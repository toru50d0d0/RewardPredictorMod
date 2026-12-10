using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// RandomForeseer 戦闘外機能群の移植統合モジュール：
/// 1. 毛皮のコート（FurCoat）マップ弱体化マス予測（ゲーム内マップ＋詳細GUIマップ両対応）
/// 2. 変化カード選択画面（NDeckTransformSelectScreen）での個別カード変化先ホバー予測
/// 3. ショップ再補充（クーリエ）およびブリッツ商人パック購入ホバー予測
/// 4. カード報酬リロール＆パエルの翼（PaelsWing）生贄ボタンホバー予測
/// </summary>
public static class OutOfCombatForeseer
{
    private static readonly FieldInfo? EventRoomEventField = AccessTools.Field(typeof(NEventRoom), "_event");
    private static readonly FieldInfo? MapScreenPointDictField = AccessTools.Field(typeof(NMapScreen), "_mapPointDictionary");
    private static readonly FieldInfo? NormalMapPointQuestIconField = AccessTools.Field(typeof(NNormalMapPoint), "_questIcon");

    private static readonly FieldInfo? TransformSelectedCardsField = AccessTools.Field(typeof(NDeckTransformSelectScreen), "_selectedCards");
    private static readonly FieldInfo? TransformPreviewContainerField = AccessTools.Field(typeof(NDeckTransformSelectScreen), "_previewContainer");

    private static readonly FieldInfo? MerchantCardPoolField = AccessTools.Field(typeof(MerchantCardEntry), "_cardPool");
    private static readonly FieldInfo? MerchantCardTypeField = AccessTools.Field(typeof(MerchantCardEntry), "_cardType");
    private static readonly FieldInfo? MerchantCardRarityField = AccessTools.Field(typeof(MerchantCardEntry), "_cardRarity");
    private static readonly FieldInfo? MerchantEntryPlayerField = AccessTools.Field(typeof(MerchantEntry), "_player");

    private static readonly PropertyInfo? RarityOddsCurrentValueProp = AccessTools.Property(typeof(CardRarityOdds), nameof(CardRarityOdds.CurrentValue));
    private static readonly PropertyInfo? CardRewardOptionsProp = AccessTools.Property(typeof(CardReward), "Options");
    private static readonly PropertyInfo? CardRewardRerollOptionsProp = AccessTools.Property(typeof(CardReward), "RerollOptions");
    private static readonly PropertyInfo? CardRewardOptionCountProp = AccessTools.Property(typeof(CardReward), "OptionCount");

    private static readonly List<(TextureRect QuestIcon, TextureRect PreviewIcon)> ActiveFurCoatMapIcons = new();
    private static readonly ConditionalWeakTable<CardRewardAlternative, CardReward> AltToRewardMap = new();
    private static readonly ConditionalWeakTable<NCardRewardAlternativeButton, CardRewardAlternative> ButtonToAltMap = new();

    private static Control? _activeHoverOwner;

    // =========================================================================
    // 1. 毛皮のコート（FurCoat）マップ弱体化対象マス予測（ゲーム内マップ＆詳細GUIマップ共用）
    // =========================================================================
    public static (HashSet<MapCoord> Coords, bool IsPreview) GetFurCoatMarkedCoordsForAct(
        IRunState? runState,
        ActMap? actMap,
        int targetActIndex)
    {
        var result = new HashSet<MapCoord>();
        if (runState == null || actMap == null) return (result, false);

        Player? me = LocalContext.GetMe(runState) ?? PredictionManager.LastPlayer;
        if (me == null) return (result, false);

        // 既に毛皮のコートを所持している場合（対象Actと一致すれば確定済み座標をそのまま返す）
        FurCoat? owned = me.Relics?.OfType<FurCoat>().FirstOrDefault(r => !r.IsMelted);
        if (owned != null && owned.FurCoatActIndex == targetActIndex)
        {
            var marked = owned.GetMarkedCoords();
            if (marked != null)
            {
                foreach (MapCoord c in marked) result.Add(c);
                return (result, false);
            }
        }

        // 未取得だが対象Actのエンシェント選択肢に毛皮のコートが含まれる場合は事前予測を表示
        FurCoat? offered = FindOfferedFurCoatForAct(me, targetActIndex);
        if (offered != null)
        {
            foreach (MapCoord c in PredictFurCoatCoords(me, actMap, offered))
            {
                result.Add(c);
            }
            return (result, true);
        }

        return (result, false);
    }

