using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RewardPredictorMod.Core.Events;

namespace RewardPredictorMod;

public enum EventQueueEntryStatus
{
    PassedInQueue,
    AlreadyVisited,
    ImpossibleInAct,
    SkippedByCondition,
    Available
}

public sealed class ActEventQueueEntry
{
    public required int QueueOrder { get; init; }
    public required EventModel EventModel { get; init; }
    public required string Title { get; init; }
    public required EventQueueEntryStatus Status { get; init; }
    public string? ConditionText { get; init; }
    public string? MissingReason { get; init; }
}

public sealed class ActForecastInfo
{
    public required int ActIndex { get; init; }
    public required ActModel ActModel { get; init; }
    public required string ActTitle { get; init; }
    public required ActMap? Map { get; init; }
    public required bool IsCurrentAct { get; init; }
    public required bool IsPastAct { get; init; }
    public required AncientEventModel? Ancient { get; init; }
    public required SimulatedEventPreview? AncientPreview { get; init; }
    public required EncounterModel? Boss { get; init; }
    public required EncounterModel? SecondBoss { get; init; }
    public required IReadOnlyList<EncounterModel> NormalEncounters { get; init; }
    public required IReadOnlyList<EncounterModel> EliteEncounters { get; init; }
    public required IReadOnlyList<EncounterModel> AllNormalEncounters { get; init; }
    public required int NormalVisitedCount { get; init; }
    public required IReadOnlyList<EncounterModel> AllEliteEncounters { get; init; }
    public required int EliteVisitedCount { get; init; }
    public required IReadOnlyList<EventModel> UpcomingEvents { get; init; }
    public required IReadOnlyList<ActEventQueueEntry> FullEventQueue { get; init; }
}

public static class ActForecastService
{
    private static readonly FieldInfo? ActRoomsField = AccessTools.Field(typeof(ActModel), "_rooms");
    private static readonly Dictionary<string, ActMap> _futureMapCache = new(StringComparer.Ordinal);

    public static void ClearCache()
    {
        _futureMapCache.Clear();
    }

    public static int GetActCount(IRunState? runState)
    {
        return runState?.Acts?.Count ?? 0;
    }

    public static ActModel? GetActModel(IRunState? runState, int actIndex)
    {
        if (runState?.Acts == null || actIndex < 0 || actIndex >= runState.Acts.Count)
        {
            return null;
        }
        return runState.Acts[actIndex];
    }

    public static string GetSafeActTitle(ActModel? actModel, int actIndex)
    {
        if (actModel == null) return $"Act {actIndex + 1}";
        try
        {
            string title = EventQueueSimulator.CleanRichText(actModel.Title.GetFormattedText());
            return string.IsNullOrWhiteSpace(title) ? $"Act {actIndex + 1}" : title;
        }
        catch
        {
            return actModel.Id.Entry;
        }
    }

    public static string GetSafeEncounterTitle(EncounterModel? encounter)
    {
        if (encounter == null) return "不明";
        try
        {
            string title = EventQueueSimulator.CleanRichText(encounter.Title.GetFormattedText());
            return string.IsNullOrWhiteSpace(title) ? encounter.Id.Entry : title;
        }
        catch
        {
            return encounter.Id.Entry;
        }
    }

