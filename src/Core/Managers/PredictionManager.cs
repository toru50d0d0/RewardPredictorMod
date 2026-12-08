using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public static class PredictionManager
{
    public static string CompactPredictionText => PredictionState.CompactPredictionText;
    public static string DetailedFutureText => PredictionState.DetailedFutureText;
    public static List<PredictionSnapshot> Snapshots => PredictionState.Snapshots;

    public static Player? LastPlayer => PredictionState.LastPlayer;
    public static IReadOnlyList<MapPoint> PlannedRoute => PredictionState.PlannedRoute;
    public static IReadOnlyList<string> NeowOptionNames => PredictionState.NeowOptionNames;
    public static int SelectedNeowIndex => PredictionState.SelectedNeowIndex;
    public static bool IsNeowActive => PredictionState.IsNeowActive;

    // 現在の報酬用RNGカウンター（RngConsumptionPatch連携用）
    public static int CurrentRewardsCounter { get; private set; }

    /// <summary>
    /// RngConsumptionPatch から呼ばれ、消費されたRngがローカルプレイヤーのRewardsか判定する
    /// </summary>
    public static void CheckAndHandleRewardsRngConsumption(Rng rngInstance, string methodName)
    {
        Player? localPlayer = LastPlayer;
        if (localPlayer == null || localPlayer.PlayerRng?.Rewards == null) return;

        if (ReferenceEquals(rngInstance, localPlayer.PlayerRng.Rewards))
        {
            var state = rngInstance.ToSerializable();
            CurrentRewardsCounter = state.counter;
            ModLogger.Info($"[RewardPredictor] Rewards RNG consumed via {methodName} -> Counter: {state.counter}");

            // 最新の状態に基づいて予測をリフレッシュ
            RefreshWithLastPlayer($"RNG消費 ({methodName})");
        }
    }

    public static void ResetState()
    {
        PredictionState.Reset();
        PersistentOverlayUi.RefreshAllViews();
        ModLogger.Info("[Prediction] 予測状態と履歴をリセットしました。");
    }

    public static void UpdateNeowPrediction(Player? player, IReadOnlyList<string> neowOptionNames)
    {
        if (player == null) return;
        PredictionState.SetLastPlayer(player, false);
        PredictionState.SetNeowState(new List<string>(neowOptionNames), true);

        PredictionCalculator.PrunePassedNodes(player.RunState, PredictionState.GetPlannedRouteMutable());
        RebuildPredictionText("ネオー入場");

        int floor = player.RunState?.TotalFloor ?? 0;
        var snapshot = new PredictionSnapshot(
            floor,
            "ネオー入場",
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

    public static void SelectNeowOption(int index)
    {
        if (NeowOptionNames.Count == 0) return;
        int clamped = Mathf.Clamp(index, 0, NeowOptionNames.Count - 1);
        PredictionState.SetSelectedNeowIndex(clamped);
        RebuildPredictionText(PlannedRoute.Count > 0 ? "マップルート選択" : "ネオー入場");
        PersistentOverlayUi.RefreshAllViews();
    }

    public static void CompleteNeowSelection()
    {
        PredictionState.DeactivateNeow();
        RebuildPredictionText("ネオー獲得後");
        PersistentOverlayUi.RefreshAllViews();
    }

    private static void RebuildPredictionText(string triggerSource)
    {
        Player? player = LastPlayer;
        if (player == null) return;

        try
        {
            if (IsNeowActive && NeowOptionNames.Count > 0)
            {
                string selectedRelicName = (NeowOptionNames.Count > SelectedNeowIndex)
                    ? NeowOptionNames[SelectedNeowIndex]
                    : "通常";

                var compactSb = new StringBuilder();
                compactSb.AppendLine("【ネオー選択別 1戦目カード報酬予測】");

                Rng baseRng = PredictionCalculator.CreateBaseRng(player, PredictionState.GetLastAssumePendingTreasure());
                float basePotionOdds = player.PlayerOdds.PotionReward.CurrentValue;
                float baseRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;

                for (int i = 0; i < NeowOptionNames.Count; i++)
                {
                    string relicName = NeowOptionNames[i];
                    bool isSelected = (i == SelectedNeowIndex);
                    string marker = isSelected ? "👉 【選択中】" : "   ";

                    var sim = CombatSimulator.SimulateSingleCombat(
                        player,
                        new Rng(baseRng.ToSerializable()),
                        basePotionOdds,
                        baseRarityOdds,
                        RoomType.Monster
                    );
                    compactSb.AppendLine($"{marker} {relicName}：{CombatSimulator.FormatCards(sim.Cards)}");
                }
                PredictionState.CompactPredictionText = compactSb.ToString().TrimEnd();

                if (PlannedRoute.Count > 0)
                {
                    PredictionState.DetailedFutureText = PredictionCalculator.BuildPlannedRoutePredictionText(
                        player,
                        PredictionState.GetLastAssumePendingTreasure(),
                        $"{triggerSource} / 仮定: {selectedRelicName}",
                        PredictionState.GetPlannedRouteMutable(),
                        selectedRelicName
                    );
                }
                else
                {
                    PredictionState.DetailedFutureText =
                        $"■ ネオー入場時点（選択中: {selectedRelicName}）\n" +
                        $"※ マップでルートを右ドラッグすると、このレリックを選んだ場合の先々の予測が表示されます。\n" +
                        $"--------------------------------------------------\n" +
                        PredictionState.CompactPredictionText;
                }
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

                if (PlannedRoute.Count > 0)
                {
                    PredictionState.DetailedFutureText = PredictionCalculator.BuildPlannedRoutePredictionText(
                        player,
                        PredictionState.GetLastAssumePendingTreasure(),
                        triggerSource,
                        PredictionState.GetPlannedRouteMutable()
                    );
                }
                else
                {
                    PredictionState.DetailedFutureText = $"■ ルート未選択\n--------------------------------------------------\n" + PredictionState.CompactPredictionText;
                }
            }
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[Prediction] 予測テキスト再構築中にエラー: {ex}");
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

        if (IsNeowActive)
        {
            PredictionState.DeactivateNeow();
        }

        PredictionCalculator.PrunePassedNodes(player.RunState, PredictionState.GetPlannedRouteMutable());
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
        Player? player = LastPlayer;
        if (player?.RunState?.CurrentMapPoint != null && route.Count > 0)
        {
            var current = player.RunState.CurrentMapPoint;
            if (!current.Children.Any(c => c.coord.Equals(route[0].coord)))
            {
                var bridge = current.BFS_FindPath(route[0]).ToList();
                if (bridge.Count > 1)
                {
                    route.Clear();
                    route.AddRange(bridge.Skip(1));
                }
            }
        }

        var planned = PredictionState.GetPlannedRouteMutable();
        planned.Clear();
        planned.AddRange(route);

        if (player != null)
        {
            RebuildPredictionText("マップルート選択");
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
