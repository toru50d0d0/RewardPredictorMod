using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// 戦闘報酬に影響する所持・仮定レリック群（長持ちキャンディ・ホワイトスター・マニ車・翼のチャーム・
/// 銀のるつぼ・ブラックスター・溶岩石・ウォンゴのミステリーボックス・各種卵等）のシミュレート用カウンタ。
/// </summary>
public sealed class SimulatedRelicContext
{
    public HashSet<string> AssumedRelicIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int SilverCrucibleRemaining { get; set; }
    public int LastingCandySeenCount { get; set; }
    public bool HasLastingCandy { get; set; }
    public bool HasWingCharm { get; set; }
    public bool HasPrayerWheel { get; set; }
    public bool HasWhiteStar { get; set; }
    public bool HasBlackStar { get; set; }
    public bool HasSilkenTress { get; set; }
    public bool HasGlitter { get; set; }
    public bool HasFresnelLens { get; set; }
    public bool HasFrozenEgg { get; set; }
    public bool HasMoltenEgg { get; set; }
    public bool HasToxicEgg { get; set; }
    public bool HasLavaRockPending { get; set; }
    public int WongosCombatsRemaining { get; set; }
    public bool HasShovel { get; set; }
    public bool HasDreamCatcher { get; set; }
    public bool HasTinyMailbox { get; set; }

    public static SimulatedRelicContext FromPlayer(Player? player)
    {
        var ctx = new SimulatedRelicContext();
        if (player?.Relics == null) return ctx;

        foreach (RelicModel r in player.Relics)
        {
            if (r == null || r.IsMelted) continue;
            ctx.RegisterRelic(r, isNewlyAssumed: false);
        }
        return ctx;
    }

    public SimulatedRelicContext Clone()
    {
        var copy = new SimulatedRelicContext
        {
            SilverCrucibleRemaining = SilverCrucibleRemaining,
            LastingCandySeenCount = LastingCandySeenCount,
            HasLastingCandy = HasLastingCandy,
            HasWingCharm = HasWingCharm,
            HasPrayerWheel = HasPrayerWheel,
            HasWhiteStar = HasWhiteStar,
            HasBlackStar = HasBlackStar,
            HasSilkenTress = HasSilkenTress,
            HasGlitter = HasGlitter,
            HasFresnelLens = HasFresnelLens,
            HasFrozenEgg = HasFrozenEgg,
            HasMoltenEgg = HasMoltenEgg,
            HasToxicEgg = HasToxicEgg,
            HasLavaRockPending = HasLavaRockPending,
            WongosCombatsRemaining = WongosCombatsRemaining,
            HasShovel = HasShovel,
            HasDreamCatcher = HasDreamCatcher,
            HasTinyMailbox = HasTinyMailbox
        };
        foreach (string id in AssumedRelicIds) copy.AssumedRelicIds.Add(id);
        return copy;
    }

    public void RegisterRelic(RelicModel relic, bool isNewlyAssumed)
    {
        if (relic == null) return;
        string id = relic.Id.Entry;
        if (isNewlyAssumed) AssumedRelicIds.Add(id);

        switch (id)
        {
            case "LASTING_CANDY":
                HasLastingCandy = true;
                if (!isNewlyAssumed && relic is LastingCandy lc)
                {
                    LastingCandySeenCount = lc.CombatRewardsSeen;
                }
                break;
            case "WING_CHARM":
                HasWingCharm = true;
                break;
            case "PRAYER_WHEEL":
                HasPrayerWheel = true;
                break;
            case "WHITE_STAR":
                HasWhiteStar = true;
                break;
            case "BLACK_STAR":
                HasBlackStar = true;
                break;
            case "SILVER_CRUCIBLE":
                if (isNewlyAssumed)
                {
                    SilverCrucibleRemaining = 3;
                }
                else
                {
                    int used = relic is SilverCrucible sc ? sc.TimesUsed : 0;
                    SilverCrucibleRemaining = Math.Max(0, 3 - used);
                }
                break;
            case "SILKEN_TRESS":
                if (isNewlyAssumed || !relic.IsUsedUp) HasSilkenTress = true;
                break;
            case "GLITTER":
                HasGlitter = true;
                break;
            case "FRESNEL_LENS":
                HasFresnelLens = true;
                break;
            case "FROZEN_EGG":
                HasFrozenEgg = true;
                break;
            case "MOLTEN_EGG":
                HasMoltenEgg = true;
                break;
            case "TOXIC_EGG":
                HasToxicEgg = true;
                break;
            case "LAVA_ROCK":
                if (isNewlyAssumed || (relic is LavaRock lr && !lr.HasTriggered))
                {
                    HasLavaRockPending = true;
                }
                break;
            case "WONGOS_MYSTERY_TICKET":
                if (isNewlyAssumed)
                {
                    WongosCombatsRemaining = 5;
                }
                else if (relic is WongosMysteryTicket wmt && !wmt.GaveRelic)
                {
                    WongosCombatsRemaining = Math.Max(0, 5 - wmt.CombatsFinished);
                }
                break;
            case "SHOVEL":
                HasShovel = true;
                break;
            case "DREAM_CATCHER":
                HasDreamCatcher = true;
                break;
            case "TINY_MAILBOX":
                HasTinyMailbox = true;
                break;
        }
    }
}

