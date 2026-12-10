using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace RewardPredictorMod;

public static class UiHookHelper
{
    public static bool IsAttachedCalled { get; set; } = false;

    public static void TryEnsureAttachedSafe(SceneTree? tree)
    {
        if (tree == null) return;
        try
        {
            PersistentOverlayUi.EnsureAttached(tree);
            IsAttachedCalled = true;
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[GameHooks] EnsureAttached 実行時エラー: {ex}");
        }
    }
}

[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
public static class MainMenuReadyPatch
{
    public static void Postfix(NMainMenu __instance)
    {
        if (__instance != null)
        {
            UiHookHelper.TryEnsureAttachedSafe(__instance.GetTree());
            ShopSimulator.ClearCache();
            TopBarPreviewOverlay.OnRunEnded();
            PredictionManager.ResetState();
            DebugConsoleDrawer.UpdateVisibilityAndLayout();
            EventPredictionHandler.Initialize();
        }
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.CreateForNewRun), new[] { typeof(CharacterModel), typeof(UnlockState), typeof(ulong) })]
public static class PlayerCreateForNewRunPatch
{
    public static void Postfix()
    {
        // ラン進行中の内部生成で予測・マップ状態が誤リセットされないよう保護
        if (RunManager.Instance != null && RunManager.Instance.IsInProgress)
        {
            return;
        }
        PredictionManager.ResetState();
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.FromSerializable), new[] { typeof(SerializablePlayer) })]
public static class PlayerFromSerializablePatch
{
    public static void Postfix(Player __result)
    {
        if (__result == null || __result.RunState == null) return;

        try
        {
            Player? localPlayer = LocalContext.GetMe(__result.RunState);
            if (localPlayer != null && localPlayer.NetId == __result.NetId)
            {
                PredictionManager.UpdatePrediction(localPlayer, "セーブデータロード再開");
                ModLogger.Info("[Prediction] セーブデータからプレイヤーと予測状態を復元しました。");
            }
        }
        catch
        {
            // 予測計算目的の特殊な逆シリアライズ時は処理をスキップ
        }
    }
}

[HarmonyPatch(typeof(EventRoom), nameof(EventRoom.EnterInternal))]
public static class EventRoomEnterPatch
{
    public static void Postfix(EventRoom __instance, IRunState? runState)
    {
        if (runState == null) return;
        if (__instance?.CanonicalEvent is Neow) return;

        PredictionManager.UpdateFromRunState(runState, "イベント入場");
    }
}

[HarmonyPatch(typeof(RunManager), "AfterMapLocationChanged")]
public static class RunManagerAfterMapLocationChangedPatch
{
    public static void Postfix(RunManager __instance)
    {
        if (__instance == null || !__instance.IsInProgress) return;
        RunState? state = __instance.DebugOnlyGetState();
        if (state == null) return;

        ShopSimulator.ClearCache();
        DebugConsoleDrawer.UpdateVisibilityAndLayout();

        // 宝箱部屋・ネオー入場時は専用パッチと重複更新を避けつつ、戦闘・焚火・ショップ・次Act遷移で常に最新化
        if (state.CurrentRoom is TreasureRoom) return;
        if (state.CurrentRoom is EventRoom evRoom && evRoom.CanonicalEvent is AncientEventModel) return;

        string source = state.CurrentRoom?.RoomType switch
        {
            RoomType.Monster => "通常戦入場",
            RoomType.Elite => "エリート戦入場",
            RoomType.Boss => "ボス戦入場",
            RoomType.Shop => "ショップ入場",
            RoomType.RestSite => "焚火入場",
            RoomType.Event => "イベント入場",
            _ => "マップ移動"
        };
        PredictionManager.UpdateFromRunState(state, source);
    }
}