    public static ActMap? GetOrCreateMapForAct(IRunState? runState, int actIndex)
    {
        if (runState == null) return null;

        if (actIndex == runState.CurrentActIndex && runState.Map != null)
        {
            return runState.Map;
        }

        ActModel? actModel = GetActModel(runState, actIndex);
        if (actModel == null || runState.Rng == null) return null;

        bool isMultiplayer = (runState.Players?.Count ?? 1) > 1;
        string cacheKey = $"{runState.Rng.Seed}:{actIndex}:{actModel.Id.Entry}:{runState.GameMode}:{isMultiplayer}:{actModel.HasSecondBoss}";

        if (_futureMapCache.TryGetValue(cacheKey, out ActMap? cached))
        {
            return cached;
        }

        try
        {
            ActMap generated;
            if (runState.GameMode == GameMode.Blitz)
            {
                generated = new BlitzActMap(runState);
            }
            else
            {
                var mapRng = new Rng(runState.Rng.Seed, $"act_{actIndex + 1}_map");
                generated = new StandardActMap(
                    mapRng,
                    actModel,
                    isMultiplayer,
                    shouldReplaceTreasureWithElites: false,
                    hasSecondBoss: actModel.HasSecondBoss,
                    mapPointTypeCountsOverride: null,
                    enablePruning: true
                );
            }

            _futureMapCache[cacheKey] = generated;
            return generated;
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[ActForecastService] Act {actIndex + 1} マップ生成エラー: {ex.Message}");
            return null;
        }
    }

    public static ActForecastInfo? BuildForecast(Player? player, int actIndex, HashSet<ModelId>? inheritedVisitedEventIds = null)
    {
        IRunState? runState = player?.RunState;
        ActModel? actModel = GetActModel(runState, actIndex);
        if (runState == null || actModel == null) return null;

        bool isCurrentAct = (actIndex == runState.CurrentActIndex);
        bool isPastAct = (actIndex < runState.CurrentActIndex);

        ActMap? map = GetOrCreateMapForAct(runState, actIndex);
        RoomSet? roomSet = ActRoomsField?.GetValue(actModel) as RoomSet;

        AncientEventModel? ancient = null;
        EncounterModel? boss = null;
        EncounterModel? secondBoss = null;
        var allNormalEncounters = new List<EncounterModel>();
        var allEliteEncounters = new List<EncounterModel>();
        var normalEncounters = new List<EncounterModel>();
        var eliteEncounters = new List<EncounterModel>();
        int normalVisited = 0;
        int eliteVisited = 0;
        var fullEventQueue = new List<ActEventQueueEntry>();

        HashSet<ModelId> visitedEventIds = inheritedVisitedEventIds != null
            ? new HashSet<ModelId>(inheritedVisitedEventIds)
            : EventQueueSimulator.GetVisitedEventIds(runState);

        if (roomSet != null)
        {
            try { if (roomSet.HasAncient) ancient = roomSet.Ancient; } catch { }
            try { boss = roomSet.Boss; } catch { }
            try { if (roomSet.HasSecondBoss) secondBoss = roomSet.SecondBoss; } catch { }

            normalVisited = isCurrentAct ? Math.Max(0, roomSet.normalEncountersVisited) : 0;
            if (roomSet.normalEncounters != null)
            {
                allNormalEncounters.AddRange(roomSet.normalEncounters);
                normalEncounters.AddRange(roomSet.normalEncounters.Skip(normalVisited));
            }

            eliteVisited = isCurrentAct ? Math.Max(0, roomSet.eliteEncountersVisited) : 0;
            if (roomSet.eliteEncounters != null)
            {
                allEliteEncounters.AddRange(roomSet.eliteEncounters);
                eliteEncounters.AddRange(roomSet.eliteEncounters.Skip(eliteVisited));
            }

            if (roomSet.events != null)
            {
                int eventsVisitedIdx = isCurrentAct ? Math.Max(0, roomSet.eventsVisited) : 0;
                for (int i = 0; i < roomSet.events.Count; i++)
                {
                    EventModel ev = roomSet.events[i];
                    if (ev == null) continue;

                    string title = EventQueueSimulator.GetSafeEventTitle(ev);
                    EventConfigData? cfg = EventPredictionHandler.GetEventData(ev.Id);
                    string? condText = cfg?.IsAllowedCondition;

                    EventQueueEntryStatus status;
                    string? missingReason = null;

                    if (isCurrentAct && i < eventsVisitedIdx)
                    {
                        status = visitedEventIds.Contains(ev.Id)
                            ? EventQueueEntryStatus.AlreadyVisited
                            : EventQueueEntryStatus.PassedInQueue;
                    }
                    else if (visitedEventIds.Contains(ev.Id))
                    {
                        status = EventQueueEntryStatus.AlreadyVisited;
                    }
                    else if (IsPermanentlyImpossibleInAct(ev, actIndex, ancient))
                    {
                        // Act制限・エンシェント制限によりこのActでは絶対に出現しないイベント
                        status = EventQueueEntryStatus.ImpossibleInAct;
                    }
                    else
                    {
                        bool allowed = true;
                        try
                        {
                            allowed = ev.IsAllowed(runState);
                        }
                        catch
                        {
                            allowed = true;
                        }

                        if (allowed)
                        {
                            status = EventQueueEntryStatus.Available;
                        }
                        else
                        {
                            status = EventQueueEntryStatus.SkippedByCondition;
                            missingReason = DiagnoseMissingCondition(ev, runState, ancient, condText);
                        }
                    }

                    fullEventQueue.Add(new ActEventQueueEntry
                    {
                        QueueOrder = i + 1,
                        EventModel = ev,
                        Title = title,
                        Status = status,
                        ConditionText = condText,
                        MissingReason = missingReason
                    });
                }
            }
        }

        SimulatedEventPreview? ancientPreview = null;
        if (ancient != null && player != null)
        {
            ancientPreview = EventQueueSimulator.SimulateEventPreview(player, ancient);
        }

        var eventSim = EventQueueSimulator.FromAct(runState, actModel, isCurrentAct, visitedEventIds);
        var upcomingEvents = eventSim?.PeekUpcomingEvents(12) ?? new List<EventModel>();

        return new ActForecastInfo
        {
            ActIndex = actIndex,
            ActModel = actModel,
            ActTitle = GetSafeActTitle(actModel, actIndex),
            Map = map,
            IsCurrentAct = isCurrentAct,
            IsPastAct = isPastAct,
            Ancient = ancient,
            AncientPreview = ancientPreview,
            Boss = boss,
            SecondBoss = secondBoss,
            NormalEncounters = normalEncounters,
            EliteEncounters = eliteEncounters,
            AllNormalEncounters = allNormalEncounters,
            NormalVisitedCount = normalVisited,
            AllEliteEncounters = allEliteEncounters,
            EliteVisitedCount = eliteVisited,
            UpcomingEvents = upcomingEvents,
            FullEventQueue = fullEventQueue
        };
    }