public record CombatSimResult(
    bool PotionDropped,
    PotionModel? DroppedPotion,
    List<object> Cards,
    RelicModel? EliteRelic,
    Rng NextRng,
    float NextPotionOdds,
    float NextRarityOdds,
    int GoldAmount = 0,
    List<List<CardModel>>? ExtraCardRewards = null,
    List<RelicModel>? ExtraRelics = null,
    string? WingCharmEnchantedTitle = null
);

public static class CombatSimulator
{
    public static CombatSimResult SimulateSingleCombat(
        Player player,
        Rng rng,
        float currentPotionOdds,
        float currentRarityOdds,
        RoomType roomType,
        RelicGrabBag? simulatedPlayerBag = null,
        SimulatedRelicContext? relicCtx = null,
        int actIndexOverride = -1)
    {
        if (player.RunState != null)
        {
            var localMe = LocalContext.GetMe(player.RunState);
            if (localMe != null) player = localMe;
        }

        relicCtx ??= SimulatedRelicContext.FromPlayer(player);
        int effectiveActIdx = actIndexOverride >= 0 ? actIndexOverride : (player.RunState?.CurrentActIndex ?? 0);

        // 1. ポーションドロップ判定
        bool potionDropped;
        float nextPotionOdds = currentPotionOdds;

        if (player.RunState != null && Hook.ShouldForcePotionReward(player.RunState, player, roomType))
        {
            potionDropped = true;
        }
        else
        {
            float bonus = (roomType == RoomType.Elite) ? 0.25f : 0f;
            float threshold = currentPotionOdds + bonus * 0.5f;
            float roll = rng.NextFloat();
            potionDropped = roll < threshold;
            nextPotionOdds = potionDropped ? (currentPotionOdds - 0.1f) : (currentPotionOdds + 0.1f);
        }

        // 2. ゴールド抽選（Rewards RNG を 1 回消費、A3+ は 0.75 倍）
        int baseGold = roomType switch
        {
            RoomType.Elite => rng.NextInt(35, 46),
            RoomType.Boss => rng.NextInt(95, 106),
            _ => rng.NextInt(10, 21)
        };
        int goldAmount = (player.RunState != null && player.RunState.AscensionLevel >= 3)
            ? (int)Math.Round(baseGold * 0.75)
            : baseGold;

        // 3. ポーション本体抽選
        PotionModel? droppedPotion = null;
        if (potionDropped)
        {
            try { droppedPotion = PotionFactory.CreateRandomPotionOutOfCombat(player, rng); }
            catch { }
        }

        // 4. メインカード報酬生成（長持ちキャンディ・翼のチャーム・銀のるつぼ・卵等を完全反映）
        float originalPlayerRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
        var rarityProp = AccessTools.Property(typeof(CardRarityOdds), nameof(CardRarityOdds.CurrentValue));
        var cards = new List<object>();
        var extraCardRewards = new List<List<CardModel>>();
        string? wingCharmEnchantedTitle = null;
        float nextRarityOdds = currentRarityOdds;

        try
        {
            rarityProp?.SetValue(player.PlayerOdds.CardRarity, currentRarityOdds);

            // 長持ちキャンディ：偶数戦ごと（CombatRewardsSeen > 0 && CombatRewardsSeen % 2 == 1）にパワーカード+1枚
            bool triggerLastingCandy = false;
            if (relicCtx.HasLastingCandy)
            {
                triggerLastingCandy = relicCtx.LastingCandySeenCount > 0 && (relicCtx.LastingCandySeenCount % 2 == 1);
                relicCtx.LastingCandySeenCount++;
            }

            List<CardModel> primaryCards = GenerateSingleCardRewardBundle(
                player,
                roomType,
                rng,
                relicCtx,
                isFromCombat: true,
                triggerLastingCandy: triggerLastingCandy,
                out string? wingTarget);

            if (!string.IsNullOrEmpty(wingTarget)) wingCharmEnchantedTitle = wingTarget;
            foreach (CardModel c in primaryCards) cards.Add(c);
            nextRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;

            // 5. エリート戦メインレリック
            RelicModel? eliteRelic = null;
            var extraRelics = new List<RelicModel>();
            if (roomType == RoomType.Elite)
            {
                eliteRelic = PullSimulatedRelic(player, rng, simulatedPlayerBag);
            }

            // 6. TryModifyRewards 系レリック（マニ車・ホワイトスター・ブラックスター・溶岩石・ウォンゴのミステリーボックス）
            if (roomType == RoomType.Monster && relicCtx.HasPrayerWheel)
            {
                List<CardModel> pwCards = GenerateSingleCardRewardBundle(
                    player,
                    RoomType.Monster,
                    rng,
                    relicCtx,
                    isFromCombat: false,
                    triggerLastingCandy: false,
                    out _);
                if (pwCards.Count > 0) extraCardRewards.Add(pwCards);
                nextRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
            }

            if (roomType == RoomType.Elite && relicCtx.HasWhiteStar)
            {
                List<CardModel> wsCards = GenerateSingleCardRewardBundle(
                    player,
                    RoomType.Boss,
                    rng,
                    relicCtx,
                    isFromCombat: false,
                    triggerLastingCandy: false,
                    out _);
                if (wsCards.Count > 0) extraCardRewards.Add(wsCards);
                nextRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
            }

            if (roomType == RoomType.Elite && relicCtx.HasBlackStar)
            {
                RelicModel? bsRelic = PullSimulatedRelic(player, rng, simulatedPlayerBag);
                if (bsRelic != null) extraRelics.Add(bsRelic);
            }

            if (roomType == RoomType.Boss && effectiveActIdx == 0 && relicCtx.HasLavaRockPending)
            {
                relicCtx.HasLavaRockPending = false;
                for (int i = 0; i < 2; i++)
                {
                    RelicModel? lrRelic = PullSimulatedRelic(player, rng, simulatedPlayerBag);
                    if (lrRelic != null) extraRelics.Add(lrRelic);
                }
            }

            if (relicCtx.WongosCombatsRemaining > 0)
            {
                relicCtx.WongosCombatsRemaining--;
                if (relicCtx.WongosCombatsRemaining == 0)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        RelicModel? wRelic = PullSimulatedRelic(player, rng, simulatedPlayerBag);
                        if (wRelic != null) extraRelics.Add(wRelic);
                    }
                }
            }

