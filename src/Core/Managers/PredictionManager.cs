using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public static class PredictionManager
{
    public static string CompactPredictionText => PredictionState.CompactPredictionText;
    public static string DetailedFutureText => PredictionState.DetailedFutureText;
    public static string ActQueueOverviewText => PredictionState.ActQueueOverviewText;
    public static ActQueueDisplayData? CurrentQueueDisplay => PredictionState.CurrentQueueDisplay;
    public static IReadOnlyList<PlannedEventChoiceGroup> CurrentPlannedEventChoices => PredictionState.CurrentPlannedEventChoices;
    public static IReadOnlyList<DetailedCenterBlock> CurrentCenterBlocks => PredictionState.CurrentCenterBlocks;
    public static List<PredictionSnapshot> Snapshots => PredictionState.Snapshots;

    /// <summary>
    /// 進行中のランが存在する場合は常に RunManager から最新のローカルプレイヤーを解決し、
    /// マップ・状態の欠落を防ぐ。
    /// </summary>
    public static Player? LastPlayer
    {
        get
        {
            if (RunManager.Instance != null && RunManager.Instance.IsInProgress)
            {
                RunState? liveState = RunManager.Instance.DebugOnlyGetState();
                if (liveState != null)
                {
                    Player? me = LocalContext.GetMe(liveState);
                    if (me != null) return me;
                }
            }
            return PredictionState.LastPlayer;
        }
    }

    public static int SelectedActIndex => PredictionState.SelectedActIndex;
    public static IReadOnlyList<MapPoint> PlannedRoute => PredictionState.PlannedRoute;
    public static IReadOnlyList<MapPoint> GetPlannedRouteForAct(int actIndex) => PredictionState.GetPlannedRouteMutable(actIndex);
    public static IReadOnlyList<string> NeowOptionNames => PredictionState.NeowOptionNames;
    public static int SelectedNeowIndex => PredictionState.SelectedNeowIndex;
    public static bool IsNeowActive => PredictionState.IsNeowActive;

    public static int CurrentRewardsCounter { get; private set; }

    public static void CheckAndHandleRewardsRngConsumption(Rng rngInstance, string methodName)
    {
        Player? localPlayer = LastPlayer;
        if (localPlayer == null || localPlayer.PlayerRng?.Rewards == null) return;

        if (ReferenceEquals(rngInstance, localPlayer.PlayerRng.Rewards))
        {
            var state = rngInstance.ToSerializable();
            CurrentRewardsCounter = state.counter;
            ModLogger.Info($"[RewardPredictor] Rewards RNG consumed via {methodName} -> Counter: {state.counter}");

            RefreshWithLastPlayer($"RNG消費 ({methodName})");
        }
    }

    public static void ResetState()
    {
        PredictionState.Reset();
        PersistentOverlayUi.RefreshAllViews();
        ModLogger.Info("[Prediction] 予測状態と履歴をリセットしました。");
    }

    public static void SelectActTab(int actIndex)
    {
        Player? player = LastPlayer;
        int maxCount = ActForecastService.GetActCount(player?.RunState);
        int clamped = maxCount > 0 ? Math.Clamp(actIndex, 0, maxCount - 1) : Math.Max(0, actIndex);
        PredictionState.SetSelectedActIndex(clamped);

        if (player != null)
        {
            RebuildPredictionText($"Act {clamped + 1} 表示切替");
            PersistentOverlayUi.RefreshAllViews();
        }
    }

    public static bool IsAncientSelectionAvailable(int actIndex)
    {
        return PredictionState.IsAncientPendingForAct(LastPlayer?.RunState, actIndex);
    }

    public static int GetSelectedAncientIndex(int actIndex)
    {
        return PredictionState.GetSelectedAncientIndex(actIndex);
    }

    public static IReadOnlyList<SimulatedEventOptionInfo> GetAncientOptionsForAct(int actIndex)
    {
        Player? player = LastPlayer;
        if (player?.RunState == null) return Array.Empty<SimulatedEventOptionInfo>();

        ActForecastInfo? forecast = ActForecastService.BuildForecast(player, actIndex);
        return forecast?.AncientPreview?.Options ?? Array.Empty<SimulatedEventOptionInfo>();
    }

    public static void SelectAncientOption(int actIndex, int optionIndex)
    {
        PredictionState.SetSelectedAncientIndex(actIndex, optionIndex);
        RebuildPredictionText($"Act {actIndex + 1} エンシェント選択切替");
        PersistentOverlayUi.RefreshAllViews();
    }

    public static void SelectPlannedEventOption(int actIndex, int row, int col, string optionKey)
    {
        PredictionState.SetAssumedEventOption(actIndex, row, col, optionKey);
        RebuildPredictionText($"イベント選択肢仮定切替");
        PersistentOverlayUi.RefreshAllViews();
    }

    public static void UpdateAncientPrediction(Player? player, AncientEventModel ancient, IReadOnlyList<string> optionNames)
    {
        if (player == null) return;
        int actIndex = player.RunState?.CurrentActIndex ?? 0;
        PredictionState.SetLastPlayer(player, false);
        PredictionState.SetAncientRoomState(actIndex, new List<string>(optionNames), true);

        PredictionCalculator.PrunePassedNodes(player.RunState, PredictionState.GetPlannedRouteMutable(actIndex));
        string ancientName = EventQueueSimulator.GetSafeEventTitle(ancient);
        RebuildPredictionText($"{ancientName}入場");

        int floor = player.RunState?.TotalFloor ?? 0;
        var snapshot = new PredictionSnapshot(
            floor,
            $"{ancientName}入場",
            PredictionState.CompactPredictionText,
            PredictionState.DetailedFutureText
        );

        Snapshots.Insert(0, snapshot);
        if (Snapshots.Count > 40)
        {
            Snapshots.RemoveAt(Snapshots.Count - 1);
        }

        PersistentOverlayUi.RefreshAllViews();
    }

    public static void CompleteAncientSelection(int actIndex)
    {
        PredictionState.MarkAncientCompleted(actIndex);
        RebuildPredictionText("エンシェント獲得後");
        PersistentOverlayUi.RefreshAllViews();
    }

    private static void RebuildPredictionText(string triggerSource)
    {
        Player? player = LastPlayer;
        if (player == null) return;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            int actCount = ActForecastService.GetActCount(player.RunState);
            int targetAct = actCount > 0
                ? Math.Clamp(PredictionState.SelectedActIndex, 0, actCount - 1)
                : 0;
            PredictionState.SetSelectedActIndex(targetAct);

            int currentAct = player.RunState?.CurrentActIndex ?? 0;
            bool isCurrentAncientActive = PredictionState.IsAncientPendingForAct(player.RunState, currentAct);

            if (isCurrentAncientActive && NeowOptionNames.Count > 0)
            {
                int selectedCurrentIdx = PredictionState.GetSelectedAncientIndex(currentAct);
                var ancientOptions = GetAncientOptionsForAct(currentAct);
                var compactSb = new StringBuilder();
                compactSb.AppendLine("【エンシェント選択別 1戦目カード報酬予測】");

                for (int i = 0; i < NeowOptionNames.Count; i++)
                {
                    string relicName = NeowOptionNames[i];
                    bool isSelected = (i == selectedCurrentIdx);
                    string marker = isSelected ? "👉 【選択中】" : "   ";

                    var branchCarry = PredictionCalculator.CreateCarryForBranch(player, PredictionState.GetLastAssumePendingTreasure());
                    if (i < ancientOptions.Count && ancientOptions[i].Relic != null)
                    {
                        AncientRelicPredictor.AdvanceCarryStateForAssumedRelic(player, ancientOptions[i].Relic, branchCarry);
                    }

                    var sim = CombatSimulator.SimulateSingleCombat(
                        player,
                        branchCarry.RewardRng,
                        branchCarry.PotionOdds,
                        branchCarry.RarityOdds,
                        RoomType.Monster,
                        branchCarry.PlayerRelicBag,
                        branchCarry.RelicCtx
                    );
                    compactSb.AppendLine($"{marker} {relicName}：{CombatSimulator.FormatCards(sim.Cards)}");
                }
                PredictionState.CompactPredictionText = compactSb.ToString().TrimEnd();
            }
            else
            {
                Rng baseRng = PredictionCalculator.CreateBaseRng(player, PredictionState.GetLastAssumePendingTreasure());
                float basePotionOdds = player.PlayerOdds.PotionReward.CurrentValue;
                float baseRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;

                var s1Normal = CombatSimulator.SimulateSingleCombat(player, new Rng(baseRng.ToSerializable()), basePotionOdds, baseRarityOdds, RoomType.Monster);
                var s1Elite = CombatSimulator.SimulateSingleCombat(player, new Rng(baseRng.ToSerializable()), basePotionOdds, baseRarityOdds, RoomType.Elite);
                var s1Boss = CombatSimulator.SimulateSingleCombat(player, new Rng(baseRng.ToSerializable()), basePotionOdds, baseRarityOdds, RoomType.Boss);

                string statusTag = PredictionState.GetLastAssumePendingTreasure() ? " [宝箱開封済]" : "";

                PredictionState.CompactPredictionText =
                    $"【次の戦闘のカード報酬予測】{statusTag}\n" +
                    $"・通常戦：{CombatSimulator.FormatCards(s1Normal.Cards)}\n" +
                    $"・エリート：{CombatSimulator.FormatCards(s1Elite.Cards)}\n" +
                    $"・ボス戦：{CombatSimulator.FormatCards(s1Boss.Cards)}";
            }

            var actResult = PredictionCalculator.BuildActPrediction(
                player,
                PredictionState.GetLastAssumePendingTreasure(),
                triggerSource,
                targetAct,
                PredictionState.GetPlannedRouteMutable
            );
            PredictionState.DetailedFutureText = actResult.CenterRouteText;
            PredictionState.ActQueueOverviewText = actResult.RightQueueText;
            PredictionState.CurrentQueueDisplay = actResult.QueueDisplay;
            PredictionState.CurrentPlannedEventChoices = actResult.PlannedEventChoices;
            PredictionState.CurrentCenterBlocks = actResult.CenterBlocks;
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[Prediction] 予測テキスト再構築中にエラー: {ex}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
        }
    }

    public static void UpdateFromRunState(IRunState? runState, string triggerSource, bool assumePendingTreasure = false)
    {
        if (runState == null) return;
        Player? localPlayer = LocalContext.GetMe(runState);
        if (localPlayer != null)
        {
            UpdatePrediction(localPlayer, triggerSource, assumePendingTreasure);
        }
    }

    public static void UpdatePrediction(Player? player, string triggerSource, bool assumePendingTreasure = false)
    {
        if (player == null) return;
        PredictionState.SetLastPlayer(player, assumePendingTreasure);

        int currentAct = player.RunState?.CurrentActIndex ?? 0;
        if (player.RunState != null && player.RunState.ActFloor > 1)
        {
            PredictionState.MarkAncientCompleted(currentAct);
        }

        PredictionCalculator.PrunePassedNodes(player.RunState, PredictionState.GetPlannedRouteMutable(currentAct));
        RebuildPredictionText(triggerSource);

        int floor = player.RunState?.TotalFloor ?? 0;
        string statusTag = assumePendingTreasure ? " [宝箱開封済]" : "";

        var snapshot = new PredictionSnapshot(
            floor,
            $"{triggerSource}{statusTag}",
            PredictionState.CompactPredictionText,
            PredictionState.DetailedFutureText
        );

        Snapshots.Insert(0, snapshot);
        if (Snapshots.Count > 40)
        {
            Snapshots.RemoveAt(Snapshots.Count - 1);
        }

        PersistentOverlayUi.RefreshAllViews();
    }

    public static void SetPlannedRoute(List<MapPoint> route)
    {
        SetPlannedRouteForAct(PredictionState.SelectedActIndex, route);
    }

    public static void SetPlannedRouteForAct(int actIndex, List<MapPoint> route)
    {
        Player? player = LastPlayer;
        IRunState? runState = player?.RunState;
        bool isCurrentAct = (runState != null && actIndex == runState.CurrentActIndex);

        if (runState != null && route.Count > 0)
        {
            ActMap? actMap = ActForecastService.GetOrCreateMapForAct(runState, actIndex);
            MapPoint? origin = isCurrentAct
                ? (runState.CurrentMapPoint ?? actMap?.StartingMapPoint)
                : actMap?.StartingMapPoint;

            if (origin != null && !origin.coord.Equals(route[0].coord) && !origin.Children.Any(c => c.coord.Equals(route[0].coord)))
            {
                var bridge = origin.BFS_FindPath(route[0]).ToList();
                if (bridge.Count > 1)
                {
                    var rest = route.Skip(1).ToList();
                    route.Clear();
                    route.AddRange(bridge.Skip(1));
                    foreach (var step in rest)
                    {
                        if (!route.Any(p => p.coord.Equals(step.coord)))
                        {
                            route.Add(step);
                        }
                    }
                }
            }
        }

        var planned = PredictionState.GetPlannedRouteMutable(actIndex);
        planned.Clear();
        planned.AddRange(route);

        if (player != null)
        {
            RebuildPredictionText($"Act {actIndex + 1} マップルート選択");
            PersistentOverlayUi.RefreshAllViews();
        }
    }

    public static void RefreshWithLastPlayer(string triggerSource)
    {
        Player? player = LastPlayer;
        if (player != null)
        {
            UpdatePrediction(player, triggerSource, PredictionState.GetLastAssumePendingTreasure());
        }
    }
}