    private static FurCoat? FindOfferedFurCoatForAct(Player player, int targetActIndex)
    {
        // 現在Actでエンシェント画面が開いている場合はライブ選択肢を優先確認
        if (player.RunState != null && targetActIndex == player.RunState.CurrentActIndex)
        {
            try
            {
                NEventRoom? evRoom = NEventRoom.Instance;
                if (evRoom != null && GodotObject.IsInstanceValid(evRoom) &&
                    EventRoomEventField?.GetValue(evRoom) is AncientEventModel anc && !anc.IsFinished &&
                    evRoom.Layout is NAncientEventLayout layout && layout.OptionButtons != null)
                {
                    foreach (NEventOptionButton btn in layout.OptionButtons)
                    {
                        if (btn?.Option?.Relic is FurCoat fc) return fc;
                    }
                }
            }
            catch { }
        }

        // 事前予測（ActForecastService）からも毛皮のコート選択肢を検出
        try
        {
            if (PredictionState.IsAncientPendingForAct(player.RunState, targetActIndex) ||
                (player.RunState != null && targetActIndex > player.RunState.CurrentActIndex))
            {
                ActForecastInfo? forecast = ActForecastService.BuildForecast(player, targetActIndex);
                if (forecast?.AncientPreview?.Options != null)
                {
                    foreach (SimulatedEventOptionInfo opt in forecast.AncientPreview.Options)
                    {
                        if (opt.Relic is FurCoat fc) return fc;
                    }
                }
            }
        }
        catch { }

        return null;
    }

