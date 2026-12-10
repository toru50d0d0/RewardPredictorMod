using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.PotionPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using RewardPredictorMod.Core.Events;

namespace RewardPredictorMod;

public sealed class EventOptionOutcomePrediction
{
    public string HeaderTitle { get; set; } = string.Empty;
    public string PopupSubtitleBbCode { get; set; } = string.Empty;
    public int? ForcedColumns { get; set; }
    public List<CardModel> Cards { get; } = new();
    public List<PotionModel> Potions { get; } = new();
    public List<RelicModel> Relics { get; } = new();
    public List<string> SummaryLinesBbCode { get; } = new();

    public bool HasAnyResult => Cards.Count > 0 || Potions.Count > 0 || Relics.Count > 0 || SummaryLinesBbCode.Count > 0;
}

/// <summary>
/// 全 30 種の主要ランダムイベント＋「チーズまみれの部屋」＋汎用 events_config.json の選択肢ごとの
/// 具体的な結果（カード獲得・報酬・変化・強化・劣化・削除・ポーション・レリック・多段階ループ）を
/// 副作用なしで完全シミュレートし、
/// 1) 選択肢ボタン（NEventOptionButton）マウスオーバー時の実カード画像ポップアップ／HoverTip
/// 2) 詳細GUI中央枠での事前予測（イベントマスを踏む前＆現在マス）
/// の両方に統一提供する。
/// </summary>
public static class EventOptionHoverPreview
{
    private static readonly PropertyInfo? RarityOddsCurrentValueProp =
        AccessTools.Property(typeof(CardRarityOdds), nameof(CardRarityOdds.CurrentValue));

    // 各イベントの途中状態フィールド（ライブ／事前初期化済みクローン共通参照）
    private static readonly FieldInfo? TabletDecipherCountField = AccessTools.Field(typeof(TabletOfTruth), "_decipherCount");
    private static readonly FieldInfo? ConveyorNumGrabsField = AccessTools.Field(typeof(EndlessConveyor), "_numOfGrabs");
    private static readonly FieldInfo? ConveyorLastDishField = AccessTools.Field(typeof(EndlessConveyor), "_lastDishId");
    private static readonly FieldInfo? ConveyorCurrentDishField = AccessTools.Field(typeof(EndlessConveyor), "_currentDish");
    private static readonly FieldInfo? MuseumOfferedRelicField = AccessTools.Field(typeof(MuseumOfTorture), "_offeredRelic");
    private static readonly FieldInfo? SlipperyHoldOnsField = AccessTools.Field(typeof(SlipperyBridge), "_numberOfHoldOns");
    private static readonly FieldInfo? SlipperyCardField = AccessTools.Field(typeof(SlipperyBridge), "_randomCardToLose");
    private static readonly FieldInfo? SlipperySkippedField = AccessTools.Field(typeof(SlipperyBridge), "_skippedRemovals");
    private static readonly FieldInfo? FuturePotionMapField = AccessTools.Field(typeof(TheFutureOfPotions), "_cardTypes");
    private static readonly FieldInfo? WongosFeaturedField = AccessTools.Field(typeof(WelcomeToWongos), "_featuredItem");
    private static readonly FieldInfo? TinkerCardTypeField = AccessTools.Field(typeof(TinkerTime), "_chosenCardType");

    private static readonly FieldInfo? ActiveHoverTipsField = AccessTools.Field(typeof(NHoverTipSet), "_activeHoverTips");
    private static readonly FieldInfo? TextHoverTipContainerField = AccessTools.Field(typeof(NHoverTipSet), "_textHoverTipContainer");

    private static Control? _activeTipOwner;