[HarmonyPatch(typeof(AncientEventModel), "SetInitialEventState")]
public static class AncientEventInitialStatePatch
{
    public static void Postfix(AncientEventModel __instance)
    {
        if (__instance == null) return;

        Player? owner = __instance.Owner;
        if (owner == null) return;

        Player? localPlayer = LocalContext.GetMe(owner.RunState);
        if (localPlayer == null || localPlayer.NetId != owner.NetId) return;

        var generatedOptions = Traverse.Create(__instance).Field("_generatedOptions").GetValue<List<EventOption>>();
        var optionNames = new List<string>();

        if (generatedOptions != null)
        {
            foreach (var opt in generatedOptions)
            {
                string name = opt.Relic != null
                    ? EventQueueSimulator.CleanRichText(opt.Relic.Title.GetFormattedText())
                    : EventQueueSimulator.CleanRichText(opt.Title.GetFormattedText());

                if (!string.IsNullOrWhiteSpace(name))
                {
                    optionNames.Add(name);
                }
            }
        }

        PredictionManager.UpdateAncientPrediction(owner, __instance, optionNames);
    }
}

[HarmonyPatch(typeof(AncientEventModel), "Done")]
public static class AncientEventDonePatch
{
    public static void Postfix(AncientEventModel __instance)
    {
        if (__instance == null) return;

        Player? owner = __instance.Owner;
        if (owner == null) return;

        Player? localPlayer = LocalContext.GetMe(owner.RunState);
        if (localPlayer == null || localPlayer.NetId != owner.NetId) return;

        int actIndex = owner.RunState?.CurrentActIndex ?? 0;
        PredictionManager.CompleteAncientSelection(actIndex);
    }
}

[HarmonyPatch(typeof(TreasureRoom), nameof(TreasureRoom.EnterInternal))]
public static class TreasureRoomEnterPatch
{
    public static void Postfix(IRunState? runState)
    {
        if (runState != null)
        {
            PredictionManager.UpdateFromRunState(runState, "宝箱マス入場", assumePendingTreasure: true);
        }
    }
}

[HarmonyPatch(typeof(NRewardsScreen), nameof(NRewardsScreen.ShowScreen))]
public static class RewardsScreenPatch
{
    private static readonly System.Reflection.FieldInfo? CardRewardCardsField =
        AccessTools.Field(typeof(CardReward), "_cards");

    public static void Postfix(NRewardsScreen __result, RewardsSet set)
    {
        if (__result == null || set?.Player == null) return;

        Player? localPlayer = LocalContext.GetMe(set.Player.RunState);
        if (localPlayer == null || localPlayer.NetId != set.Player.NetId) return;

        CaptureActiveRoomRewards(set);

        if (!UiHookHelper.IsAttachedCalled)
        {
            UiHookHelper.TryEnsureAttachedSafe(__result.GetTree());
        }
        PredictionManager.UpdatePrediction(set.Player, "報酬画面表示");
        PersistentOverlayUi.SetCompactPanelVisible(true);
    }

    private static void CaptureActiveRoomRewards(RewardsSet set)
    {
        try
        {
            IRunState? rs = set.Player?.RunState;
            if (rs == null) return;

            RoomType roomType = set.Room?.RoomType ?? rs.CurrentRoom?.RoomType ?? RoomType.Monster;
            string encName = string.Empty;
            if (set.Room is CombatRoom cr && cr.Encounter != null)
            {
                encName = ActForecastService.GetSafeEncounterTitle(cr.Encounter);
            }
            else if (rs.CurrentRoom is CombatRoom curCr && curCr.Encounter != null)
            {
                encName = ActForecastService.GetSafeEncounterTitle(curCr.Encounter);
            }

            var cardGroups = new List<IReadOnlyList<CardModel>>();
            var relics = new List<RelicModel>();
            var potions = new List<PotionModel>();

            if (set.Rewards != null)
            {
                foreach (Reward r in set.Rewards)
                {
                    if (r is CardReward cardReward)
                    {
                        var cards = new List<CardModel>();
                        if (cardReward.Cards != null)
                        {
                            foreach (CardModel c in cardReward.Cards)
                            {
                                if (c != null) cards.Add(c);
                            }
                        }
                        if (cards.Count == 0 && CardRewardCardsField?.GetValue(cardReward) is System.Collections.IEnumerable list)
                        {
                            foreach (object? item in list)
                            {
                                if (item is MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult res && res.Card != null)
                                {
                                    cards.Add(res.Card);
                                }
                            }
                        }
                        if (cards.Count > 0) cardGroups.Add(cards);
                    }
                    else if (r is RelicReward relicReward && relicReward.Relic != null)
                    {
                        relics.Add(relicReward.Relic);
                    }
                    else if (r is PotionReward potionReward && potionReward.Potion != null)
                    {
                        potions.Add(potionReward.Potion);
                    }
                }
            }

            PredictionState.SetActiveRoomRewards(new ActiveRoomRewardsSnapshot(
                rs.CurrentActIndex,
                rs.ActFloor,
                roomType,
                encName,
                cardGroups,
                relics,
                potions));
        }
        catch { }
    }
}

[HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.ShowScreen))]
public static class CardRewardScreenShowPatch
{
    public static void Postfix(NCardRewardSelectionScreen __result)
    {
        if (__result == null) return;

        if (!UiHookHelper.IsAttachedCalled)
        {
            UiHookHelper.TryEnsureAttachedSafe(__result.GetTree());
        }
        PredictionManager.RefreshWithLastPlayer("カード選択画面表示");
        PersistentOverlayUi.SetCompactPanelVisible(true);
    }
}

[HarmonyPatch(typeof(CardReward), "OnSelect")]
public static class CardRewardSelectPatch
{
    public static void Postfix(CardReward __instance)
    {
        if (__instance?.Player != null)
        {
            Player? localPlayer = LocalContext.GetMe(__instance.Player.RunState);
            if (localPlayer == null || localPlayer.NetId != __instance.Player.NetId) return;

            PredictionManager.UpdatePrediction(__instance.Player, "カード報酬獲得後");
        }
    }
}

[HarmonyPatch(typeof(NSubmenu), nameof(NSubmenu.OnSubmenuOpened))]
public static class SubmenuOpenPatch
{
    public static void Postfix()
    {
        PersistentOverlayUi.CloseAll();
    }
}

[HarmonyPatch(typeof(NSubmenu), nameof(NSubmenu.OnSubmenuClosed))]
public static class SubmenuClosePatch
{
    public static void Postfix(NSubmenu __instance)
    {
        if (__instance != null)
        {
            RunHistoryManager.OnScreenClosed(__instance);
        }
    }
}

[HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.OnSubmenuOpened))]
public static class RunHistoryOpenPatch
{
    public static void Postfix(NRunHistory __instance)
    {
        if (__instance == null) return;
        PersistentOverlayUi.CloseAll();
        if (!UiHookHelper.IsAttachedCalled)
        {
            UiHookHelper.TryEnsureAttachedSafe(__instance.GetTree());
        }
        RunHistoryManager.OnScreenOpened(__instance);
    }
}

[HarmonyPatch(typeof(NRunHistory), "OnSubmenuShown")]
public static class RunHistoryShownPatch
{
    public static void Postfix(NRunHistory __instance)
    {
        if (__instance == null) return;
        RunHistoryManager.OnScreenShown(__instance);
    }
}

[HarmonyPatch(typeof(NRunHistory), "OnSubmenuHidden")]
public static class RunHistoryHiddenPatch
{
    public static void Postfix(NRunHistory __instance)
    {
        if (__instance == null) return;
        RunHistoryManager.OnScreenHidden(__instance);
    }
}

[HarmonyPatch(typeof(NRunHistory), "RefreshAndSelectRun")]
public static class RunHistorySelectPatch
{
    public static void Postfix(NRunHistory __instance)
    {
        if (__instance == null) return;
        RunHistoryManager.OnRunSelectionChanged(__instance);
    }
}

internal static class DrawPileReshuffleTracker
{
    private sealed class GridMeta
    {
        public int CurrentDrawCount { get; set; }
        public HashSet<CardModel> PredictedReshuffleCards { get; } = new(ReferenceEqualityComparer.Instance);
    }

    private static readonly ConditionalWeakTable<NCardGrid, GridMeta> GridMetas = new();