    public static List<MapCoord> PredictFurCoatCoords(Player player, ActMap map, FurCoat? furCoatModel = null)
    {
        var coords = new List<MapCoord>();
        if (player == null || map == null) return coords;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            FurCoat model = furCoatModel ?? ModelDb.Relic<FurCoat>();
            var rng = new Rng(player, model.Id, 0UL);
            int combats = 8;
            try
            {
                if (model.DynamicVars != null && model.DynamicVars.TryGetValue("Combats", out DynamicVar? dv) && dv != null && dv.IntValue > 0)
                {
                    combats = dv.IntValue;
                }
            }
            catch { }

            List<MapPoint> candidates = map.GetAllMapPoints()
                .Where(p => p != null && (p.PointType == MapPointType.Monster || p.PointType == MapPointType.Elite))
                .ToList();
            candidates.UnstableShuffle(rng);
            foreach (MapPoint pt in candidates.Take(combats))
            {
                coords.Add(pt.coord);
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[OutOfCombatForeseer] 毛皮のコート座標予測エラー: {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
        }
        return coords;
    }

    public static void RefreshInGameFurCoatMap(NMapScreen? screen)
    {
        ClearInGameFurCoatMap();
        if (screen == null || !GodotObject.IsInstanceValid(screen) || !screen.IsOpen) return;

        try
        {
            Player? me = LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState()) ?? PredictionManager.LastPlayer;
            if (me?.RunState?.Map == null) return;

            // 既に所持している場合はゲーム本体がクエストアイコンを付けるので、未取得時のエンシェント提示中のみ表示
            if (me.Relics != null && me.Relics.Any(r => r is FurCoat && !r.IsMelted)) return;

            FurCoat? offered = FindOfferedFurCoatForAct(me, me.RunState.CurrentActIndex);
            if (offered == null) return;

            if (MapScreenPointDictField?.GetValue(screen) is not Dictionary<MapCoord, NMapPoint> pointDict) return;

            Texture2D? iconTex = UiFormatHelper.LoadRelicTextureSafe(offered);
            if (iconTex == null) return;

            List<MapCoord> coords = PredictFurCoatCoords(me, me.RunState.Map, offered);
            foreach (MapCoord coord in coords)
            {
                if (!pointDict.TryGetValue(coord, out NMapPoint? mp) || mp is not NNormalMapPoint normalPt) continue;
                if (NormalMapPointQuestIconField?.GetValue(normalPt) is not TextureRect questIcon || !GodotObject.IsInstanceValid(questIcon)) continue;

                var previewIcon = new TextureRect
                {
                    Name = "RpmFurCoatPreviewIcon",
                    Texture = iconTex,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    SelfModulate = new Color(0.95f, 0.90f, 1.0f, 0.92f),
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    Size = questIcon.Size * 0.85f,
                    Position = questIcon.Position + questIcon.Size * 0.08f,
                    ZIndex = 15
                };
                questIcon.AddSibling(previewIcon);
                ActiveFurCoatMapIcons.Add((questIcon, previewIcon));
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[OutOfCombatForeseer] ゲーム内マップ毛皮のコート表示エラー: {ex.Message}");
        }
    }

    public static void ClearInGameFurCoatMap()
    {
        foreach (var (_, icon) in ActiveFurCoatMapIcons)
        {
            if (icon != null && GodotObject.IsInstanceValid(icon))
            {
                icon.Hide();
                icon.QueueFree();
            }
        }
        ActiveFurCoatMapIcons.Clear();
    }

    // =========================================================================
    // 2. 統合ホバー入口（DeckTransform / ショップ再補充 / ブリッツ商人）
    // =========================================================================
    public static bool TryHandleHoverInit(Control owner)
    {
        if (owner == null || !GodotObject.IsInstanceValid(owner)) return false;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;

            // A. デッキ変化選択画面（NDeckTransformSelectScreen）での各カード変化先ホバー予測
            if (owner is NGridCardHolder gridHolder && gridHolder.CardModel != null)
            {
                NDeckTransformSelectScreen? transformScreen = FindAncestorOfType<NDeckTransformSelectScreen>(gridHolder);
                if (transformScreen != null)
                {
                    return ShowDeckTransformHover(gridHolder, transformScreen);
                }
            }

            // B. ブリッツ商人スロット（NBlitzMerchantSlot）の購入結果予測
            if (owner is NBlitzMerchantSlot blitzSlot && blitzSlot.Entry is BlitzMerchantEntry blitzEntry)
            {
                return ShowBlitzMerchantHover(blitzSlot, blitzEntry);
            }

            // C. 通常ショップ再補充（クーリエ等）予測（カード／ポーション）
            if (owner is NMerchantCard mCard && mCard.Entry is MerchantCardEntry cardEntry)
            {
                return ShowMerchantRestockCardHover(mCard, cardEntry);
            }
            if (owner is NMerchantPotion mPot && mPot.Entry is MerchantPotionEntry potEntry)
            {
                return ShowMerchantRestockPotionHover(mPot, potEntry);
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[OutOfCombatForeseer] ホバー予測エラー: {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
        }

        return false;
    }

    /// <summary>
    /// ショップのレリック枠ホバー時に「再補充（クーリエ）レリック予測」の追加テキスト行を返す。
    /// </summary>
    public static string? TryPredictMerchantRelicRestockLine(MerchantRelicEntry entry)
    {
        if (entry == null || !entry.IsStocked || !entry.EnoughGold) return null;
        try
        {
            RngConsumptionPatch.SuppressDepth++;
            Player? player = (MerchantEntryPlayerField?.GetValue(entry) as Player)
                ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState())
                ?? PredictionManager.LastPlayer;
            if (player?.RunState == null || player.PlayerRng?.Shops == null || player.RelicGrabBag == null) return null;

            if (!Hook.ShouldRefillMerchantEntry(player.RunState, entry, player)) return null;

            var shopsRng = new Rng(player.PlayerRng.Shops.ToSerializable());
            var bag = RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable());
            RelicRarity rarity = RelicFactory.RollRarity(shopsRng);
            RelicModel nextRelic = bag.PullFromBack(rarity, r => r.IsAllowedInShops, player.RunState) ?? RelicFactory.FallbackRelic;
            int cost = (int)Math.Round(nextRelic.MerchantCost * shopsRng.NextFloat(0.85f, 1.15f));
            try
            {
                cost = (int)Hook.ModifyMerchantPrice(player.RunState, player, entry, cost);
            }
            catch { }

            return $"[color=#8CC6FF]補充予測:[/color] {UiFormatHelper.FormatRelicBbCode(nextRelic, iconSize: 20)} ([color=#FFD700]{cost}G[/color])";
        }
        catch
        {
            return null;
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
        }
    }

    public static void OnHoverRemoved(Control? owner)
    {
        if (owner == null || ReferenceEquals(_activeHoverOwner, owner))
        {
            _activeHoverOwner = null;
            FloatingCardPreviewPopup.Hide();
        }
    }

