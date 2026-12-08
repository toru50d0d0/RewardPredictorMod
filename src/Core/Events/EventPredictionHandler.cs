using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;
using RewardPredictorMod.Core.Events; // ★ 追加：EventConfigDataなどの名前空間をインポート

namespace RewardPredictorMod;

public static class EventPredictionHandler
{
    private static readonly Dictionary<string, EventConfigData> _eventDatabase = new(StringComparer.OrdinalIgnoreCase);
    private static bool _isInitialized = false;

    public static void Initialize(string? jsonFilePath = null)
    {
        if (_isInitialized) return;
        _isInitialized = true;

        try
        {
            if (!string.IsNullOrEmpty(jsonFilePath) && File.Exists(jsonFilePath))
            {
                string json = File.ReadAllText(jsonFilePath);
                LoadFromJson(json);
            }
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[EventPredictionHandler] Failed to load event configs: {ex}");
        }
    }

    public static void LoadFromJson(string json)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        // ルートが { "events": [...] } の場合と、直接 [...] の配列の場合の両方に対応
        if (json.TrimStart().StartsWith("["))
        {
            var list = JsonSerializer.Deserialize<List<EventConfigData>>(json, options);
            if (list != null)
            {
                foreach (var item in list)
                {
                    if (!string.IsNullOrEmpty(item.EventId))
                        _eventDatabase[item.EventId] = item;
                }
            }
        }
        else
        {
            var db = JsonSerializer.Deserialize<EventDatabase>(json, options);
            if (db?.Events != null)
            {
                foreach (var item in db.Events)
                {
                    if (!string.IsNullOrEmpty(item.EventId))
                        _eventDatabase[item.EventId] = item;
                }
            }
        }
    }

    public static EventConfigData? GetEventData(ModelId eventId)
    {
        return GetEventData(eventId.Entry);
    }

    public static EventConfigData? GetEventData(string eventIdEntry)
    {
        _eventDatabase.TryGetValue(eventIdEntry, out var data);
        return data;
    }

    /// <summary>
    /// 特定のイベントの選択肢を選んだときに消費される PlayerRng.Rewards の回数を取得する
    /// </summary>
    public static int GetRngConsumption(ModelId eventId, string pageId, string optionId)
    {
        var data = GetEventData(eventId);
        if (data != null && data.Pages.TryGetValue(pageId, out var page))
        {
            var opt = page.Options.Find(o => o.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
            if (opt != null) return opt.RngConsumption;
        }
        return 0;
    }

    /// <summary>
    /// 特定のイベントの選択肢に含まれるアクション一覧（パース済みEnum付き）を取得する
    /// </summary>
    public static IReadOnlyList<(EventActionType ActionType, EventActionConfig Config)> GetOptionActions(
        ModelId eventId, string pageId, string optionId)
    {
        var data = GetEventData(eventId);
        if (data != null && data.Pages.TryGetValue(pageId, out var page))
        {
            var opt = page.Options.Find(o => o.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
            if (opt?.RngActions != null)
            {
                return opt.RngActions
                    .Select(a => (EventActionParser.Parse(a.Type), a))
                    .ToList();
            }
        }
        return Array.Empty<(EventActionType, EventActionConfig)>();
    }

    /// <summary>
    /// イベント開始時（CalculateVars / GenerateInitialOptions）に実行されるアクション一覧を取得する
    /// </summary>
    public static IReadOnlyList<(EventActionType ActionType, EventActionConfig Config)> GetInitActions(ModelId eventId)
    {
        var data = GetEventData(eventId);
        if (data?.InitRngActions != null)
        {
            return data.InitRngActions
                .Select(a => (EventActionParser.Parse(a.Type), a))
                .ToList();
        }
        return Array.Empty<(EventActionType, EventActionConfig)>();
    }
}