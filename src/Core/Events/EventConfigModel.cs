using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RewardPredictorMod.Core.Events;

// JSONのルート構造（normal_events / ancient_events / events 配列に対応）
public class EventDatabase
{
    [JsonPropertyName("events")]
    public List<EventConfigData>? Events { get; set; }

    [JsonPropertyName("normal_events")]
    public List<EventConfigData>? NormalEvents { get; set; }

    [JsonPropertyName("ancient_events")]
    public List<EventConfigData>? AncientEvents { get; set; }
}

public class EventConfigData
{
    [JsonPropertyName("event_id")]
    public string EventId { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public string Confidence { get; set; } = "estimated";

    [JsonPropertyName("is_allowed_condition")]
    public string? IsAllowedCondition { get; set; }

    [JsonPropertyName("history")]
    public List<EventHistoryEntry> History { get; set; } = new();

    [JsonPropertyName("rng_source")]
    public string? RngSource { get; set; }

    [JsonPropertyName("init_rng_actions")]
    public List<EventActionConfig>? InitRngActions { get; set; }

    [JsonPropertyName("pages")]
    public Dictionary<string, EventPageConfig> Pages { get; set; } = new();
}

public class EventHistoryEntry
{
    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    [JsonPropertyName("note")]
    public string Note { get; set; } = string.Empty;
}

public class EventPageConfig
{
    [JsonPropertyName("options")]
    public List<EventOptionConfig> Options { get; set; } = new();
}

public class EventOptionConfig
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("next_page")]
    public string NextPage { get; set; } = string.Empty;

    [JsonPropertyName("rng_consumption")]
    public int RngConsumption { get; set; }

    [JsonPropertyName("rng_actions")]
    public List<EventActionConfig>? RngActions { get; set; }
}

public class EventActionConfig
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("rng")]
    public string? RngTarget { get; set; }

    [JsonPropertyName("pool")]
    public object? Pool { get; set; }

    [JsonPropertyName("count")]
    public int? Count { get; set; }

    [JsonPropertyName("rarities")]
    public List<string>? Rarities { get; set; }

    [JsonPropertyName("count_per_rarity")]
    public int? CountPerRarity { get; set; }

    [JsonPropertyName("condition")]
    public string? Condition { get; set; }
}