    private static bool ShowDeckTransformHover(NGridCardHolder holder, NDeckTransformSelectScreen screen)
    {
        if (TransformPreviewContainerField?.GetValue(screen) is Control preview && GodotObject.IsInstanceValid(preview) && preview.Visible)
        {
            return false;
        }

        CardModel? card = holder.CardModel;
        Player? owner = card?.Owner ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState()) ?? PredictionManager.LastPlayer;
        if (card == null || owner?.PlayerRng?.Transformations == null) return false;

        var rng = new Rng(owner.PlayerRng.Transformations.ToSerializable());
        var selectedList = (TransformSelectedCardsField?.GetValue(screen) as IEnumerable<CardModel>)?.Where(c => c != null).ToList()
            ?? new List<CardModel>();

        CardModel? predicted = null;
        int alreadyIdx = selectedList.IndexOf(card);
        if (alreadyIdx >= 0)
        {
            for (int i = 0; i <= alreadyIdx; i++)
            {
                CardModel? next = PredictSingleTransform(selectedList[i], isInCombat: false, rng);
                if (i == alreadyIdx) predicted = next;
            }
        }
        else
        {
            foreach (CardModel sel in selectedList)
            {
                PredictSingleTransform(sel, isInCombat: false, rng);
            }
            predicted = PredictSingleTransform(card, isInCombat: false, rng);
        }

        if (predicted == null) return false;