    /// <summary>
    /// Act 番号や決定済みのエンシェントによって、その Act では絶対に出現し得ないイベントを判定する。
    /// （ゲーム本体の EventModel.IsAllowed の Act/Ancient 制約に準拠）
    /// </summary>
    public static bool IsPermanentlyImpossibleInAct(EventModel ev, int actIndex, AncientEventModel? actAncient)
    {
        if (ev == null) return false;
        string id = ev.Id.Entry.ToUpperInvariant();

        // Act 1 のみ出現
        if (id == "THE_LEGENDS_WERE_TRUE" && actIndex != 0)
            return true;

        // Act 2 のみ出現
        if ((id == "MUSEUM_OF_TORTURE" ||
             id == "DOLL_ROOM" ||
             id == "STONE_OF_ALL_TIME" ||
             id == "WELCOME_TO_WONGOS") && actIndex != 1)
            return true;

        // Act 2 以降のみ出現（Act 1 では絶対に出ない）
        if ((id == "SYMBIOTE" ||
             id == "POTION_COURIER" ||
             id == "CRYSTAL_SPHERE" ||
             id == "FAKE_MERCHANT" ||
             id == "RANWID_THE_ELDER" ||
             id == "RELIC_TRADER") && actIndex < 1)
            return true;

        // Act 1・2 のみ出現（Act 3 では絶対に出ない）
        if ((id == "BRAIN_LEECH" ||
             id == "ROOM_FULL_OF_CHEESE" ||
             id == "TEA_MASTER") && actIndex >= 2)
            return true;

        // エンシェント確定時点で出現不可となるイベント
        if (actAncient != null)
        {
            string ancientId = actAncient.Id.Entry.ToUpperInvariant();
            if (id == "THERMAE_NONUPEIPE" && ancientId == "NONUPEIPE")
                return true;
            if (id == "SHRINE_OF_THE_WARLORD" && ancientId == "TANX")
                return true;
        }

        return false;
    }