    public static void SetPredictedCards(NCardGrid grid, int currentDrawCount, IEnumerable<CardModel> reshuffledCards)
    {
        GridMetas.Remove(grid);
        var meta = new GridMeta { CurrentDrawCount = currentDrawCount };
        foreach (CardModel card in reshuffledCards)
        {
            if (card != null) meta.PredictedReshuffleCards.Add(card);
        }
        GridMetas.Add(grid, meta);
    }

    public static void Clear(NCardGrid grid)
    {
        GridMetas.Remove(grid);
    }

    public static bool TryGetPredictedCards(NCardGrid grid, out HashSet<CardModel> predictedCards, out int currentDrawCount)
    {
        if (GridMetas.TryGetValue(grid, out GridMeta? meta))
        {
            predictedCards = meta.PredictedReshuffleCards;
            currentDrawCount = meta.CurrentDrawCount;
            return true;
        }
        predictedCards = null!;
        currentDrawCount = 0;
        return false;
    }
}

[HarmonyPatch(typeof(NCardPileScreen), "OnPileContentsChanged")]
public static class DrawPileOrderDisplayPatch
{
    private static readonly FieldInfo? GridField = AccessTools.Field(typeof(NCardPileScreen), "_grid");

    public static bool Prefix(NCardPileScreen __instance)
    {
        if (__instance?.Pile == null) return true;

        if (GridField?.GetValue(__instance) is not NCardGrid grid || !GodotObject.IsInstanceValid(grid))
        {
            return true;
        }

        if (!ConfigManager.Current.ShowDrawPileInOrder || __instance.Pile.Type != PileType.Draw)
        {
            DrawPileReshuffleTracker.Clear(grid);
            return true;
        }

        try
        {
            var drawCards = __instance.Pile.Cards.ToList();
            var combined = new List<CardModel>(drawCards);

            // 次ターン以降にリシャッフルされるカード群（現在の捨て札 ＋ ターン終了時に捨てられる手札）を
            // RunState.Rng.Shuffle のクローンでシミュレーションし、現山札の後ろに半透明枠として追加する
            Player? owner = drawCards.FirstOrDefault()?.Owner ?? PredictionManager.LastPlayer;
            var reshuffledCards = new List<CardModel>();
            if (owner?.RunState?.Rng?.Shuffle != null)
            {
                var poolToShuffle = new List<CardModel>();

                try
                {
                    CardPile? discardPile = PileType.Discard.GetPile(owner);
                    if (discardPile?.Cards != null)
                    {
                        poolToShuffle.AddRange(discardPile.Cards);
                    }
                }
                catch { }

                try
                {
                    CardPile? handPile = PileType.Hand.GetPile(owner);
                    if (handPile?.Cards != null)
                    {
                        foreach (CardModel handCard in handPile.Cards)
                        {
                            if (handCard == null) continue;
                            if (handCard.ShouldRetainThisTurn) continue;
                            if (handCard.Keywords.Contains(CardKeyword.Ethereal)) continue;
                            poolToShuffle.Add(handCard);
                        }
                    }
                }
                catch { }

                if (poolToShuffle.Count > 0)
                {
                    var clonedShuffleRng = new Rng(owner.RunState.Rng.Shuffle.ToSerializable());
                    poolToShuffle.StableShuffle(clonedShuffleRng);
                    reshuffledCards.AddRange(poolToShuffle);
                    combined.AddRange(poolToShuffle);
                }
            }

            DrawPileReshuffleTracker.SetPredictedCards(grid, drawCards.Count, reshuffledCards);

            // CardPileCmd.DrawInternal は Pile.Cards.FirstOrDefault() からドローするため、
            // ソートを省いて SortingOrders.Ascending で渡すと実際に引く順になる
            grid.SetCards(
                combined,
                __instance.Pile.Type,
                new List<SortingOrders> { SortingOrders.Ascending },
                null
            );
            return false;
        }
        catch (Exception ex)
        {
            DrawPileReshuffleTracker.Clear(grid);
            ModLogger.Warn($"[DrawPileOrderPatch] 山札順・リシャッフル予測表示に失敗したため標準動作へフォールバック: {ex.Message}");
        }

        return true;
    }
}