        _activeHoverOwner = holder;
        string sub = $"[color=#7AD8F8]変化先:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(predicted))}";
        FloatingCardPreviewPopup.Show(holder, null, sub, new[] { predicted }, forceColumns: 1);
        return true;
    }

    private static CardModel? PredictSingleTransform(CardModel original, bool isInCombat, Rng rng)
    {
        try
        {
            IEnumerable<CardModel> options = CardFactory.GetDefaultTransformationOptions(original, isInCombat);
            return rng.NextItem(options);
        }
        catch
        {
            return null;
        }
    }

    private static bool ShowMerchantRestockCardHover(NMerchantCard slot, MerchantCardEntry entry)
    {
        if (!entry.IsStocked || !entry.EnoughGold) return false;
        Player? player = (MerchantEntryPlayerField?.GetValue(entry) as Player)
            ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState())
            ?? PredictionManager.LastPlayer;
        if (player?.RunState == null || player.PlayerRng?.Shops == null) return false;
        if (!Hook.ShouldRefillMerchantEntry(player.RunState, entry, player)) return false;

        MerchantInventory? inv = NMerchantRoom.Instance?.Inventory?.Inventory;
        if (inv == null) return false;

        var stockedIds = inv.CardEntries
            .Select(e => e?.CreationResult?.Card?.CanonicalInstance)
            .Where(c => c != null)
            .ToHashSet();

        IEnumerable<CardModel>? rawPool = MerchantCardPoolField?.GetValue(entry) as IEnumerable<CardModel>;
        if (rawPool == null) return false;

        List<CardModel> candidates = rawPool
            .Where(c => c != null && c.Rarity != CardRarity.Basic && !stockedIds.Contains(c.CanonicalInstance))
            .ToList();

        var shopsRng = new Rng(player.PlayerRng.Shops.ToSerializable());
        CardType? cType = MerchantCardTypeField?.GetValue(entry) as CardType?;
        CardRarity? cRarity = MerchantCardRarityField?.GetValue(entry) as CardRarity?;

        if (cType.HasValue)
        {
            CardRarity rolledRarity = player.PlayerOdds.CardRarity.RollWithoutChangingFutureOdds(CardRarityOddsType.Shop, shopsRng);
            var filtered = candidates.Where(c => c.Type == cType.Value && c.Rarity == rolledRarity).ToList();
            if (filtered.Count > 0) candidates = filtered;
        }
        else if (cRarity.HasValue)
        {
            var filtered = candidates.Where(c => c.Rarity == cRarity.Value).ToList();
            if (filtered.Count > 0) candidates = filtered;
        }

        if (candidates.Count == 0) return false;
        CardModel? nextCard = shopsRng.NextItem(candidates);
        if (nextCard == null) return false;

        // 実ゲームと同じく価格抽選前にアップグレード判定用 NextFloat(1f) を 1 回消費
        _ = shopsRng.NextFloat(1f);

        int baseCost = nextCard.Rarity switch
        {
            CardRarity.Common => 50,
            CardRarity.Uncommon => 75,
            CardRarity.Rare => 150,
            _ => 50
        };
        if (nextCard.Pool is ColorlessCardPool) baseCost = (int)Math.Round(baseCost * 1.15);
        int cost = (int)Math.Round(baseCost * shopsRng.NextFloat(0.95f, 1.05f));
        try { cost = (int)Hook.ModifyMerchantPrice(player.RunState, player, entry, cost); } catch { }

        _activeHoverOwner = slot;
        string sub = $"[color=#8CC6FF]補充予測:[/color] {UiFormatHelper.EscapeBbCode(nextCard.Title)} ([color=#FFD700]{cost}G[/color])";
        FloatingCardPreviewPopup.Show(slot, null, sub, new[] { nextCard }, forceColumns: 1);
        return true;
    }

    private static bool ShowMerchantRestockPotionHover(NMerchantPotion slot, MerchantPotionEntry entry)
    {
        if (!entry.IsStocked || !entry.EnoughGold) return false;
        Player? player = (MerchantEntryPlayerField?.GetValue(entry) as Player)
            ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState())
            ?? PredictionManager.LastPlayer;
        if (player?.RunState == null || player.PlayerRng?.Shops == null) return false;
        if (!Hook.ShouldRefillMerchantEntry(player.RunState, entry, player)) return false;

        var shopsRng = new Rng(player.PlayerRng.Shops.ToSerializable());
        PotionModel? nextPot = PotionFactory.CreateRandomPotionOutOfCombat(player, shopsRng);
        if (nextPot == null) return false;

        int baseCost = nextPot.Rarity switch
        {
            MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Common => 50,
            MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Uncommon => 75,
            MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Rare => 100,
            _ => 50
        };
        int cost = (int)Math.Round(baseCost * shopsRng.NextFloat(0.95f, 1.05f));
        try { cost = (int)Hook.ModifyMerchantPrice(player.RunState, player, entry, cost); } catch { }

        _activeHoverOwner = slot;
        string line = $"[color=#8CC6FF]補充予測:[/color] {UiFormatHelper.FormatPotionBbCode(nextPot, iconSize: 22)} ([color=#FFD700]{cost}G[/color])";
        FloatingCardPreviewPopup.ShowRichText(slot, line);
        return true;
    }

    private static bool ShowBlitzMerchantHover(NBlitzMerchantSlot slot, BlitzMerchantEntry entry)
    {
        if (!entry.IsStocked) return false;
        Player? player = (MerchantEntryPlayerField?.GetValue(entry) as Player)
            ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState())
            ?? PredictionManager.LastPlayer;
        if (player?.RunState == null || player.PlayerRng?.Shops == null || player.PlayerRng?.Rewards == null) return false;

        var shopsRng = new Rng(player.PlayerRng.Shops.ToSerializable());
        var rewardRng = new Rng(player.PlayerRng.Rewards.ToSerializable());
        RelicGrabBag? bag = player.RelicGrabBag != null ? RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable()) : null;
        var cards = new List<CardModel>();
        var lines = new List<string>();

        float savedRarity = player.PlayerOdds?.CardRarity?.CurrentValue ?? 0f;
        try
        {
            switch (entry)
            {
                case BlitzMerchantRelicEntry:
                case BlitzMerchantTwoRelicsEntry:
                {
                    int cnt = entry is BlitzMerchantTwoRelicsEntry ? 2 : 1;
                    for (int i = 0; i < cnt && bag != null; i++)
                    {
                        RelicRarity r = RelicFactory.RollRarity(shopsRng);
                        RelicModel rel = bag.PullFromBack(r, _ => true, player.RunState) ?? RelicFactory.FallbackRelic;
                        lines.Add(UiFormatHelper.FormatRelicBbCode(rel, iconSize: 22));
                    }
                    break;
                }
                case BlitzMerchantPotionsEntry:
                {
                    for (int i = 0; i < 2; i++)
                    {
                        PotionModel? pot = PotionFactory.CreateRandomPotionOutOfCombat(player, shopsRng);
                        if (pot != null) lines.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
                    }
                    break;
                }
                case BlitzMerchantCardRewardsEntry:
                case BlitzMerchantUpgradedCardRewardEntry:
                {
                    int bundles = entry is BlitzMerchantCardRewardsEntry ? 2 : 1;
                    for (int b = 0; b < bundles; b++)
                    {
                        var opts = new CardCreationOptions(new[] { player.Character.CardPool }, CardCreationSource.Other, CardRarityOddsType.Blitz)
                            .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.NoModifyHooks)
                            .WithRngOverride(shopsRng);
                        List<CardModel> got = CardFactory.CreateForReward(player, 3, opts)
                            .Select(r => r.Card).Where(c => c != null).ToList();
                        if (entry is BlitzMerchantUpgradedCardRewardEntry)
                        {
                            got = got.Select(CloneUpgradeSafe).ToList();
                        }
                        cards.AddRange(got);
                    }
                    break;
                }
                case BlitzMerchantRareCardRewardEntry:
                case BlitzMerchantUpgradedRareCardRewardEntry:
                case BlitzMerchantUpgradedRareCardEntry:
                {
                    int cnt = entry is BlitzMerchantUpgradedRareCardEntry ? 1 : 3;
                    var opts = CardCreationOptions.ForNonCombatWithUniformOdds(new[] { player.Character.CardPool }, c => c.Rarity == CardRarity.Rare)
                        .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoModifyHooks)
                        .WithRngOverride(shopsRng);
                    List<CardModel> got = CardFactory.CreateForReward(player, cnt, opts)
                        .Select(r => r.Card).Where(c => c != null).ToList();
                    if (entry is BlitzMerchantUpgradedRareCardRewardEntry or BlitzMerchantUpgradedRareCardEntry)
                    {
                        got = got.Select(CloneUpgradeSafe).ToList();
                    }
                    cards.AddRange(got);
                    break;
                }
                case BlitzMerchantColorlessCardRewardEntry:
                {
                    var opts = new CardCreationOptions(new[] { ModelDb.CardPool<ColorlessCardPool>() }, CardCreationSource.Other, CardRarityOddsType.Blitz)
                        .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.NoModifyHooks)
                        .WithRngOverride(shopsRng);
                    cards.AddRange(CardFactory.CreateForReward(player, 3, opts).Select(r => r.Card).Where(c => c != null));
                    break;
                }
                case BlitzMerchantCardRewardOfEachRarityEntry:
                {
                    foreach (CardRarity rar in new[] { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare })
                    {
                        var opts = CardCreationOptions.ForNonCombatWithUniformOdds(new[] { player.Character.CardPool }, c => c.Rarity == rar)
                            .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoModifyHooks)
                            .WithRngOverride(rewardRng);
                        cards.AddRange(CardFactory.CreateForReward(player, 3, opts).Select(r => r.Card).Where(c => c != null));
                    }
                    break;
                }
                case BlitzMerchantRandomCardUpgradesEntry:
                {
                    List<CardModel> upgradable = player.Deck.Cards.Where(c => c != null && c.IsUpgradable).ToList();
                    upgradable.StableShuffle(shopsRng);
                    cards.AddRange(upgradable.Take(2).Select(CloneUpgradeSafe));
                    if (cards.Count > 0) lines.Add($"強化予測: {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(cards))}");
                    break;
                }
            }
        }
        finally
        {
            try
            {
                if (player.PlayerOdds?.CardRarity != null) RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, savedRarity);
            }
            catch { }
        }

        if (cards.Count == 0 && lines.Count == 0) return false;
        _activeHoverOwner = slot;
        if (cards.Count > 0)
        {
            FloatingCardPreviewPopup.Show(slot, null, string.Join("\n", lines), cards, cards.Count == 9 ? 3 : null);
        }
        else
        {
            FloatingCardPreviewPopup.ShowRichText(slot, string.Join("\n", lines));
        }
        return true;
    }

    // =========================================================================
    // 3. カード報酬リロール＆パエルの翼（PaelsWing）生贄ホバー予測
    // =========================================================================
    public static void RegisterAlternativesForReward(CardReward reward, IReadOnlyList<CardRewardAlternative>? alts)
    {
        if (reward == null || alts == null) return;
        foreach (CardRewardAlternative alt in alts)
        {
            if (alt == null) continue;
            AltToRewardMap.Remove(alt);
            AltToRewardMap.Add(alt, reward);
        }
    }

    public static void BindAlternativeButtons(NCardRewardSelectionScreen screen, IReadOnlyList<CardRewardAlternative>? extraOptions)
    {
        if (screen == null || !GodotObject.IsInstanceValid(screen) || extraOptions == null) return;
        try
        {
            Control? container = screen.GetNodeOrNull<Control>("UI/RewardAlternatives");
            if (container == null || !GodotObject.IsInstanceValid(container)) return;

            List<NCardRewardAlternativeButton> buttons = container.GetChildren().OfType<NCardRewardAlternativeButton>().ToList();
            int count = Math.Min(buttons.Count, extraOptions.Count);
            for (int i = 0; i < count; i++)
            {
                ButtonToAltMap.Remove(buttons[i]);
                ButtonToAltMap.Add(buttons[i], extraOptions[i]);
            }
        }
        catch { }
    }

    public static void OnAlternativeButtonFocused(NCardRewardAlternativeButton? btn)
    {
        if (btn == null || !GodotObject.IsInstanceValid(btn)) return;
        if (!ButtonToAltMap.TryGetValue(btn, out CardRewardAlternative? alt) || alt == null) return;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;

            AltToRewardMap.TryGetValue(alt, out CardReward? reward);
            Player? player = reward?.Player ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState()) ?? PredictionManager.LastPlayer;
            if (player?.RunState == null || player.PlayerRng?.Rewards == null) return;

            // A. パエルの翼（PaelsWing）生贄予測
            if (alt.OnSelect?.Target is PaelsWing paelsWing)
            {
                int threshold = 2;
                try
                {
                    if (paelsWing.DynamicVars != null && paelsWing.DynamicVars.TryGetValue("Sacrifices", out DynamicVar? dv) && dv != null && dv.IntValue > 0)
                    {
                        threshold = dv.IntValue;
                    }
                }
                catch { }

                int nextSacrifices = paelsWing.RewardsSacrificed + 1;
                if (nextSacrifices % threshold == 0 && player.RelicGrabBag != null)
                {
                    var rng = new Rng(player.PlayerRng.Rewards.ToSerializable());
                    var bag = RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable());
                    RelicRarity rar = RelicFactory.RollRarity(rng);
                    RelicModel rel = bag.PullFromFront(rar, player.RunState) ?? RelicFactory.FallbackRelic;

                    var lines = new List<string> { $"[color=#B8E6FF]パエルの翼 獲得レリック:[/color] {UiFormatHelper.FormatRelicBbCode(rel, iconSize: 24)}" };
                    RelicPickupOutcome nested = AncientRelicPredictor.PredictRelicPickup(player, rel, rng, bagOverride: bag);
                    foreach (string nl in nested.SummaryLinesBbCode) lines.Add($"  └ {nl}");

                    _activeHoverOwner = btn;
                    if (nested.Cards.Count > 0)
                    {
                        FloatingCardPreviewPopup.Show(btn, null, string.Join("\n", lines), nested.Cards, nested.ForcedColumns);
                    }
                    else
                    {
                        FloatingCardPreviewPopup.ShowRichText(btn, string.Join("\n", lines), fontSize: nested.PreferredFontSize ?? UiTheme.FontBodySm);
                    }
                }
                else
                {
                    int remain = threshold - (nextSacrifices % threshold);
                    _activeHoverOwner = btn;
                    FloatingCardPreviewPopup.ShowRichText(btn, $"[color=#B8E6FF]パエルの翼:[/color] 生贄 {nextSacrifices % threshold}/{threshold}（あと {remain} 回でレリック獲得）");
                }
                return;
            }

            // B. カード報酬リロール（流木 / Driftwood 等）予測
            if (reward != null && reward.CanReroll &&
                (string.Equals(alt.OptionId, "REROLL", StringComparison.OrdinalIgnoreCase) ||
                 (alt.OnSelect?.Method?.Name?.Contains("Reroll", StringComparison.OrdinalIgnoreCase) ?? false)))
            {
                CardCreationOptions? rerollOpts = (CardRewardRerollOptionsProp?.GetValue(reward) as CardCreationOptions)
                    ?? (CardRewardOptionsProp?.GetValue(reward) as CardCreationOptions);
                int optCount = CardRewardOptionCountProp?.GetValue(reward) is int c && c > 0 ? c : 3;
                if (rerollOpts == null) return;

                float savedRarity = player.PlayerOdds?.CardRarity?.CurrentValue ?? 0f;
                try
                {
                    var rng = new Rng(player.PlayerRng.Rewards.ToSerializable());
                    var safeOpts = rerollOpts
                        .WithFlags(rerollOpts.Flags | CardCreationFlags.NoModifyHooks)
                        .WithRngOverride(rng);
                    List<CardModel> nextCards = CardFactory.CreateForReward(player, optCount, safeOpts)
                        .Select(r => r.Card).Where(x => x != null).ToList();
                    if (nextCards.Count > 0)
                    {
                        _activeHoverOwner = btn;
                        FloatingCardPreviewPopup.Show(btn, null, "[color=#7AD8F8]リロール後カード予測[/color]", nextCards, forceColumns: nextCards.Count);
                    }
                }
                finally
                {
                    try
                    {
                        if (player.PlayerOdds?.CardRarity != null) RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, savedRarity);
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[OutOfCombatForeseer] 代替報酬ボタン予測エラー: {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
        }
    }

    public static void OnAlternativeButtonUnfocused(NCardRewardAlternativeButton? btn)
    {
        OnHoverRemoved(btn);
    }

    private static CardModel CloneUpgradeSafe(CardModel src)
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

    private static T? FindAncestorOfType<T>(Node node) where T : Node
    {
        Node? cur = node.GetParent();
        while (cur != null && GodotObject.IsInstanceValid(cur))
        {
            if (cur is T hit) return hit;
            cur = cur.GetParent();
        }
        return null;
    }
}

