using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public sealed record ActiveRoomRewardsSnapshot(
    int ActIndex,
    int ActFloor,
    RoomType RoomType,
    string EncounterName,
    IReadOnlyList<IReadOnlyList<CardModel>> CardRewardGroups,
    IReadOnlyList<RelicModel> Relics,
    IReadOnlyList<PotionModel> Potions
);

public sealed record PlannedEventChoiceOption(
    string OptionKey,
    string Label,
    bool IsSelected
);

public sealed record PlannedEventChoiceGroup(
    int ActIndex,
    int Floor,
    int Row,
    int Col,
    string EventTitle,
    IReadOnlyList<PlannedEventChoiceOption> Options
);

public sealed record DetailedCenterBlock(
    string BbCodeText,
    PlannedEventChoiceGroup? InlineChoiceGroup = null
);

public record PredictionSnapshot(
    int Floor,
    string TriggerSource,
    string CompactText,
    string DetailedMultiStepText
);

public sealed class ActQueueDisplayData
{
    public string HeaderText { get; init; } = string.Empty;
    public string BossLine { get; init; } = string.Empty;
    public string NormalTopText { get; init; } = string.Empty;
    public string NormalOverflowText { get; init; } = string.Empty;
    public int NormalOverflowCount { get; init; }
    public string EliteText { get; init; } = string.Empty;
    public string EventText { get; init; } = string.Empty;
    public string PotionQueueBbCode { get; init; } = string.Empty;
    public string ShopCurrentBbCode { get; init; } = string.Empty;
    public string ShopFutureBbCode { get; init; } = string.Empty;
    public int ShopFutureCount { get; init; }
}

public static class PredictionState
{
    public static string CompactPredictionText { get; set; } =
        "【報酬予測待機中】\nラン開始後、次の戦闘報酬を自動予測します。";

    public static string DetailedFutureText { get; set; } = "";

    public static string ActQueueOverviewText { get; set; } =
        "ラン開始後に敵・エリート・イベントの出現キュー一覧が表示されます。";

    public static ActQueueDisplayData? CurrentQueueDisplay { get; set; }

    public static IReadOnlyList<PlannedEventChoiceGroup> CurrentPlannedEventChoices { get; set; } = new List<PlannedEventChoiceGroup>();

    public static IReadOnlyList<DetailedCenterBlock> CurrentCenterBlocks { get; set; } = new List<DetailedCenterBlock>();

    public static List<PredictionSnapshot> Snapshots { get; } = new List<PredictionSnapshot>();

    private static Player? _lastPlayer;
    private static bool _lastAssumePendingTreasure;
    private static readonly Dictionary<int, List<MapPoint>> _plannedRoutesByAct = new();
    private static readonly Dictionary<(int ActIndex, int Row, int Col), string> _assumedEventOptions = new();
    private static readonly Dictionary<int, int> _selectedAncientIndexByAct = new();
    private static readonly HashSet<int> _completedAncientActs = new();
    private static int _selectedActIndex = 0;
    private static int _lastObservedActIndex = -1;

    private static List<string> _activeAncientOptionNames = new List<string>();
    private static int _activeAncientActIndex = -1;
    private static bool _isAncientRoomActive = false;
    private static ActiveRoomRewardsSnapshot? _activeRoomRewards;

    public static void SetActiveRoomRewards(ActiveRoomRewardsSnapshot? snapshot)
    {
        _activeRoomRewards = snapshot;
    }

    public static ActiveRoomRewardsSnapshot? GetActiveRoomRewards(int actIndex, int actFloor)
    {
        if (_activeRoomRewards == null) return null;
        if (_activeRoomRewards.ActIndex != actIndex || _activeRoomRewards.ActFloor != actFloor) return null;
        return _activeRoomRewards;
    }

    public static Player? LastPlayer => _lastPlayer;
    public static int SelectedActIndex => _selectedActIndex;
    public static IReadOnlyList<MapPoint> PlannedRoute => GetPlannedRouteMutable(_selectedActIndex);
    public static IReadOnlyList<string> NeowOptionNames => _activeAncientOptionNames;
    public static int SelectedNeowIndex => GetSelectedAncientIndex(_activeAncientActIndex >= 0 ? _activeAncientActIndex : _selectedActIndex);
    public static bool IsNeowActive => _isAncientRoomActive;

