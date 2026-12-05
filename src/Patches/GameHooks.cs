using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace RewardPredictorMod;

[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
public static class MainMenuReadyPatch
{
    public static void Postfix(NMainMenu __instance)
    {
        if (__instance != null)
        {
            PersistentOverlayUi.EnsureAttached(__instance.GetTree());
            PredictionManager.ResetState();
            EventPredictionHandler.Initialize(); // ★ ここに追加！
        }
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.CreateForNewRun), new[] { typeof(CharacterModel), typeof(UnlockState), typeof(ulong) })]
public static class PlayerCreateForNewRunPatch
{
    public static void Postfix()
    {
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
            // FullMapPreview等の分析用クローン生成時など、ローカルコンテキストが存在しない環境での例外をガード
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

[HarmonyPatch(typeof(AncientEventModel), "SetInitialEventState")]
public static class AncientEventInitialStatePatch
{
    public static void Postfix(AncientEventModel __instance)
    {
        if (__instance is not Neow neow) return;

        Player? owner = neow.Owner;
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
                    ? opt.Relic.Title.GetFormattedText()
                    : opt.Title.GetFormattedText();

                if (!string.IsNullOrWhiteSpace(name))
                {
                    optionNames.Add(name);
                }
            }
        }

        PredictionManager.UpdateNeowPrediction(owner, optionNames);
    }
}

[HarmonyPatch(typeof(AncientEventModel), "Done")]
public static class AncientEventDonePatch
{
    public static void Postfix(AncientEventModel __instance)
    {
        if (__instance is not Neow neow) return;

        Player? owner = neow.Owner;
        if (owner == null) return;

        Player? localPlayer = LocalContext.GetMe(owner.RunState);
        if (localPlayer == null || localPlayer.NetId != owner.NetId) return;

        PredictionManager.CompleteNeowSelection();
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
    public static void Postfix(NRewardsScreen __result, RewardsSet set)
    {
        if (__result == null || set?.Player == null) return;

        Player? localPlayer = LocalContext.GetMe(set.Player.RunState);
        if (localPlayer == null || localPlayer.NetId != set.Player.NetId) return;

        PersistentOverlayUi.EnsureAttached(__result.GetTree());
        PredictionManager.UpdatePrediction(set.Player, "報酬画面表示");
        PersistentOverlayUi.SetCompactPanelVisible(true);
    }
}

[HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.ShowScreen))]
public static class CardRewardScreenShowPatch
{
    public static void Postfix(NCardRewardSelectionScreen __result)
    {
        if (__result == null) return;

        PersistentOverlayUi.EnsureAttached(__result.GetTree());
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