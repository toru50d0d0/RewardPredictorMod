using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;
using RewardPredictorMod.Core.Events;

namespace RewardPredictorMod;

public static class EventPredictionHandler
{
    private static readonly Dictionary<string, EventConfigData> _eventDatabase = new(StringComparer.OrdinalIgnoreCase);
    private static bool _isInitialized;

    public static void Initialize(string? jsonFilePath = null)
    {
        if (_isInitialized) return;
        _isInitialized = true;

        try
        {
            string? resolvedPath = ResolveConfigPath(jsonFilePath);
            if (!string.IsNullOrEmpty(resolvedPath) && File.Exists(resolvedPath))
            {
                string json = File.ReadAllText(resolvedPath);
                LoadFromJson(json);
                ModLogger.Info($"[EventPredictionHandler] Loaded {_eventDatabase.Count} event configs from {resolvedPath}");
            }
            else
            {
                ModLogger.Warn("[EventPredictionHandler] events_config.json が見つかりませんでした。");
            }
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[EventPredictionHandler] Failed to load event configs: {ex}");
        }
    }

    private static string? ResolveConfigPath(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
        {
            return explicitPath;
        }

        string? asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        if (!string.IsNullOrEmpty(asmDir))
        {
            string besideDll = Path.Combine(asmDir, "events_config.json");
            if (File.Exists(besideDll)) return besideDll;

            DirectoryInfo? dir = new DirectoryInfo(asmDir);
            for (int depth = 0; depth < 4 && dir != null; depth++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "events_config.json");
                if (File.Exists(candidate)) return candidate;
            }
        }

        string cwdCandidate = Path.Combine(Environment.CurrentDirectory, "events_config.json");
        return File.Exists(cwdCandidate) ? cwdCandidate : null;
    }

    public static void LoadFromJson(string json)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        if (json.TrimStart().StartsWith("["))
        {
            var list = JsonSerializer.Deserialize<List<EventConfigData>>(json, options);
            RegisterEvents(list);
        }
        else
        {
            var db = JsonSerializer.Deserialize<EventDatabase>(json, options);
            if (db != null)
            {
                RegisterEvents(db.Events);
                RegisterEvents(db.NormalEvents);
                RegisterEvents(db.AncientEvents);
            }
        }
    }

    private static void RegisterEvents(IEnumerable<EventConfigData>? items)
    {
        if (items == null) return;
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.EventId)) continue;
            _eventDatabase[NormalizeKey(item.EventId)] = item;
        }
    }

    public static string NormalizeKey(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey)) return string.Empty;
        Span<char> buf = stackalloc char[rawKey.Length];
        int len = 0;
        foreach (char c in rawKey)
        {
            if (char.IsLetterOrDigit(c))
            {
                buf[len++] = char.ToLowerInvariant(c);
            }
        }
        return new string(buf[..len]);
    }

    public static EventConfigData? GetEventData(ModelId eventId)
    {
        return GetEventData(eventId.Entry);
    }

    public static EventConfigData? GetEventData(string eventIdEntry)
    {
        if (!_isInitialized)
        {
            Initialize();
        }
        _eventDatabase.TryGetValue(NormalizeKey(eventIdEntry), out var data);
        return data;
    }

    public static EventOptionConfig? FindOptionConfig(EventConfigData? data, string pageId, string optionKeyOrId, int fallbackIndex = -1)
    {
        if (data == null || !data.Pages.TryGetValue(pageId, out var page) || page.Options == null || page.Options.Count == 0)
        {
            return null;
        }

        string normTarget = NormalizeKey(optionKeyOrId);
        if (!string.IsNullOrEmpty(normTarget))
        {
            // TextKey は "EVENT_ID.pages.INITIAL.options.OPTION_NAME" の形式の場合があるため末尾セグメントでも照合
            string lastSeg = optionKeyOrId.Contains('.')
                ? optionKeyOrId[(optionKeyOrId.LastIndexOf('.') + 1)..]
                : optionKeyOrId;
            string normLast = NormalizeKey(lastSeg);

            var exact = page.Options.Find(o =>
            {
                string normOpt = NormalizeKey(o.Id);
                return normOpt == normTarget || normOpt == normLast;
            });
            if (exact != null) return exact;
        }

        if (fallbackIndex >= 0 && fallbackIndex < page.Options.Count)
        {
            return page.Options[fallbackIndex];
        }

        return null;
    }

    public static int GetRngConsumption(ModelId eventId, string pageId, string optionId)
    {
        var data = GetEventData(eventId);
        var opt = FindOptionConfig(data, pageId, optionId);
        return opt?.RngConsumption ?? 0;
    }

    public static IReadOnlyList<(EventActionType ActionType, EventActionConfig Config)> GetOptionActions(
        ModelId eventId, string pageId, string optionId, int fallbackIndex = -1)
    {
        var data = GetEventData(eventId);
        var opt = FindOptionConfig(data, pageId, optionId, fallbackIndex);
        if (opt?.RngActions != null)
        {
            return opt.RngActions
                .Select(a => (EventActionParser.Parse(a.Type), a))
                .ToList();
        }
        return Array.Empty<(EventActionType, EventActionConfig)>();
    }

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
