using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using RewardPredictorMod.Core.Events;

namespace RewardPredictorMod;

public sealed class SimulatedEventOptionInfo
{
    public required string TextKey { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public string? RelicName { get; init; }
    public RelicModel? Relic { get; init; }
    public bool IsLocked { get; init; }
}

public sealed class SimulatedEventPreview
{
    public required EventModel EventModel { get; init; }
    public EventModel? InitializedMutableEvent { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<SimulatedEventOptionInfo> Options { get; init; } = Array.Empty<SimulatedEventOptionInfo>();
    public Rng? PostInitEventRng { get; init; }
}

public class EventQueueSimulator
{
    private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly PropertyInfo? EventOwnerProp = typeof(EventModel).GetProperty("Owner", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    private static readonly PropertyInfo? EventRngProp = typeof(EventModel).GetProperty("Rng", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    private static readonly MethodInfo? GenerateInitialOptionsWrapperMethod = typeof(EventModel).GetMethod("GenerateInitialOptionsWrapper", NonPublicInstance);
    private static readonly FieldInfo? ActRoomsField = AccessTools.Field(typeof(ActModel), "_rooms");
    private static readonly PropertyInfo? RarityOddsCurrentValueProp = AccessTools.Property(typeof(CardRarityOdds), nameof(CardRarityOdds.CurrentValue));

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
        return FromAct(runState, runState.Act, isCurrentAct: true);
    }

    public static EventQueueSimulator? FromAct(IRunState? runState, ActModel? actModel, bool isCurrentAct, HashSet<ModelId>? inheritedVisitedIds = null)
    {
        if (runState == null || actModel == null) return null;
        if (ActRoomsField?.GetValue(actModel) is not RoomSet roomSet) return null;

        HashSet<ModelId> visitedIds;
        if (inheritedVisitedIds != null)
        {
            visitedIds = new HashSet<ModelId>(inheritedVisitedIds);
        }
        else
        {
            visitedIds = GetVisitedEventIds(runState);
        }

        AncientEventModel? ancient = null;
        try
        {
            if (roomSet.HasAncient) ancient = roomSet.Ancient;
        }
        catch { }

        int startIndex = isCurrentAct ? roomSet.eventsVisited : 0;

        return new EventQueueSimulator(
            runState,
            roomSet.events.ToList(),
            startIndex,
            visitedIds,
            ancient
        );
    }

    public static HashSet<ModelId> GetVisitedEventIds(IRunState? runState)
    {
        if (runState == null) return new HashSet<ModelId>();
        if (runState is RunState concrete && concrete.VisitedEventIds != null)
        {
            return new HashSet<ModelId>(concrete.VisitedEventIds);
        }

        var visitedProp = AccessTools.Property(runState.GetType(), "VisitedEventIds");
        return (visitedProp?.GetValue(runState) as IEnumerable<ModelId>)?.ToHashSet()
               ?? new HashSet<ModelId>();
    }

    public AncientEventModel? Ancient => _ancient;

    public HashSet<ModelId> GetSimulatedVisitedIdsCopy() => new HashSet<ModelId>(_simulatedVisitedIds);

    public string? GetAncientName()
    {
        if (_ancient == null) return null;
        return GetSafeEventTitle(_ancient);
    }

    public List<EventModel> PeekUpcomingEvents(int maxCount = 12)
    {
        var copy = new EventQueueSimulator(
            _runState,
            new List<EventModel>(_events),
            _eventsVisited,
            new HashSet<ModelId>(_simulatedVisitedIds),
            _ancient
        );

        var list = new List<EventModel>();
        int limit = Math.Min(maxCount, _events.Count);
        for (int i = 0; i < limit; i++)
        {
            EventModel? ev = copy.PullNextSimulatedEvent();
            if (ev == null) break;
            if (list.Any(existing => existing.Id.Equals(ev.Id))) break;
            list.Add(ev);
        }
        return list;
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
        return UiFormatHelper.CleanRichText(input);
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

    /// <summary>
    /// 進行中の可変イベントインスタンス（EventRoom.LocalMutableEvent）から、
    /// ToMutable() を呼ばずに現在の選択肢と展開済み DynamicVars をそのまま読み取る。
    /// </summary>
    public static SimulatedEventPreview FromLiveEvent(EventModel liveEvent)
    {
        string title = GetSafeEventTitle(liveEvent);
        var optionInfos = new List<SimulatedEventOptionInfo>();
        try
        {
            IReadOnlyList<EventOption>? opts = liveEvent.CurrentOptions;
            if (opts != null && opts.Count > 0)
            {
                foreach (EventOption opt in opts)
                {
                    if (opt == null) continue;
                    string? relicName = null;
                    if (opt.Relic != null)
                    {
                        try { relicName = CleanRichText(opt.Relic.Title.GetFormattedText()); }
                        catch { relicName = opt.Relic.Id.Entry; }
                    }

                    string optTitle = string.Empty;
                    try
                    {
                        if (opt.Title != null)
                        {
                            liveEvent.DynamicVars.AddTo(opt.Title);
                            opt.Relic?.DynamicVars?.AddTo(opt.Title);
                            optTitle = CleanRichText(opt.Title.GetFormattedText());
                        }
                    }
                    catch
                    {
                        optTitle = FormatLocStringFallback(opt.Title, liveEvent.DynamicVars, opt.Relic?.DynamicVars);
                    }

                    string optDesc = string.Empty;
                    try
                    {
                        if (opt.Description != null)
                        {
                            liveEvent.DynamicVars.AddTo(opt.Description);
                            opt.Relic?.DynamicVars?.AddTo(opt.Description);
                            optDesc = CleanRichText(opt.Description.GetFormattedText());
                        }
                    }
                    catch
                    {
                        optDesc = FormatLocStringFallback(opt.Description, liveEvent.DynamicVars, opt.Relic?.DynamicVars);
                        if (string.IsNullOrWhiteSpace(optDesc) && opt.Relic != null)
                        {
                            try { optDesc = CleanRichText(opt.Relic.DynamicDescription.GetFormattedText()); }
                            catch { }
                        }
                    }

                    if (string.IsNullOrWhiteSpace(optTitle) && !string.IsNullOrWhiteSpace(relicName))
                    {
                        optTitle = relicName;
                    }

                    optionInfos.Add(new SimulatedEventOptionInfo
                    {
                        TextKey = opt.TextKey ?? string.Empty,
                        Title = optTitle,
                        Description = optDesc,
                        RelicName = relicName,
                        Relic = opt.Relic,
                        IsLocked = opt.IsLocked
                    });
                }
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[EventSim] FromLiveEvent 例外 ({liveEvent.Id.Entry}): {ex.Message}");
        }

        if (optionInfos.Count == 0)
        {
            optionInfos.AddRange(GetFallbackOptionInfos(liveEvent, liveEvent.DynamicVars));
        }

        Rng? liveRng = liveEvent.Rng != null ? new Rng(liveEvent.Rng.ToSerializable()) : null;
        return new SimulatedEventPreview
        {
            EventModel = liveEvent,
            InitializedMutableEvent = liveEvent,
            Title = title,
            Options = optionInfos,
            PostInitEventRng = liveRng
        };
    }

    /// <summary>
    /// EventModel / AncientEventModel を副作用なしで複製・初期化し、
    /// DynamicVars を完全展開した選択肢一覧と初期化後 RNG を取得する。
    /// </summary>
    public static SimulatedEventPreview SimulateEventPreview(Player? player, EventModel canonicalEvent)
    {
        string title = GetSafeEventTitle(canonicalEvent);
        if (player?.RunState == null)
        {
            return new SimulatedEventPreview
            {
                EventModel = canonicalEvent,
                Title = title,
                Options = GetFallbackOptionInfos(canonicalEvent, null)
            };
        }

        IRunState runState = player.RunState;
        SerializablePlayerRngSet? savedPlayerRng = null;
        SerializableRunRngSet? savedRunRng = null;
        SerializableRelicGrabBag? savedPlayerBag = null;
        SerializableRelicGrabBag? savedSharedBag = null;
        float savedRarityOdds = player.PlayerOdds?.CardRarity?.CurrentValue ?? 0f;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            // 万一イベントの CalculateVars / GenerateInitialOptions が共有 RNG やレリック袋を参照しても
            // 実ゲーム状態に一切影響を与えないようスナップショットを退避
            savedPlayerRng = player.PlayerRng?.ToSerializable();
            savedRunRng = runState.Rng?.ToSerializable();
            savedPlayerBag = player.RelicGrabBag?.ToSerializable();
            savedSharedBag = runState.SharedRelicGrabBag?.ToSerializable();

            EventModel mutable = canonicalEvent.ToMutable();
            EventOwnerProp?.SetValue(mutable, player);

            ulong seed = CreateEventSeed(player, mutable);
            EventRngProp?.SetValue(mutable, new Rng(seed));

            try
            {
                mutable.CalculateVars();
            }
            catch (Exception ex)
            {
                ModLogger.Warn($"[EventSim] CalculateVars 例外 ({canonicalEvent.Id.Entry}): {ex.Message}");
            }

            var optionInfos = new List<SimulatedEventOptionInfo>();
            try
            {
                if (GenerateInitialOptionsWrapperMethod?.Invoke(mutable, null) is IReadOnlyList<EventOption> generatedOptions &&
                    generatedOptions.Count > 0)
                {
                    foreach (EventOption opt in generatedOptions)
                    {
                        if (opt == null) continue;

                        string? relicName = null;
                        if (opt.Relic != null)
                        {
                            try
                            {
                                relicName = CleanRichText(opt.Relic.Title.GetFormattedText());
                            }
                            catch
                            {
                                relicName = opt.Relic.Id.Entry;
                            }
                        }

                        string optTitle = string.Empty;
                        try
                        {
                            if (opt.Title != null)
                            {
                                mutable.DynamicVars.AddTo(opt.Title);
                                opt.Relic?.DynamicVars?.AddTo(opt.Title);
                                optTitle = CleanRichText(opt.Title.GetFormattedText());
                            }
                        }
                        catch
                        {
                            optTitle = FormatLocStringFallback(opt.Title, mutable.DynamicVars, opt.Relic?.DynamicVars);
                        }

                        string optDesc = string.Empty;
                        try
                        {
                            if (opt.Description != null)
                            {
                                mutable.DynamicVars.AddTo(opt.Description);
                                opt.Relic?.DynamicVars?.AddTo(opt.Description);
                                optDesc = CleanRichText(opt.Description.GetFormattedText());
                            }
                        }
                        catch
                        {
                            optDesc = FormatLocStringFallback(opt.Description, mutable.DynamicVars, opt.Relic?.DynamicVars);
                            if (string.IsNullOrWhiteSpace(optDesc) && opt.Relic != null)
                            {
                                try
                                {
                                    optDesc = CleanRichText(opt.Relic.DynamicDescription.GetFormattedText());
                                }
                                catch { }
                            }
                        }

                        if (string.IsNullOrWhiteSpace(optTitle) && !string.IsNullOrWhiteSpace(relicName))
                        {
                            optTitle = relicName;
                        }

                        optionInfos.Add(new SimulatedEventOptionInfo
                        {
                            TextKey = opt.TextKey ?? string.Empty,
                            Title = optTitle,
                            Description = optDesc,
                            RelicName = relicName,
                            Relic = opt.Relic,
                            IsLocked = opt.IsLocked
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                ModLogger.Warn($"[EventSim] GenerateInitialOptionsWrapper 例外 ({canonicalEvent.Id.Entry}): {ex.Message}");
            }

            if (optionInfos.Count == 0)
            {
                optionInfos.AddRange(GetFallbackOptionInfos(mutable, mutable.DynamicVars));
            }

            Rng? postInitRng = mutable.Rng != null ? new Rng(mutable.Rng.ToSerializable()) : null;

            return new SimulatedEventPreview
            {
                EventModel = canonicalEvent,
                InitializedMutableEvent = mutable,
                Title = title,
                Options = optionInfos,
                PostInitEventRng = postInitRng
            };
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[EventSim] イベント事前シミュレート失敗 ({canonicalEvent.Id.Entry}): {ex.Message}");
            return new SimulatedEventPreview
            {
                EventModel = canonicalEvent,
                Title = title,
                Options = GetFallbackOptionInfos(canonicalEvent, null)
            };
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            try
            {
                if (savedPlayerRng != null) player.PlayerRng?.LoadFromSerializable(savedPlayerRng);
                if (savedRunRng != null) runState.Rng?.LoadFromSerializable(savedRunRng);
                if (savedPlayerBag != null) player.RelicGrabBag?.LoadFromSerializable(savedPlayerBag);
                if (savedSharedBag != null) runState.SharedRelicGrabBag?.LoadFromSerializable(savedSharedBag);
                if (player.PlayerOdds?.CardRarity != null)
                {
                    RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, savedRarityOdds);
                }
            }
            catch (Exception restoreEx)
            {
                ModLogger.Error($"[EventSim] 状態復元に失敗: {restoreEx}");
            }
        }
    }

    /// <summary>
    /// 選択肢ごとのカード変化・カード報酬・アップグレード予測文字列を生成する。
    /// </summary>
    public static List<string> PredictOptionCardOutcomes(
        Player player,
        SimulatedEventPreview preview,
        EventOptionConfig? optionConfig,
        Rng currentRewardRng,
        float currentRarityOdds)
    {
        var lines = new List<string>();
        if (optionConfig?.RngActions == null || optionConfig.RngActions.Count == 0)
        {
            return lines;
        }

        Rng? clonedEventRng = preview.PostInitEventRng != null
            ? new Rng(preview.PostInitEventRng.ToSerializable())
            : null;
        Rng clonedRewardRng = new Rng(currentRewardRng.ToSerializable());
        Rng? clonedTransformRng = player.PlayerRng?.Transformations != null
            ? new Rng(player.PlayerRng.Transformations.ToSerializable())
            : null;

        float originalRarityOdds = player.PlayerOdds?.CardRarity?.CurrentValue ?? currentRarityOdds;
        float workingRarityOdds = currentRarityOdds;

        try
        {
            foreach (EventActionConfig action in optionConfig.RngActions)
            {
                EventActionType actionType = EventActionParser.Parse(action.Type);
                int count = Math.Max(1, action.Count ?? 1);

                if (actionType == EventActionType.TransformSelectedCards)
                {
                    Rng? rngToUse = string.Equals(action.RngTarget, "event_rng", StringComparison.OrdinalIgnoreCase)
                        ? clonedEventRng
                        : (clonedTransformRng ?? clonedEventRng);

                    if (rngToUse != null)
                    {
                        string transformPrediction = SimulateTransformOutcome(player, rngToUse, count);
                        if (!string.IsNullOrEmpty(transformPrediction))
                        {
                            lines.Add($"カード変化予測: {transformPrediction}");
                        }
                    }
                }
                else if (actionType == EventActionType.CreateCardReward || actionType == EventActionType.CreateCardForReward)
                {
                    string poolName = action.Pool?.ToString() ?? "character";
                    int cardCount = Math.Max(1, action.Count ?? 3);
                    string rewardPrediction = SimulateEventCardReward(player, clonedRewardRng, ref workingRarityOdds, poolName, cardCount);
                    if (!string.IsNullOrEmpty(rewardPrediction))
                    {
                        string poolLabel = poolName.Equals("colorless", StringComparison.OrdinalIgnoreCase) ? "無色カード報酬" : "カード報酬";
                        lines.Add($"{poolLabel}予測: {rewardPrediction}");
                    }
                }
                else if (actionType == EventActionType.CreateCardRewardByRarity)
                {
                    var rarities = action.Rarities ?? new List<string> { "Common", "Uncommon", "Rare" };
                    int perRarity = Math.Max(1, action.CountPerRarity ?? 3);
                    foreach (string rarityName in rarities)
                    {
                        if (Enum.TryParse<CardRarity>(rarityName, ignoreCase: true, out CardRarity rarity))
                        {
                            string rarityCards = SimulateEventCardRewardByRarity(player, clonedRewardRng, rarity, perRarity);
                            if (!string.IsNullOrEmpty(rarityCards))
                            {
                                lines.Add($"カード報酬({rarityName})予測: {rarityCards}");
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[EventSim] オプション結果予測エラー ({preview.EventModel.Id.Entry}): {ex.Message}");
        }
        finally
        {
            if (player.PlayerOdds?.CardRarity != null)
            {
                RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, originalRarityOdds);
            }
        }

        return lines;
    }

    private static string SimulateTransformOutcome(Player player, Rng baseRng, int count)
    {
        var deckCards = player.Deck?.Cards?.Where(c => c != null && c.IsTransformable).ToList();
        if (deckCards == null || deckCards.Count == 0)
        {
            return string.Empty;
        }

        // 基本カード（ストライク系・防御系）を代表サンプルとして変化先を算出
        CardModel sampleA = deckCards.FirstOrDefault(c => c.Rarity == CardRarity.Basic && c.Type == CardType.Attack) ?? deckCards[0];
        CardModel? sampleB = deckCards.FirstOrDefault(c => c.Rarity == CardRarity.Basic && c.Type == CardType.Skill && !c.Id.Equals(sampleA.Id));

        string seqA = RollTransformSequence(sampleA, new Rng(baseRng.ToSerializable()), count);
        if (sampleB != null)
        {
            string seqB = RollTransformSequence(sampleB, new Rng(baseRng.ToSerializable()), count);
            if (!string.Equals(seqA, seqB, StringComparison.Ordinal))
            {
                return $"{sampleA.Title}等→{seqA} / {sampleB.Title}等→{seqB}";
            }
        }

        // 先頭サンプルで RNG を count 回進める（同一オプション内に後続アクションがある場合のため）
        for (int i = 0; i < count; i++)
        {
            var opts = CardFactory.GetDefaultTransformationOptions(sampleA, isInCombat: false)?.ToList();
            if (opts != null && opts.Count > 0)
            {
                baseRng.NextItem(opts);
            }
        }

        return seqA;
    }

    private static string RollTransformSequence(CardModel sampleCard, Rng rng, int count)
    {
        var names = new List<string>();
        var opts = CardFactory.GetDefaultTransformationOptions(sampleCard, isInCombat: false)?.ToList();
        if (opts == null || opts.Count == 0) return string.Empty;

        for (int i = 0; i < count; i++)
        {
            CardModel? picked = rng.NextItem(opts);
            if (picked != null)
            {
                names.Add(picked.Title);
            }
        }
        return string.Join(" / ", names);
    }

    private static string SimulateEventCardReward(Player player, Rng rewardRng, ref float rarityOdds, string poolName, int cardCount)
    {
        if (player.PlayerOdds?.CardRarity != null)
        {
            RarityOddsCurrentValueProp?.SetValue(player.PlayerOdds.CardRarity, rarityOdds);
        }

        bool isColorless = poolName.Equals("colorless", StringComparison.OrdinalIgnoreCase);
        CardPoolModel pool = isColorless
            ? ModelDb.CardPool<ColorlessCardPool>()
            : player.Character.CardPool;

        CardCreationOptions options = CardCreationOptions
            .ForNonCombatWithDefaultOdds(new[] { pool }, null)
            .WithFlags(isColorless
                ? (CardCreationFlags.NoRarityModification | CardCreationFlags.NoModifyHooks)
                : CardCreationFlags.NoModifyHooks)
            .WithRngOverride(rewardRng);

        var results = CardFactory.CreateForReward(player, cardCount, options);
        var cardObjs = ExtractCardObjects(results);

        if (player.PlayerOdds?.CardRarity != null)
        {
            rarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
        }

        return CombatSimulator.FormatCards(cardObjs);
    }

    private static string SimulateEventCardRewardByRarity(Player player, Rng rewardRng, CardRarity rarity, int cardCount)
    {
        CardCreationOptions options = CardCreationOptions
            .ForNonCombatWithDefaultOdds(new[] { player.Character.CardPool }, c => c.Rarity == rarity)
            .WithFlags(CardCreationFlags.NoRarityModification | CardCreationFlags.NoModifyHooks)
            .WithRngOverride(rewardRng);

        var results = CardFactory.CreateForReward(player, cardCount, options);
        var cardObjs = ExtractCardObjects(results);
        return CombatSimulator.FormatCards(cardObjs);
    }

    private static List<object> ExtractCardObjects(IEnumerable<CardCreationResult>? results)
    {
        var cards = new List<object>();
        if (results == null) return cards;

        foreach (var res in results)
        {
            if (res == null) continue;
            var cardProp = res.GetType().GetProperty("Card") ?? res.GetType().GetProperty("card");
            object? cardObj = cardProp != null ? cardProp.GetValue(res) : res;
            if (cardObj != null) cards.Add(cardObj);
        }
        return cards;
    }

    private static string FormatLocStringFallback(LocString? locStr, DynamicVarSet? eventVars, DynamicVarSet? relicVars)
    {
        if (locStr == null) return string.Empty;
        string raw;
        try
        {
            raw = locStr.GetRawText();
        }
        catch
        {
            return string.Empty;
        }

        if (string.IsNullOrEmpty(raw)) return string.Empty;

        string replaced = Regex.Replace(raw, @"\{([A-Za-z0-9_]+)(?::[^}]*)?\}", match =>
        {
            string varName = match.Groups[1].Value;
            if (TryFormatDynamicVar(eventVars, varName, out string val)) return val;
            if (TryFormatDynamicVar(relicVars, varName, out val)) return val;
            return match.Value;
        });

        return CleanRichText(replaced);
    }

    private static bool TryFormatDynamicVar(DynamicVarSet? vars, string varName, out string formatted)
    {
        formatted = string.Empty;
        if (vars == null) return false;

        try
        {
            if (vars.TryGetValue(varName, out DynamicVar? dynVar) && dynVar != null)
            {
                if (dynVar is StringVar sv && !string.IsNullOrEmpty(sv.StringValue))
                {
                    formatted = sv.StringValue;
                    return true;
                }
                formatted = dynVar.IntValue.ToString();
                return true;
            }
        }
        catch { }

        return false;
    }

    private static ulong CreateEventSeed(Player player, EventModel ev)
    {
        ulong baseSeed = player.RunState.Rng.Seed;
        ulong slotOffset = ev.IsShared ? 0UL : (ulong)player.RunState.GetPlayerSlotIndex(player);
        ulong idHash = StringHelper.GetDeterministicHashCode(ev.Id.Entry);
        return baseSeed + slotOffset + idHash;
    }

    private static List<SimulatedEventOptionInfo> GetFallbackOptionInfos(EventModel ev, DynamicVarSet? dynamicVars)
    {
        var results = new List<SimulatedEventOptionInfo>();
        try
        {
            string locTable = ev.LocTable;
            string entryPrefix = ev.Id.Entry + ".pages.INITIAL.options.";
            var table = LocManager.Instance.GetTable(locTable);
            if (table != null)
            {
                var descKeys = table.Keys
                    .Where(k => k.StartsWith(entryPrefix, StringComparison.Ordinal) && k.EndsWith(".description", StringComparison.Ordinal))
                    .OrderBy(k => k, StringComparer.Ordinal);

                foreach (string descKey in descKeys)
                {
                    string optionPrefix = descKey[..^".description".Length];
                    string titleKey = optionPrefix + ".title";

                    string optTitle = ResolveLocStringWithVars(locTable, titleKey, dynamicVars);
                    string optDesc = ResolveLocStringWithVars(locTable, descKey, dynamicVars);

                    if (!string.IsNullOrEmpty(optTitle) || !string.IsNullOrEmpty(optDesc))
                    {
                        results.Add(new SimulatedEventOptionInfo
                        {
                            TextKey = optionPrefix,
                            Title = optTitle,
                            Description = optDesc
                        });
                    }
                }
            }
        }
        catch { }

        return results;
    }

    private static string ResolveLocStringWithVars(string locTable, string key, DynamicVarSet? dynamicVars)
    {
        try
        {
            LocString? locStr = LocString.GetIfExists(locTable, key);
            if (locStr == null) return string.Empty;

            if (dynamicVars != null)
            {
                dynamicVars.AddTo(locStr);
                try
                {
                    return CleanRichText(locStr.GetFormattedText());
                }
                catch { }
            }

            return CleanRichText(locStr.GetRawText());
        }
        catch
        {
            return string.Empty;
        }
    }

    public static List<string> GetEventOptionDescriptions(EventModel ev, Player? player = null)
    {
        var preview = SimulateEventPreview(player, ev);
        return preview.Options
            .Select(o => string.IsNullOrWhiteSpace(o.Title) ? o.Description : $"{o.Title}: {o.Description}")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
    }
}