    /// <summary>
    /// IsAllowed(runState) == false となったイベントについて、現在満たしていない具体的な項目を診断する。
    /// </summary>
    private static string DiagnoseMissingCondition(
        EventModel ev,
        IRunState runState,
        AncientEventModel? actAncient,
        string? configuredCondition)
    {
        var reasons = new List<string>();
        var players = runState.Players;
        string id = ev.Id.Entry;

        int minGold = players != null && players.Count > 0 ? players.Min(p => p.Gold) : 0;
        int minHp = players != null && players.Count > 0 ? players.Min(p => p.Creature.CurrentHp) : 0;
        int maxHpPercent = players != null && players.Count > 0
            ? players.Max(p => p.Creature.MaxHp > 0 ? (int)Math.Round(100.0 * p.Creature.CurrentHp / p.Creature.MaxHp) : 100)
            : 100;
        int minHpPercent = players != null && players.Count > 0
            ? players.Min(p => p.Creature.MaxHp > 0 ? (int)Math.Round(100.0 * p.Creature.CurrentHp / p.Creature.MaxHp) : 100)
            : 100;
        int minPotions = players != null && players.Count > 0 ? players.Min(p => p.Potions.Count()) : 0;
        int minTransformable = players != null && players.Count > 0
            ? players.Min(p => p.Deck?.Cards?.Count(c => c.IsTransformable) ?? 0)
            : 0;
        int minRemovable = players != null && players.Count > 0
            ? players.Min(p => p.Deck?.Cards?.Count(c => c.IsRemovable) ?? 0)
            : 0;
        int minRemovableBasic = players != null && players.Count > 0
            ? players.Min(p => p.Deck?.Cards?.Count(c => c.IsRemovable && c.Rarity == CardRarity.Basic) ?? 0)
            : 0;
        int minTradableRelics = players != null && players.Count > 0
            ? players.Min(p => p.Relics?.Count(r => r.IsTradable) ?? 0)
            : 0;
        bool anyHasPet = players != null && players.Any(p => p.HasEventPet());
        int totalFloor = runState.TotalFloor;

        void CheckGold(int required)
        {
            if (minGold < required)
                reasons.Add($"所持金不足: 現在{minGold}G / 必要{required}G以上");
        }
        void CheckMinHp(int required)
        {
            if (minHp < required)
                reasons.Add($"HP不足: 現在{minHp} / 必要{required}以上");
        }
        void CheckMaxHpPct(int maxAllowedPct)
        {
            if (maxHpPercent > maxAllowedPct)
                reasons.Add($"HP割合超過: 現在{maxHpPercent}% / 必要{maxAllowedPct}%以下");
        }
        void CheckFloor(int requiredMinFloor)
        {
            if (totalFloor < requiredMinFloor)
                reasons.Add($"階層不足: 現在{totalFloor}F / 必要{requiredMinFloor}F以上");
        }
        void CheckPotions(int required)
        {
            if (minPotions < required)
                reasons.Add($"ポーション不足: 現在{minPotions}個 / 必要{required}個以上");
        }

        switch (id)
        {
            case "CRYSTAL_SPHERE":
            case "WELCOME_TO_WONGOS":
                CheckGold(100);
                break;
            case "ENDLESS_CONVEYOR":
                CheckGold(120);
                break;
            case "LUMINOUS_CHOIR":
                CheckGold(149);
                if (players != null && players.Any(p => p.RelicGrabBag != null && !p.RelicGrabBag.HasAvailableRelics(runState)))
                    reasons.Add("レリック袋の残りなし");
                break;
            case "MORPHIC_GROVE":
                CheckGold(100);
                if (minTransformable < 2)
                    reasons.Add($"変化可能カード不足: 現在{minTransformable}枚 / 必要2枚以上");
                break;
            case "TEA_MASTER":
                CheckGold(150);
                break;
            case "WATERLOGGED_SCRIPTORIUM":
                CheckGold(55);
                break;
            case "WHISPERING_HOLLOW":
                CheckGold(44);
                break;
            case "ZEN_WEAVER":
                CheckGold(125);
                break;
            case "COLOSSAL_FLOWER":
                CheckMinHp(19);
                break;
            case "ROUND_TEA_PARTY":
                CheckMinHp(12);
                break;
            case "THE_LEGENDS_WERE_TRUE":
                CheckMinHp(10);
                break;
            case "TRASH_HEAP":
                CheckMinHp(6);
                break;
            case "UNREST_SITE":
                CheckMaxHpPct(70);
                break;
            case "THERMAE_NONUPEIPE":
                CheckGold(176);
                CheckMaxHpPct(75);
                if (actAncient != null && string.Equals(actAncient.Id.Entry, "NONUPEIPE", StringComparison.OrdinalIgnoreCase))
                    reasons.Add("Actのエンシェントがノヌペイプのため不可");
                break;
            case "SHRINE_OF_THE_WARLORD":
                if (actAncient != null && string.Equals(actAncient.Id.Entry, "TANX", StringComparison.OrdinalIgnoreCase))
                    reasons.Add("Actのエンシェントがタンクスのため不可");
                break;
            case "PUNCH_OFF":
                CheckFloor(6);
                break;
            case "SLIPPERY_BRIDGE":
                CheckFloor(7);
                if (minRemovable < 1)
                    reasons.Add("削除可能カードなし");
                break;
            case "THE_FUTURE_OF_POTIONS":
                CheckPotions(2);
                break;
            case "STONE_OF_ALL_TIME":
                CheckPotions(1);
                break;
            case "RANWID_THE_ELDER":
                CheckGold(100);
                CheckPotions(1);
                if (minTradableRelics < 1)
                    reasons.Add("交換可能レリックなし");
                break;
            case "RELIC_TRADER":
                if (minTradableRelics < 5)
                    reasons.Add($"交換可能レリック不足: 現在{minTradableRelics}個 / 必要5個以上");
                break;
            case "WOOD_CARVINGS":
                if (minRemovableBasic < 1)
                    reasons.Add("削除可能な基本カードなし");
                break;
            case "BYRDONIS_NEST":
                if (anyHasPet)
                    reasons.Add("イベントペット所持中");
                break;
            case "WUPPY_IN_TROUBLE":
                if (anyHasPet)
                    reasons.Add("イベントペット所持中");
                if (minHpPercent <= 5)
                    reasons.Add($"HP割合不足: 現在{minHpPercent}% / 必要6%以上");
                break;
            case "FIELD_OF_MAN_SIZED_HOLES":
                reasons.Add("PerfectFit付与可能なカードなし");
                break;
            case "SPIRALING_WHIRLPOOL":
                reasons.Add("Spiral付与可能なカードなし");
                break;
            case "COLORFUL_PHILOSOPHERS":
                reasons.Add("他キャラカードプールのアンロック不足");
                break;
        }

        if (reasons.Count > 0)
        {
            return string.Join(" / ", reasons);
        }

        if (!string.IsNullOrWhiteSpace(configuredCondition))
        {
            return configuredCondition;
        }

        return "現在のラン条件を満たしていない";
    }
}
