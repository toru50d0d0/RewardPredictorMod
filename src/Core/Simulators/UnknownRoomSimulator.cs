using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;

namespace RewardPredictorMod;

public class UnknownRoomSimulator
{
    private readonly IRunState _runState;
    private readonly Rng _rng;
    private readonly Dictionary<RoomType, float> _baseOdds;
    private readonly Dictionary<RoomType, float> _nonEventOdds;
    private int _simulatedUnknownCount;

    private UnknownRoomSimulator(
        IRunState runState,
        Rng rng,
        Dictionary<RoomType, float> baseOdds,
        Dictionary<RoomType, float> nonEventOdds,
        int initialUnknownCount)
    {
        _runState = runState;
        _rng = rng;
        _baseOdds = baseOdds;
        _nonEventOdds = nonEventOdds;
        _simulatedUnknownCount = initialUnknownCount;
    }

    public static UnknownRoomSimulator? FromRunState(IRunState? runState)
    {
        if (runState?.Odds?.UnknownMapPoint == null) return null;

        UnknownMapPointOdds odds = runState.Odds.UnknownMapPoint;
        var rngField = AccessTools.Field(typeof(AbstractOdds), "_rng");
        var baseField = AccessTools.Field(typeof(UnknownMapPointOdds), "_baseOdds");
        var nonEventField = AccessTools.Field(typeof(UnknownMapPointOdds), "_nonEventOdds");

        if (rngField?.GetValue(odds) is not Rng origRng) return null;

        Rng clonedRng = new Rng(origRng.ToSerializable());
        var baseDict = (baseField?.GetValue(odds) as Dictionary<RoomType, float>)?.ToDictionary(k => k.Key, v => v.Value)
                       ?? new Dictionary<RoomType, float>
                       {
                           [RoomType.Monster] = 0.1f,
                           [RoomType.Elite] = -1f,
                           [RoomType.Treasure] = 0.02f,
                           [RoomType.Shop] = 0.03f
                       };

        var nonEventDict = (nonEventField?.GetValue(odds) as Dictionary<RoomType, float>)?.ToDictionary(k => k.Key, v => v.Value)
                           ?? new Dictionary<RoomType, float>
                           {
                               [RoomType.Monster] = odds.MonsterOdds,
                               [RoomType.Elite] = odds.EliteOdds,
                               [RoomType.Treasure] = odds.TreasureOdds,
                               [RoomType.Shop] = odds.ShopOdds
                           };

        int visitedUnknowns = runState.MapPointHistory
            .SelectMany(l => l)
            .Count(p => p.MapPointType == MapPointType.Unknown);

        return new UnknownRoomSimulator(runState, clonedRng, baseDict, nonEventDict, visitedUnknowns);
    }

    public UnknownRoomSimulator Clone()
    {
        return new UnknownRoomSimulator(
            _runState,
            new Rng(_rng.ToSerializable()),
            _baseOdds.ToDictionary(k => k.Key, v => v.Value),
            _nonEventOdds.ToDictionary(k => k.Key, v => v.Value),
            _simulatedUnknownCount
        );
    }

    public RoomType RollNext(MapPoint point, bool prevWasShop)
    {
        bool nextAllShop = point != null && point.Children.Count > 0 && point.Children.All(p => p.PointType == MapPointType.Shop);
        return RollNextInternal(prevWasShop || nextAllShop);
    }

    /// <summary>
    /// マップノード非依存で次の？マスの部屋種別（イベント／戦闘／ショップ／宝箱）を連続シミュレーションする。
    /// </summary>
    public RoomType RollNextGeneric(bool prevWasShop = false)
    {
        return RollNextInternal(prevWasShop);
    }

    private RoomType RollNextInternal(bool disallowShop)
    {
        if (_runState.UnlockState.NumberOfRuns == 0)
        {
            int idx = _simulatedUnknownCount++;
            if (idx < 2) return RoomType.Event;
            if (idx == 2) return RoomType.Monster;
        }
        else
        {
            _simulatedUnknownCount++;
        }

        var blacklist = new HashSet<RoomType>();
        if (disallowShop)
        {
            blacklist.Add(RoomType.Shop);
        }

        IReadOnlySet<RoomType> roomTypes = _nonEventOdds.Keys.Append(RoomType.Event).Except(blacklist).ToHashSet();
        roomTypes = Hook.ModifyUnknownMapPointRoomTypes(_runState, roomTypes);

        RoomType rolled = roomTypes.Contains(RoomType.Event) ? RoomType.Event : roomTypes.Order().First();
        float rollVal = _rng.NextFloat();
        float acc = 0f;

        foreach (var kvp in _nonEventOdds)
        {
            if (roomTypes.Contains(kvp.Key) && !(kvp.Value < 0f))
            {
                acc += kvp.Value;
                if (rollVal <= acc)
                {
                    rolled = kvp.Key;
                    break;
                }
            }
        }

        foreach (var kvp in _baseOdds)
        {
            if (rolled == kvp.Key)
            {
                _nonEventOdds[kvp.Key] = kvp.Value;
            }
            else if (roomTypes.Contains(kvp.Key))
            {
                float inc = Hook.ModifyOddsIncreaseForUnrolledRoomType(_runState, kvp.Key, kvp.Value);
                _nonEventOdds[kvp.Key] += inc;
            }
        }

        return rolled;
    }
}