    public static void OnOptionFocused(NEventOptionButton? button)
    {
        Hide();
        if (button == null || !GodotObject.IsInstanceValid(button)) return;

        EventModel? ev = button.Event;
        EventOption? opt = button.Option;
        if (ev == null || opt == null || opt.IsLocked) return;

        Player? owner = ev.Owner ?? PredictionManager.LastPlayer;
        if (owner?.PlayerRng?.Rewards == null) return;

        // エンシェント選択肢（opt.Relic != null）はレリック取得予測（全29種＋銀のるつぼ・ブラックスター・ネオーの骨再帰）へ委譲
        if (ev is AncientEventModel && opt.Relic != null)
        {
            RelicAndRestHoverPreview.ShowRelicPickupHover(button, owner, opt.Relic);
            return;
        }
        if (ev is AncientEventModel) return;

        try
        {
            int optionIndex = -1;
            if (ev.CurrentOptions != null)
            {
                for (int i = 0; i < ev.CurrentOptions.Count; i++)
                {
                    if (ReferenceEquals(ev.CurrentOptions[i], opt))
                    {
                        optionIndex = i;
                        break;
                    }
                }
            }

            Rng rewardRng = new Rng(owner.PlayerRng.Rewards.ToSerializable());
            Rng? eventRng = ev.Rng != null ? new Rng(ev.Rng.ToSerializable()) : null;
            float rarityOdds = owner.PlayerOdds?.CardRarity?.CurrentValue ?? 0f;

            EventConfigData? eventData = EventPredictionHandler.GetEventData(ev.Id);
            EventOptionConfig? optCfg = EventPredictionHandler.FindOptionConfig(eventData, "INITIAL", opt.TextKey ?? string.Empty, optionIndex);

            EventOptionOutcomePrediction outcome = PredictOptionOutcome(
                owner,
                ev,
                opt.TextKey ?? string.Empty,
                optCfg,
                eventRng,
                rewardRng,
                rarityOdds,
                owner.RelicGrabBag != null ? RelicGrabBag.FromSerializable(owner.RelicGrabBag.ToSerializable()) : null,
                optionIndex: optionIndex,
                isHover: true);

            if (!outcome.HasAnyResult) return;

            if (outcome.Cards.Count > 0)
            {
                // 冗長なヘッダータイトルは出さず、必要な補足テキスト＋実カード画像のみを自動フィット枠で表示
                string subtitle = !string.IsNullOrWhiteSpace(outcome.PopupSubtitleBbCode)
                    ? outcome.PopupSubtitleBbCode
                    : string.Empty;
                FloatingCardPreviewPopup.Show(button, null, subtitle, outcome.Cards, outcome.ForcedColumns);
            }
            else if (outcome.SummaryLinesBbCode.Count > 0)
            {
                // レリック・ポーション・テキスト予測も冗長タイトルなしの Cool Glassmorphism 自動フィット枠で統一表示
                FloatingCardPreviewPopup.ShowRichText(button, string.Join("\n", outcome.SummaryLinesBbCode));
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[EventOptionHoverPreview] 選択肢予測エラー ({ev.Id.Entry}): {ex.Message}");
        }
    }

    public static void Hide(Control? owner = null)
    {
        FloatingCardPreviewPopup.Hide();
        try
        {
            if (owner != null && GodotObject.IsInstanceValid(owner)) NHoverTipSet.Remove(owner);
            if (_activeTipOwner != null && GodotObject.IsInstanceValid(_activeTipOwner)) NHoverTipSet.Remove(_activeTipOwner);
        }
        catch { }
        _activeTipOwner = null;
    }

    /// <summary>
    /// 指定イベントの指定選択肢を選んだ場合の具体的な結果を、ゲーム実状態へ一切副作用を与えずに予測する。
    /// </summary>
    public static EventOptionOutcomePrediction PredictOptionOutcome(
        Player owner,
        EventModel eventModel,
        string optionTextKey,
        EventOptionConfig? optCfg,
        Rng? eventRng,
        Rng rewardRng,
        float rarityOdds,
        RelicGrabBag? relicBagClone,
        int optionIndex = -1,
        bool isHover = false,
        SimulatedRelicContext? relicCtx = null)
    {
        var result = new EventOptionOutcomePrediction();
        if (owner?.RunState == null || eventModel == null) return result;

        string eventId = eventModel.Id.Entry.ToUpperInvariant();
        string fullKey = (optionTextKey ?? string.Empty).ToUpperInvariant();
        string lastSeg = fullKey.Contains('.') ? fullKey[(fullKey.LastIndexOf('.') + 1)..] : fullKey;

        // 押しても次ページへ遷移するだけの選択肢では、マウスオーバー時は何も表示しない（詳細GUI事前予測のみ表示）
        if (isHover && IsTransitionOnlyOption(eventId, lastSeg))
        {
            return result;
        }

        // 元の PlayerRng / CardRarityOdds / RelicGrabBag / SharedRelicGrabBag を確実に退避し finally で復元
        SerializablePlayerRngSet? savedPlayerRng = owner.PlayerRng?.ToSerializable();
        float savedRarityOdds = owner.PlayerOdds?.CardRarity?.CurrentValue ?? rarityOdds;
        SerializableRelicGrabBag? savedPlayerBag = owner.RelicGrabBag?.ToSerializable();
        SerializableRelicGrabBag? savedSharedBag = owner.RunState.SharedRelicGrabBag?.ToSerializable();

        Rng localRewardRng = new Rng(rewardRng.ToSerializable());
        Rng? localEventRng = eventRng != null ? new Rng(eventRng.ToSerializable()) : null;
        Rng? localNonCombatRng = owner.PlayerRng?.NonCombatGeneration != null
            ? new Rng(owner.PlayerRng.NonCombatGeneration.ToSerializable())
            : null;
        RelicGrabBag? localBag = relicBagClone != null
            ? RelicGrabBag.FromSerializable(relicBagClone.ToSerializable())
            : (savedPlayerBag != null ? RelicGrabBag.FromSerializable(savedPlayerBag) : null);

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;
            bool handled = eventId switch
            {
                "ROOM_FULL_OF_CHEESE" => PredictRoomFullOfCheese(owner, lastSeg, localRewardRng, rarityOdds, result),
                "DENSE_VEGETATION" => PredictDenseVegetation(owner, lastSeg, localRewardRng, rarityOdds, localBag, relicCtx, result),
                "AROMA_OF_CHAOS" => PredictAromaOfChaos(owner, lastSeg, localEventRng, result),
                "LUMINOUS_CHOIR" => PredictLuminousChoir(owner, lastSeg, localEventRng, localBag, result),
                "MORPHIC_GROVE" => PredictMorphicGrove(owner, lastSeg, localEventRng, result),
                "TABLET_OF_TRUTH" => PredictTabletOfTruth(owner, eventModel, lastSeg, localEventRng, result),
                "UNREST_SITE" => PredictUnrestSite(owner, lastSeg, localEventRng, localBag, result),
                "WHISPERING_HOLLOW" => PredictWhisperingHollow(owner, lastSeg, localEventRng, localRewardRng, result),
                "ENDLESS_CONVEYOR" => PredictEndlessConveyor(owner, eventModel, fullKey, lastSeg, localEventRng, localRewardRng, rarityOdds, result),
                "PUNCH_OFF" => PredictPunchOff(owner, lastSeg, localRewardRng, rarityOdds, localBag, relicCtx, result),
                "TRASH_HEAP" => PredictTrashHeap(owner, lastSeg, localEventRng, result),
                "WATERFALL_OF_OBVIOUS_SECRETS" => PredictWaterfall(owner, lastSeg, localEventRng, localRewardRng, rarityOdds, localBag, result),
                "WUPPY_IN_TROUBLE" => PredictWuppyInTrouble(owner, lastSeg, localRewardRng, result),
                "COLORFUL_PHILOSOPHERS" => PredictColorfulPhilosophers(owner, lastSeg, localRewardRng, rarityOdds, result),
                "INFESTED_AUTOMATON" => PredictInfestedAutomaton(owner, lastSeg, localRewardRng, rarityOdds, result),
                "BATTLEWORN_DUMMY" => PredictBattlewornDummy(owner, lastSeg, localEventRng, localRewardRng, localBag, result),
                "REFLECTIONS" => PredictReflections(owner, lastSeg, localEventRng, result),
                "ROUND_TEA_PARTY" => PredictRoundTeaParty(owner, lastSeg, localEventRng, localBag, result),
                "TINKER_TIME" => PredictTinkerTime(owner, eventModel, fullKey, lastSeg, localEventRng, result),
                "TRIAL" => PredictTrial(owner, fullKey, lastSeg, localEventRng, localRewardRng, rarityOdds, localBag, result),
                "BRAIN_LEECH" => PredictBrainLeech(owner, lastSeg, localRewardRng, rarityOdds, result),
                "DOLL_ROOM" => PredictDollRoom(owner, lastSeg, localEventRng, result),
                "MUSEUM_OF_TORTURE" => PredictMuseumOfTorture(owner, eventModel, fullKey, lastSeg, localEventRng, localNonCombatRng, result),
                "POTION_COURIER" => PredictPotionCourier(owner, lastSeg, localRewardRng, result),
                "RANWID_THE_ELDER" => PredictRanwidTheElder(owner, lastSeg, localEventRng, localBag, result),
                "SLIPPERY_BRIDGE" => PredictSlipperyBridge(owner, eventModel, fullKey, lastSeg, localEventRng, result),
                "SYMBIOTE" => PredictSymbiote(owner, lastSeg, localEventRng, result),
                "THE_FUTURE_OF_POTIONS" => PredictTheFutureOfPotions(owner, eventModel, lastSeg, optionIndex, localEventRng, localRewardRng, rarityOdds, result),
                "THE_LEGENDS_WERE_TRUE" => PredictTheLegendsWereTrue(owner, lastSeg, localRewardRng, result),
                "THIS_OR_THAT" => PredictThisOrThat(owner, lastSeg, localEventRng, localBag, result),
                "WAR_HISTORIAN_REPY" => PredictWarHistorianRepy(owner, lastSeg, localRewardRng, localBag, result),
                "WELCOME_TO_WONGOS" => PredictWelcomeToWongos(owner, eventModel, lastSeg, localEventRng, localBag, result),
                _ => false
            };

            if (!handled && optCfg?.RngActions != null && optCfg.RngActions.Count > 0)
            {
                PredictFromConfigActions(owner, optCfg, localEventRng, localRewardRng, rarityOdds, localBag, result);
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[EventOptionHoverPreview] PredictOptionOutcome 例外 ({eventId}/{lastSeg}): {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
            try
            {
                if (savedPlayerRng != null) owner.PlayerRng?.LoadFromSerializable(savedPlayerRng);
                if (owner.PlayerOdds?.CardRarity != null) RarityOddsCurrentValueProp?.SetValue(owner.PlayerOdds.CardRarity, savedRarityOdds);
                if (savedPlayerBag != null) owner.RelicGrabBag?.LoadFromSerializable(savedPlayerBag);
                if (savedSharedBag != null) owner.RunState.SharedRelicGrabBag?.LoadFromSerializable(savedSharedBag);
            }
            catch { }
        }

        return result;
    }

    /// <summary>
    /// 指定イベントに「選択肢によって後続の報酬RNGやレリック袋が分岐する」選択肢が含まれるかを判定する。
    /// </summary>
    public static bool EventHasBranchingCarryOptions(string eventIdEntry)
    {
        return eventIdEntry.ToUpperInvariant() is
            "DENSE_VEGETATION" or "THIS_OR_THAT" or "LUMINOUS_CHOIR" or "UNREST_SITE" or
            "WHISPERING_HOLLOW" or "BRAIN_LEECH" or "ROOM_FULL_OF_CHEESE" or "COLORFUL_PHILOSOPHERS" or
            "INFESTED_AUTOMATON" or "PUNCH_OFF" or "WATERFALL_OF_OBVIOUS_SECRETS" or "WUPPY_IN_TROUBLE" or
            "BATTLEWORN_DUMMY" or "ROUND_TEA_PARTY" or "TRIAL" or "POTION_COURIER" or
            "RANWID_THE_ELDER" or "THE_FUTURE_OF_POTIONS" or "THE_LEGENDS_WERE_TRUE" or
            "WAR_HISTORIAN_REPY" or "WELCOME_TO_WONGOS";
    }

    /// <summary>
    /// 詳細GUIでルート上のイベント選択肢を仮に選んだものとして carry（RewardRng / 確率 / RelicGrabBag / RelicCtx）を進める。
    /// </summary>
    public static void AdvanceCarryForEventOption(
        Player owner,
        EventModel eventModel,
        string optionTextKey,
        Rng? eventRng,
        CrossActCarryState carry,
        int optionIndex = -1)
    {
        if (owner?.RunState == null || eventModel == null || carry == null) return;

        string eventId = eventModel.Id.Entry.ToUpperInvariant();
        string fullKey = (optionTextKey ?? string.Empty).ToUpperInvariant();
        string lastSeg = fullKey.Contains('.') ? fullKey[(fullKey.LastIndexOf('.') + 1)..] : fullKey;

        SerializablePlayerRngSet? savedPlayerRng = owner.PlayerRng?.ToSerializable();
        float savedRarityOdds = owner.PlayerOdds?.CardRarity?.CurrentValue ?? carry.RarityOdds;
        SerializableRelicGrabBag? savedPlayerBag = owner.RelicGrabBag?.ToSerializable();
        SerializableRelicGrabBag? savedSharedBag = owner.RunState.SharedRelicGrabBag?.ToSerializable();

        Rng? localEvRng = eventRng != null ? new Rng(eventRng.ToSerializable()) : null;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;
            if (owner.PlayerOdds?.CardRarity != null)
            {
                RarityOddsCurrentValueProp?.SetValue(owner.PlayerOdds.CardRarity, carry.RarityOdds);
            }

            switch (eventId)
            {
                case "DENSE_VEGETATION" when lastSeg is "REST" or "FIGHT":
                {
                    if (lastSeg == "REST" && owner.Relics != null)
                    {
                        foreach (RelicModel r in owner.Relics.Where(x => x != null && !x.IsMelted))
                        {
                            if (r.Id.Entry == "DREAM_CATCHER")
                            {
                                CombatSimulator.GenerateSingleCardRewardBundle(owner, MegaCrit.Sts2.Core.Rooms.RoomType.Monster, carry.RewardRng, carry.RelicCtx, false, false, out _);
                                carry.RarityOdds = owner.PlayerOdds?.CardRarity?.CurrentValue ?? carry.RarityOdds;
                            }
                            else if (r.Id.Entry == "TINY_MAILBOX")
                            {
                                PotionFactory.CreateRandomPotionOutOfCombat(owner, carry.RewardRng);
                                PotionFactory.CreateRandomPotionOutOfCombat(owner, carry.RewardRng);
                            }
                        }
                    }
                    CombatSimResult sim = CombatSimulator.SimulateSingleCombat(
                        owner, carry.RewardRng, carry.PotionOdds, carry.RarityOdds,
                        MegaCrit.Sts2.Core.Rooms.RoomType.Monster, carry.PlayerRelicBag, carry.RelicCtx);
                    carry.RewardRng = sim.NextRng;
                    carry.PotionOdds = sim.NextPotionOdds;
                    carry.RarityOdds = sim.NextRarityOdds;
                    break;
                }
                case "THIS_OR_THAT" when lastSeg == "ORNATE" && localEvRng != null:
                case "LUMINOUS_CHOIR" when lastSeg == "OFFER_TRIBUTE" && localEvRng != null:
                case "UNREST_SITE" when lastSeg == "KILL" && localEvRng != null:
                case "ROUND_TEA_PARTY" when lastSeg is "PICK_FIGHT" or "CONTINUE_FIGHT" && localEvRng != null:
                case "WATERFALL_OF_OBVIOUS_SECRETS" when lastSeg == "BEAT_UP" && localEvRng != null:
                case "BATTLEWORN_DUMMY" when lastSeg == "SETTING_3" && localEvRng != null:
                    PullNextRelic(owner, localEvRng, carry.PlayerRelicBag);
                    break;
                case "RANWID_THE_ELDER" when lastSeg is "POTION" or "GOLD" && localEvRng != null:
                    PullNextRelic(owner, localEvRng, carry.PlayerRelicBag);
                    break;
                case "RANWID_THE_ELDER" when lastSeg == "RELIC" && localEvRng != null:
                    PullNextRelic(owner, localEvRng, carry.PlayerRelicBag);
                    PullNextRelic(owner, localEvRng, carry.PlayerRelicBag);
                    break;
                case "WHISPERING_HOLLOW" when lastSeg == "GOLD":
                    PotionFactory.CreateRandomPotionOutOfCombat(owner, carry.RewardRng);
                    PotionFactory.CreateRandomPotionOutOfCombat(owner, carry.RewardRng);
                    break;
                case "BRAIN_LEECH" when lastSeg == "SHARE_KNOWLEDGE":
                    GenerateRewardCards(owner, 5, CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, null), carry.RewardRng, carry.RarityOdds);
                    break;
                case "BRAIN_LEECH" when lastSeg == "RIP":
                    GenerateRewardCards(owner, 3, CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { ModelDb.CardPool<ColorlessCardPool>() }, null).WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications | CardCreationFlags.IsCardReward), carry.RewardRng, carry.RarityOdds);
                    break;
                case "ROOM_FULL_OF_CHEESE" when lastSeg == "GORGE":
                    GenerateRewardCards(owner, 8, CardCreationOptions.ForNonCombatWithUniformOdds(new[] { owner.Character.CardPool }, c => c.Rarity == CardRarity.Common).WithFlags(CardCreationFlags.NoRarityModification), carry.RewardRng, carry.RarityOdds);
                    break;
                case "COLORFUL_PHILOSOPHERS":
                {
                    CardPoolModel? pool = ModelDb.AllCharacterCardPools.FirstOrDefault(p => p != null && string.Equals(p.EnergyColorName, lastSeg, StringComparison.OrdinalIgnoreCase));
                    if (pool != null)
                    {
                        foreach (CardRarity r in new[] { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare })
                        {
                            var opts = new CardCreationOptions(new[] { pool }, CardCreationSource.Other, CardRarityOddsType.Uniform, c => c.Rarity == r)
                                .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications | CardCreationFlags.IsCardReward);
                            GenerateRewardCards(owner, 3, opts, carry.RewardRng, carry.RarityOdds);
                        }
                    }
                    break;
                }
                case "INFESTED_AUTOMATON" when lastSeg == "STUDY":
                    GenerateRewardCards(owner, 1, CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, c => c.Type == CardType.Power), carry.RewardRng, carry.RarityOdds);
                    break;
                case "INFESTED_AUTOMATON" when lastSeg == "TOUCH_CORE":
                    GenerateRewardCards(owner, 1, CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, c => c.EnergyCost != null && c.EnergyCost.Canonical == 0 && !c.EnergyCost.CostsX).WithFlags(CardCreationFlags.NoCardPoolModifications), carry.RewardRng, carry.RarityOdds);
                    break;
                case "WATERFALL_OF_OBVIOUS_SECRETS" when lastSeg == "NEGOTIATE":
                    GenerateRewardCards(owner, 1, new CardCreationOptions(new[] { owner.Character.CardPool }, CardCreationSource.Other, CardRarityOddsType.Uniform, c => c.Rarity == CardRarity.Rare).WithFlags(CardCreationFlags.NoUpgradeRoll), carry.RewardRng, carry.RarityOdds);
                    break;
                case "WUPPY_IN_TROUBLE" when lastSeg == "IGNORE":
                case "THE_LEGENDS_WERE_TRUE" when lastSeg == "SLOWLY_FIND_AN_EXIT":
                case "BATTLEWORN_DUMMY" when lastSeg == "SETTING_1":
                    RollUniformUnlockedPotion(owner, carry.RewardRng);
                    break;
                case "POTION_COURIER" when lastSeg == "RANSACK":
                {
                    List<PotionModel> pool = owner.Character.PotionPool.GetUnlockedPotions(owner.UnlockState)
                        .Concat(ModelDb.PotionPool<SharedPotionPool>().GetUnlockedPotions(owner.UnlockState))
                        .Where(p => p.Rarity == PotionRarity.Uncommon).ToList();
                    if (pool.Count > 0) carry.RewardRng.NextItem(pool);
                    break;
                }
                case "PUNCH_OFF" when lastSeg == "NAB":
                    PullNextRelic(owner, carry.RewardRng, carry.PlayerRelicBag);
                    break;
                case "PUNCH_OFF" when lastSeg is "I_CAN_TAKE_THEM" or "FIGHT":
                {
                    CombatSimResult sim = CombatSimulator.SimulateSingleCombat(
                        owner, carry.RewardRng, carry.PotionOdds, carry.RarityOdds,
                        MegaCrit.Sts2.Core.Rooms.RoomType.Monster, carry.PlayerRelicBag, carry.RelicCtx);
                    carry.RewardRng = sim.NextRng;
                    carry.PotionOdds = sim.NextPotionOdds;
                    carry.RarityOdds = sim.NextRarityOdds;
                    PullNextRelic(owner, carry.RewardRng, carry.PlayerRelicBag);
                    PotionFactory.CreateRandomPotionOutOfCombat(owner, carry.RewardRng);
                    break;
                }
                case "WAR_HISTORIAN_REPY" when lastSeg == "UNLOCK_CHEST":
                    PotionFactory.CreateRandomPotionOutOfCombat(owner, carry.RewardRng);
                    PotionFactory.CreateRandomPotionOutOfCombat(owner, carry.RewardRng);
                    PullNextRelic(owner, carry.RewardRng, carry.PlayerRelicBag);
                    PullNextRelic(owner, carry.RewardRng, carry.PlayerRelicBag);
                    break;
                case "WELCOME_TO_WONGOS" when lastSeg == "BARGAIN_BIN":
                    carry.PlayerRelicBag?.PullFromFront(RelicRarity.Common, r => r.IsAllowedInShops, owner.RunState);
                    break;
                case "WELCOME_TO_WONGOS" when lastSeg == "FEATURED_ITEM":
                    carry.PlayerRelicBag?.PullFromFront(RelicRarity.Rare, r => r.IsAllowedInShops, owner.RunState);
                    break;
                case "WELCOME_TO_WONGOS" when lastSeg == "MYSTERY_BOX":
                    carry.RelicCtx.WongosCombatsRemaining = 5;
                    break;
                case "THE_FUTURE_OF_POTIONS" when lastSeg == "POTION":
                {
                    var sink = new EventOptionOutcomePrediction();
                    PredictTheFutureOfPotions(owner, eventModel, lastSeg, optionIndex, localEvRng, carry.RewardRng, carry.RarityOdds, sink);
                    // GenerateRewardCards は RewardRng クローンを使わないよう直接3回進める
                    List<PotionModel> pots = owner.Potions.ToList();
                    if (optionIndex >= 0 && optionIndex < pots.Count)
                    {
                        PotionModel pot = pots[optionIndex];
                        CardRarity tr = pot.Rarity switch { PotionRarity.Common or PotionRarity.Token => CardRarity.Common, PotionRarity.Uncommon => CardRarity.Uncommon, _ => CardRarity.Rare };
                        CardType ct = CardType.Attack;
                        if (eventModel is TheFutureOfPotions && FuturePotionMapField?.GetValue(eventModel) is Dictionary<PotionModel, CardType> m && m.TryGetValue(pot, out CardType mapped)) ct = mapped;
                        var opts = CardCreationOptions.ForNonCombatWithUniformOdds(new[] { owner.Character.CardPool }, c => c.Rarity == tr && c.Type == ct)
                            .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications | CardCreationFlags.IsCardReward);
                        GenerateRewardCards(owner, 3, opts, carry.RewardRng, carry.RarityOdds);
                    }
                    break;
                }
            }
        }
        catch { }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
            try
            {
                if (savedPlayerRng != null) owner.PlayerRng?.LoadFromSerializable(savedPlayerRng);
                if (owner.PlayerOdds?.CardRarity != null) RarityOddsCurrentValueProp?.SetValue(owner.PlayerOdds.CardRarity, savedRarityOdds);
                if (savedPlayerBag != null) owner.RelicGrabBag?.LoadFromSerializable(savedPlayerBag);
                if (savedSharedBag != null) owner.RunState.SharedRelicGrabBag?.LoadFromSerializable(savedSharedBag);
            }
            catch { }
        }
    }

    private static bool IsTransitionOnlyOption(string eventId, string lastSeg) => eventId switch
    {
        "WATERFALL_OF_OBVIOUS_SECRETS" => lastSeg == "ENTER",
        "TINKER_TIME" => lastSeg == "CHOOSE_CARD_TYPE",
        "TRIAL" => lastSeg == "ACCEPT",
        "MUSEUM_OF_TORTURE" => lastSeg == "CONTINUE",
        _ => false
    };

    // =========================================================================
    // 1. チーズまみれの部屋 (ROOM_FULL_OF_CHEESE)
    // =========================================================================
    private static bool PredictRoomFullOfCheese(Player owner, string optKey, Rng rewardRng, float rarityOdds, EventOptionOutcomePrediction result)
    {
        if (optKey != "GORGE") return true;
        var opts = CardCreationOptions
            .ForNonCombatWithUniformOdds(new[] { owner.Character.CardPool }, c => c.Rarity == CardRarity.Common)
            .WithFlags(CardCreationFlags.NoRarityModification);
        List<CardModel> cards = GenerateRewardCards(owner, 8, opts, rewardRng, rarityOdds);
        if (cards.Count > 0)
        {
            result.Cards.AddRange(cards);
            result.SummaryLinesBbCode.Add($"出現カード(8枚から2枚): {FormatCardNamesEscaped(cards)}");
        }
        return true;
    }

    // =========================================================================
    // 1b. 密林 (DENSE_VEGETATION) — 休息→戦闘（通常戦報酬一式＋焚火系レリック連動）
    // =========================================================================
    private static bool PredictDenseVegetation(
        Player owner,
        string optKey,
        Rng rewardRng,
        float rarityOdds,
        RelicGrabBag? bag,
        SimulatedRelicContext? relicCtx,
        EventOptionOutcomePrediction result)
    {
        if (optKey != "REST" && optKey != "FIGHT") return true;

        var rng = new Rng(rewardRng.ToSerializable());
        var ctx = relicCtx?.Clone() ?? SimulatedRelicContext.FromPlayer(owner);
        float potOdds = owner.PlayerOdds?.PotionReward?.CurrentValue ?? 0.4f;
        float curRarity = rarityOdds;

        var popupLines = new List<string>();

        // REST 時：MimicRestSiteHeal で TinyMailbox / DreamCatcher が先に発動する
        if (optKey == "REST" && owner.Relics != null)
        {
            foreach (RelicModel r in owner.Relics)
            {
                if (r == null || r.IsMelted) continue;
                if (r.Id.Entry == "DREAM_CATCHER")
                {
                    List<CardModel> dcCards = CombatSimulator.GenerateSingleCardRewardBundle(
                        owner, MegaCrit.Sts2.Core.Rooms.RoomType.Monster, rng, ctx, isFromCombat: false, triggerLastingCandy: false, out _);
                    if (dcCards.Count > 0)
                    {
                        result.Cards.AddRange(dcCards);
                        string line = $"ドリームキャッチャー: {FormatCardNamesEscaped(dcCards)}";
                        result.SummaryLinesBbCode.Add(line);
                        popupLines.Add(line);
                    }
                    curRarity = owner.PlayerOdds?.CardRarity?.CurrentValue ?? curRarity;
                }
                else if (r.Id.Entry == "TINY_MAILBOX")
                {
                    var pots = new List<string>();
                    for (int i = 0; i < 2; i++)
                    {
                        PotionModel? p = PotionFactory.CreateRandomPotionOutOfCombat(owner, rng);
                        if (p != null) { result.Potions.Add(p); pots.Add(UiFormatHelper.FormatPotionBbCode(p, iconSize: 20)); }
                    }
                    if (pots.Count > 0)
                    {
                        string line = $"小さなポスト: {string.Join(" / ", pots)}";
                        result.SummaryLinesBbCode.Add(line);
                        popupLines.Add(line);
                    }
                }
            }
        }

        // DenseVegetationEventEncounter 勝利時の通常戦報酬一式
        CombatSimResult sim = CombatSimulator.SimulateSingleCombat(
            owner, rng, potOdds, curRarity, MegaCrit.Sts2.Core.Rooms.RoomType.Monster, bag, ctx);

        string goldLine = $"[color=#FFD700]{sim.GoldAmount}G[/color]"
            + (sim.PotionDropped && sim.DroppedPotion != null
                ? $"  {UiFormatHelper.FormatPotionBbCode(sim.DroppedPotion, iconSize: 20)}"
                : "  ポーションなし");
        result.SummaryLinesBbCode.Add($"戦闘報酬: {goldLine} / {CombatSimulator.FormatCards(sim.Cards)}");
        popupLines.Add(goldLine);

        foreach (object obj in sim.Cards)
        {
            if (obj is CardModel cm) result.Cards.Add(cm);
        }
        if (sim.ExtraCardRewards != null)
        {
            foreach (List<CardModel> extra in sim.ExtraCardRewards)
            {
                result.Cards.AddRange(extra);
                result.SummaryLinesBbCode.Add($"追加カード報酬: {CombatSimulator.FormatCardModels(extra)}");
            }
        }
        if (sim.ExtraRelics != null && sim.ExtraRelics.Count > 0)
        {
            result.Relics.AddRange(sim.ExtraRelics);
            string relLine = string.Join(" / ", sim.ExtraRelics.Select(r => UiFormatHelper.FormatRelicBbCode(r, iconSize: 20)));
            result.SummaryLinesBbCode.Add($"追加レリック: {relLine}");
            popupLines.Add(relLine);
        }
        result.PopupSubtitleBbCode = string.Join("\n", popupLines);
        return true;
    }

    // =========================================================================
    // 2. 混沌の香り (AROMA_OF_CHAOS)
    // =========================================================================
    private static bool PredictAromaOfChaos(Player owner, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "LET_GO" || eventRng == null) return true;
        result.HeaderTitle = "混沌の香り: カード変化先予測";
        AppendTransformPreview(owner, eventRng, 1, result);
        return true;
    }

    // =========================================================================
    // 3. 輝く合唱団 (LUMINOUS_CHOIR)
    // =========================================================================
    private static bool PredictLuminousChoir(Player owner, string optKey, Rng? eventRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if (optKey != "OFFER_TRIBUTE" || eventRng == null) return true;
        RelicModel? relic = PullNextRelic(owner, eventRng, bag);
        if (relic != null)
        {
            result.Relics.Add(relic);
            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
        }
        return true;
    }

    // =========================================================================
    // 4. モーフィックの木立 (MORPHIC_GROVE)
    // =========================================================================
    private static bool PredictMorphicGrove(Player owner, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "GROUP" || eventRng == null) return true;
        result.HeaderTitle = "モーフィックの木立: 2枚変化先予測";
        AppendTransformPreview(owner, eventRng, 2, result);
        return true;
    }

    // =========================================================================
    // 5. 真実の石板 (TABLET_OF_TRUTH) — 多段階 1〜5 回目をすべて並べて表示
    // =========================================================================
    private static bool PredictTabletOfTruth(Player owner, EventModel eventModel, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "DECIPHER_1" && optKey != "DECIPHER") return true;
        if (eventRng == null) return true;

        int decipherCount = 0;
        if (eventModel is TabletOfTruth && TabletDecipherCountField?.GetValue(eventModel) is int dc)
        {
            decipherCount = Math.Clamp(dc, 0, 4);
        }

        int[] hpCosts = { 3, 6, 12, 24 };
        List<CardModel> upgradable = owner.Deck.Cards.Where(c => c != null && c.IsUpgradable).ToList();
        var rng = new Rng(eventRng.ToSerializable());

        result.HeaderTitle = "真実の石板: 連続解読アップグレード順";
        var popupLines = new List<string>();

        for (int step = decipherCount; step <= 4; step++)
        {
            int stepNo = step + 1;
            if (step == 4)
            {
                string line = $"[color=#FFD97A]{stepNo}回目（最大HP→1）:[/color] 残り全カードアップグレード（{upgradable.Count}枚）";
                result.SummaryLinesBbCode.Add(line);
                popupLines.Add(line);
                break;
            }

            int cost = hpCosts[step];
            if (upgradable.Count == 0)
            {
                string line = $"{stepNo}回目（最大HP -{cost}）: 強化対象なし";
                result.SummaryLinesBbCode.Add(line);
                popupLines.Add(line);
                continue;
            }

            CardModel? picked = rng.NextItem(upgradable);
            if (picked != null)
            {
                upgradable.Remove(picked);
                CardModel previewCard = CloneAndUpgradeForPreview(picked);
                result.Cards.Add(previewCard);
                string cardName = UiFormatHelper.EscapeBbCode(picked.Title + "+");
                string line = $"[color=#7AD8F8]{stepNo}回目（最大HP -{cost}）:[/color] {cardName}";
                result.SummaryLinesBbCode.Add(line);
                popupLines.Add(line);
            }
        }

        result.PopupSubtitleBbCode = string.Join("\n", popupLines);
        return true;
    }

    // =========================================================================
    // 6. 休まらない場所 (UNREST_SITE)
    // =========================================================================
    private static bool PredictUnrestSite(Player owner, string optKey, Rng? eventRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if (optKey != "KILL" || eventRng == null) return true;
        RelicModel? relic = PullNextRelic(owner, eventRng, bag);
        if (relic != null)
        {
            result.Relics.Add(relic);
            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
        }
        return true;
    }

    // =========================================================================
    // 7. 囁きの窪地 (WHISPERING_HOLLOW)
    // =========================================================================
    private static bool PredictWhisperingHollow(Player owner, string optKey, Rng? eventRng, Rng rewardRng, EventOptionOutcomePrediction result)
    {
        if (optKey == "GOLD")
        {
            var rng = new Rng(rewardRng.ToSerializable());
            for (int i = 0; i < 2; i++)
            {
                PotionModel? pot = PotionFactory.CreateRandomPotionOutOfCombat(owner, rng);
                if (pot != null)
                {
                    result.Potions.Add(pot);
                    result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
                }
            }
            return true;
        }
        if (optKey == "HUG" && eventRng != null)
        {
            AppendTransformPreview(owner, eventRng, 1, result);
            return true;
        }
        return true;
    }

    // =========================================================================
    // 8. 無限コンベア (ENDLESS_CONVEYOR) — 現在皿＋先 5 皿（計 6 皿）を連続予測
    // =========================================================================
    private static bool PredictEndlessConveyor(
        Player owner,
        EventModel eventModel,
        string fullKey,
        string optKey,
        Rng? eventRng,
        Rng rewardRng,
        float rarityOdds,
        EventOptionOutcomePrediction result)
    {
        if (eventRng == null) return true;

        if (optKey == "OBSERVE_CHEF")
        {
            List<CardModel> upgradable = owner.Deck.Cards.Where(c => c != null && c.IsUpgradable).ToList();
            if (upgradable.Count > 0)
            {
                CardModel? picked = new Rng(eventRng.ToSerializable()).NextItem(upgradable);
                if (picked != null)
                {
                    result.HeaderTitle = "無限コンベア（シェフ観察）: 強化カード予測";
                    result.Cards.Add(CloneAndUpgradeForPreview(picked));
                    string line = $"強化対象: {UiFormatHelper.EscapeBbCode(picked.Title + "+")}";
                    result.PopupSubtitleBbCode = line;
                    result.SummaryLinesBbCode.Add(line);
                }
            }
            return true;
        }

        if (optKey == "LEAVE" || optKey == "LOCKED") return true;
        if (!fullKey.Contains(".ALL.OPTIONS.") && !IsConveyorDishId(optKey)) return true;

        var evRng = new Rng(eventRng.ToSerializable());
        var rewRng = new Rng(rewardRng.ToSerializable());

        int numOfGrabs = 1;
        string lastDishId = string.Empty;
        string currentDishId = IsConveyorDishId(optKey) ? optKey : string.Empty;

        if (eventModel is EndlessConveyor)
        {
            if (ConveyorNumGrabsField?.GetValue(eventModel) is int ng && ng > 0) numOfGrabs = ng;
            if (ConveyorLastDishField?.GetValue(eventModel) is string ld) lastDishId = ld ?? string.Empty;
            object? dishObj = ConveyorCurrentDishField?.GetValue(eventModel);
            if (dishObj != null)
            {
                FieldInfo? idField = dishObj.GetType().GetField("id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (idField?.GetValue(dishObj) is string cid && !string.IsNullOrWhiteSpace(cid))
                {
                    currentDishId = cid;
                }
            }
        }

        int virtHp = owner.Creature.CurrentHp;
        int virtMaxHp = owner.Creature.MaxHp;
        int virtGold = owner.Gold;
        int openPotionSlots = owner.MaxPotionCount - owner.Potions.Count();
        List<CardModel> upgradablePool = owner.Deck.Cards.Where(c => c != null && c.IsUpgradable).ToList();

        if (string.IsNullOrWhiteSpace(currentDishId))
        {
            numOfGrabs = 0;
            lastDishId = string.Empty;
            currentDishId = RollNextConveyorDish(evRng, ref numOfGrabs, ref lastDishId, openPotionSlots > 0, virtHp != virtMaxHp);
        }

        result.HeaderTitle = "無限コンベア: 連続レーン予測（現在＋先5皿）";
        var popupLines = new List<string>();
        const int maxSteps = 6;

        for (int step = 0; step < maxSteps; step++)
        {
            string dishId = currentDishId;
            string dishName = GetConveyorDishTitle(dishId);
            string costTag = dishId == "GOLDEN_FYSH" ? "無料" : "-40G";
            if (dishId != "GOLDEN_FYSH") virtGold = Math.Max(0, virtGold - 40);

            string effectDesc;
            switch (dishId)
            {
                case "CAVIAR":
                    virtMaxHp += 4;
                    virtHp += 4;
                    effectDesc = "最大HP +4";
                    break;
                case "CLAM_ROLL":
                    virtHp = Math.Min(virtMaxHp, virtHp + 10);
                    effectDesc = "HP 10回復";
                    break;
                case "GOLDEN_FYSH":
                    virtGold += 75;
                    effectDesc = "+75G";
                    break;
                case "SEAPUNK_SALAD":
                {
                    CardModel saladCard = ModelDb.Card<FeedingFrenzy>();
                    result.Cards.Add(saladCard);
                    effectDesc = $"獲得: {UiFormatHelper.EscapeBbCode(saladCard.Title)}（5皿目確定）";
                    break;
                }
                case "SPICY_SNAPPY":
                {
                    if (upgradablePool.Count > 0)
                    {
                        CardModel? upg = evRng.NextItem(upgradablePool);
                        if (upg != null)
                        {
                            upgradablePool.Remove(upg);
                            result.Cards.Add(CloneAndUpgradeForPreview(upg));
                            effectDesc = $"強化: {UiFormatHelper.EscapeBbCode(upg.Title + "+")}";
                        }
                        else effectDesc = "強化対象なし";
                    }
                    else effectDesc = "強化対象なし";
                    break;
                }
                case "JELLY_LIVER":
                {
                    CardModel? sample = owner.Deck.Cards.FirstOrDefault(c => c != null && c.IsTransformable && c.Pool != null && c.Pool.Id.Equals(owner.Character.CardPool.Id))
                                        ?? owner.Deck.Cards.FirstOrDefault(c => c != null && c.IsTransformable);
                    if (sample != null)
                    {
                        CardModel? transformed = CardFactory.CreateRandomCardForTransform(sample, isInCombat: false, evRng);
                        if (transformed != null)
                        {
                            result.Cards.Add(transformed);
                            effectDesc = $"変化先(キャラカード): {UiFormatHelper.EscapeBbCode(transformed.Title)}";
                        }
                        else effectDesc = "カード変化";
                    }
                    else effectDesc = "変化対象なし";
                    break;
                }
                case "FRIED_EEL":
                {
                    var eelOpts = CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { ModelDb.CardPool<ColorlessCardPool>() }, null);
                    List<CardModel> eelCards = GenerateRewardCards(owner, 1, eelOpts, rewRng, rarityOdds);
                    if (eelCards.Count > 0)
                    {
                        result.Cards.Add(eelCards[0]);
                        effectDesc = $"無色獲得: {UiFormatHelper.EscapeBbCode(eelCards[0].Title)}";
                    }
                    else effectDesc = "無色カード1枚獲得";
                    break;
                }
                case "SUSPICIOUS_CONDIMENT":
                {
                    PotionModel? pot = RollUniformUnlockedPotion(owner, rewRng);
                    if (pot != null)
                    {
                        result.Potions.Add(pot);
                        if (openPotionSlots > 0) openPotionSlots--;
                        effectDesc = $"ポーション: {UiFormatHelper.FormatPotionBbCode(pot, iconSize: 18)}";
                    }
                    else effectDesc = "ポーション獲得";
                    break;
                }
                default:
                    effectDesc = dishId;
                    break;
            }

            string prefix = step == 0 ? "[color=#7AD8F8]現在皿" : $"[color=#A5B8D0]+{step}皿先";
            string line = $"{prefix}（{UiFormatHelper.EscapeBbCode(dishName)} / {costTag}）:[/color] {effectDesc}";
            result.SummaryLinesBbCode.Add(line);
            popupLines.Add(line);

            // 次皿を抽選
            currentDishId = RollNextConveyorDish(evRng, ref numOfGrabs, ref lastDishId, openPotionSlots > 0, virtHp != virtMaxHp);
        }

        result.PopupSubtitleBbCode = string.Join("\n", popupLines);
        return true;
    }

    private static bool IsConveyorDishId(string s) => s is
        "CAVIAR" or "SPICY_SNAPPY" or "JELLY_LIVER" or "FRIED_EEL" or
        "SUSPICIOUS_CONDIMENT" or "CLAM_ROLL" or "GOLDEN_FYSH" or "SEAPUNK_SALAD";

    private static string RollNextConveyorDish(Rng rng, ref int numOfGrabs, ref string lastDishId, bool hasOpenPotionSlots, bool isDamaged)
    {
        numOfGrabs++;
        if (numOfGrabs % 5 == 0)
        {
            lastDishId = "SEAPUNK_SALAD";
            return "SEAPUNK_SALAD";
        }

        var dishes = new List<(string Id, float Weight)>
        {
            ("CAVIAR", 6f),
            ("SPICY_SNAPPY", 3f),
            ("JELLY_LIVER", 3f),
            ("FRIED_EEL", 3f)
        };
        if (hasOpenPotionSlots) dishes.Add(("SUSPICIOUS_CONDIMENT", 3f));
        if (isDamaged) dishes.Add(("CLAM_ROLL", 6f));
        if (numOfGrabs > 1) dishes.Add(("GOLDEN_FYSH", 1f));

        string prev = lastDishId;
        dishes.RemoveAll(d => d.Id == prev);

        float totalWeight = dishes.Sum(d => d.Weight);
        float roll = rng.NextFloat(1f) * totalWeight;
        float acc = 0f;
        string chosen = dishes.Count > 0 ? dishes[^1].Id : "CAVIAR";
        foreach (var (id, weight) in dishes)
        {
            acc += weight;
            if (roll < acc)
            {
                chosen = id;
                break;
            }
        }
        lastDishId = chosen;
        return chosen;
    }

    private static string GetConveyorDishTitle(string dishId)
    {
        try
        {
            string loc = UiFormatHelper.CleanRichText(new LocString("events", $"ENDLESS_CONVEYOR.DISHES.{dishId}.title").GetFormattedText());
            if (!string.IsNullOrWhiteSpace(loc) && !loc.Contains("ENDLESS_CONVEYOR")) return loc;
        }
        catch { }
        return dishId switch
        {
            "CAVIAR" => "キャビア",
            "SPICY_SNAPPY" => "スパイシースナッピー",
            "JELLY_LIVER" => "ジェリーレバー",
            "FRIED_EEL" => "ウナギのフライ",
            "SUSPICIOUS_CONDIMENT" => "怪しい調味料",
            "CLAM_ROLL" => "クラムロール",
            "GOLDEN_FYSH" => "ゴールデンフィッシュ",
            "SEAPUNK_SALAD" => "シーパンクサラダ",
            _ => dishId
        };
    }

    // =========================================================================
    // 9. パンチ対決 (PUNCH_OFF) — 戦闘時はゴールド・ポーション(最大2)・レリック・カードすべて予測
    // =========================================================================
    private static bool PredictPunchOff(
        Player owner,
        string optKey,
        Rng rewardRng,
        float rarityOdds,
        RelicGrabBag? bag,
        SimulatedRelicContext? relicCtx,
        EventOptionOutcomePrediction result)
    {
        if (optKey == "NAB")
        {
            RelicModel? relic = PullNextRelic(owner, new Rng(rewardRng.ToSerializable()), bag);
            if (relic != null)
            {
                result.Relics.Add(relic);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
            }
            return true;
        }
        if (optKey == "I_CAN_TAKE_THEM" || optKey == "FIGHT")
        {
            var rng = new Rng(rewardRng.ToSerializable());
            var ctx = relicCtx?.Clone() ?? SimulatedRelicContext.FromPlayer(owner);
            float potOdds = owner.PlayerOdds?.PotionReward?.CurrentValue ?? 0.4f;

            // 1. 通常戦報酬（ポーション判定・ゴールド・ポーション1・カード報酬3枚＋修飾レリック）
            CombatSimResult sim = CombatSimulator.SimulateSingleCombat(
                owner, rng, potOdds, rarityOdds, MegaCrit.Sts2.Core.Rooms.RoomType.Monster, bag, ctx);

            // 2. PunchOff 固有の追加報酬（RelicReward + PotionReward）
            RelicModel? extraRelic = PullNextRelic(owner, sim.NextRng, bag);
            PotionModel? extraPot = PotionFactory.CreateRandomPotionOutOfCombat(owner, sim.NextRng);

            var popupLines = new List<string>();
            popupLines.Add($"[color=#FFD700]{sim.GoldAmount}G[/color]");

            if (extraRelic != null)
            {
                result.Relics.Add(extraRelic);
                string relBb = UiFormatHelper.FormatRelicBbCode(extraRelic, iconSize: 22);
                popupLines.Add(relBb);
                result.SummaryLinesBbCode.Add(relBb);
            }
            if (sim.ExtraRelics != null)
            {
                foreach (RelicModel er in sim.ExtraRelics)
                {
                    result.Relics.Add(er);
                    string erBb = UiFormatHelper.FormatRelicBbCode(er, iconSize: 22);
                    popupLines.Add(erBb);
                    result.SummaryLinesBbCode.Add(erBb);
                }
            }
            if (sim.PotionDropped && sim.DroppedPotion != null)
            {
                result.Potions.Add(sim.DroppedPotion);
                string p1 = UiFormatHelper.FormatPotionBbCode(sim.DroppedPotion, iconSize: 22);
                popupLines.Add(p1);
                result.SummaryLinesBbCode.Add(p1);
            }
            if (extraPot != null)
            {
                result.Potions.Add(extraPot);
                string p2 = UiFormatHelper.FormatPotionBbCode(extraPot, iconSize: 22);
                popupLines.Add(p2);
                result.SummaryLinesBbCode.Add(p2);
            }

            foreach (object obj in sim.Cards)
            {
                if (obj is CardModel cm) result.Cards.Add(cm);
            }
            if (sim.ExtraCardRewards != null)
            {
                foreach (List<CardModel> extra in sim.ExtraCardRewards) result.Cards.AddRange(extra);
            }
            result.SummaryLinesBbCode.Insert(0, $"[color=#FFD700]{sim.GoldAmount}G[/color] / {CombatSimulator.FormatCards(sim.Cards)}");
            result.PopupSubtitleBbCode = string.Join("\n", popupLines);
            return true;
        }
        return true;
    }

    // =========================================================================
    // 10. ガラクタの山 (TRASH_HEAP)
    // =========================================================================
    private static bool PredictTrashHeap(Player owner, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (eventRng == null) return true;
        var rng = new Rng(eventRng.ToSerializable());

        if (optKey == "DIVE_IN")
        {
            RelicModel[] relics =
            {
                ModelDb.Relic<DarkstonePeriapt>(),
                ModelDb.Relic<DreamCatcher>(),
                ModelDb.Relic<HandDrill>(),
                ModelDb.Relic<MawBank>(),
                ModelDb.Relic<TheBoot>()
            };
            RelicModel? picked = rng.NextItem(relics);
            if (picked != null)
            {
                result.Relics.Add(picked);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(picked, iconSize: 22));
            }
            return true;
        }
        if (optKey == "GRAB")
        {
            CardModel[] cards =
            {
                ModelDb.Card<Caltrops>(),
                ModelDb.Card<Clash>(),
                ModelDb.Card<Distraction>(),
                ModelDb.Card<DualWield>(),
                ModelDb.Card<Entrench>(),
                ModelDb.Card<HelloWorld>(),
                ModelDb.Card<Outmaneuver>(),
                ModelDb.Card<Rebound>(),
                ModelDb.Card<RipAndTear>(),
                ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.Stack>()
            };
            CardModel? picked = rng.NextItem(cards);
            if (picked != null)
            {
                result.Cards.Add(picked);
                result.SummaryLinesBbCode.Add($"獲得カード: {UiFormatHelper.EscapeBbCode(picked.Title)}");
            }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 11. いかにもな滝の秘密 (WATERFALL_OF_OBVIOUS_SECRETS)
    // =========================================================================
    private static bool PredictWaterfall(
        Player owner,
        string optKey,
        Rng? eventRng,
        Rng rewardRng,
        float rarityOdds,
        RelicGrabBag? bag,
        EventOptionOutcomePrediction result)
    {
        if (optKey == "BEAT_UP" && eventRng != null)
        {
            RelicModel? relic = PullNextRelic(owner, new Rng(eventRng.ToSerializable()), bag);
            if (relic != null)
            {
                result.Relics.Add(relic);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
            }
            return true;
        }
        if (optKey == "NEGOTIATE")
        {
            var opts = new CardCreationOptions(
                new[] { owner.Character.CardPool },
                CardCreationSource.Other,
                CardRarityOddsType.Uniform,
                c => c.Rarity == CardRarity.Rare).WithFlags(CardCreationFlags.NoUpgradeRoll);
            List<CardModel> cards = GenerateRewardCards(owner, 1, opts, new Rng(rewardRng.ToSerializable()), rarityOdds);
            if (cards.Count > 0)
            {
                result.Cards.Add(cards[0]);
                result.SummaryLinesBbCode.Add($"獲得レアカード: {UiFormatHelper.EscapeBbCode(cards[0].Title)}");
            }
            return true;
        }
        if (optKey == "ENTER")
        {
            if (eventRng != null)
            {
                RelicModel? relic = PullNextRelic(owner, new Rng(eventRng.ToSerializable()), bag);
                if (relic != null)
                {
                    result.Relics.Add(relic);
                    result.SummaryLinesBbCode.Add($"[力ずく] {UiFormatHelper.FormatRelicBbCode(relic, iconSize: 20)}");
                }
            }
            var opts = new CardCreationOptions(
                new[] { owner.Character.CardPool },
                CardCreationSource.Other,
                CardRarityOddsType.Uniform,
                c => c.Rarity == CardRarity.Rare).WithFlags(CardCreationFlags.NoUpgradeRoll);
            List<CardModel> cards = GenerateRewardCards(owner, 1, opts, new Rng(rewardRng.ToSerializable()), rarityOdds);
            if (cards.Count > 0)
            {
                result.Cards.Add(cards[0]);
                result.SummaryLinesBbCode.Add($"[交渉 -70G] {UiFormatHelper.EscapeBbCode(cards[0].Title)}");
            }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 12. ワッピーのピンチ (WUPPY_IN_TROUBLE)
    // =========================================================================
    private static bool PredictWuppyInTrouble(Player owner, string optKey, Rng rewardRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "IGNORE") return true;
        PotionModel? pot = RollUniformUnlockedPotion(owner, new Rng(rewardRng.ToSerializable()));
        if (pot != null)
        {
            result.Potions.Add(pot);
            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
        }
        return true;
    }

    // =========================================================================
    // 13. 色とりどりの哲学者たち (COLORFUL_PHILOSOPHERS) — 3×3 表示
    // =========================================================================
    private static bool PredictColorfulPhilosophers(Player owner, string optKey, Rng rewardRng, float rarityOdds, EventOptionOutcomePrediction result)
    {
        CardPoolModel? pool = ModelDb.AllCharacterCardPools
            .FirstOrDefault(p => p != null && string.Equals(p.EnergyColorName, optKey, StringComparison.OrdinalIgnoreCase));
        if (pool == null) return true;

        var rng = new Rng(rewardRng.ToSerializable());
        CardRarity[] rarities = { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare };
        result.ForcedColumns = 3;

        foreach (CardRarity rarity in rarities)
        {
            var opts = new CardCreationOptions(
                new[] { pool },
                CardCreationSource.Other,
                CardRarityOddsType.Uniform,
                c => c.Rarity == rarity)
                .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications | CardCreationFlags.IsCardReward);

            List<CardModel> cards = GenerateRewardCards(owner, 3, opts, rng, rarityOdds);
            if (cards.Count > 0)
            {
                result.Cards.AddRange(cards);
                result.SummaryLinesBbCode.Add($"{RarityToJp(rarity)}報酬: {FormatCardNamesEscaped(cards)}");
            }
        }
        return true;
    }

    // =========================================================================
    // 14. 寄生されたオートマトン (INFESTED_AUTOMATON)
    // =========================================================================
    private static bool PredictInfestedAutomaton(Player owner, string optKey, Rng rewardRng, float rarityOdds, EventOptionOutcomePrediction result)
    {
        if (optKey == "STUDY")
        {
            var opts = CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, c => c.Type == CardType.Power);
            List<CardModel> cards = GenerateRewardCards(owner, 1, opts, new Rng(rewardRng.ToSerializable()), rarityOdds);
            if (cards.Count > 0)
            {
                result.HeaderTitle = "寄生されたオートマトン（調査）: 獲得パワー";
                result.Cards.Add(cards[0]);
                string line = $"獲得パワー: {UiFormatHelper.EscapeBbCode(cards[0].Title)}";
                result.PopupSubtitleBbCode = line;
                result.SummaryLinesBbCode.Add(line);
            }
            return true;
        }
        if (optKey == "TOUCH_CORE")
        {
            var opts = CardCreationOptions
                .ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, c => c.EnergyCost != null && c.EnergyCost.Canonical == 0 && !c.EnergyCost.CostsX)
                .WithFlags(CardCreationFlags.NoCardPoolModifications);
            List<CardModel> cards = GenerateRewardCards(owner, 1, opts, new Rng(rewardRng.ToSerializable()), rarityOdds);
            if (cards.Count > 0)
            {
                result.HeaderTitle = "寄生されたオートマトン（コアに触れる）: 0コスト獲得";
                result.Cards.Add(cards[0]);
                string line = $"獲得0コストカード: {UiFormatHelper.EscapeBbCode(cards[0].Title)}";
                result.PopupSubtitleBbCode = line;
                result.SummaryLinesBbCode.Add(line);
            }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 15. 歴戦の訓練人形 (BATTLEWORN_DUMMY)
    // =========================================================================
    private static bool PredictBattlewornDummy(Player owner, string optKey, Rng? eventRng, Rng rewardRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if (optKey == "SETTING_1")
        {
            PotionModel? pot = RollUniformUnlockedPotion(owner, new Rng(rewardRng.ToSerializable()));
            if (pot != null)
            {
                result.Potions.Add(pot);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
            }
            return true;
        }
        if (optKey == "SETTING_2" && eventRng != null)
        {
            List<CardModel> pool = owner.Deck.Cards.Where(c => c != null && c.IsUpgradable).ToList();
            pool.StableShuffle(new Rng(eventRng.ToSerializable()));
            List<CardModel> targets = pool.Take(2).ToList();
            if (targets.Count > 0)
            {
                foreach (CardModel c in targets) result.Cards.Add(CloneAndUpgradeForPreview(c));
                result.SummaryLinesBbCode.Add($"強化対象: {string.Join(" / ", targets.Select(c => UiFormatHelper.EscapeBbCode(c.Title + "+")))}");
            }
            return true;
        }
        if (optKey == "SETTING_3" && eventRng != null)
        {
            RelicModel? relic = PullNextRelic(owner, new Rng(eventRng.ToSerializable()), bag);
            if (relic != null)
            {
                result.Relics.Add(relic);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
            }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 16. 鏡の反射射反の鏡 (REFLECTIONS)
    // =========================================================================
    private static bool PredictReflections(Player owner, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "TOUCH_A_MIRROR" || eventRng == null) return true;

        var rng = new Rng(eventRng.ToSerializable());
        List<CardModel> upgradedPool = owner.Deck.Cards.Where(c => c != null && c.IsUpgraded).ToList();
        var downgraded = new List<CardModel>();
        for (int i = 0; i < 2 && upgradedPool.Count > 0; i++)
        {
            CardModel? c = rng.NextItem(upgradedPool);
            if (c != null)
            {
                upgradedPool.Remove(c);
                downgraded.Add(c);
            }
        }

        // 第2段階：直前にダウングレードされたカードもアップグレード候補に含まれる（デッキ順を維持）
        var downgradedSet = new HashSet<CardModel>(downgraded);
        List<CardModel> upgradablePool = owner.Deck.Cards
            .Where(c => c != null && (c.IsUpgradable || downgradedSet.Contains(c)))
            .ToList();
        var upgraded = new List<CardModel>();
        for (int i = 0; i < 4 && upgradablePool.Count > 0; i++)
        {
            CardModel? c = rng.NextItem(upgradablePool);
            if (c != null)
            {
                upgradablePool.Remove(c);
                upgraded.Add(c);
            }
        }

        result.HeaderTitle = "鏡の反射: 劣化(最大2枚) → 強化(最大4枚)";
        var lines = new List<string>();
        if (downgraded.Count > 0)
        {
            string dn = string.Join(" / ", downgraded.Select(c => UiFormatHelper.EscapeBbCode(c.Title)));
            lines.Add($"[color=#FF8888]劣化対象:[/color] {dn}");
        }
        else
        {
            lines.Add("[color=#8A9AB2]劣化対象: なし[/color]");
        }
        if (upgraded.Count > 0)
        {
            foreach (CardModel c in upgraded)
            {
                result.Cards.Add(downgradedSet.Contains(c) ? c : CloneAndUpgradeForPreview(c));
            }
            string up = string.Join(" / ", upgraded.Select(c => UiFormatHelper.EscapeBbCode(c.Title + (downgradedSet.Contains(c) ? "（元に戻る）" : "+"))));
            lines.Add($"[color=#74E0AF]強化対象:[/color] {up}");
        }
        result.SummaryLinesBbCode.AddRange(lines);
        result.PopupSubtitleBbCode = string.Join("\n", lines);
        return true;
    }

    // =========================================================================
    // 17. 円卓のティーパーティー (ROUND_TEA_PARTY)
    // =========================================================================
    private static bool PredictRoundTeaParty(Player owner, string optKey, Rng? eventRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if ((optKey != "PICK_FIGHT" && optKey != "CONTINUE_FIGHT") || eventRng == null) return true;
        RelicModel? relic = PullNextRelic(owner, new Rng(eventRng.ToSerializable()), bag);
        if (relic != null)
        {
            result.Relics.Add(relic);
            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
        }
        return true;
    }

    // =========================================================================
    // 18. 発明の時間だ (TINKER_TIME) — アタック/スキル/パワー選択時は実 MadScience カード画像2枚を表示
    // =========================================================================
    private static bool PredictTinkerTime(Player owner, EventModel eventModel, string fullKey, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (eventRng == null) return true;
        var rng = new Rng(eventRng.ToSerializable());

        if (optKey == "CHOOSE_CARD_TYPE")
        {
            CardType[] allTypes = { CardType.Attack, CardType.Skill, CardType.Power };
            List<CardType> pickedTypes = allTypes.TakeRandom(2, rng).ToList();
            foreach (CardType ct in pickedTypes)
            {
                var riderRng = new Rng(rng.ToSerializable());
                string riders = string.Join(" / ", GetTinkerRidersForType(ct).TakeRandom(2, riderRng).Select(FormatRiderName));
                result.SummaryLinesBbCode.Add($"[color=#7AD8F8]{CardTypeToJp(ct)}選択時:[/color] {riders}");
            }
            return true;
        }

        CardType? chosenType = optKey switch
        {
            "ATTACK" => CardType.Attack,
            "SKILL" => CardType.Skill,
            "POWER" => CardType.Power,
            _ => null
        };
        if (chosenType.HasValue && fullKey.Contains("CHOOSE_CARD_TYPE"))
        {
            List<TinkerTime.RiderEffect> riders = GetTinkerRidersForType(chosenType.Value).TakeRandom(2, rng).ToList();
            foreach (TinkerTime.RiderEffect rider in riders)
            {
                try
                {
                    MadScience card = owner.RunState.CreateCard<MadScience>(owner);
                    card.TinkerTimeType = chosenType.Value;
                    card.TinkerTimeRider = rider;
                    result.Cards.Add(card);
                }
                catch { }
            }
            result.SummaryLinesBbCode.Add($"提示される効果: {string.Join(" / ", riders.Select(FormatRiderName))}");
            return true;
        }

        return true;
    }

    private static TinkerTime.RiderEffect[] GetTinkerRidersForType(CardType type) => type switch
    {
        CardType.Attack => new[] { TinkerTime.RiderEffect.Sapping, TinkerTime.RiderEffect.Violence, TinkerTime.RiderEffect.Choking },
        CardType.Skill => new[] { TinkerTime.RiderEffect.Energized, TinkerTime.RiderEffect.Wisdom, TinkerTime.RiderEffect.Chaos },
        CardType.Power => new[] { TinkerTime.RiderEffect.Expertise, TinkerTime.RiderEffect.Curious, TinkerTime.RiderEffect.Improvement },
        _ => Array.Empty<TinkerTime.RiderEffect>()
    };

    private static string FormatRiderName(TinkerTime.RiderEffect rider)
    {
        string key = rider.ToString().ToUpperInvariant();
        try
        {
            string loc = UiFormatHelper.CleanRichText(new LocString("events", $"TINKER_TIME.pages.CHOOSE_RIDER.options.{key}.title").GetFormattedText());
            if (!string.IsNullOrWhiteSpace(loc) && !loc.Contains("TINKER_TIME")) return loc;
        }
        catch { }
        return rider.ToString();
    }

    // =========================================================================
    // 19. 裁判 (TRIAL)
    // =========================================================================
    private static bool PredictTrial(
        Player owner,
        string fullKey,
        string optKey,
        Rng? eventRng,
        Rng rewardRng,
        float rarityOdds,
        RelicGrabBag? bag,
        EventOptionOutcomePrediction result)
    {
        if (optKey == "ACCEPT" && eventRng != null)
        {
            var rng = new Rng(eventRng.ToSerializable());
            int defendant = rng.NextInt(3);
            result.HeaderTitle = "裁判: 被告＆判決結果予測";
            if (defendant == 0)
            {
                RelicModel? r1 = PullNextRelic(owner, rng, bag);
                RelicModel? r2 = PullNextRelic(owner, rng, bag);
                result.SummaryLinesBbCode.Add("被告: [color=#FFD97A]商人 (Merchant)[/color]");
                var rels = new List<string>();
                if (r1 != null) { result.Relics.Add(r1); rels.Add(UiFormatHelper.FormatRelicBbCode(r1, iconSize: 20)); }
                if (r2 != null) { result.Relics.Add(r2); rels.Add(UiFormatHelper.FormatRelicBbCode(r2, iconSize: 20)); }
                if (rels.Count > 0) result.SummaryLinesBbCode.Add($"[有罪] 後悔＋レリック2個: {string.Join(" / ", rels)}");
                result.SummaryLinesBbCode.Add("[無罪] 恥辱＋カード2枚選択強化");
            }
            else if (defendant == 1)
            {
                result.SummaryLinesBbCode.Add("被告: [color=#FFD97A]貴族 (Noble)[/color]");
                result.SummaryLinesBbCode.Add("[有罪] HP 10回復 / [無罪] 後悔＋300G");
            }
            else
            {
                result.SummaryLinesBbCode.Add("被告: [color=#FFD97A]特徴のない人物 (Nondescript)[/color]");
                var rewRng = new Rng(rewardRng.ToSerializable());
                var opts = CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, null);
                List<CardModel> g1 = GenerateRewardCards(owner, 3, opts, rewRng, rarityOdds);
                List<CardModel> g2 = GenerateRewardCards(owner, 3, opts, rewRng, rarityOdds);
                result.Cards.AddRange(g1);
                result.Cards.AddRange(g2);
                result.SummaryLinesBbCode.Add($"[有罪] 疑念＋カード報酬①: {FormatCardNamesEscaped(g1)}");
                result.SummaryLinesBbCode.Add($"[有罪] カード報酬②: {FormatCardNamesEscaped(g2)}");
                var trResult = new EventOptionOutcomePrediction();
                AppendTransformPreview(owner, rng, 2, trResult);
                foreach (string l in trResult.SummaryLinesBbCode) result.SummaryLinesBbCode.Add($"[無罪] 疑念＋{l}");
                result.PopupSubtitleBbCode = "被告: 特徴のない人物（有罪時の2組×3枚カード報酬）";
            }
            return true;
        }

        if (fullKey.Contains(".MERCHANT.") && optKey == "GUILTY" && eventRng != null)
        {
            var rng = new Rng(eventRng.ToSerializable());
            RelicModel? r1 = PullNextRelic(owner, rng, bag);
            RelicModel? r2 = PullNextRelic(owner, rng, bag);
            if (r1 != null) { result.Relics.Add(r1); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r1, iconSize: 22)); }
            if (r2 != null) { result.Relics.Add(r2); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r2, iconSize: 22)); }
            return true;
        }

        if (fullKey.Contains(".NONDESCRIPT.") && optKey == "GUILTY")
        {
            var rewRng = new Rng(rewardRng.ToSerializable());
            var opts = CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, null);
            List<CardModel> g1 = GenerateRewardCards(owner, 3, opts, rewRng, rarityOdds);
            List<CardModel> g2 = GenerateRewardCards(owner, 3, opts, rewRng, rarityOdds);
            result.ForcedColumns = 3;
            result.Cards.AddRange(g1);
            result.Cards.AddRange(g2);
            result.SummaryLinesBbCode.Add($"報酬①: {FormatCardNamesEscaped(g1)}");
            result.SummaryLinesBbCode.Add($"報酬②: {FormatCardNamesEscaped(g2)}");
            return true;
        }

        if (fullKey.Contains(".NONDESCRIPT.") && optKey == "INNOCENT" && eventRng != null)
        {
            AppendTransformPreview(owner, eventRng, 2, result);
            return true;
        }

        return true;
    }

    // =========================================================================
    // 20. 脳ヒル (BRAIN_LEECH) — 5枚は横1列(5列)
    // =========================================================================
    private static bool PredictBrainLeech(Player owner, string optKey, Rng rewardRng, float rarityOdds, EventOptionOutcomePrediction result)
    {
        if (optKey == "SHARE_KNOWLEDGE")
        {
            var opts = CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { owner.Character.CardPool }, null);
            List<CardModel> cards = GenerateRewardCards(owner, 5, opts, new Rng(rewardRng.ToSerializable()), rarityOdds);
            if (cards.Count > 0)
            {
                result.ForcedColumns = 5;
                result.Cards.AddRange(cards);
                result.SummaryLinesBbCode.Add($"提示カード(5枚から1枚): {FormatCardNamesEscaped(cards)}");
            }
            return true;
        }
        if (optKey == "RIP")
        {
            var opts = CardCreationOptions
                .ForNonCombatWithDefaultOdds(new[] { ModelDb.CardPool<ColorlessCardPool>() }, null)
                .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications | CardCreationFlags.IsCardReward);
            List<CardModel> cards = GenerateRewardCards(owner, 3, opts, new Rng(rewardRng.ToSerializable()), rarityOdds);
            if (cards.Count > 0)
            {
                result.ForcedColumns = 3;
                result.Cards.AddRange(cards);
                result.SummaryLinesBbCode.Add($"無色カード報酬: {FormatCardNamesEscaped(cards)}");
            }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 21. ドール・ルーム (DOLL_ROOM) — レリック画像＋名前のみ、複数は改行(空行なし)
    // =========================================================================
    private static bool PredictDollRoom(Player owner, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (eventRng == null) return true;
        var rng = new Rng(eventRng.ToSerializable());
        RelicModel[] dolls =
        {
            ModelDb.Relic<DaughterOfTheWind>(),
            ModelDb.Relic<MrStruggles>(),
            ModelDb.Relic<BingBong>()
        };

        if (optKey == "RANDOM")
        {
            RelicModel? picked = rng.NextItem(dolls);
            if (picked != null)
            {
                result.Relics.Add(picked);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(picked, iconSize: 22));
            }
            return true;
        }
        if (optKey == "TAKE_SOME_TIME")
        {
            List<RelicModel> shuffled = dolls.ToList();
            shuffled.StableShuffle(rng);
            foreach (RelicModel r in shuffled.Take(2))
            {
                result.Relics.Add(r);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r, iconSize: 22));
            }
            return true;
        }
        if (optKey == "EXAMINE")
        {
            List<RelicModel> shuffled = dolls.ToList();
            shuffled.StableShuffle(rng);
            foreach (RelicModel r in shuffled)
            {
                result.Relics.Add(r);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r, iconSize: 22));
            }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 22. 拷問博物館 (MUSEUM_OF_TORTURE)
    // =========================================================================
    private static bool PredictMuseumOfTorture(
        Player owner,
        EventModel eventModel,
        string fullKey,
        string optKey,
        Rng? eventRng,
        Rng? nonCombatRng,
        EventOptionOutcomePrediction result)
    {
        if (optKey == "BREAK_OUT") return true;
        if (optKey != "TAKE" && optKey != "CONTINUE") return true;

        RelicModel? offered = null;
        if (eventModel is MuseumOfTorture && MuseumOfferedRelicField?.GetValue(eventModel) is RelicModel r)
        {
            offered = r;
        }
        else if (eventRng != null)
        {
            RelicModel[] pool = { ModelDb.Relic<ObsidianVice>(), ModelDb.Relic<Thumbscrew>(), ModelDb.Relic<TormentousCollar>() };
            offered = new Rng(eventRng.ToSerializable()).NextItem(pool);
        }

        CardModel? curse = null;
        if (nonCombatRng != null)
        {
            List<CardModel> curses = ModelDb.CardPool<CurseCardPool>()
                .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
                .Where(c => c.CanBeGeneratedByModifiers)
                .OrderBy(c => c.Id)
                .ToList();
            if (curses.Count > 0)
            {
                curse = new Rng(nonCombatRng.ToSerializable()).NextItem(curses);
            }
        }

        result.HeaderTitle = "拷問博物館: 展示レリック＆獲得呪い予測";
        if (offered != null)
        {
            result.Relics.Add(offered);
            result.SummaryLinesBbCode.Add($"展示レリック: {UiFormatHelper.FormatRelicBbCode(offered, iconSize: 20)}");
        }
        if (curse != null)
        {
            result.Cards.Add(curse);
            result.SummaryLinesBbCode.Add($"獲得する呪い: [color=#FF8888]{UiFormatHelper.EscapeBbCode(curse.Title)}[/color]");
            result.PopupSubtitleBbCode = string.Join("\n", result.SummaryLinesBbCode);
        }
        return true;
    }

    // =========================================================================
    // 23. ポーションの運び屋 (POTION_COURIER)
    // =========================================================================
    private static bool PredictPotionCourier(Player owner, string optKey, Rng rewardRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "RANSACK") return true;
        List<PotionModel> pool = owner.Character.PotionPool.GetUnlockedPotions(owner.UnlockState)
            .Concat(ModelDb.PotionPool<SharedPotionPool>().GetUnlockedPotions(owner.UnlockState))
            .Where(p => p.Rarity == PotionRarity.Uncommon)
            .ToList();
        PotionModel? picked = pool.Count > 0 ? new Rng(rewardRng.ToSerializable()).NextItem(pool) : null;
        if (picked != null)
        {
            result.Potions.Add(picked);
            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(picked, iconSize: 22));
        }
        return true;
    }

    // =========================================================================
    // 24. 長老ランウィッド (RANWID_THE_ELDER) — レリック画像＋名前のみ、複数は改行(空行なし)
    // =========================================================================
    private static bool PredictRanwidTheElder(Player owner, string optKey, Rng? eventRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if (eventRng == null) return true;
        var rng = new Rng(eventRng.ToSerializable());

        if (optKey == "POTION" || optKey == "GOLD")
        {
            RelicModel? relic = PullNextRelic(owner, rng, bag);
            if (relic != null)
            {
                result.Relics.Add(relic);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
            }
            return true;
        }
        if (optKey == "RELIC")
        {
            RelicModel? r1 = PullNextRelic(owner, rng, bag);
            RelicModel? r2 = PullNextRelic(owner, rng, bag);
            if (r1 != null) { result.Relics.Add(r1); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r1, iconSize: 22)); }
            if (r2 != null) { result.Relics.Add(r2); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r2, iconSize: 22)); }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 25. 滑りやすい橋 (SLIPPERY_BRIDGE) — 先 6 回の「しがみつく」削除候補を連続表示
    // =========================================================================
    private static bool PredictSlipperyBridge(Player owner, EventModel eventModel, string fullKey, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        CardModel? currentTarget = null;
        int holdOns = 0;
        var skipped = new HashSet<CardModel>();

        if (eventModel is SlipperyBridge)
        {
            if (SlipperyHoldOnsField?.GetValue(eventModel) is int h) holdOns = Math.Max(0, h);
            if (SlipperyCardField?.GetValue(eventModel) is CardModel c) currentTarget = c;
            if (SlipperySkippedField?.GetValue(eventModel) is HashSet<CardModel> s)
            {
                foreach (CardModel item in s) skipped.Add(item);
            }
        }

        if (optKey == "OVERCOME")
        {
            if (currentTarget != null)
            {
                result.HeaderTitle = "滑りやすい橋（乗り越える）: 削除対象カード";
                result.Cards.Add(currentTarget);
                string line = $"削除されるカード: [color=#FF8888]{UiFormatHelper.EscapeBbCode(currentTarget.Title + (currentTarget.IsUpgraded ? "+" : ""))}[/color]";
                result.PopupSubtitleBbCode = line;
                result.SummaryLinesBbCode.Add(line);
            }
            return true;
        }

        if (!optKey.StartsWith("HOLD_ON", StringComparison.OrdinalIgnoreCase) || eventRng == null) return true;

        var rng = new Rng(eventRng.ToSerializable());
        List<CardModel> deck = owner.Deck.Cards.Where(c => c != null).ToList();

        // 事前初期化で未抽選の場合の安全フォールバック
        if (currentTarget == null)
        {
            currentTarget = PickSlipperyNextCard(deck, null, skipped, rng);
        }

        result.HeaderTitle = "滑りやすい橋: しがみつく連続候補（先6回）";
        var lines = new List<string>();
        int cumulativeHp = 0;

        for (int step = 0; step < 6; step++)
        {
            int hpLoss = 3 + holdOns + step;
            cumulativeHp += hpLoss;
            CardModel? nextCard = PickSlipperyNextCard(deck, currentTarget, skipped, rng);
            if (nextCard == null) break;

            currentTarget = nextCard;
            result.Cards.Add(nextCard);
            string cardName = UiFormatHelper.EscapeBbCode(nextCard.Title + (nextCard.IsUpgraded ? "+" : ""));
            lines.Add($"[color=#7AD8F8]+{step + 1}回目 (-{hpLoss}HP / 計-{cumulativeHp}HP):[/color] {cardName}");
        }

        result.SummaryLinesBbCode.AddRange(lines);
        result.PopupSubtitleBbCode = string.Join("\n", lines);
        return true;
    }

    private static CardModel? PickSlipperyNextCard(List<CardModel> deck, CardModel? prevTarget, HashSet<CardModel> skipped, Rng rng)
    {
        List<CardModel> candidates;
        if (prevTarget == null)
        {
            candidates = deck.Where(c => c.Rarity != CardRarity.Basic).ToList();
        }
        else
        {
            skipped.Add(prevTarget);
            Type prevType = prevTarget.GetType();
            candidates = deck.Where(c => c.GetType() != prevType).ToList();
        }

        candidates.RemoveAll(c => !c.IsRemovable || skipped.Contains(c));
        if (candidates.Count == 0)
        {
            candidates = deck.Where(c => c.IsRemovable).ToList();
        }
        return candidates.Count > 0 ? rng.NextItem(candidates) : null;
    }

    // =========================================================================
    // 26. シンビオート (SYMBIOTE)
    // =========================================================================
    private static bool PredictSymbiote(Player owner, string optKey, Rng? eventRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "KILL_WITH_FIRE" || eventRng == null) return true;
        result.HeaderTitle = "シンビオート（焼き払う）: カード変化先予測";
        AppendTransformPreview(owner, eventRng, 1, result);
        return true;
    }

    // =========================================================================
    // 27. 未来のポーション (THE_FUTURE_OF_POTIONS)
    // =========================================================================
    private static bool PredictTheFutureOfPotions(
        Player owner,
        EventModel eventModel,
        string optKey,
        int optionIndex,
        Rng? eventRng,
        Rng rewardRng,
        float rarityOdds,
        EventOptionOutcomePrediction result)
    {
        if (optKey != "POTION") return true;
        List<PotionModel> potions = owner.Potions.ToList();
        if (optionIndex < 0 || optionIndex >= potions.Count) return true;

        PotionModel potion = potions[optionIndex];
        CardType targetType = CardType.Attack;
        bool resolvedType = false;

        if (eventModel is TheFutureOfPotions && FuturePotionMapField?.GetValue(eventModel) is Dictionary<PotionModel, CardType> map && map.TryGetValue(potion, out CardType mapped))
        {
            targetType = mapped;
            resolvedType = true;
        }
        else if (eventRng != null)
        {
            // フォールバック：先頭から再構築
            var rng = new Rng(eventRng.ToSerializable());
            foreach (PotionModel p in potions)
            {
                var types = new List<CardType> { CardType.Attack, CardType.Skill, CardType.Power };
                if (p.Rarity == PotionRarity.Common || p.Rarity == PotionRarity.Token) types.Remove(CardType.Power);
                CardType rolled = rng.NextItem(types);
                if (ReferenceEquals(p, potion))
                {
                    targetType = rolled;
                    resolvedType = true;
                }
            }
        }
        if (!resolvedType) return true;

        CardRarity targetRarity = potion.Rarity switch
        {
            PotionRarity.Common or PotionRarity.Token => CardRarity.Common,
            PotionRarity.Uncommon => CardRarity.Uncommon,
            _ => CardRarity.Rare
        };

        var opts = CardCreationOptions
            .ForNonCombatWithUniformOdds(new[] { owner.Character.CardPool }, c => c.Rarity == targetRarity && c.Type == targetType)
            .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications | CardCreationFlags.IsCardReward);

        List<CardModel> cards = GenerateRewardCards(owner, 3, opts, new Rng(rewardRng.ToSerializable()), rarityOdds);
        if (cards.Count > 0)
        {
            List<CardModel> upgradedCards = cards.Select(CloneAndUpgradeForPreview).ToList();
            string potName = UiFormatHelper.GetPotionPlainName(potion);
            result.HeaderTitle = $"未来のポーション（{potName} → {RarityToJp(targetRarity)}・{CardTypeToJp(targetType)}+）";
            result.PopupSubtitleBbCode = $"強化済み {RarityToJp(targetRarity)}{CardTypeToJp(targetType)} 3枚から選択";
            result.Cards.AddRange(upgradedCards);
            result.SummaryLinesBbCode.Add($"出現カード(+): {FormatCardNamesEscaped(upgradedCards)}");
        }
        return true;
    }

    // =========================================================================
    // 28. 伝説は本当だった (THE_LEGENDS_WERE_TRUE)
    // =========================================================================
    private static bool PredictTheLegendsWereTrue(Player owner, string optKey, Rng rewardRng, EventOptionOutcomePrediction result)
    {
        if (optKey != "SLOWLY_FIND_AN_EXIT") return true;
        PotionModel? pot = RollUniformUnlockedPotion(owner, new Rng(rewardRng.ToSerializable()));
        if (pot != null)
        {
            result.Potions.Add(pot);
            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
        }
        return true;
    }

    // =========================================================================
    // 29. こっちかそっちか？ (THIS_OR_THAT) — 確定呪い「ぶきっちょ」は不要、レリックのみ
    // =========================================================================
    private static bool PredictThisOrThat(Player owner, string optKey, Rng? eventRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if (optKey != "ORNATE" || eventRng == null) return true;
        RelicModel? relic = PullNextRelic(owner, new Rng(eventRng.ToSerializable()), bag);
        if (relic != null)
        {
            result.Relics.Add(relic);
            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(relic, iconSize: 22));
        }
        return true;
    }

    // =========================================================================
    // 30. 戦史家レピー (WAR_HISTORIAN_REPY)
    // =========================================================================
    private static bool PredictWarHistorianRepy(Player owner, string optKey, Rng rewardRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if (optKey != "UNLOCK_CHEST") return true;
        var rng = new Rng(rewardRng.ToSerializable());
        PotionModel? p1 = PotionFactory.CreateRandomPotionOutOfCombat(owner, rng);
        PotionModel? p2 = PotionFactory.CreateRandomPotionOutOfCombat(owner, rng);
        RelicModel? r1 = PullNextRelic(owner, rng, bag);
        RelicModel? r2 = PullNextRelic(owner, rng, bag);

        if (p1 != null) { result.Potions.Add(p1); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(p1, iconSize: 22)); }
        if (p2 != null) { result.Potions.Add(p2); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(p2, iconSize: 22)); }
        if (r1 != null) { result.Relics.Add(r1); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r1, iconSize: 22)); }
        if (r2 != null) { result.Relics.Add(r2); result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(r2, iconSize: 22)); }
        return true;
    }

    // =========================================================================
    // 31. ウォンゴズへようこそ (WELCOME_TO_WONGOS)
    // =========================================================================
    private static bool PredictWelcomeToWongos(Player owner, EventModel eventModel, string optKey, Rng? eventRng, RelicGrabBag? bag, EventOptionOutcomePrediction result)
    {
        if (optKey == "BARGAIN_BIN" && bag != null)
        {
            RelicModel? common = bag.PullFromFront(RelicRarity.Common, r => r.IsAllowedInShops, owner.RunState);
            if (common != null)
            {
                result.Relics.Add(common);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(common, iconSize: 22));
            }
            return true;
        }
        if (optKey == "FEATURED_ITEM")
        {
            RelicModel? featured = (eventModel is WelcomeToWongos && WongosFeaturedField?.GetValue(eventModel) is RelicModel fr)
                ? fr
                : bag?.PullFromFront(RelicRarity.Rare, r => r.IsAllowedInShops, owner.RunState);
            if (featured != null)
            {
                result.Relics.Add(featured);
                result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(featured, iconSize: 22));
            }
            return true;
        }
        if (optKey == "LEAVE" && eventRng != null)
        {
            List<CardModel> upgraded = owner.Deck.Cards.Where(c => c != null && c.IsUpgraded).ToList();
            if (upgraded.Count > 0)
            {
                CardModel? target = new Rng(eventRng.ToSerializable()).NextItem(upgraded);
                if (target != null)
                {
                    result.Cards.Add(target);
                    result.SummaryLinesBbCode.Add($"劣化対象: [color=#FF8888]{UiFormatHelper.EscapeBbCode(target.Title)}[/color]");
                }
            }
            return true;
        }
        return true;
    }

    // =========================================================================
    // 汎用フォールバック（events_config.json の RngActions 用）
    // =========================================================================
    private static void PredictFromConfigActions(
        Player owner,
        EventOptionConfig optCfg,
        Rng? eventRng,
        Rng rewardRng,
        float rarityOdds,
        RelicGrabBag? bag,
        EventOptionOutcomePrediction result)
    {
        if (optCfg.RngActions == null) return;
        foreach (EventActionConfig act in optCfg.RngActions)
        {
            EventActionType type = EventActionParser.Parse(act.Type);
            Rng activeRng = ResolveActionRng(owner, act.RngTarget, eventRng, rewardRng);
            int actionCount = Math.Max(1, act.Count ?? 1);
            string poolName = act.Pool?.ToString() ?? string.Empty;

            switch (type)
            {
                case EventActionType.TransformSelectedCards:
                    AppendTransformPreview(owner, activeRng, actionCount, result);
                    break;

                case EventActionType.CreateCardReward:
                case EventActionType.CreateCardForReward:
                case EventActionType.CreateCardRewardByRarity:
                {
                    CardPoolModel pool = string.Equals(poolName, "Colorless", StringComparison.OrdinalIgnoreCase)
                        ? ModelDb.CardPool<ColorlessCardPool>()
                        : owner.Character.CardPool;
                    if (act.Rarities != null && act.Rarities.Count > 0)
                    {
                        int perRarity = Math.Max(1, act.CountPerRarity ?? 3);
                        foreach (string rStr in act.Rarities)
                        {
                            if (!Enum.TryParse(rStr, true, out CardRarity targetRarity)) continue;
                            var opts = CardCreationOptions.ForNonCombatWithUniformOdds(new[] { pool }, c => c.Rarity == targetRarity)
                                .WithFlags(CardCreationFlags.NoRarityModification);
                            List<CardModel> cards = GenerateRewardCards(owner, perRarity, opts, activeRng, rarityOdds);
                            if (cards.Count > 0)
                            {
                                result.Cards.AddRange(cards);
                                result.SummaryLinesBbCode.Add($"{RarityToJp(targetRarity)}報酬: {FormatCardNamesEscaped(cards)}");
                            }
                        }
                    }
                    else
                    {
                        var opts = CardCreationOptions.ForNonCombatWithDefaultOdds(new[] { pool }, null);
                        List<CardModel> cards = GenerateRewardCards(owner, actionCount, opts, activeRng, rarityOdds);
                        if (cards.Count > 0)
                        {
                            result.Cards.AddRange(cards);
                            result.SummaryLinesBbCode.Add($"出現カード: {FormatCardNamesEscaped(cards)}");
                        }
                    }
                    break;
                }

                case EventActionType.PotionReward:
                case EventActionType.PotionRewardNextItem:
                {
                    for (int i = 0; i < actionCount; i++)
                    {
                        PotionModel? pot = type == EventActionType.PotionRewardNextItem
                            ? RollUniformUnlockedPotion(owner, activeRng)
                            : PotionFactory.CreateRandomPotionOutOfCombat(owner, activeRng);
                        if (pot != null)
                        {
                            result.Potions.Add(pot);
                            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
                        }
                    }
                    break;
                }

                case EventActionType.RelicReward:
                case EventActionType.PullRelicFromFront:
                case EventActionType.PullRelicFromFrontQueue:
                {
                    for (int i = 0; i < actionCount; i++)
                    {
                        RelicModel? rel = PullNextRelic(owner, activeRng, bag);
                        if (rel != null)
                        {
                            result.Relics.Add(rel);
                            result.SummaryLinesBbCode.Add(UiFormatHelper.FormatRelicBbCode(rel, iconSize: 22));
                        }
                    }
                    break;
                }
            }
        }
    }

    // =========================================================================
    // 共通シミュレーションヘルパー群
    // =========================================================================

    private static void AppendTransformPreview(Player owner, Rng eventRng, int count, EventOptionOutcomePrediction result)
    {
        List<CardModel> transformable = owner.Deck.Cards.Where(c => c != null && c.IsTransformable).ToList();
        if (transformable.Count == 0) return;

        // 1枚目・2枚目の代表的な変化先（キャラカード共通変化先＋例外があるカード・無色カード）を算出
        CardModel? repCharCard = transformable.FirstOrDefault(c => c.Pool != null && c.Pool.Id.Equals(owner.Character.CardPool.Id))
                                 ?? transformable[0];

        var seqRng = new Rng(eventRng.ToSerializable());
        var popupLines = new List<string>();

        for (int step = 0; step < count; step++)
        {
            var stepBaseRng = new Rng(seqRng.ToSerializable());
            CardModel? mainResult = CardFactory.CreateRandomCardForTransform(repCharCard, isInCombat: false, seqRng);
            if (mainResult == null) break;

            result.Cards.Add(mainResult);
            string label = count > 1 ? $"{step + 1}枚目変化先(キャラ枠)" : "変化先(キャラ枠)";
            string line = $"[color=#7AD8F8]{label}:[/color] {UiFormatHelper.EscapeBbCode(mainResult.Title)}";
            result.SummaryLinesBbCode.Add(line);
            popupLines.Add(line);

            // 1枚目の変化で、デッキ内の他プール（無色等）や本人衝突により別の変化先になるカードがあれば補足表示
            if (step == 0)
            {
                var seenIds = new HashSet<ModelId> { repCharCard.Id };
                var diffs = new List<string>();
                foreach (CardModel c in transformable)
                {
                    if (!seenIds.Add(c.Id)) continue;
                    CardModel? alt = CardFactory.CreateRandomCardForTransform(c, isInCombat: false, new Rng(stepBaseRng.ToSerializable()));
                    if (alt != null && !alt.Id.Equals(mainResult.Id))
                    {
                        if (!result.Cards.Any(x => x.Id.Equals(alt.Id))) result.Cards.Add(alt);
                        diffs.Add($"{UiFormatHelper.EscapeBbCode(c.Title)}→{UiFormatHelper.EscapeBbCode(alt.Title)}");
                        if (diffs.Count >= 3) break;
                    }
                }
                if (diffs.Count > 0)
                {
                    string diffLine = $"例外変化: {string.Join(" / ", diffs)}";
                    result.SummaryLinesBbCode.Add(diffLine);
                    popupLines.Add(diffLine);
                }
            }
        }

        if (popupLines.Count > 0)
        {
            result.PopupSubtitleBbCode = string.Join("\n", popupLines);
        }
    }

    private static List<CardModel> GenerateRewardCards(Player owner, int count, CardCreationOptions options, Rng rewardRng, float rarityOdds)
    {
        var list = new List<CardModel>();
        if (owner.PlayerRng?.Rewards == null) return list;

        if (owner.PlayerOdds?.CardRarity != null)
        {
            RarityOddsCurrentValueProp?.SetValue(owner.PlayerOdds.CardRarity, rarityOdds);
        }

        CardCreationOptions safeOptions = options
            .WithFlags(options.Flags | CardCreationFlags.NoModifyHooks)
            .WithRngOverride(rewardRng);
        IEnumerable<CardCreationResult>? created = CardFactory.CreateForReward(owner, count, safeOptions);
        if (created != null)
        {
            foreach (CardCreationResult res in created)
            {
                if (res?.Card != null) list.Add(res.Card);
            }
        }
        return list;
    }

    private static RelicModel? PullNextRelic(Player owner, Rng rng, RelicGrabBag? bag)
    {
        if (bag == null) return null;
        RelicRarity rarity = RelicFactory.RollRarity(rng);
        return bag.PullFromFront(rarity, owner.RunState);
    }

    private static PotionModel? RollUniformUnlockedPotion(Player owner, Rng rng)
    {
        List<PotionModel> pool = owner.Character.PotionPool.GetUnlockedPotions(owner.UnlockState)
            .Concat(ModelDb.PotionPool<SharedPotionPool>().GetUnlockedPotions(owner.UnlockState))
            .ToList();
        return pool.Count > 0 ? rng.NextItem(pool) : null;
    }

    private static CardModel CloneAndUpgradeForPreview(CardModel source)
    {
        try
        {
            CardModel clone = source.CreateClone();
            if (clone.IsUpgradable)
            {
                clone.UpgradeInternal(silent: true);
                clone.FinalizeUpgradeInternal();
            }
            return clone;
        }
        catch
        {
            return source;
        }
    }

    private static Rng ResolveActionRng(Player owner, string? rngType, Rng? eventRng, Rng rewardRng)
    {
        if (string.Equals(rngType, "Event", StringComparison.OrdinalIgnoreCase) && eventRng != null)
            return new Rng(eventRng.ToSerializable());
        if (string.Equals(rngType, "Transformations", StringComparison.OrdinalIgnoreCase) && owner.PlayerRng?.Transformations != null)
            return new Rng(owner.PlayerRng.Transformations.ToSerializable());
        if (string.Equals(rngType, "NonCombatGeneration", StringComparison.OrdinalIgnoreCase) && owner.PlayerRng?.NonCombatGeneration != null)
            return new Rng(owner.PlayerRng.NonCombatGeneration.ToSerializable());
        return new Rng(rewardRng.ToSerializable());
    }

    private static void TryWidenActiveTip(Control owner, float widthPx)
    {
        try
        {
            if (ActiveHoverTipsField?.GetValue(null) is not IDictionary dict) return;
            if (!dict.Contains(owner)) return;
            object? tipSet = dict[owner];
            if (tipSet == null) return;
            if (TextHoverTipContainerField?.GetValue(tipSet) is Control textContainer && GodotObject.IsInstanceValid(textContainer))
            {
                textContainer.CustomMinimumSize = new Vector2(widthPx, textContainer.CustomMinimumSize.Y);
            }
        }
        catch { }
    }

    private static string FormatCardNamesEscaped(IReadOnlyList<CardModel> cards)
    {
        return string.Join(" / ", cards.Select(c => UiFormatHelper.EscapeBbCode(c.Title + (c.IsUpgraded ? "+" : ""))));
    }

    private static string RarityToJp(CardRarity rarity) => rarity switch
    {
        CardRarity.Common => "コモン",
        CardRarity.Uncommon => "アンコモン",
        CardRarity.Rare => "レア",
        _ => rarity.ToString()
    };

    private static string CardTypeToJp(CardType type) => type switch
    {
        CardType.Attack => "アタック",
        CardType.Skill => "スキル",
        CardType.Power => "パワー",
        _ => type.ToString()
    };
}

[HarmonyPatch(typeof(NEventOptionButton), "OnFocus")]
public static class EventOptionButtonFocusPatch
{
    public static void Postfix(NEventOptionButton __instance)
    {
        EventOptionHoverPreview.OnOptionFocused(__instance);
    }
}

[HarmonyPatch(typeof(NEventOptionButton), "OnUnfocus")]
public static class EventOptionButtonUnfocusPatch
{
    public static void Postfix(NEventOptionButton __instance)
    {
        EventOptionHoverPreview.Hide(__instance);
    }
}

[HarmonyPatch(typeof(NEventOptionButton), "_ExitTree")]
public static class EventOptionButtonExitPatch
{
    public static void Postfix(NEventOptionButton __instance)
    {
        EventOptionHoverPreview.Hide(__instance);
    }
}