    public static void SetLastPlayer(Player? player, bool assumePendingTreasure)
    {
        _lastPlayer = player;
        _lastAssumePendingTreasure = assumePendingTreasure;

        int currentAct = player?.RunState?.CurrentActIndex ?? 0;
        if (_lastObservedActIndex != currentAct)
        {
            _lastObservedActIndex = currentAct;
            _selectedActIndex = currentAct;
        }
    }

    public static bool GetLastAssumePendingTreasure() => _lastAssumePendingTreasure;

    public static void SetSelectedActIndex(int actIndex)
    {
        _selectedActIndex = actIndex;
    }

    public static int GetSelectedAncientIndex(int actIndex)
    {
        return _selectedAncientIndexByAct.TryGetValue(actIndex, out int idx) ? idx : 0;
    }

    public static void SetSelectedAncientIndex(int actIndex, int optionIndex)
    {
        _selectedAncientIndexByAct[actIndex] = optionIndex < 0 ? 0 : optionIndex;
    }

    public static void MarkAncientCompleted(int actIndex)
    {
        _completedAncientActs.Add(actIndex);
        if (_activeAncientActIndex == actIndex)
        {
            _isAncientRoomActive = false;
        }
    }

    public static bool IsAncientPendingForAct(IRunState? runState, int actIndex)
    {
        if (runState == null) return false;
        if (actIndex < runState.CurrentActIndex) return false;
        if (_completedAncientActs.Contains(actIndex)) return false;

        // 将来Actはまだエンシェントを取得していないため常に選択ボタンを表示
        if (actIndex > runState.CurrentActIndex) return true;

        // 現在Act: エンシェント部屋滞在中で未完了、または ActFloor <= 1 かつ未完了の場合のみ表示
        if (_isAncientRoomActive && _activeAncientActIndex == actIndex) return true;
        if (runState.CurrentRoom is EventRoom evRoom && evRoom.CanonicalEvent is MegaCrit.Sts2.Core.Models.AncientEventModel)
        {
            return true;
        }

        return false;
    }

    public static string? GetAssumedEventOption(int actIndex, int row, int col)
    {
        return _assumedEventOptions.TryGetValue((actIndex, row, col), out string? key) ? key : null;
    }

    public static void SetAssumedEventOption(int actIndex, int row, int col, string optionKey)
    {
        _assumedEventOptions[(actIndex, row, col)] = optionKey;
    }

    public static List<MapPoint> GetPlannedRouteMutable(int actIndex)
    {
        if (!_plannedRoutesByAct.TryGetValue(actIndex, out List<MapPoint>? list))
        {
            list = new List<MapPoint>();
            _plannedRoutesByAct[actIndex] = list;
        }
        return list;
    }

    public static List<MapPoint> GetPlannedRouteMutable() => GetPlannedRouteMutable(_selectedActIndex);

    public static void SetAncientRoomState(int actIndex, List<string> optionNames, bool isActive)
    {
        _activeAncientActIndex = actIndex;
        _activeAncientOptionNames = optionNames;
        _isAncientRoomActive = isActive;
        if (isActive)
        {
            _completedAncientActs.Remove(actIndex);
            if (!_selectedAncientIndexByAct.ContainsKey(actIndex))
            {
                _selectedAncientIndexByAct[actIndex] = 0;
            }
        }
    }

    public static void Reset()
    {
        CompactPredictionText = "【報酬予測待機中】\nラン開始後、次の戦闘報酬を自動予測します。";
        DetailedFutureText = "";
        ActQueueOverviewText = "ラン開始後に敵・エリート・イベントの出現キュー一覧が表示されます。";
        CurrentQueueDisplay = null;
        CurrentPlannedEventChoices = new List<PlannedEventChoiceGroup>();
        CurrentCenterBlocks = new List<DetailedCenterBlock>();
        Snapshots.Clear();
        _lastPlayer = null;
        _lastAssumePendingTreasure = false;
        _plannedRoutesByAct.Clear();
        _assumedEventOptions.Clear();
        _selectedAncientIndexByAct.Clear();
        _completedAncientActs.Clear();
        _selectedActIndex = 0;
        _lastObservedActIndex = -1;
        _activeAncientOptionNames.Clear();
        _activeAncientActIndex = -1;
        _isAncientRoomActive = false;
        _activeRoomRewards = null;
        ActForecastService.ClearCache();
    }
}