// =========================================================================
// Harmony パッチ群（FurCoat マップ / カード報酬代替ボタン）
// =========================================================================

[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Open))]
public static class FurCoatMapOpenPatch
{
    public static void Postfix(NMapScreen __instance) => OutOfCombatForeseer.RefreshInGameFurCoatMap(__instance);
}

[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
public static class FurCoatMapSetMapPatch
{
    public static void Postfix(NMapScreen __instance) => OutOfCombatForeseer.RefreshInGameFurCoatMap(__instance);
}

[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Close))]
public static class FurCoatMapClosePatch
{
    public static void Postfix() => OutOfCombatForeseer.ClearInGameFurCoatMap();
}

[HarmonyPatch(typeof(FurCoat), nameof(FurCoat.AfterObtained))]
public static class FurCoatAfterObtainedPatch
{
    public static void Postfix() => OutOfCombatForeseer.ClearInGameFurCoatMap();
}

[HarmonyPatch(typeof(CardRewardAlternative), nameof(CardRewardAlternative.Generate))]
public static class CardRewardAlternativeGeneratePatch
{
    public static void Postfix(CardReward cardReward, IReadOnlyList<CardRewardAlternative> __result)
    {
        OutOfCombatForeseer.RegisterAlternativesForReward(cardReward, __result);
    }
}

[HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.ShowScreen))]
public static class CardRewardAltShowScreenPatch
{
    public static void Postfix(IReadOnlyList<CardRewardAlternative> extraOptions, NCardRewardSelectionScreen __result)
    {
        OutOfCombatForeseer.BindAlternativeButtons(__result, extraOptions);
    }
}

[HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.RefreshOptions))]
public static class CardRewardAltRefreshOptionsPatch
{
    public static void Postfix(NCardRewardSelectionScreen __instance, IReadOnlyList<CardRewardAlternative> extraOptions)
    {
        OutOfCombatForeseer.BindAlternativeButtons(__instance, extraOptions);
    }
}

[HarmonyPatch(typeof(NCardRewardAlternativeButton), "OnFocus")]
public static class CardRewardAltButtonFocusPatch
{
    public static void Postfix(NCardRewardAlternativeButton __instance) => OutOfCombatForeseer.OnAlternativeButtonFocused(__instance);
}

[HarmonyPatch(typeof(NCardRewardAlternativeButton), "OnUnfocus")]
public static class CardRewardAltButtonUnfocusPatch
{
    public static void Postfix(NCardRewardAlternativeButton __instance) => OutOfCombatForeseer.OnAlternativeButtonUnfocused(__instance);
}