internal static class DrawPileReshuffleDimHelper
{
    // リシャッフル後に引き直す予測カードは明確に暗く・半透明にして現山札と一目で区別可能にする
    private static readonly Color PredictedReshuffleTint = new(0.28f, 0.30f, 0.36f, 0.34f);

    public static void ApplyToHolders(NCardGrid grid, IEnumerable<NGridCardHolder>? holders, int? rowStartIndex = null)
    {
        if (grid == null || holders == null) return;

        bool hasSplit = DrawPileReshuffleTracker.TryGetPredictedCards(grid, out HashSet<CardModel> predictedSet, out int currentDrawCount);
        int localIdx = 0;
        foreach (NGridCardHolder holder in holders)
        {
            if (holder == null || !GodotObject.IsInstanceValid(holder))
            {
                localIdx++;
                continue;
            }

            bool isReshuffled = false;
            if (hasSplit && holder.Visible)
            {
                CardModel? model = holder.CardModel;
                if (model != null && predictedSet.Contains(model))
                {
                    isReshuffled = true;
                }
                else if (rowStartIndex.HasValue && (rowStartIndex.Value + localIdx) >= currentDrawCount)
                {
                    isReshuffled = true;
                }
            }

            Color targetColor = isReshuffled ? PredictedReshuffleTint : Colors.White;
            if (holder.CardNode != null && GodotObject.IsInstanceValid(holder.CardNode))
            {
                holder.CardNode.Modulate = targetColor;
            }
            holder.Modulate = Colors.White;
            localIdx++;
        }
    }
}

[HarmonyPatch(typeof(NCardGrid), "InitGrid", new Type[0])]
public static class DrawPileReshuffleInitGridDimPatch
{
    public static void Postfix(NCardGrid __instance)
    {
        if (__instance == null) return;
        DrawPileReshuffleDimHelper.ApplyToHolders(__instance, __instance.CurrentlyDisplayedCardHolders);
    }
}

[HarmonyPatch(typeof(NCardGrid), "AssignCardsToRow", new[] { typeof(List<NGridCardHolder>), typeof(int) })]
public static class DrawPileReshuffleDimPatch
{
    public static void Postfix(NCardGrid __instance, List<NGridCardHolder> row, int startIndex)
    {
        if (__instance == null || row == null) return;
        DrawPileReshuffleDimHelper.ApplyToHolders(__instance, row, startIndex);
    }
}

[HarmonyPatch(typeof(NCardPileScreen), nameof(NCardPileScreen._Ready))]
public static class DrawPileOrderNoticePatch
{
    private static readonly FieldInfo? BottomLabelField = AccessTools.Field(typeof(NCardPileScreen), "_bottomLabel");

    public static void Postfix(NCardPileScreen __instance)
    {
        if (!ConfigManager.Current.ShowDrawPileInOrder) return;
        if (__instance?.Pile == null || __instance.Pile.Type != PileType.Draw) return;

        try
        {
            if (BottomLabelField?.GetValue(__instance) is MegaRichTextLabel bottomLabel && GodotObject.IsInstanceValid(bottomLabel))
            {
                bottomLabel.Text = "[center]【RewardPredictorMod】左上から実際に引く順に表示中（半透明＝次ターン以降のリシャッフル予測・設定タブで切替可）";
            }
        }
        catch { }
    }
}

[HarmonyPatch(typeof(NTopBar), nameof(NTopBar.Initialize))]
public static class TopBarPreviewAttachPatch
{
    public static void Postfix(NTopBar __instance)
    {
        if (__instance == null) return;
        TopBarPreviewOverlay.AttachToTopBar(__instance);
        DebugConsoleDrawer.UpdateVisibilityAndLayout();
    }
}

[HarmonyPatch(typeof(MerchantRoom), nameof(MerchantRoom.EnterInternal))]
public static class MerchantRoomEnterPatch
{
    public static void Postfix(IRunState? runState)
    {
        if (runState == null) return;
        ShopSimulator.ClearCache();
        PredictionManager.UpdateFromRunState(runState, "ショップ入場（次ショップ更新）");
    }
}