            return new CombatSimResult(
                potionDropped,
                droppedPotion,
                cards,
                eliteRelic,
                rng,
                nextPotionOdds,
                nextRarityOdds,
                GoldAmount: goldAmount,
                ExtraCardRewards: extraCardRewards.Count > 0 ? extraCardRewards : null,
                ExtraRelics: extraRelics.Count > 0 ? extraRelics : null,
                WingCharmEnchantedTitle: wingCharmEnchantedTitle
            );
        }
        finally
        {
            rarityProp?.SetValue(player.PlayerOdds.CardRarity, originalPlayerRarityOdds);
        }
    }

    public static List<CardModel> GenerateSingleCardRewardBundle(
        Player player,
        RoomType roomType,
        Rng rng,
        SimulatedRelicContext relicCtx,
        bool isFromCombat,
        bool triggerLastingCandy,
        out string? wingCharmTargetTitle)
    {
        wingCharmTargetTitle = null;
        var list = new List<CardModel>();

        // 既に実プレイヤーが WingCharm / SilverCrucible 等を所持している場合、CardFactory 内部の
        // Hook.TryModifyCardRewardOptions が実プレイヤー RNG を触らないよう NoModifyHooks で自前再現する
        var flags = CardCreationFlags.IsCardReward | CardCreationFlags.NoModifyHooks;
        if (isFromCombat) flags |= CardCreationFlags.IsFromCombat;

        var options = CardCreationOptions.ForRoom(player, roomType)
            .WithFlags(flags)
            .WithRngOverride(rng);

        if (player.RunState != null)
        {
            var myAllowedCards = player.Character.CardPool
                .GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
                .Select(c => c.Id)
                .ToHashSet();
            options = options.WithFilter(c => myAllowedCards.Contains(c.Id));
        }

        IEnumerable<CardCreationResult>? rewardResults = CardFactory.CreateForReward(player, 3, options);
        if (rewardResults != null)
        {
            foreach (CardCreationResult res in rewardResults)
            {
                if (res?.Card != null) list.Add(res.Card);
            }
        }

        // 長持ちキャンディ: トリガー戦闘ではパワーカードを+1枚追加
        if (triggerLastingCandy && isFromCombat)
        {
            var existingIds = list.Select(c => c.Id).ToHashSet();
            var candyOpts = new CardCreationOptions(
                new[] { player.Character.CardPool },
                CardCreationSource.Other,
                CardRarityOddsType.RegularEncounter,
                c => c.Type == CardType.Power && !existingIds.Contains(c.Id))
                .WithFlags(CardCreationFlags.NoModifyHooks | CardCreationFlags.NoCardPoolModifications)
                .WithRngOverride(rng);

            CardModel? extraPower = CardFactory.CreateForReward(player, 1, candyOpts).FirstOrDefault()?.Card;
            if (extraPower == null)
            {
                var fallbackOpts = new CardCreationOptions(
                    new[] { player.Character.CardPool },
                    CardCreationSource.Other,
                    CardRarityOddsType.RegularEncounter,
                    c => c.Type == CardType.Power)
                    .WithFlags(CardCreationFlags.NoModifyHooks | CardCreationFlags.NoCardPoolModifications)
                    .WithRngOverride(rng);
                extraPower = CardFactory.CreateForReward(player, 1, fallbackOpts).FirstOrDefault()?.Card;
            }
            if (extraPower != null) list.Add(extraPower);
        }

        // Late 修飾フック再現（卵・銀のるつぼ・絹の髪束・グリッター・フレネルレンズ・翼のチャーム）
        bool useSilverCrucible = relicCtx.SilverCrucibleRemaining > 0;
        if (useSilverCrucible) relicCtx.SilverCrucibleRemaining--;

        bool useSilkenTress = relicCtx.HasSilkenTress;
        if (useSilkenTress) relicCtx.HasSilkenTress = false;

        for (int i = 0; i < list.Count; i++)
        {
            CardModel c = list[i];
            bool shouldUpgrade = useSilverCrucible
                || (relicCtx.HasFrozenEgg && c.Type == CardType.Power)
                || (relicCtx.HasMoltenEgg && c.Type == CardType.Attack)
                || (relicCtx.HasToxicEgg && c.Type == CardType.Skill);

            if (shouldUpgrade && c.IsUpgradable)
            {
                c = CloneCardForUpgrade(c);
                list[i] = c;
            }

            if (useSilkenTress || relicCtx.HasGlitter)
            {
                list[i] = TryApplyEnchantPreview(list[i], ModelDb.Enchantment<Glam>(), 1);
            }
            if (relicCtx.HasFresnelLens)
            {
                list[i] = TryApplyEnchantPreview(list[i], ModelDb.Enchantment<Nimble>(), 2);
            }
        }

        // 翼のチャーム: Swift エンチャント可能なカードから Rewards RNG で 1 枚選択して付与
        if (relicCtx.HasWingCharm && list.Count > 0)
        {
            EnchantmentModel swift = ModelDb.Enchantment<Swift>();
            List<int> enchantableIndices = new();
            for (int i = 0; i < list.Count; i++)
            {
                if (swift.CanEnchant(list[i])) enchantableIndices.Add(i);
            }
            if (enchantableIndices.Count > 0)
            {
                int chosenIdx = rng.NextItem(enchantableIndices);
                list[chosenIdx] = TryApplyEnchantPreview(list[chosenIdx], swift, 1);
                wingCharmTargetTitle = list[chosenIdx].Title + (list[chosenIdx].IsUpgraded ? "+" : "");
            }
        }

        return list;
    }

    private static CardModel CloneCardForUpgrade(CardModel src)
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

    private static CardModel TryApplyEnchantPreview(CardModel src, EnchantmentModel canonicalEnchant, int amount)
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

    private static RelicModel? PullSimulatedRelic(Player player, Rng rng, RelicGrabBag? bag)
    {
        try
        {
            RelicRarity rarity = RelicFactory.RollRarity(rng);
            if (bag != null && player.RunState != null)
            {
                return bag.PullFromFront(rarity, player.RunState) ?? RelicFactory.FallbackRelic;
            }
        }
        catch { }
        return null;
    }

    public static string FormatCards(List<object> cards)
    {
        if (cards == null || cards.Count == 0) return "（カード予測なし）";
        return string.Join(" / ", cards.Select(FormatSingleCardObj));
    }

    public static string FormatCardModels(IReadOnlyList<CardModel> cards)
    {
        if (cards == null || cards.Count == 0) return "（カード予測なし）";
        return string.Join(" / ", cards.Select(FormatSingleCard));
    }

    public static string FormatSingleCard(CardModel card)
    {
        string plus = card.IsUpgraded ? "+" : string.Empty;
        string ench = string.Empty;
        try
        {
            if (card.Enchantment != null)
            {
                string enchTitle = UiFormatHelper.CleanRichText(card.Enchantment.Title.GetFormattedText());
                if (!string.IsNullOrWhiteSpace(enchTitle)) ench = $"[{enchTitle}]";
            }
        }
        catch { }
        return $"{card.Title}{plus}{ench}";
    }

    private static string FormatSingleCardObj(object c)
    {
        if (c is CardModel cm) return FormatSingleCard(cm);
        try
        {
            dynamic card = c;
            string plus = card.IsUpgraded ? "+" : "";
            return $"{card.Title}{plus}";
        }
        catch
        {
            return c.ToString() ?? "カード";
        }
    }
}
