using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace RewardPredictorMod;

public sealed class RelicPickupOutcome
{
    public List<CardModel> Cards { get; } = new();
    public List<RelicModel> Relics { get; } = new();
    public List<PotionModel> Potions { get; } = new();
    public List<string> SummaryLinesBbCode { get; } = new();
    public string PopupSubtitleBbCode { get; set; } = string.Empty;
    public int? ForcedColumns { get; set; }
    public int? PreferredFontSize { get; set; }

    public bool HasAnyResult => Cards.Count > 0 || Relics.Count > 0 || Potions.Count > 0 || SummaryLinesBbCode.Count > 0;
}

/// <summary>
/// 全 29 種の取得時ランダムレリック（エンシェント＋通常/ショップ/イベントレリック：砥石・戦化粧・太陽系儀・大釜等）に加え、
/// 銀のるつぼ（最初3戦闘）・ブラックスター（最初2エリート）・溶岩石（Act1ボス）・ネオーの骨（連鎖再帰予測）を
/// 副作用なしで完全シミュレートし、ホバー表示と詳細GUIのルート引き継ぎ RNG 消費の両方を統一提供する。
/// </summary>
public static class AncientRelicPredictor
{
    private static readonly PropertyInfo? RarityOddsCurrentValueProp =
        AccessTools.Property(typeof(CardRarityOdds), nameof(CardRarityOdds.CurrentValue));

