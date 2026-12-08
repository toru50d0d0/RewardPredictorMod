using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RewardPredictorMod.Core.Events;

// JSONのルート構造（events配列を持つ場合）
public class EventDatabase
{
    [JsonPropertyName("events")]
    public List<EventConfigData> Events { get; set; } = new();
}

public class EventConfigData
{
    [JsonPropertyName("event_id")]
    public string EventId { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public string Confidence { get; set; } = "estimated";

    [JsonPropertyName("history")]
    public List<EventHistoryEntry> History { get; set; } = new();

    // 追加：イベント固有のRNGソース
    [JsonPropertyName("rng_source")]
    public string? RngSource { get; set; }

    // 追加：初期化時のRNGアクション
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
    public string Id { get; set; } = string.Empty; // 修正: get: set; から get; set; へ

    [JsonPropertyName("next_page")]
    public string NextPage { get; set; } = string.Empty;

    [JsonPropertyName("rng_consumption")]
    public int RngConsumption { get; set; }

    // 追加：選択肢ごとの詳細なRNGアクション
    [JsonPropertyName("rng_actions")]
    public List<EventActionConfig>? RngActions { get; set; }
}

public class EventActionConfig
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("rng")]
    public string? RngTarget { get; set; }
}