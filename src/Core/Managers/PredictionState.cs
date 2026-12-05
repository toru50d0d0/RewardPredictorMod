using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;

namespace RewardPredictorMod;

public record PredictionSnapshot(
    int Floor,
    string TriggerSource,
    string CompactText,
    string DetailedMultiStepText
);

public static class PredictionState
{
    public static string CompactPredictionText { get; set; } =
        "【報酬予測待機中】\nラン開始後、次の戦闘報酬を自動予測します。";

    public static string DetailedFutureText { get; set; } = "";

    public static List<PredictionSnapshot> Snapshots { get; } = new List<PredictionSnapshot>();

    private static Player? _lastPlayer;
    private static bool _lastAssumePendingTreasure;
    private static List<MapPoint> _plannedRoute = new List<MapPoint>();

    private static List<string> _neowOptionNames = new List<string>();
    private static int _selectedNeowIndex = 0;
    private static bool _isNeowActive = false;

    public static Player? LastPlayer => _lastPlayer;
    public static IReadOnlyList<MapPoint> PlannedRoute => _plannedRoute;
    public static IReadOnlyList<string> NeowOptionNames => _neowOptionNames;
    public static int SelectedNeowIndex => _selectedNeowIndex;
    public static bool IsNeowActive => _isNeowActive;

    public static void SetLastPlayer(Player? player, bool assumePendingTreasure)
    {
        _lastPlayer = player;
        _lastAssumePendingTreasure = assumePendingTreasure;
    }

    public static bool GetLastAssumePendingTreasure() => _lastAssumePendingTreasure;

    public static List<MapPoint> GetPlannedRouteMutable() => _plannedRoute;

    public static void SetNeowState(List<string> optionNames, bool isActive)
    {
        _neowOptionNames = optionNames;
        _isNeowActive = isActive;
        _selectedNeowIndex = 0;
    }

    public static void SetSelectedNeowIndex(int index)
    {
        _selectedNeowIndex = index;
    }

    public static void DeactivateNeow()
    {
        _isNeowActive = false;
    }

    public static void Reset()
    {
        CompactPredictionText = "【報酬予測待機中】\nラン開始後、次の戦闘報酬を自動予測します。";
        DetailedFutureText = "";
        Snapshots.Clear();
        _lastPlayer = null;
        _lastAssumePendingTreasure = false;
        _plannedRoute.Clear();
        _neowOptionNames.Clear();
        _selectedNeowIndex = 0;
        _isNeowActive = false;
    }
}