    public static string PredictRelicOutcome(
        Player? player,
        RelicModel? relic,
        Rng currentRewardRng,
        float currentRarityOdds,
        bool useBbCode = false)
    {
        if (player?.RunState == null || relic == null) return string.Empty;
        RelicPickupOutcome outcome = PredictRelicPickup(
            player,
            relic,
            currentRewardRng,
            currentRarityOdds,
            player.PlayerOdds?.PotionReward?.CurrentValue ?? 0.4f,
            player.RelicGrabBag != null ? RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable()) : null);
        if (!outcome.HasAnyResult) return string.Empty;
        string joined = string.Join(" | ", outcome.SummaryLinesBbCode);
        return useBbCode ? joined : UiFormatHelper.CleanRichText(joined);
    }

    /// <summary>
    /// 指定レリックを取得した際の具体的な結果（カード・レリック・ポーション・変化/強化・連鎖結果）を予測する。
    /// ゲーム本体状態へは一切副作用を残さない。
    /// </summary>
    public static RelicPickupOutcome PredictRelicPickup(
        Player player,
        RelicModel relic,
        Rng? rewardRngOverride = null,
        float? rarityOddsOverride = null,
        float? potionOddsOverride = null,
        RelicGrabBag? bagOverride = null,
        Rng? transformRngOverride = null,
        Rng? nonCombatRngOverride = null,
        int recursionDepth = 0)
    {
        var outcome = new RelicPickupOutcome();
        if (player?.RunState == null || relic == null || recursionDepth > 3) return outcome;

        SerializablePlayerRngSet? savedPlayerRng = player.PlayerRng?.ToSerializable();
        float savedRarityOdds = player.PlayerOdds?.CardRarity?.CurrentValue ?? 0f;
        SerializableRelicGrabBag? savedPlayerBag = player.RelicGrabBag?.ToSerializable();
        SerializableRelicGrabBag? savedSharedBag = player.RunState.SharedRelicGrabBag?.ToSerializable();

        Rng rewardRng = rewardRngOverride != null
            ? new Rng(rewardRngOverride.ToSerializable())
            : new Rng(player.PlayerRng!.Rewards.ToSerializable());
        Rng? transformRng = transformRngOverride != null
            ? new Rng(transformRngOverride.ToSerializable())
            : (player.PlayerRng?.Transformations != null ? new Rng(player.PlayerRng.Transformations.ToSerializable()) : null);
        Rng? nonCombatRng = nonCombatRngOverride != null
            ? new Rng(nonCombatRngOverride.ToSerializable())
            : (player.PlayerRng?.NonCombatGeneration != null ? new Rng(player.PlayerRng.NonCombatGeneration.ToSerializable()) : null);
        RelicGrabBag? playerBag = bagOverride != null
            ? RelicGrabBag.FromSerializable(bagOverride.ToSerializable())
            : (savedPlayerBag != null ? RelicGrabBag.FromSerializable(savedPlayerBag) : null);

        float rarityOdds = rarityOddsOverride ?? savedRarityOdds;
        float potionOdds = potionOddsOverride ?? (player.PlayerOdds?.PotionReward?.CurrentValue ?? 0.4f);

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;
            SimulateRelicPickupCore(
                player,
                relic,
                rewardRng,
                ref rarityOdds,
                ref potionOdds,
                playerBag,
                transformRng,
                nonCombatRng,
                SimulatedRelicContext.FromPlayer(player),
                outcome,
                recursionDepth);
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[AncientRelicPredictor] レリック予測エラー ({relic.Id.Entry}): {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
            try
            {
                if (savedPlayerRng != null) player.PlayerRng?.LoadFromSerializable(savedPlayerRng);
                if (player.PlayerOdds?.CardRarity != null) RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, savedRarityOdds);
                if (savedPlayerBag != null) player.RelicGrabBag?.LoadFromSerializable(savedPlayerBag);
                if (savedSharedBag != null) player.RunState.SharedRelicGrabBag?.LoadFromSerializable(savedSharedBag);
            }
            catch { }
        }

        return outcome;
    }

    /// <summary>
    /// 詳細GUIで選択中のエンシェントレリックを取得したと仮定し、carry の RNG / レア率 / GrabBag /
    /// 報酬修飾レリック状態（銀のるつぼ・ブラックスター・マニ車・ホワイトスター等）をすべて進める。
    /// </summary>
    public static void AdvanceCarryStateForAssumedRelic(Player player, RelicModel? relic, CrossActCarryState carry)
    {
        if (player?.RunState == null || relic == null || carry == null) return;

        SerializablePlayerRngSet? savedPlayerRng = player.PlayerRng?.ToSerializable();
        float savedRarityOdds = player.PlayerOdds?.CardRarity?.CurrentValue ?? carry.RarityOdds;
        SerializableRelicGrabBag? savedPlayerBag = player.RelicGrabBag?.ToSerializable();
        SerializableRelicGrabBag? savedSharedBag = player.RunState.SharedRelicGrabBag?.ToSerializable();

        Rng? transformRng = player.PlayerRng?.Transformations != null
            ? new Rng(player.PlayerRng.Transformations.ToSerializable())
            : null;
        Rng? nonCombatRng = player.PlayerRng?.NonCombatGeneration != null
            ? new Rng(player.PlayerRng.NonCombatGeneration.ToSerializable())
            : null;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;
            float rarity = carry.RarityOdds;
            float potion = carry.PotionOdds;
            carry.RelicCtx.RegisterRelic(relic, isNewlyAssumed: true);

            // 取得時即発 RNG 消費系のみ carry の RNG / Bag / 確率へ正確に反映（将来戦の覗き見系は進めない）
            if (relic.Id.Entry is not ("SILVER_CRUCIBLE" or "BLACK_STAR" or "SILKEN_TRESS" or "LAVA_ROCK"))
            {
                var sink = new RelicPickupOutcome();
                SimulateRelicPickupCore(
                    player,
                    relic,
                    carry.RewardRng,
                    ref rarity,
                    ref potion,
                    carry.PlayerRelicBag,
                    transformRng,
                    nonCombatRng,
                    carry.RelicCtx,
                    sink,
                    recursionDepth: 0,
                    isCarryAdvance: true);
                carry.RarityOdds = rarity;
                carry.PotionOdds = potion;
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[AncientRelicPredictor] 仮定レリックRNG進行エラー ({relic.Id.Entry}): {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
            try
            {
                if (savedPlayerRng != null) player.PlayerRng?.LoadFromSerializable(savedPlayerRng);
                if (player.PlayerOdds?.CardRarity != null) RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, savedRarityOdds);
                if (savedPlayerBag != null) player.RelicGrabBag?.LoadFromSerializable(savedPlayerBag);
                if (savedSharedBag != null) player.RunState.SharedRelicGrabBag?.LoadFromSerializable(savedSharedBag);
            }
            catch { }
        }
    }

    private static void SimulateRelicPickupCore(
        Player player,
        RelicModel relic,
        Rng rewardRng,
        ref float rarityOdds,
        ref float potionOdds,
        RelicGrabBag? playerBag,
        Rng? transformRng,
        Rng? nonCombatRng,
        SimulatedRelicContext relicCtx,
        RelicPickupOutcome outcome,
        int recursionDepth,
        bool isCarryAdvance = false)
    {
        string id = relic.Id.Entry;
        if (player.PlayerOdds?.CardRarity != null)
        {
            RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, rarityOdds);
        }

        switch (id)
        {
            case "ARCANE_SCROLL":
            {
                int count = GetDynamicInt(relic, "Cards", 1);
                var opts = new CardCreationOptions(
                    new[] { player.Character.CardPool },
                    CardCreationSource.Other,
                    CardRarityOddsType.Uniform,
                    c => c.Rarity == CardRarity.Rare)
                    .WithFlags(CardCreationFlags.NoUpgradeRoll | CardCreationFlags.NoModifyHooks)
                    .WithRngOverride(rewardRng);
                List<CardModel> cards = ExtractCards(CardFactory.CreateForReward(player, count, opts));
                outcome.Cards.AddRange(cards);
                if (cards.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(cards));
                break;
            }

            case "HEFTY_TABLET":
            {
                int count = GetDynamicInt(relic, "Cards", 3);
                var opts = new CardCreationOptions(
                    new[] { player.Character.CardPool },
                    CardCreationSource.Other,
                    CardRarityOddsType.Uniform,
                    c => c.Rarity == CardRarity.Rare)
                    .WithFlags(CardCreationFlags.NoUpgradeRoll | CardCreationFlags.NoModifyHooks)
                    .WithRngOverride(rewardRng);
                List<CardModel> cards = ExtractCards(CardFactory.CreateForReward(player, count, opts));
                outcome.ForcedColumns = 3;
                outcome.Cards.AddRange(cards);
                if (cards.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(cards));
                break;
            }

            case "LEAD_PAPERWEIGHT":
            {
                var opts = new CardCreationOptions(
                    new[] { ModelDb.CardPool<ColorlessCardPool>() },
                    CardCreationSource.Other,
                    CardRarityOddsType.RegularEncounter)
                    .WithFlags(CardCreationFlags.NoModifyHooks)
                    .WithRngOverride(rewardRng);
                List<CardModel> cards = ExtractCards(CardFactory.CreateForReward(player, 2, opts));
                outcome.Cards.AddRange(cards);
                if (cards.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(cards));
                break;
            }

            case "MASSIVE_SCROLL":
            {
                var opts = new CardCreationOptions(
                    new[] { player.Character.CardPool, ModelDb.CardPool<ColorlessCardPool>() },
                    CardCreationSource.Other,
                    CardRarityOddsType.RegularEncounter)
                    .WithFlags(CardCreationFlags.NoModifyHooks)
                    .WithRngOverride(rewardRng);
                List<CardModel> cards = ExtractCards(CardFactory.CreateForReward(player, 3, opts));
                outcome.ForcedColumns = 3;
                outcome.Cards.AddRange(cards);
                if (cards.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(cards));
                break;
            }

            case "SCROLL_BOXES":
            {
                var bundles = ScrollBoxes.GenerateRandomBundles(player, rewardRng);
                if (bundles != null && bundles.Count > 0)
                {
                    outcome.ForcedColumns = 3;
                    for (int i = 0; i < bundles.Count; i++)
                    {
                        var bCards = bundles[i].Where(c => c != null).ToList();
                        outcome.Cards.AddRange(bCards);
                        outcome.SummaryLinesBbCode.Add($"束{i + 1}: {FormatCardList(bCards)}");
                    }
                    outcome.PopupSubtitleBbCode = string.Join("\n", outcome.SummaryLinesBbCode);
                }
                break;
            }

            case "ORRERY":
            {
                int bundles = GetDynamicInt(relic, "Cards", 5);
                outcome.ForcedColumns = 3;
                var sub = new List<string>();
                for (int b = 0; b < bundles; b++)
                {
                    var opts = new CardCreationOptions(
                        new[] { player.Character.CardPool },
                        CardCreationSource.Other,
                        CardRarityOddsType.RegularEncounter)
                        .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.NoModifyHooks)
                        .WithRngOverride(rewardRng);
                    List<CardModel> cards = ApplyNonCombatRewardModifiers(player, ExtractCards(CardFactory.CreateForReward(player, 3, opts)), rewardRng, relicCtx);
                    outcome.Cards.AddRange(cards);
                    string line = $"{b + 1}: {FormatCardList(cards)}";
                    outcome.SummaryLinesBbCode.Add(line);
                    sub.Add(line);
                }
                // 15枚ポップアップ時は上部にコンパクト一覧ではなく実カードのみでも見やすいよう最大9枚表示＋残り一覧
                if (outcome.Cards.Count > 9)
                {
                    outcome.PopupSubtitleBbCode = string.Join("\n", sub);
                }
                break;
            }

            case "LOST_COFFER":
            {
                var opts = new CardCreationOptions(
                    new[] { player.Character.CardPool },
                    CardCreationSource.Other,
                    CardRarityOddsType.RegularEncounter)
                    .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.NoModifyHooks)
                    .WithRngOverride(rewardRng);
                List<CardModel> cards = ApplyNonCombatRewardModifiers(player, ExtractCards(CardFactory.CreateForReward(player, 3, opts)), rewardRng, relicCtx);
                PotionModel? potion = PotionFactory.CreateRandomPotionOutOfCombat(player, rewardRng);
                outcome.ForcedColumns = 3;
                outcome.Cards.AddRange(cards);
                if (potion != null)
                {
                    outcome.Potions.Add(potion);
                    string potBb = UiFormatHelper.FormatPotionBbCode(potion, iconSize: 22);
                    outcome.PopupSubtitleBbCode = potBb;
                    outcome.SummaryLinesBbCode.Add($"{FormatCardList(cards)} / {potBb}");
                }
                else if (cards.Count > 0)
                {
                    outcome.SummaryLinesBbCode.Add(FormatCardList(cards));
                }
                break;
            }

            case "CAULDRON":
            {
                int count = GetDynamicInt(relic, "Potions", 5);
                for (int i = 0; i < count; i++)
                {
                    PotionModel? pot = PotionFactory.CreateRandomPotionOutOfCombat(player, rewardRng);
                    if (pot != null)
                    {
                        outcome.Potions.Add(pot);
                        outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
                    }
                }
                break;
            }

            case "PHIAL_HOLSTER":
            case "ALCHEMICAL_COFFER":
            {
                if (nonCombatRng == null) break;
                int count = id == "ALCHEMICAL_COFFER"
                    ? GetDynamicInt(relic, "PotionSlots", GetDynamicInt(relic, "Potions", 4))
                    : GetDynamicInt(relic, "Potions", 3);
                var potions = PotionFactory.CreateRandomPotionsOutOfCombat(player, count, nonCombatRng);
                foreach (PotionModel pot in potions)
                {
                    if (pot == null) continue;
                    outcome.Potions.Add(pot);
                    outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
                }
                break;
            }

            case "SMALL_CAPSULE":
            case "LARGE_CAPSULE":
            case "TOY_BOX":
            {
                if (playerBag == null) break;
                int count = id switch
                {
                    "SMALL_CAPSULE" => 1,
                    "LARGE_CAPSULE" => GetDynamicInt(relic, "Relics", 2),
                    _ => GetDynamicInt(relic, "Relics", 5)
                };
                var pulled = new List<RelicModel>();
                for (int i = 0; i < count; i++)
                {
                    RelicRarity r = RelicFactory.RollRarity(rewardRng);
                    RelicModel? got = playerBag.PullFromFront(r, player.RunState) ?? RelicFactory.FallbackRelic;
                    if (got != null)
                    {
                        pulled.Add(got);
                        outcome.Relics.Add(got);
                        if (id == "TOY_BOX")
                        {
                            outcome.PreferredFontSize = 18;
                            string toyName = $"おもちゃの{UiFormatHelper.GetRelicPlainName(got)}";
                            outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCodeWithLabel(got, toyName, iconSize: 30));
                        }
                        else
                        {
                            outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(got, iconSize: 22));
                        }
                    }
                }
                // 取得したレリックに即発ランダム効果がある場合は再帰的に中身も表示＆carry反映
                foreach (RelicModel got in pulled)
                {
                    relicCtx.RegisterRelic(got, isNewlyAssumed: true);
                    if (recursionDepth < 2 && HasImmediatePickupEffect(got.Id.Entry))
                    {
                        var nested = new RelicPickupOutcome();
                        SimulateRelicPickupCore(player, got, rewardRng, ref rarityOdds, ref potionOdds, playerBag, transformRng, nonCombatRng, relicCtx, nested, recursionDepth + 1, isCarryAdvance);
                        AppendNestedOutcome(got, nested, outcome);
                    }
                }
                break;
            }

            case "CALLING_BELL":
            {
                if (playerBag == null) break;
                RelicRarity[] rarities = { RelicRarity.Common, RelicRarity.Uncommon, RelicRarity.Rare };
                var pulled = new List<RelicModel>();
                foreach (RelicRarity r in rarities)
                {
                    RelicModel? got = playerBag.PullFromFront(r, player.RunState) ?? RelicFactory.FallbackRelic;
                    if (got != null)
                    {
                        pulled.Add(got);
                        outcome.Relics.Add(got);
                        outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(got, iconSize: 22));
                    }
                }
                foreach (RelicModel got in pulled)
                {
                    relicCtx.RegisterRelic(got, isNewlyAssumed: true);
                    if (recursionDepth < 2 && HasImmediatePickupEffect(got.Id.Entry))
                    {
                        var nested = new RelicPickupOutcome();
                        SimulateRelicPickupCore(player, got, rewardRng, ref rarityOdds, ref potionOdds, playerBag, transformRng, nonCombatRng, relicCtx, nested, recursionDepth + 1, isCarryAdvance);
                        AppendNestedOutcome(got, nested, outcome);
                    }
                }
                break;
            }

            case "NEOWS_BONES":
            {
                if (nonCombatRng == null) break;
                int relicCount = GetDynamicInt(relic, "Relics", 2);
                int curseCount = GetDynamicInt(relic, "Curses", 2);

                var pool = new List<RelicModel>();
                try
                {
                    AncientEventModel? neow = ModelDb.Event<Neow>();
                    if (neow?.AllPossibleOptions != null)
                    {
                        foreach (var opt in neow.AllPossibleOptions)
                        {
                            if (opt?.Relic != null && opt.Relic is not NeowsBones && !pool.Any(x => x.Id.Equals(opt.Relic.Id)))
                            {
                                pool.Add(opt.Relic);
                            }
                        }
                    }
                }
                catch { }

                if (pool.Count > 0)
                {
                    // NeowsBones は NonCombatGeneration で UnstableShuffle → 先頭 relicCount 個を取得
                    pool.UnstableShuffle(nonCombatRng);
                    List<RelicModel> granted = pool.Take(relicCount).ToList();
                    foreach (RelicModel r in granted)
                    {
                        outcome.Relics.Add(r);
                        outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r, iconSize: 22));
                    }
                    // ネオーの骨の先で得た各レリックの効果を再帰的にすべて予測！
                    foreach (RelicModel r in granted)
                    {
                        relicCtx.RegisterRelic(r, isNewlyAssumed: true);
                        if (recursionDepth < 2)
                        {
                            var nested = new RelicPickupOutcome();
                            SimulateRelicPickupCore(player, r, rewardRng, ref rarityOdds, ref potionOdds, playerBag, transformRng, nonCombatRng, relicCtx, nested, recursionDepth + 1, isCarryAdvance);
                            AppendNestedOutcome(r, nested, outcome);
                        }
                    }
                    // 呪い予測（NonCombatGeneration から重複なし抽出）
                    List<CardModel> curses = PredictUnlockedCurses(player, nonCombatRng, curseCount);
                    if (curses.Count > 0)
                    {
                        outcome.SummaryLinesBbCode.Add($"[color=#FF8888]呪い: {FormatCardList(curses)}[/color]");
                        if (outcome.Cards.Count > 0)
                        {
                            outcome.PopupSubtitleBbCode = string.Join("\n", outcome.SummaryLinesBbCode);
                        }
                    }
                }
                break;
            }

            case "DISTINGUISHED_CAPE":
            {
                if (nonCombatRng == null) break;
                int curseCount = GetDynamicInt(relic, "Curses", 2);
                List<CardModel> curses = PredictUnlockedCurses(player, nonCombatRng, curseCount);
                outcome.Cards.AddRange(curses);
                if (curses.Count > 0) outcome.SummaryLinesBbCode.Add($"[color=#FF8888]{FormatCardList(curses)}[/color]");
                break;
            }

            case "WHETSTONE":
            {
                if (nonCombatRng == null) break;
                int count = GetDynamicInt(relic, "Cards", 2);
                List<CardModel> targets = PredictShuffledUpgrades(player, nonCombatRng, count, c => c.Type == CardType.Attack && c.IsUpgradable);
                outcome.Cards.AddRange(targets);
                if (targets.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(targets));
                break;
            }

            case "WAR_PAINT":
            {
                if (nonCombatRng == null) break;
                int count = GetDynamicInt(relic, "Cards", 2);
                List<CardModel> targets = PredictShuffledUpgrades(player, nonCombatRng, count, c => c.Type == CardType.Skill && c.IsUpgradable);
                outcome.Cards.AddRange(targets);
                if (targets.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(targets));
                break;
            }

            case "FRAGRANT_MUSHROOM":
            case "SAND_CASTLE":
            {
                if (nonCombatRng == null) break;
                int count = GetDynamicInt(relic, "Cards", id == "SAND_CASTLE" ? 6 : 2);
                List<CardModel> targets = PredictShuffledUpgrades(player, nonCombatRng, count, c => c.IsUpgradable);
                outcome.Cards.AddRange(targets);
                if (targets.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(targets));
                break;
            }

            case "BEAUTIFUL_BRACELET":
            {
                if (nonCombatRng == null) break;
                int count = GetDynamicInt(relic, "Cards", 3);
                int swiftAmt = GetDynamicInt(relic, "Swift", 3);
                EnchantmentModel swift = ModelDb.Enchantment<Swift>();
                List<CardModel> pool = player.Deck.Cards.Where(c => c != null && swift.CanEnchant(c)).ToList();
                List<CardModel> picked = pool.TakeRandom(count, nonCombatRng).ToList();
                foreach (CardModel c in picked)
                {
                    CardModel preview = ApplyEnchantClone(c, swift, swiftAmt);
                    outcome.Cards.Add(preview);
                }
                if (outcome.Cards.Count > 0) outcome.SummaryLinesBbCode.Add(FormatCardList(outcome.Cards));
                break;
            }

            case "NEW_LEAF":
            {
                if (transformRng == null) break;
                int count = GetDynamicInt(relic, "Cards", 1);
                AppendDeckTransformPreview(player, transformRng, count, upgradeResult: false, outcome);
                break;
            }

            case "ASTROLABE":
            {
                if (transformRng == null) break;
                int count = GetDynamicInt(relic, "Cards", 3);
                outcome.ForcedColumns = 3;
                AppendDeckTransformPreview(player, transformRng, count, upgradeResult: true, outcome);
                break;
            }

            case "LEAFY_POULTICE":
            {
                if (transformRng == null) break;
                CardModel? strike = player.Deck?.Cards?.FirstOrDefault(c => c.Rarity == CardRarity.Basic && c.Tags.Contains(CardTag.Strike));
                CardModel? defend = player.Deck?.Cards?.FirstOrDefault(c => c.Rarity == CardRarity.Basic && c.Tags.Contains(CardTag.Defend));
                var lines = new List<string>();
                if (strike != null)
                {
                    CardModel? res = CardFactory.CreateRandomCardForTransform(strike, false, transformRng);
                    if (res != null) { outcome.Cards.Add(res); lines.Add($"{UiFormatHelper.EscapeBbCode(strike.Title)}→{UiFormatHelper.EscapeBbCode(res.Title)}"); }
                }
                if (defend != null)
                {
                    CardModel? res = CardFactory.CreateRandomCardForTransform(defend, false, transformRng);
                    if (res != null) { outcome.Cards.Add(res); lines.Add($"{UiFormatHelper.EscapeBbCode(defend.Title)}→{UiFormatHelper.EscapeBbCode(res.Title)}"); }
                }
                if (lines.Count > 0)
                {
                    outcome.SummaryLinesBbCode.AddRange(lines);
                    outcome.PopupSubtitleBbCode = string.Join("\n", lines);
                }
                break;
            }

            case "PANDORAS_BOX":
            {
                if (transformRng == null || player.Deck?.Cards == null) break;
                var targets = player.Deck.Cards
                    .Where(c => c.Rarity == CardRarity.Basic && (c.Tags.Contains(CardTag.Strike) || c.Tags.Contains(CardTag.Defend)) && c.IsRemovable)
                    .ToList();
                foreach (CardModel card in targets)
                {
                    CardModel? res = CardFactory.CreateRandomCardForTransform(card, false, transformRng);
                    if (res != null) outcome.Cards.Add(res);
                }
                if (outcome.Cards.Count > 0)
                {
                    outcome.SummaryLinesBbCode.Add($"全変化先({outcome.Cards.Count}枚): {FormatCardList(outcome.Cards)}");
                }
                break;
            }

            case "KALEIDOSCOPE":
            {
                if (nonCombatRng == null || player.UnlockState?.CharacterCardPools == null) break;
                outcome.ForcedColumns = 3;
                for (int bundle = 0; bundle < 2; bundle++)
                {
                    var otherPools = player.UnlockState.CharacterCardPools
                        .Where(p => p != null && !p.Id.Equals(player.Character.CardPool.Id))
                        .ToList();
                    otherPools.StableShuffle(nonCombatRng);
                    var bCards = new List<CardModel>();
                    foreach (CardPoolModel pool in otherPools.Take(3))
                    {
                        var opts = new CardCreationOptions(new[] { pool }, CardCreationSource.Other, CardRarityOddsType.RegularEncounter)
                            .WithFlags(CardCreationFlags.NoCardPoolModifications | CardCreationFlags.NoModifyHooks)
                            .WithRngOverride(rewardRng);
                        CardModel? c = CardFactory.CreateForReward(player, 1, opts).FirstOrDefault()?.Card;
                        if (c != null) bCards.Add(c);
                    }
                    bCards = ApplyNonCombatRewardModifiers(player, bCards, rewardRng, relicCtx);
                    outcome.Cards.AddRange(bCards);
                    if (bCards.Count > 0) outcome.SummaryLinesBbCode.Add($"報酬{bundle + 1}: {FormatCardList(bCards)}");
                }
                break;
            }

            case "GLASS_EYE":
            {
                outcome.ForcedColumns = 3;
                CardRarity[] rarities = { CardRarity.Common, CardRarity.Common, CardRarity.Uncommon, CardRarity.Uncommon, CardRarity.Rare };
                var sub = new List<string>();
                for (int i = 0; i < rarities.Length; i++)
                {
                    CardRarity r = rarities[i];
                    var opts = CardCreationOptions
                        .ForNonCombatWithUniformOdds(new[] { player.Character.CardPool }, c => c.Rarity == r)
                        .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.IsCardReward | CardCreationFlags.NoModifyHooks)
                        .WithRngOverride(rewardRng);
                    List<CardModel> cards = ApplyNonCombatRewardModifiers(player, ExtractCards(CardFactory.CreateForReward(player, 3, opts)), rewardRng, relicCtx);
                    outcome.Cards.AddRange(cards);
                    string line = $"{i + 1}({RarityShort(r)}): {FormatCardList(cards)}";
                    outcome.SummaryLinesBbCode.Add(line);
                    sub.Add(line);
                }
                outcome.PopupSubtitleBbCode = string.Join("\n", sub);
                break;
            }

            case "SEA_GLASS":
            {
                if (relic is SeaGlass seaGlass && seaGlass.CharacterId != null)
                {
                    CharacterModel? targetChar = ModelDb.GetByIdOrNull<CharacterModel>(seaGlass.CharacterId);
                    if (targetChar == null) break;
                    CardPoolModel pool = targetChar.CardPool;
                    int total = GetDynamicInt(relic, "Cards", 15);
                    int perRarity = Math.Max(1, total / 3);
                    outcome.ForcedColumns = Math.Min(5, perRarity);
                    var sub = new List<string>();
                    foreach (CardRarity r in new[] { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare })
                    {
                        var opts = CardCreationOptions
                            .ForNonCombatWithUniformOdds(new[] { pool }, c => c.Rarity == r)
                            .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications | CardCreationFlags.NoModifyHooks)
                            .WithRngOverride(rewardRng);
                        List<CardModel> cards = ExtractCards(CardFactory.CreateForReward(player, perRarity, opts));
                        outcome.Cards.AddRange(cards);
                        string line = $"{RarityShort(r)}: {FormatCardList(cards)}";
                        outcome.SummaryLinesBbCode.Add(line);
                        sub.Add(line);
                    }
                    outcome.PopupSubtitleBbCode = string.Join("\n", sub);
                }
                break;
            }

            case "SILVER_CRUCIBLE":
            {
                if (isCarryAdvance) break;
                // 最初の3戦闘（通常戦前提・イベント非経由）の強化済みカード報酬を親切表示
                var simRng = new Rng(rewardRng.ToSerializable());
                float simPot = potionOdds;
                float simRar = rarityOdds;
                var simCtx = relicCtx.Clone();
                simCtx.RegisterRelic(relic, isNewlyAssumed: true);
                outcome.ForcedColumns = 3;
                var sub = new List<string>();
                for (int cIdx = 1; cIdx <= 3; cIdx++)
                {
                    CombatSimResult sim = CombatSimulator.SimulateSingleCombat(player, simRng, simPot, simRar, RoomType.Monster, playerBag, simCtx);
                    simRng = sim.NextRng;
                    simPot = sim.NextPotionOdds;
                    simRar = sim.NextRarityOdds;
                    var rowCards = sim.Cards.OfType<CardModel>().ToList();
                    outcome.Cards.AddRange(rowCards);
                    string line = $"{cIdx}戦目: {CombatSimulator.FormatCardModels(rowCards)}";
                    outcome.SummaryLinesBbCode.Add(line);
                    sub.Add(line);
                }
                outcome.PopupSubtitleBbCode = string.Join("\n", sub);
                break;
            }

            case "SILKEN_TRESS":
            {
                if (isCarryAdvance) break;
                var simRng = new Rng(rewardRng.ToSerializable());
                var simCtx = relicCtx.Clone();
                simCtx.RegisterRelic(relic, isNewlyAssumed: true);
                CombatSimResult sim = CombatSimulator.SimulateSingleCombat(player, simRng, potionOdds, rarityOdds, RoomType.Monster, playerBag, simCtx);
                var rowCards = sim.Cards.OfType<CardModel>().ToList();
                outcome.ForcedColumns = 3;
                outcome.Cards.AddRange(rowCards);
                if (rowCards.Count > 0) outcome.SummaryLinesBbCode.Add($"次戦報酬: {CombatSimulator.FormatCardModels(rowCards)}");
                break;
            }

            case "BLACK_STAR":
            {
                if (isCarryAdvance || playerBag == null) break;
                // 最初の2エリートで増加する追加レリックを表示（通常戦を挟まない基準）
                var simRng = new Rng(rewardRng.ToSerializable());
                var simBag = RelicGrabBag.FromSerializable(playerBag.ToSerializable());
                float simPot = potionOdds;
                float simRar = rarityOdds;
                var simCtx = relicCtx.Clone();
                simCtx.RegisterRelic(relic, isNewlyAssumed: true);
                for (int eIdx = 1; eIdx <= 2; eIdx++)
                {
                    CombatSimResult sim = CombatSimulator.SimulateSingleCombat(player, simRng, simPot, simRar, RoomType.Elite, simBag, simCtx);
                    simRng = sim.NextRng;
                    simPot = sim.NextPotionOdds;
                    simRar = sim.NextRarityOdds;
                    if (sim.EliteRelic != null) outcome.Relics.Add(sim.EliteRelic);
                    RelicModel? bonus = sim.ExtraRelics?.FirstOrDefault();
                    if (bonus != null)
                    {
                        outcome.Relics.Add(bonus);
                        string normStr = sim.EliteRelic != null ? UiFormatHelper.FormatRelicBbCode(sim.EliteRelic, iconSize: 20) : "-";
                        string addStr = UiFormatHelper.FormatRelicBbCode(bonus, iconSize: 20);
                        outcome.SummaryLinesBbCode.Add($"エリート{eIdx}: {normStr} ＋ {addStr}");
                    }
                }
                break;
            }

            case "LAVA_ROCK":
            {
                if (isCarryAdvance || playerBag == null) break;
                var simRng = new Rng(rewardRng.ToSerializable());
                var simBag = RelicGrabBag.FromSerializable(playerBag.ToSerializable());
                var r1 = PullRelic(player, simRng, simBag);
                var r2 = PullRelic(player, simRng, simBag);
                if (r1 != null) { outcome.Relics.Add(r1); outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r1, iconSize: 22)); }
                if (r2 != null) { outcome.Relics.Add(r2); outcome.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r2, iconSize: 22)); }
                break;
            }
        }

        if (player.PlayerOdds?.CardRarity != null)
        {
            rarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
        }
    }

    private static bool HasImmediatePickupEffect(string relicId) => relicId is
        "ARCANE_SCROLL" or "HEFTY_TABLET" or "LEAD_PAPERWEIGHT" or "MASSIVE_SCROLL" or
        "SCROLL_BOXES" or "ORRERY" or "LOST_COFFER" or "CAULDRON" or "PHIAL_HOLSTER" or
        "ALCHEMICAL_COFFER" or "SMALL_CAPSULE" or "LARGE_CAPSULE" or "TOY_BOX" or
        "CALLING_BELL" or "NEOWS_BONES" or "DISTINGUISHED_CAPE" or "WHETSTONE" or
        "WAR_PAINT" or "FRAGRANT_MUSHROOM" or "SAND_CASTLE" or "BEAUTIFUL_BRACELET" or
        "NEW_LEAF" or "ASTROLABE" or "LEAFY_POULTICE" or "PANDORAS_BOX" or
        "KALEIDOSCOPE" or "GLASS_EYE" or "SEA_GLASS";

    private static void AppendNestedOutcome(RelicModel sourceRelic, RelicPickupOutcome nested, RelicPickupOutcome target)
    {
        if (!nested.HasAnyResult) return;
        string srcName = UiFormatHelper.EscapeBbCode(UiFormatHelper.GetRelicPlainName(sourceRelic));
        foreach (string line in nested.SummaryLinesBbCode)
        {
            target.SummaryLinesBbCode.Add($"  └ [{srcName}] {line}");
        }
        target.Cards.AddRange(nested.Cards);
        target.Relics.AddRange(nested.Relics);
        target.Potions.AddRange(nested.Potions);
        if (target.Cards.Count > 0)
        {
            target.PopupSubtitleBbCode = string.Join("\n", target.SummaryLinesBbCode);
        }
    }

    private static List<CardModel> ApplyNonCombatRewardModifiers(Player player, List<CardModel> cards, Rng rewardRng, SimulatedRelicContext relicCtx)
    {
        bool useSilver = relicCtx.SilverCrucibleRemaining > 0;
        if (useSilver) relicCtx.SilverCrucibleRemaining--;

        for (int i = 0; i < cards.Count; i++)
        {
            CardModel c = cards[i];
            bool upg = useSilver
                || (relicCtx.HasFrozenEgg && c.Type == CardType.Power)
                || (relicCtx.HasMoltenEgg && c.Type == CardType.Attack)
                || (relicCtx.HasToxicEgg && c.Type == CardType.Skill);
            if (upg && c.IsUpgradable) cards[i] = CloneAndUpgrade(c);
            if (relicCtx.HasGlitter) cards[i] = ApplyEnchantClone(cards[i], ModelDb.Enchantment<Glam>(), 1);
            if (relicCtx.HasFresnelLens) cards[i] = ApplyEnchantClone(cards[i], ModelDb.Enchantment<Nimble>(), 2);
        }

        if (relicCtx.HasWingCharm && cards.Count > 0)
        {
            EnchantmentModel swift = ModelDb.Enchantment<Swift>();
            var indices = new List<int>();
            for (int i = 0; i < cards.Count; i++) if (swift.CanEnchant(cards[i])) indices.Add(i);
            if (indices.Count > 0)
            {
                int idx = rewardRng.NextItem(indices);
                cards[idx] = ApplyEnchantClone(cards[idx], swift, 1);
            }
        }
        return cards;
    }

    private static void AppendDeckTransformPreview(Player player, Rng transformRng, int count, bool upgradeResult, RelicPickupOutcome outcome)
    {
        List<CardModel> deckCards = player.Deck?.Cards?.Where(c => c != null && c.IsTransformable).ToList() ?? new();
        if (deckCards.Count == 0) return;

        CardModel sample = deckCards.FirstOrDefault(c => c.Pool != null && c.Pool.Id.Equals(player.Character.CardPool.Id)) ?? deckCards[0];
        var lines = new List<string>();

        for (int i = 0; i < count; i++)
        {
            CardModel? res = CardFactory.CreateRandomCardForTransform(sample, isInCombat: false, transformRng);
            if (res == null) break;
            if (upgradeResult) res = CloneAndUpgrade(res);
            outcome.Cards.Add(res);
            string label = count > 1 ? $"{i + 1}枚目: " : string.Empty;
            lines.Add($"{label}{UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(res))}");
        }
        if (lines.Count > 0)
        {
            outcome.SummaryLinesBbCode.AddRange(lines);
        }
    }

    private static List<CardModel> PredictShuffledUpgrades(Player player, Rng nonCombatRng, int count, Func<CardModel, bool> filter)
    {
        List<CardModel> pool = player.Deck?.Cards?.Where(c => c != null && filter(c)).ToList() ?? new();
        if (pool.Count == 0) return new List<CardModel>();
        pool.StableShuffle(nonCombatRng);
        return pool.Take(count).Select(CloneAndUpgrade).ToList();
    }

    private static List<CardModel> PredictUnlockedCurses(Player player, Rng nonCombatRng, int count)
    {
        var list = new List<CardModel>();
        List<CardModel> pool = ModelDb.CardPool<CurseCardPool>()
            .GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
            .Where(c => c.CanBeGeneratedByModifiers)
            .OrderBy(c => c.Id)
            .ToList();
        for (int i = 0; i < count && pool.Count > 0; i++)
        {
            CardModel? picked = nonCombatRng.NextItem(pool);
            if (picked != null)
            {
                pool.Remove(picked);
                list.Add(picked);
            }
        }
        return list;
    }

    private static RelicModel? PullRelic(Player player, Rng rng, RelicGrabBag bag)
    {
        RelicRarity rarity = RelicFactory.RollRarity(rng);
        return bag.PullFromFront(rarity, player.RunState) ?? RelicFactory.FallbackRelic;
    }

    private static List<CardModel> ExtractCards(IEnumerable<CardCreationResult>? results)
    {
        var list = new List<CardModel>();
        if (results == null) return list;
        foreach (CardCreationResult r in results) if (r?.Card != null) list.Add(r.Card);
        return list;
    }

    private static CardModel CloneAndUpgrade(CardModel src)
    {
        try
        {
            CardModel clone = src.CreateClone();
            if (clone.IsUpgradable)
            {
                clone.UpgradeInternal(silent: true);
                clone.FinalizeUpgradeInternal();
            }
            return clone;
        }
        catch { return src; }
    }

    private static CardModel ApplyEnchantClone(CardModel src, EnchantmentModel canonicalEnchant, int amount)
    {
        try
        {
            if (!canonicalEnchant.CanEnchant(src)) return src;
            CardModel clone = src.CreateClone();
            EnchantmentModel mut = canonicalEnchant.ToMutable();
            clone.EnchantInternal(mut, amount);
            mut.ModifyCard();
            return clone;
        }
        catch { return src; }
    }

    private static int GetDynamicInt(RelicModel relic, string varName, int fallback)
    {
        try
        {
            if (relic.DynamicVars != null && relic.DynamicVars.TryGetValue(varName, out DynamicVar? dv) && dv != null && dv.IntValue > 0)
            {
                return dv.IntValue;
            }
        }
        catch { }
        return fallback;
    }

    private static string FormatCardList(IReadOnlyList<CardModel> cards)
    {
        return string.Join(" / ", cards.Select(c => UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(c))));
    }

    private static string RarityShort(CardRarity r) => r switch
    {
        CardRarity.Common => "C",
        CardRarity.Uncommon => "U",
        CardRarity.Rare => "R",
        _ => r.ToString()
    };
}
