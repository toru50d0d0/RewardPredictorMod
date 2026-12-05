using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public class EventQueueSimulator
{
    private readonly IRunState _runState;
    private readonly List<EventModel> _events;
    private readonly HashSet<ModelId> _simulatedVisitedIds;
    private readonly AncientEventModel? _ancient;
    private int _eventsVisited;

    private EventQueueSimulator(
        IRunState runState,
        List<EventModel> events,
        int eventsVisited,
        HashSet<ModelId> visitedIds,
        AncientEventModel? ancient)
    {
        _runState = runState;
        _events = events;
        _eventsVisited = eventsVisited;
        _simulatedVisitedIds = visitedIds;
        _ancient = ancient;
    }

    public static EventQueueSimulator? FromRunState(IRunState? runState)
    {
        if (runState?.Act == null) return null;

        var roomsField = AccessTools.Field(typeof(ActModel), "_rooms");
        if (roomsField?.GetValue(runState.Act) is not RoomSet roomSet) return null;

        var visitedProp = AccessTools.Property(runState.GetType(), "VisitedEventIds");
        var visitedIds = (visitedProp?.GetValue(runState) as IEnumerable<ModelId>)?.ToHashSet()
                         ?? new HashSet<ModelId>();

        AncientEventModel? ancient = null;
        try
        {
            if (roomSet.HasAncient) ancient = roomSet.Ancient;
        }
        catch { }

        return new EventQueueSimulator(
            runState,
            roomSet.events.ToList(),
            roomSet.eventsVisited,
            visitedIds,
            ancient
        );
    }

    public string? GetAncientName()
    {
        if (_ancient == null) return null;
        return GetSafeEventTitle(_ancient);
    }

    public EventModel? PullNextSimulatedEvent()
    {
        if (_events.Count == 0) return null;

        for (int i = 0; i < _events.Count; i++)
        {
            EventModel candidate = _events[_eventsVisited % _events.Count];
            if (candidate.IsAllowed(_runState) && !_simulatedVisitedIds.Contains(candidate.Id))
            {
                _simulatedVisitedIds.Add(candidate.Id);
                _eventsVisited++;
                return candidate;
            }
            _eventsVisited++;
        }

        EventModel fallback = _events[_eventsVisited % _events.Count];
        _eventsVisited++;
        return fallback;
    }

    public static string CleanRichText(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return Regex.Replace(input, @"\[/?[a-zA-Z0-9_=#]+\]", string.Empty).Trim();
    }

    public static string GetSafeEventTitle(EventModel ev)
    {
        try
        {
            return CleanRichText(ev.Title.GetFormattedText());
        }
        catch
        {
            return ev.Id.Entry;
        }
    }

    public static List<string> GetEventOptionDescriptions(EventModel ev)
    {
        var results = new List<string>();
        try
        {
            string locTable = ev.LocTable;
            string entryPrefix = ev.Id.Entry + ".pages.INITIAL.options";
            var table = MegaCrit.Sts2.Core.Localization.LocManager.Instance.GetTable(locTable);
            if (table != null)
            {
                var descKeys = table.Keys
                    .Where(k => k.StartsWith(entryPrefix) && k.EndsWith(".description"))
                    .OrderBy(k => k);

                foreach (var k in descKeys)
                {
                    var locStr = new MegaCrit.Sts2.Core.Localization.LocString(locTable, k);
                    
                    // 動的変数（DynamicVars）による数値解決を行わず、生のテンプレート文字列を取得する
                    string txt = string.Empty;
                    try
                    {
                        var rawMethod = locStr.GetType().GetMethod("GetRawText", Type.EmptyTypes);
                        if (rawMethod != null)
                        {
                            txt = rawMethod.Invoke(locStr, null)?.ToString() ?? string.Empty;
                        }
                        if (string.IsNullOrEmpty(txt))
                        {
                            txt = locStr.ToString();
                        }
                    }
                    catch
                    {
                        txt = locStr.ToString();
                    }

                    txt = CleanRichText(txt);
                    if (!string.IsNullOrEmpty(txt) && !results.Contains(txt))
                    {
                        results.Add(txt);
                    }
                }
            }
        }
        catch
        {
        }
        return results;
    }
}