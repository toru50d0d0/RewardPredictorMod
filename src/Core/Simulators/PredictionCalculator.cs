#pragma warning disable CS8603 // ゲーム側アセンブリの型定義に起因する戻り値のnull許容警告を抑制
// -----------------------------------------------------------------------------
// [PredictionCalculator.cs]
// こちら側で十分なnullチェックおよびセーフティブロックを実装しているため、
// 外部アセンブリの定義に起因するCS8603警告をここで一括して無効化しています。
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RewardPredictorMod.Core.Events;

namespace RewardPredictorMod;

public sealed class CrossActCarryState
{
    public required Rng RewardRng { get; set; }
    public required float PotionOdds { get; set; }
    public required float RarityOdds { get; set; }
    public required TreasureSimulator? TreasureSim { get; set; }
    public required UnknownRoomSimulator? UnknownSim { get; set; }
    public required RelicGrabBag? PlayerRelicBag { get; set; }
    public required HashSet<ModelId> VisitedEventIds { get; set; }
    public required SimulatedRelicContext RelicCtx { get; set; }
    public List<int> UnplannedPrecedingActs { get; } = new();
}

public sealed class RoutePotionDropEntry
{
    public int CombatNumber { get; init; }
    public int? FloorNumber { get; init; }
    public required string RoomLabel { get; init; }
    public PotionModel? Potion { get; init; }
    public bool IsPostRouteProjection { get; init; }
}

public sealed record ImmediateNextCombatPrediction(
    RoomType RoomType,
    CombatSimResult SimResult,
    bool FromPlannedRoute,
    int TargetFloor,
    string EncounterName
);

public sealed record ActPredictionResult(
    string CenterRouteText,
    string RightQueueText,
    ActQueueDisplayData QueueDisplay,
    IReadOnlyList<PlannedEventChoiceGroup> PlannedEventChoices,
    IReadOnlyList<DetailedCenterBlock> CenterBlocks
);

public static class PredictionCalculator
{
    public static void PrunePassedNodes(IRunState? runState, List<MapPoint> plannedRoute)
    {
        if (runState?.CurrentMapPoint == null || runState.Map == null || plannedRoute.Count == 0) return;

        int currentRow = runState.CurrentMapPoint.coord.row;
        plannedRoute.RemoveAll(pt => pt.coord.row <= currentRow && !pt.coord.Equals(runState.Map.BossMapPoint.coord));
    }

    public static ActPredictionResult BuildActPrediction(
        Player player,
        bool assumePendingTreasure,
        string triggerSource,
        int targetActIndex,
        Func<int, List<MapPoint>> getRouteForAct,
        string? assumedNeowRelic = null)
    {
        IRunState runState = player.RunState;
        int currentActIndex = runState.CurrentActIndex;

        var carry = CreateInitialCarryState(player, assumePendingTreasure);

        // 現在Actから対象Actの手前まで、設定済みルートに沿ってRNG・イベント履歴をAct跨ぎで引き継ぐ
        if (targetActIndex > currentActIndex)
        {
            for (int actIdx = currentActIndex; actIdx < targetActIndex; actIdx++)
            {
                List<MapPoint> prevRoute = getRouteForAct(actIdx);
                if (prevRoute.Count == 0)
                {
                    carry.UnplannedPrecedingActs.Add(actIdx + 1);
                    continue;
                }

                SimulateActRouteSilently(player, actIdx, prevRoute, carry);
            }
        }

        ActForecastInfo? forecast = ActForecastService.BuildForecast(player, targetActIndex, carry.VisitedEventIds);
        if (forecast == null)
        {
            string msg = $"Act {targetActIndex + 1} の情報を取得できませんでした。";
            string escMsg = UiFormatHelper.EscapeBbCode(msg);
            return new ActPredictionResult(
                escMsg,
                msg,
                new ActQueueDisplayData { HeaderText = msg },
                Array.Empty<PlannedEventChoiceGroup>(),
                new[] { new DetailedCenterBlock(escMsg) });
        }

        // Act開始時点の引き継ぎ状態を退避（ルート未指定時のポーションキュー基準にも利用）
        float startPotionOdds = carry.PotionOdds;
        var routePotionDrops = new List<RoutePotionDropEntry>();
        var plannedEventChoices = new List<PlannedEventChoiceGroup>();
        int routeCombatCount = 0;

        string rawCenterText = BuildCenterPredictionText(
            player,
            forecast,
            carry,
            assumePendingTreasure,
            triggerSource,
            targetActIndex,
            getRouteForAct,
            routePotionDrops,
            plannedEventChoices,
            out routeCombatCount);

        var (cleanCenterText, centerBlocks) = SplitCenterBlocks(rawCenterText, plannedEventChoices);

        string potionQueueBbCode = BuildPotionQueueBbCode(
            player,
            forecast,
            startPotionOdds,
            carry,
            getRouteForAct(targetActIndex).Count > 0,
            routeCombatCount,
            routePotionDrops);

        var (shopCurrentBb, shopFutureBb, shopFutureCount) = BuildShopQueueBbCode(player);

        ActQueueDisplayData queueDisplay = BuildRightQueueDisplayData(
            forecast,
            potionQueueBbCode,
            shopCurrentBb,
            shopFutureBb,
            shopFutureCount);
        string rightQueueText = BuildPlainQueueSummary(queueDisplay);

        return new ActPredictionResult(cleanCenterText, rightQueueText, queueDisplay, plannedEventChoices, centerBlocks);
    }

    private const string InlineBlockStartTag = "<<RPM_INLINE_START:";
    private const string InlineBlockEndTag = "<<RPM_INLINE_END>>";

    private static (string CleanText, List<DetailedCenterBlock> Blocks) SplitCenterBlocks(
        string rawText,
        List<PlannedEventChoiceGroup> choiceGroups)
    {
        var blocks = new List<DetailedCenterBlock>();
        var cleanSb = new StringBuilder(rawText.Length);

        int cursor = 0;
        while (cursor < rawText.Length)
        {
            int startIdx = rawText.IndexOf(InlineBlockStartTag, cursor, StringComparison.Ordinal);
            if (startIdx < 0)
            {
                string tail = rawText[cursor..].Trim('\r', '\n');
                if (!string.IsNullOrEmpty(tail))
                {
                    blocks.Add(new DetailedCenterBlock(tail));
                    cleanSb.AppendLine(tail);
                }
                break;
            }

            if (startIdx > cursor)
            {
                string before = rawText[cursor..startIdx].Trim('\r', '\n');
                if (!string.IsNullOrEmpty(before))
                {
                    blocks.Add(new DetailedCenterBlock(before));
                    cleanSb.AppendLine(before);
                    cleanSb.AppendLine();
                }
            }

            int tagEnd = rawText.IndexOf(">>", startIdx, StringComparison.Ordinal);
            int endIdx = rawText.IndexOf(InlineBlockEndTag, startIdx, StringComparison.Ordinal);
            if (tagEnd < 0 || endIdx < 0 || endIdx < tagEnd)
            {
                string fallback = rawText[cursor..].Trim('\r', '\n');
                if (!string.IsNullOrEmpty(fallback))
                {
                    blocks.Add(new DetailedCenterBlock(fallback));
                    cleanSb.AppendLine(fallback);
                }
                break;
            }

            string idxStr = rawText.Substring(startIdx + InlineBlockStartTag.Length, tagEnd - (startIdx + InlineBlockStartTag.Length));
            int groupIdx = int.TryParse(idxStr, out int parsed) ? parsed : -1;
            PlannedEventChoiceGroup? grp = (groupIdx >= 0 && groupIdx < choiceGroups.Count) ? choiceGroups[groupIdx] : null;

            string body = rawText.Substring(tagEnd + 2, endIdx - (tagEnd + 2)).Trim('\r', '\n');
            if (!string.IsNullOrEmpty(body) || grp != null)
            {
                blocks.Add(new DetailedCenterBlock(body, grp));
                if (!string.IsNullOrEmpty(body))
                {
                    cleanSb.AppendLine(body);
                    cleanSb.AppendLine();
                }
            }

            cursor = endIdx + InlineBlockEndTag.Length;
        }

        if (blocks.Count == 0 && !string.IsNullOrWhiteSpace(rawText))
        {
            blocks.Add(new DetailedCenterBlock(rawText));
        }

        return (cleanSb.ToString().TrimEnd(), blocks);
    }

    public static CrossActCarryState CreateCarryForBranch(Player player, bool assumePendingTreasure)
    {
        return CreateInitialCarryState(player, assumePendingTreasure);
    }

    /// <summary>
    /// 詳細GUIで現在Actのルートが指定されていればその次の戦闘（通常／エリート／ボスを自動判別）を、
    /// ルート未指定なら次の通常戦を 1 戦分だけ正確にシミュレーションする。
    /// </summary>
    public static ImmediateNextCombatPrediction PredictImmediateNextCombat(Player player, bool assumePendingTreasure)
    {
        IRunState runState = player.RunState;
        int currentAct = runState.CurrentActIndex;
        var carry = CreateInitialCarryState(player, assumePendingTreasure);
        List<MapPoint> plannedRoute = PredictionState.GetPlannedRouteMutable(currentAct);
        ActForecastInfo? forecast = ActForecastService.BuildForecast(player, currentAct);

        // 現在Actでエンシェント未取得なら、詳細GUIで選択中のエンシェントレリック取得を仮定してRNGを進める
        if (PredictionState.IsAncientPendingForAct(runState, currentAct) && forecast?.AncientPreview?.Options.Count > 0)
        {
            int idx = Math.Clamp(PredictionState.GetSelectedAncientIndex(currentAct), 0, forecast.AncientPreview.Options.Count - 1);
            RelicModel? chosenRelic = forecast.AncientPreview.Options[idx].Relic;
            if (chosenRelic != null)
            {
                AncientRelicPredictor.AdvanceCarryStateForAssumedRelic(player, chosenRelic, carry);
            }
        }

        if (plannedRoute != null && plannedRoute.Count > 0)
        {
            int normalIdx = 0;
            int eliteIdx = 0;
            int baseFloor = runState.ActFloor;

            for (int i = 0; i < plannedRoute.Count; i++)
            {
                MapPoint pt = plannedRoute[i];
                RoomType resolved = ResolveRoomType(pt, i > 0 ? plannedRoute[i - 1] : null, carry.UnknownSim, out _);

                if (resolved == RoomType.Monster || resolved == RoomType.Elite || resolved == RoomType.Boss)
                {
                    string enemyName = resolved switch
                    {
                        RoomType.Monster => forecast != null && forecast.NormalEncounters.Count > 0
                            ? ActForecastService.GetSafeEncounterTitle(forecast.NormalEncounters[normalIdx % forecast.NormalEncounters.Count])
                            : string.Empty,
                        RoomType.Elite => forecast != null && forecast.EliteEncounters.Count > 0
                            ? ActForecastService.GetSafeEncounterTitle(forecast.EliteEncounters[eliteIdx % forecast.EliteEncounters.Count])
                            : string.Empty,
                        RoomType.Boss => forecast?.Boss != null
                            ? ActForecastService.GetSafeEncounterTitle(forecast.Boss)
                            : string.Empty,
                        _ => string.Empty
                    };

                    var sim = CombatSimulator.SimulateSingleCombat(
                        player,
                        carry.RewardRng,
                        carry.PotionOdds,
                        carry.RarityOdds,
                        resolved,
                        carry.PlayerRelicBag,
                        carry.RelicCtx);

                    return new ImmediateNextCombatPrediction(
                        resolved,
                        sim,
                        FromPlannedRoute: true,
                        TargetFloor: baseFloor + i,
                        EncounterName: enemyName
                    );
                }
                else if (resolved == RoomType.Treasure)
                {
                    if (carry.TreasureSim != null)
                    {
                        carry.TreasureSim.RollNextChest(player, carry.RewardRng);
                    }
                    else
                    {
                        TreasureSimulator.AdvanceRewardRngForGold(player, carry.RewardRng);
                    }
                }
                else if (resolved == RoomType.RestSite)
                {
                    string? savedRest = PredictionState.GetAssumedEventOption(currentAct, pt.coord.row, pt.coord.col);
                    if (!string.IsNullOrEmpty(savedRest) && savedRest != "REST_SKIP")
                    {
                        AdvanceCarryForRestSite(player, carry, savedRest);
                    }
                }
            }
        }

        string nextNormalName = forecast != null && forecast.NormalEncounters.Count > 0
            ? ActForecastService.GetSafeEncounterTitle(forecast.NormalEncounters[0])
            : string.Empty;
        var defaultSim = CombatSimulator.SimulateSingleCombat(
            player,
            carry.RewardRng,
            carry.PotionOdds,
            carry.RarityOdds,
            RoomType.Monster,
            carry.PlayerRelicBag,
            carry.RelicCtx);

        return new ImmediateNextCombatPrediction(
            RoomType.Monster,
            defaultSim,
            FromPlannedRoute: false,
            TargetFloor: runState.ActFloor + 1,
            EncounterName: nextNormalName
        );
    }

    private static (string CurrentShopBb, string FutureShopsBb, int FutureCount) BuildShopQueueBbCode(Player player)
    {
        var shops = ShopSimulator.PredictUpcomingShops(player, 3);
        if (shops.Count == 0)
        {
            return ("（予測データなし）", string.Empty, 0);
        }

        string currentBb = ShopSimulator.FormatShopBbCode(shops[0], player.Gold, compactFutureMode: false);
        if (shops.Count <= 1)
        {
            return (currentBb, string.Empty, 0);
        }

        var futureSb = new StringBuilder();
        for (int i = 1; i < shops.Count; i++)
        {
            if (i > 1) futureSb.AppendLine();
            futureSb.AppendLine($"[color=#ffd97a]【{shops[i].ShopIndex}軒目先のショップ】[/color]");
            futureSb.AppendLine(ShopSimulator.FormatShopBbCode(shops[i], player.Gold, compactFutureMode: true));
        }
        return (currentBb, futureSb.ToString().TrimEnd(), shops.Count - 1);
    }

    private static string BuildCenterPredictionText(
        Player player,
        ActForecastInfo forecast,
        CrossActCarryState carry,
        bool assumePendingTreasure,
        string triggerSource,
        int targetActIndex,
        Func<int, List<MapPoint>> getRouteForAct,
        List<RoutePotionDropEntry> routePotionDrops,
        List<PlannedEventChoiceGroup> plannedEventChoices,
        out int routeCombatCount)
    {
        routeCombatCount = 0;
        var sb = new StringBuilder();
        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);

        string actStateTag = forecast.IsCurrentAct
            ? "現在Act"
            : (forecast.IsPastAct ? "通過済Act" : "将来Act");
        string statusTag = (forecast.IsCurrentAct && assumePendingTreasure) ? " (現在地の宝箱開封済)" : string.Empty;

        sb.AppendLine(Esc($"■ Act {targetActIndex + 1}: {forecast.ActTitle}（{actStateTag} / 基準: {triggerSource}{statusTag}）"));
        sb.AppendLine("--------------------------------------------------");

        // エンシェント未取得の Act は、上部ボタンで選択中の1レリックの画像・効果・具体的な獲得内容だけを表示
        bool ancientPending = PredictionState.IsAncientPendingForAct(player.RunState, targetActIndex);
        if (ancientPending && forecast.Ancient != null && forecast.AncientPreview != null && forecast.AncientPreview.Options.Count > 0)
        {
            int selectedIdx = Math.Clamp(
                PredictionState.GetSelectedAncientIndex(targetActIndex),
                0,
                forecast.AncientPreview.Options.Count - 1);
            SimulatedEventOptionInfo selectedOpt = forecast.AncientPreview.Options[selectedIdx];

            string fallbackName = !string.IsNullOrWhiteSpace(selectedOpt.RelicName) ? selectedOpt.RelicName : selectedOpt.Title;
            string relicDisplay = selectedOpt.Relic != null
                ? UiFormatHelper.FormatRelicBbCode(selectedOpt.Relic, fallbackName, iconSize: 24)
                : Esc(fallbackName);
            string desc = !string.IsNullOrWhiteSpace(selectedOpt.Description) ? selectedOpt.Description : "（説明なし）";
            string lockTag = selectedOpt.IsLocked ? " (選択不可)" : string.Empty;

            sb.AppendLine($"🗿 選択中レリック: {relicDisplay}{Esc(lockTag)}");
            sb.AppendLine($"   効果: {Esc(desc)}");

            if (selectedOpt.Relic != null)
            {
                string concreteOutcome = AncientRelicPredictor.PredictRelicOutcome(
                    player,
                    selectedOpt.Relic,
                    carry.RewardRng,
                    carry.RarityOdds,
                    useBbCode: true
                );
                if (!string.IsNullOrWhiteSpace(concreteOutcome))
                {
                    sb.AppendLine($"   👉 {concreteOutcome}");
                }
                // 選択中エンシェントレリックを取得したものと仮定して、後続の戦闘・ルート予測のRNG/修飾状態を正確に合わせる！
                AncientRelicPredictor.AdvanceCarryStateForAssumedRelic(player, selectedOpt.Relic, carry);
            }
            sb.AppendLine("--------------------------------------------------");
        }

        if (forecast.IsPastAct)
        {
            sb.AppendLine("※ 通過済みの Act です（マップ構造と出現キューの参照のみ表示しています）。");
            return sb.ToString();
        }

        if (targetActIndex > player.RunState.CurrentActIndex)
        {
            if (carry.UnplannedPrecedingActs.Count > 0)
            {
                string missingActs = string.Join(", ", carry.UnplannedPrecedingActs.Select(a => $"Act {a}"));
                sb.AppendLine(Esc($"※ {missingActs} のルートが未指定のため、未指定分はスキップした RNG 基準で算出しています。"));
                sb.AppendLine(Esc($"   （{missingActs} タブでルートを指定すると Act をまたいだカード・ポーション予測が連動します）"));
            }
            else
            {
                sb.AppendLine("※ 前 Act の選択ルート消化後の引き継ぎ RNG から算出しています。");
            }
            sb.AppendLine();
        }

        // 現在踏んでいるマス（戦闘中・イベント中・宝箱・ショップ）を先頭に含める
        int currentRoomCombats = 0;
        if (forecast.IsCurrentAct)
        {
            currentRoomCombats = AppendCurrentRoomSection(
                sb,
                player,
                carry,
                assumePendingTreasure,
                routePotionDrops);
        }

        List<MapPoint> plannedRoute = getRouteForAct(targetActIndex);
        if (plannedRoute.Count == 0)
        {
            routeCombatCount = currentRoomCombats;
            AppendNextCombatQuickSummary(sb, player, carry, forecast);
            sb.AppendLine();
            sb.AppendLine("※ 左のマップで右ドラッグしてルートを指定すると、マスごとのカード報酬・ポーション・宝箱レリック・イベント選択肢の詳細予測が表示されます。");
            return sb.ToString();
        }

        routeCombatCount = currentRoomCombats + AppendPlannedRouteSteps(
            sb,
            player,
            forecast,
            plannedRoute,
            carry,
            routePotionDrops,
            plannedEventChoices,
            initialCombatCount: currentRoomCombats);
        return sb.ToString();
    }

    /// <summary>
    /// 現在踏んでいるマス（戦闘中・イベント中・未収得宝箱・ショップ）を詳細GUI中央枠の先頭に追加する。
    /// 戦闘中の場合はこの戦闘終了時の報酬を算出し、carry の RNG / 確率を後続ルートへ引き継ぐ。
    /// </summary>
    private static int AppendCurrentRoomSection(
        StringBuilder sb,
        Player player,
        CrossActCarryState carry,
        bool assumePendingTreasure,
        List<RoutePotionDropEntry> routePotionDrops)
    {
        IRunState runState = player.RunState;
        AbstractRoom? currentRoom = runState.CurrentRoom;
        if (currentRoom == null) return 0;

        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);
        int floor = runState.ActFloor;

        if (currentRoom is CombatRoom cr)
        {
            string roomLabel = cr.RoomType switch
            {
                RoomType.Elite => "エリート",
                RoomType.Boss => "ボス戦",
                _ => "通常戦"
            };
            string enemyName = cr.Encounter != null
                ? ActForecastService.GetSafeEncounterTitle(cr.Encounter)
                : roomLabel;

            if (!cr.IsPreFinished)
            {
                var sim = CombatSimulator.SimulateSingleCombat(
                    player,
                    carry.RewardRng,
                    carry.PotionOdds,
                    carry.RarityOdds,
                    cr.RoomType,
                    cr.RoomType == RoomType.Elite ? carry.PlayerRelicBag : null,
                    carry.RelicCtx);
                carry.RewardRng = sim.NextRng;
                carry.PotionOdds = sim.NextPotionOdds;
                carry.RarityOdds = sim.NextRarityOdds;

                sb.AppendLine($"[color=#7AD8F8]{Esc($"【現在マス】 Floor {floor} - {roomLabel}（戦闘中） 【{enemyName}】")}[/color]");
                AppendCombatRewardDetails(sb, sim, cr.RoomType, 1, floor, $"{roomLabel}(現在)", routePotionDrops);
                sb.AppendLine("--------------------------------------------------");
                return 1;
            }
            else
            {
                // 戦闘終了後の報酬提示時点（RNGは本体側で消費済みのため carry は進めない）
                ActiveRoomRewardsSnapshot? snap = PredictionState.GetActiveRoomRewards(runState.CurrentActIndex, floor);
                sb.AppendLine($"[color=#7AD8F8]{Esc($"【現在マス】 Floor {floor} - {roomLabel}（報酬提示中） 【{enemyName}】")}[/color]");
                if (snap != null && (snap.CardRewardGroups.Count > 0 || snap.Relics.Count > 0 || snap.Potions.Count > 0))
                {
                    for (int g = 0; g < snap.CardRewardGroups.Count; g++)
                    {
                        string prefix = snap.CardRewardGroups.Count > 1 ? $"カード報酬{g + 1}" : "カード";
                        string cardNames = CombatSimulator.FormatCardModels(snap.CardRewardGroups[g]);
                        sb.AppendLine($"    👉 {prefix}: {Esc(cardNames)}");
                    }
                    foreach (RelicModel rel in snap.Relics)
                    {
                        sb.AppendLine($"    レリック: {UiFormatHelper.FormatRelicBbCode(rel, iconSize: 22)}");
                    }
                    if (snap.Potions.Count > 0)
                    {
                        foreach (PotionModel pot in snap.Potions)
                        {
                            sb.AppendLine($"    ポーション: {UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22)}");
                        }
                    }
                    else
                    {
                        sb.AppendLine("    ポーション: なし");
                    }
                }
                else
                {
                    sb.AppendLine("    （報酬生成済み・後続マスの予測は現在のRNG基準です）");
                }
                sb.AppendLine("--------------------------------------------------");
                return 0;
            }
        }

        if (currentRoom is EventRoom er && !er.IsPreFinished)
        {
            EventModel? liveEv = er.LocalMutableEvent;
            EventModel? canonEv = er.CanonicalEvent;
            EventModel? ev = liveEv ?? canonEv;
            if (ev != null && ev is not AncientEventModel)
            {
                SimulatedEventPreview preview = liveEv != null
                    ? EventQueueSimulator.FromLiveEvent(liveEv)
                    : EventQueueSimulator.SimulateEventPreview(player, canonEv!);
                Rng? liveEventRng = liveEv?.Rng != null
                    ? new Rng(liveEv.Rng.ToSerializable())
                    : preview.PostInitEventRng;

                sb.AppendLine($"[color=#7AD8F8]{Esc($"【現在マス】 Floor {floor} - イベント中 【{preview.Title}】")}[/color]");
                AppendEventOptionsWithOutcomes(sb, player, ev, preview, liveEventRng, carry);
                sb.AppendLine("--------------------------------------------------");
            }
            return 0;
        }

        if (currentRoom is TreasureRoom tr && !tr.IsPreFinished && !assumePendingTreasure)
        {
            TreasureSimulationResult? chestResult = null;
            if (carry.TreasureSim != null)
            {
                chestResult = carry.TreasureSim.RollNextChest(player, carry.RewardRng);
            }
            else
            {
                TreasureSimulator.AdvanceRewardRngForGold(player, carry.RewardRng);
            }

            string chestBb = TreasureSimulator.FormatChestSummaryBbCode(chestResult);
            sb.AppendLine($"[color=#7AD8F8]{Esc($"【現在マス】 Floor {floor} - ")}[/color]{chestBb}");
            sb.AppendLine("--------------------------------------------------");
            return 0;
        }

        if (currentRoom is MerchantRoom)
        {
            sb.AppendLine($"[color=#7AD8F8]{Esc($"【現在マス】 Floor {floor} - ショップ（滞在中）")}[/color]");
            sb.AppendLine("--------------------------------------------------");
            return 0;
        }

        return 0;
    }

    private static void AppendEventOptionsWithOutcomes(
        StringBuilder sb,
        Player player,
        EventModel eventModel,
        SimulatedEventPreview preview,
        Rng? eventRng,
        CrossActCarryState carry,
        string? assumedOptionKey = null)
    {
        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);
        EventConfigData? eventData = EventPredictionHandler.GetEventData(eventModel.Id);

        for (int optIdx = 0; optIdx < preview.Options.Count; optIdx++)
        {
            SimulatedEventOptionInfo optInfo = preview.Options[optIdx];
            EventOptionConfig? optCfg = EventPredictionHandler.FindOptionConfig(eventData, "INITIAL", optInfo.TextKey, optIdx);
            bool isAssumed = !string.IsNullOrEmpty(assumedOptionKey) && string.Equals(optInfo.TextKey, assumedOptionKey, StringComparison.OrdinalIgnoreCase);

            string relicPrefix = optInfo.Relic != null
                ? $"{UiFormatHelper.FormatRelicBbCode(optInfo.Relic, optInfo.RelicName, iconSize: 20)} - "
                : string.Empty;

            string labelText = !string.IsNullOrWhiteSpace(optInfo.Title) && !string.IsNullOrWhiteSpace(optInfo.Description)
                ? $"{optInfo.Title}: {optInfo.Description}"
                : (!string.IsNullOrWhiteSpace(optInfo.Description) ? optInfo.Description : optInfo.Title);

            string lockTag = optInfo.IsLocked ? " (選択不可)" : string.Empty;
            string assumedPrefix = isAssumed ? "[color=#7AD8F8]★[仮定中] [/color]" : string.Empty;

            sb.AppendLine($"    ・({optIdx + 1}) {assumedPrefix}{relicPrefix}{Esc(labelText)}{Esc(lockTag)}");

            RelicGrabBag? bagClone = null;
            try
            {
                if (carry.PlayerRelicBag != null)
                {
                    bagClone = RelicGrabBag.FromSerializable(carry.PlayerRelicBag.ToSerializable());
                }
            }
            catch { }

            EventOptionOutcomePrediction outcome = EventOptionHoverPreview.PredictOptionOutcome(
                player,
                preview.InitializedMutableEvent ?? eventModel,
                optInfo.TextKey,
                optCfg,
                eventRng,
                carry.RewardRng,
                carry.RarityOdds,
                bagClone,
                optionIndex: optIdx,
                isHover: false,
                relicCtx: carry.RelicCtx);

            foreach (string outcomeLine in outcome.SummaryLinesBbCode)
            {
                sb.AppendLine($"      └ {outcomeLine}");
            }
        }
    }

    private static string BuildPotionQueueBbCode(
        Player player,
        ActForecastInfo forecast,
        float startPotionOdds,
        CrossActCarryState postRouteCarry,
        bool hasPlannedRoute,
        int routeCombatCount,
        List<RoutePotionDropEntry> routePotionDrops)
    {
        if (forecast.IsPastAct)
        {
            return "（通過済Act）";
        }

        var sb = new StringBuilder();
        int startPct = (int)Math.Round(Math.Clamp(startPotionOdds, 0f, 1f) * 100f);

        if (hasPlannedRoute)
        {
            int endPct = (int)Math.Round(Math.Clamp(postRouteCarry.PotionOdds, 0f, 1f) * 100f);
            sb.AppendLine($"開始時確率: {startPct}% / ルート終了時: {endPct}%（全{routeCombatCount}戦）");

            var allDrops = new List<RoutePotionDropEntry>(routePotionDrops);

            // ルート内で落ちたポーションが少ない場合は、ルート終了後も通常戦を続けた想定で最大5件まで先読み
            if (allDrops.Count < 5)
            {
                var projRng = new Rng(postRouteCarry.RewardRng.ToSerializable());
                float projOdds = postRouteCarry.PotionOdds;
                float projRarity = postRouteCarry.RarityOdds;
                int projCombats = routeCombatCount;
                const int maxExtraCombats = 12;

                for (int step = 1; step <= maxExtraCombats && allDrops.Count < 5; step++)
                {
                    projCombats++;
                    var sim = CombatSimulator.SimulateSingleCombat(player, projRng, projOdds, projRarity, RoomType.Monster);
                    projRng = sim.NextRng;
                    projOdds = sim.NextPotionOdds;
                    projRarity = sim.NextRarityOdds;

                    if (sim.PotionDropped && sim.DroppedPotion != null)
                    {
                        allDrops.Add(new RoutePotionDropEntry
                        {
                            CombatNumber = projCombats,
                            FloorNumber = null,
                            RoomLabel = $"ルート後+{step}戦",
                            Potion = sim.DroppedPotion,
                            IsPostRouteProjection = true
                        });
                    }
                }
            }

            if (routePotionDrops.Count == 0 && routeCombatCount > 0)
            {
                sb.AppendLine($"選択ルート内の全{routeCombatCount}戦ではドロップなし");
            }

            if (allDrops.Count == 0)
            {
                sb.Append("先読み範囲内でドロップなし");
            }
            else
            {
                var parts = new List<string>();
                foreach (var entry in allDrops)
                {
                    string potionBb = UiFormatHelper.FormatPotionBbCode(entry.Potion, iconSize: 18);
                    string where = entry.IsPostRouteProjection
                        ? $"{entry.CombatNumber}戦目({entry.RoomLabel})"
                        : (entry.FloorNumber.HasValue
                            ? $"{entry.CombatNumber}戦目(F{entry.FloorNumber} {entry.RoomLabel})"
                            : $"{entry.CombatNumber}戦目({entry.RoomLabel})");
                    parts.Add($"{UiFormatHelper.EscapeBbCode(where)}: {potionBb}");
                }
                sb.Append(string.Join("\n", parts));
            }
        }
        else
        {
            sb.AppendLine($"現在確率: {startPct}%（通常戦連続の目安・ルート指定で実ルート連動）");
            var projRng = new Rng(postRouteCarry.RewardRng.ToSerializable());
            float projOdds = postRouteCarry.PotionOdds;
            float projRarity = postRouteCarry.RarityOdds;
            var drops = new List<string>();

            for (int combatIdx = 1; combatIdx <= 15 && drops.Count < 5; combatIdx++)
            {
                var sim = CombatSimulator.SimulateSingleCombat(player, projRng, projOdds, projRarity, RoomType.Monster);
                projRng = sim.NextRng;
                projOdds = sim.NextPotionOdds;
                projRarity = sim.NextRarityOdds;

                if (sim.PotionDropped && sim.DroppedPotion != null)
                {
                    string potionBb = UiFormatHelper.FormatPotionBbCode(sim.DroppedPotion, iconSize: 18);
                    drops.Add($"{combatIdx}戦目: {potionBb}");
                }
            }

            sb.Append(drops.Count > 0 ? string.Join(" → ", drops) : "15戦以内にドロップなし");
        }

        return sb.ToString().TrimEnd();
    }

    private static ActQueueDisplayData BuildRightQueueDisplayData(
        ActForecastInfo forecast,
        string potionQueueBbCode,
        string shopCurrentBbCode,
        string shopFutureBbCode,
        int shopFutureCount)
    {
        string header = $"📋 Act {forecast.ActIndex + 1}: {forecast.ActTitle} 出現キュー";

        // 1. ボス
        string bossText = ActForecastService.GetSafeEncounterTitle(forecast.Boss);
        if (forecast.SecondBoss != null)
        {
            bossText += $" / 第2ボス: {ActForecastService.GetSafeEncounterTitle(forecast.SecondBoss)}";
        }
        string bossLine = $"👑 ボス: {bossText}";

        // 2. 通常敵：先頭5件（1件1行、空行なし） ＋ 6件目以降はプルダウン用（同じく1件1行）
        var upcomingNormal = forecast.NormalEncounters;
        string normalTopText;
        string normalOverflowText = string.Empty;

        if (upcomingNormal.Count == 0)
        {
            normalTopText = "（なし）";
        }
        else
        {
            int topLimit = Math.Min(5, upcomingNormal.Count);
            var topItems = new List<string>(topLimit);
            for (int i = 0; i < topLimit; i++)
            {
                string name = ActForecastService.GetSafeEncounterTitle(upcomingNormal[i]);
                string marker = (i == 0 && !forecast.IsPastAct) ? "▶ " : "";
                topItems.Add($"{i + 1}. {marker}{name}");
            }
            normalTopText = string.Join("\n", topItems);

            if (upcomingNormal.Count > topLimit)
            {
                var overflowItems = new List<string>(upcomingNormal.Count - topLimit);
                for (int i = topLimit; i < upcomingNormal.Count; i++)
                {
                    string name = ActForecastService.GetSafeEncounterTitle(upcomingNormal[i]);
                    overflowItems.Add($"{i + 1}. {name}");
                }
                normalOverflowText = string.Join("\n", overflowItems);
            }
        }
        int overflowCount = Math.Max(0, upcomingNormal.Count - 5);

        // 3. エリート：先頭4件（改行なし1行連結で見やすく）
        var upcomingElite = forecast.EliteEncounters;
        string eliteText;
        if (upcomingElite.Count == 0)
        {
            eliteText = "（なし）";
        }
        else
        {
            int eliteLimit = Math.Min(4, upcomingElite.Count);
            var eliteItems = new List<string>(eliteLimit);
            for (int i = 0; i < eliteLimit; i++)
            {
                string name = ActForecastService.GetSafeEncounterTitle(upcomingElite[i]);
                string marker = (i == 0 && !forecast.IsPastAct) ? "▶" : "";
                eliteItems.Add($"{i + 1}.{marker}{name}");
            }
            eliteText = string.Join(" → ", eliteItems);
        }

        // 4. イベント：未通過キューから先頭10件（1件1行、空行なし、スキップ時は不足条件を明記）
        var eventItems = new List<string>();
        var relevantEvents = forecast.FullEventQueue
            .Where(e => e.Status != EventQueueEntryStatus.PassedInQueue &&
                        e.Status != EventQueueEntryStatus.AlreadyVisited &&
                        e.Status != EventQueueEntryStatus.ImpossibleInAct)
            .Take(10)
            .ToList();

        if (relevantEvents.Count == 0)
        {
            eventItems.Add("（なし）");
        }
        else
        {
            bool markedNext = false;
            for (int i = 0; i < relevantEvents.Count; i++)
            {
                ActEventQueueEntry entry = relevantEvents[i];
                if (entry.Status == EventQueueEntryStatus.SkippedByCondition)
                {
                    string reason = !string.IsNullOrWhiteSpace(entry.MissingReason)
                        ? entry.MissingReason
                        : "条件を満たしていない";
                    eventItems.Add($"{i + 1}. ⏭スキップ: {entry.Title}（{reason}）");
                }
                else
                {
                    string marker = (!markedNext && !forecast.IsPastAct) ? "▶ " : "";
                    markedNext = true;
                    eventItems.Add($"{i + 1}. {marker}{entry.Title}");
                }
            }
        }

        return new ActQueueDisplayData
        {
            HeaderText = header,
            BossLine = bossLine,
            NormalTopText = normalTopText,
            NormalOverflowText = normalOverflowText,
            NormalOverflowCount = overflowCount,
            EliteText = eliteText,
            EventText = string.Join("\n", eventItems),
            PotionQueueBbCode = potionQueueBbCode,
            ShopCurrentBbCode = shopCurrentBbCode,
            ShopFutureBbCode = shopFutureBbCode,
            ShopFutureCount = shopFutureCount
        };
    }

    private static string BuildPlainQueueSummary(ActQueueDisplayData data)
    {
        var sb = new StringBuilder();
        sb.AppendLine(data.HeaderText);
        sb.AppendLine(data.BossLine);
        sb.AppendLine();
        sb.AppendLine($"⚔️ 通常敵（先頭5件）: {data.NormalTopText}");
        if (data.NormalOverflowCount > 0)
        {
            sb.AppendLine($"   6体目以降: {data.NormalOverflowText}");
        }
        sb.AppendLine($"💀 エリート（先頭4件）: {data.EliteText}");
        sb.AppendLine($"❓ イベント（先頭10件）: {data.EventText}");
        return sb.ToString();
    }

    private static CrossActCarryState CreateInitialCarryState(Player player, bool assumePendingTreasure)
    {
        IRunState runState = player.RunState;
        Rng rewardRng = CreateBaseRng(player, assumePendingTreasure);
        float potionOdds = player.PlayerOdds.PotionReward.CurrentValue;
        float rarityOdds = player.PlayerOdds.CardRarity.CurrentValue;

        TreasureSimulator? treasureSim = TreasureSimulator.FromRunState(runState);
        if (assumePendingTreasure && treasureSim != null)
        {
            treasureSim.RollNextChest(localPlayer: null, rewardRng: null);
        }

        RelicGrabBag? playerRelicBag = null;
        try
        {
            if (player.RelicGrabBag != null)
            {
                playerRelicBag = RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable());
            }
        }
        catch { }

        UnknownRoomSimulator? unknownSim = UnknownRoomSimulator.FromRunState(runState);
        HashSet<ModelId> visitedEvents = EventQueueSimulator.GetVisitedEventIds(runState);

        return new CrossActCarryState
        {
            RewardRng = rewardRng,
            PotionOdds = potionOdds,
            RarityOdds = rarityOdds,
            TreasureSim = treasureSim,
            UnknownSim = unknownSim,
            PlayerRelicBag = playerRelicBag,
            VisitedEventIds = visitedEvents,
            RelicCtx = SimulatedRelicContext.FromPlayer(player)
        };
    }

    private static void SimulateActRouteSilently(Player player, int actIndex, List<MapPoint> route, CrossActCarryState carry)
    {
        IRunState runState = player.RunState;
        ActModel? actModel = ActForecastService.GetActModel(runState, actIndex);
        if (actModel == null) return;

        var eventSim = EventQueueSimulator.FromAct(runState, actModel, isCurrentAct: actIndex == runState.CurrentActIndex, carry.VisitedEventIds);

        for (int i = 0; i < route.Count; i++)
        {
            MapPoint pt = route[i];
            RoomType resolved = ResolveRoomType(pt, i > 0 ? route[i - 1] : null, carry.UnknownSim, out _);

            if (resolved == RoomType.Monster || resolved == RoomType.Elite || resolved == RoomType.Boss)
            {
                var sim = CombatSimulator.SimulateSingleCombat(
                    player,
                    carry.RewardRng,
                    carry.PotionOdds,
                    carry.RarityOdds,
                    resolved,
                    carry.PlayerRelicBag);
                carry.RewardRng = sim.NextRng;
                carry.PotionOdds = sim.NextPotionOdds;
                carry.RarityOdds = sim.NextRarityOdds;
            }
            else if (resolved == RoomType.Treasure)
            {
                if (carry.TreasureSim != null)
                {
                    carry.TreasureSim.RollNextChest(player, carry.RewardRng);
                }
                else
                {
                    TreasureSimulator.AdvanceRewardRngForGold(player, carry.RewardRng);
                }
            }
            else if (resolved == RoomType.RestSite)
            {
                string? savedRest = PredictionState.GetAssumedEventOption(actIndex, pt.coord.row, pt.coord.col);
                if (!string.IsNullOrEmpty(savedRest) && savedRest != "REST_SKIP")
                {
                    AdvanceCarryForRestSite(player, carry, savedRest);
                }
            }
            else if (resolved == RoomType.Event && pt.PointType != MapPointType.Ancient)
            {
                eventSim?.PullNextSimulatedEvent();
            }
        }

        if (eventSim != null)
        {
            carry.VisitedEventIds = eventSim.GetSimulatedVisitedIdsCopy();
        }
    }

    private static void AppendNextCombatQuickSummary(StringBuilder sb, Player player, CrossActCarryState carry, ActForecastInfo forecast)
    {
        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);
        RelicGrabBag? eliteBagClone = null;
        try
        {
            if (carry.PlayerRelicBag != null)
            {
                eliteBagClone = RelicGrabBag.FromSerializable(carry.PlayerRelicBag.ToSerializable());
            }
        }
        catch { }

        var sNormal = CombatSimulator.SimulateSingleCombat(player, new Rng(carry.RewardRng.ToSerializable()), carry.PotionOdds, carry.RarityOdds, RoomType.Monster, null, carry.RelicCtx.Clone(), forecast.ActIndex);
        var sElite = CombatSimulator.SimulateSingleCombat(player, new Rng(carry.RewardRng.ToSerializable()), carry.PotionOdds, carry.RarityOdds, RoomType.Elite, eliteBagClone, carry.RelicCtx.Clone(), forecast.ActIndex);
        var sBoss = CombatSimulator.SimulateSingleCombat(player, new Rng(carry.RewardRng.ToSerializable()), carry.PotionOdds, carry.RarityOdds, RoomType.Boss, null, carry.RelicCtx.Clone(), forecast.ActIndex);

        string nextNormalName = forecast.NormalEncounters.Count > 0
            ? $"（{ActForecastService.GetSafeEncounterTitle(forecast.NormalEncounters[0])}）"
            : string.Empty;
        string nextEliteName = forecast.EliteEncounters.Count > 0
            ? $"（{ActForecastService.GetSafeEncounterTitle(forecast.EliteEncounters[0])}）"
            : string.Empty;
        string bossName = forecast.Boss != null
            ? $"（{ActForecastService.GetSafeEncounterTitle(forecast.Boss)}）"
            : string.Empty;

        string FormatPotionNote(CombatSimResult sim)
        {
            return sim.PotionDropped && sim.DroppedPotion != null
                ? $" | {UiFormatHelper.FormatPotionBbCode(sim.DroppedPotion, iconSize: 18)}"
                : string.Empty;
        }

        string eliteRelicNote = sElite.EliteRelic != null
            ? $" | {UiFormatHelper.FormatRelicBbCode(sElite.EliteRelic, iconSize: 20)}"
            : string.Empty;
        if (sElite.ExtraRelics != null && sElite.ExtraRelics.Count > 0)
        {
            eliteRelicNote += " ＋ " + string.Join(" / ", sElite.ExtraRelics.Select(r => UiFormatHelper.FormatRelicBbCode(r, iconSize: 20)));
        }

        string FormatExtraCards(CombatSimResult sim)
        {
            if (sim.ExtraCardRewards == null || sim.ExtraCardRewards.Count == 0) return string.Empty;
            return " | 追加報酬: " + string.Join(" | ", sim.ExtraCardRewards.Select(g => Esc(CombatSimulator.FormatCardModels(g))));
        }

        sb.AppendLine(Esc($"【Act {forecast.ActIndex + 1} 開始時点の次戦報酬予測】"));
        sb.AppendLine($"・通常戦{Esc(nextNormalName)}: {Esc(CombatSimulator.FormatCards(sNormal.Cards))}{FormatExtraCards(sNormal)}{FormatPotionNote(sNormal)}");
        sb.AppendLine($"・エリート{Esc(nextEliteName)}: {Esc(CombatSimulator.FormatCards(sElite.Cards))}{FormatExtraCards(sElite)}{FormatPotionNote(sElite)}{eliteRelicNote}");
        sb.AppendLine($"・ボス戦{Esc(bossName)}: {Esc(CombatSimulator.FormatCards(sBoss.Cards))}{FormatExtraCards(sBoss)}{FormatPotionNote(sBoss)}");
    }

    private static int AppendPlannedRouteSteps(
        StringBuilder sb,
        Player player,
        ActForecastInfo forecast,
        List<MapPoint> plannedRoute,
        CrossActCarryState carry,
        List<RoutePotionDropEntry> routePotionDrops,
        List<PlannedEventChoiceGroup> plannedEventChoices,
        int initialCombatCount = 0)
    {
        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);
        IRunState runState = player.RunState;
        var eventSim = EventQueueSimulator.FromAct(runState, forecast.ActModel, forecast.IsCurrentAct, carry.VisitedEventIds);

        int combatCount = initialCombatCount;
        int addedCombats = 0;
        int normalCursor = 0;
        int eliteCursor = 0;
        int bossCursor = 0;
        int baseFloor = forecast.IsCurrentAct ? (runState.ActFloor) : 1;

        for (int i = 0; i < plannedRoute.Count; i++)
        {
            MapPoint pt = plannedRoute[i];
            int floorLabel = baseFloor + i;
            RoomType resolvedRoomType = ResolveRoomType(pt, i > 0 ? plannedRoute[i - 1] : null, carry.UnknownSim, out bool wasUnknown);
            string prefix = wasUnknown ? "？マス → " : string.Empty;

            if (resolvedRoomType == RoomType.Monster)
            {
                combatCount++;
                addedCombats++;
                string enemyName = PickEncounterName(forecast.NormalEncounters, ref normalCursor);
                var sim = CombatSimulator.SimulateSingleCombat(player, carry.RewardRng, carry.PotionOdds, carry.RarityOdds, RoomType.Monster, carry.PlayerRelicBag, carry.RelicCtx, forecast.ActIndex);
                carry.RewardRng = sim.NextRng;
                carry.PotionOdds = sim.NextPotionOdds;
                carry.RarityOdds = sim.NextRarityOdds;

                sb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - {prefix}通常戦 ({combatCount}戦目) 【{enemyName}】"));
                AppendCombatRewardDetails(sb, sim, RoomType.Monster, combatCount, floorLabel, "通常戦", routePotionDrops);
            }
            else if (resolvedRoomType == RoomType.Elite)
            {
                combatCount++;
                addedCombats++;
                string enemyName = PickEncounterName(forecast.EliteEncounters, ref eliteCursor);
                var sim = CombatSimulator.SimulateSingleCombat(player, carry.RewardRng, carry.PotionOdds, carry.RarityOdds, RoomType.Elite, carry.PlayerRelicBag, carry.RelicCtx, forecast.ActIndex);
                carry.RewardRng = sim.NextRng;
                carry.PotionOdds = sim.NextPotionOdds;
                carry.RarityOdds = sim.NextRarityOdds;

                sb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - {prefix}エリート ({combatCount}戦目) 【{enemyName}】"));
                AppendCombatRewardDetails(sb, sim, RoomType.Elite, combatCount, floorLabel, "エリート", routePotionDrops);
            }
            else if (resolvedRoomType == RoomType.Boss)
            {
                combatCount++;
                addedCombats++;
                EncounterModel? bossModel = (bossCursor == 0) ? forecast.Boss : (forecast.SecondBoss ?? forecast.Boss);
                bossCursor++;
                string bossName = ActForecastService.GetSafeEncounterTitle(bossModel);
                var sim = CombatSimulator.SimulateSingleCombat(player, carry.RewardRng, carry.PotionOdds, carry.RarityOdds, RoomType.Boss, carry.PlayerRelicBag, carry.RelicCtx, forecast.ActIndex);
                carry.RewardRng = sim.NextRng;
                carry.PotionOdds = sim.NextPotionOdds;
                carry.RarityOdds = sim.NextRarityOdds;

                sb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - {prefix}ボス戦 ({combatCount}戦目) 【{bossName}】"));
                AppendCombatRewardDetails(sb, sim, RoomType.Boss, combatCount, floorLabel, "ボス", routePotionDrops);
            }
            else if (resolvedRoomType == RoomType.Treasure)
            {
                TreasureSimulationResult? chestResult = null;
                if (carry.TreasureSim != null)
                {
                    chestResult = carry.TreasureSim.RollNextChest(player, carry.RewardRng);
                }
                else
                {
                    TreasureSimulator.AdvanceRewardRngForGold(player, carry.RewardRng);
                }

                string chestBb = TreasureSimulator.FormatChestSummaryBbCode(chestResult);
                sb.AppendLine($"{Esc($"({i + 1}) Floor {floorLabel} - {prefix}")}{chestBb}");
            }
            else if (resolvedRoomType == RoomType.Shop)
            {
                sb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - {prefix}ショップ"));
            }
            else if (resolvedRoomType == RoomType.RestSite)
            {
                var restSb = new StringBuilder();
                int beforeCount = plannedEventChoices.Count;
                restSb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - {prefix}焚火"));
                AppendRestSitePredictionAndAssumptions(restSb, player, forecast.ActIndex, floorLabel, pt, carry, plannedEventChoices);
                if (plannedEventChoices.Count > beforeCount)
                {
                    sb.AppendLine($"{InlineBlockStartTag}{beforeCount}>>");
                    sb.Append(restSb);
                    sb.AppendLine(InlineBlockEndTag);
                }
                else
                {
                    sb.Append(restSb);
                }
            }
            else if (resolvedRoomType == RoomType.Event)
            {
                if (pt.PointType == MapPointType.Ancient)
                {
                    string ancientName = forecast.Ancient != null
                        ? EventQueueSimulator.GetSafeEventTitle(forecast.Ancient)
                        : "古の彫像";
                    sb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - 古の彫像【{ancientName}】"));
                }
                else
                {
                    EventModel? nextEv = eventSim?.PullNextSimulatedEvent();
                    if (nextEv != null)
                    {
                        SimulatedEventPreview preview = EventQueueSimulator.SimulateEventPreview(player, nextEv);
                        var evSb = new StringBuilder();
                        int beforeCount = plannedEventChoices.Count;
                        evSb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - {prefix}イベント【{preview.Title}】"));

                        string? assumedKey = null;
                        int assumedOptIdx = -1;
                        if (preview.Options.Count >= 2 && EventOptionHoverPreview.EventHasBranchingCarryOptions(nextEv.Id.Entry))
                        {
                            string? savedKey = PredictionState.GetAssumedEventOption(forecast.ActIndex, pt.coord.row, pt.coord.col);
                            assumedOptIdx = preview.Options.ToList().FindIndex(o => string.Equals(o.TextKey, savedKey, StringComparison.OrdinalIgnoreCase));
                            if (assumedOptIdx < 0) assumedOptIdx = 0;
                            assumedKey = preview.Options[assumedOptIdx].TextKey;

                            var choiceBtns = new List<PlannedEventChoiceOption>();
                            for (int oIdx = 0; oIdx < preview.Options.Count; oIdx++)
                            {
                                SimulatedEventOptionInfo oi = preview.Options[oIdx];
                                string shortLbl = !string.IsNullOrWhiteSpace(oi.Title) ? oi.Title : $"選択肢{oIdx + 1}";
                                choiceBtns.Add(new PlannedEventChoiceOption(oi.TextKey, shortLbl, oIdx == assumedOptIdx));
                            }
                            plannedEventChoices.Add(new PlannedEventChoiceGroup(
                                forecast.ActIndex,
                                floorLabel,
                                pt.coord.row,
                                pt.coord.col,
                                preview.Title,
                                choiceBtns));
                        }

                        AppendEventOptionsWithOutcomes(evSb, player, nextEv, preview, preview.PostInitEventRng, carry, assumedKey);

                        if (plannedEventChoices.Count > beforeCount)
                        {
                            sb.AppendLine($"{InlineBlockStartTag}{beforeCount}>>");
                            sb.Append(evSb);
                            sb.AppendLine(InlineBlockEndTag);
                        }
                        else
                        {
                            sb.Append(evSb);
                        }

                        // 仮定選択されているイベント選択肢の RNG・レリック袋・戦闘報酬消費を後続フロアへ正確に反映
                        if (!string.IsNullOrEmpty(assumedKey))
                        {
                            EventOptionHoverPreview.AdvanceCarryForEventOption(
                                player,
                                preview.InitializedMutableEvent ?? nextEv,
                                assumedKey,
                                preview.PostInitEventRng,
                                carry,
                                assumedOptIdx);
                        }
                    }
                    else
                    {
                        sb.AppendLine(Esc($"({i + 1}) Floor {floorLabel} - {prefix}イベント"));
                    }
                }
            }

            sb.AppendLine();
        }

        return addedCombats;
    }

    private static void AppendRestSitePredictionAndAssumptions(
        StringBuilder sb,
        Player player,
        int actIndex,
        int floorLabel,
        MapPoint pt,
        CrossActCarryState carry,
        List<PlannedEventChoiceGroup> plannedEventChoices)
    {
        bool hasShovel = carry.RelicCtx.HasShovel;
        bool hasDreamCatcher = carry.RelicCtx.HasDreamCatcher;
        bool hasTinyMailbox = carry.RelicCtx.HasTinyMailbox;
        if (!hasShovel && !hasDreamCatcher && !hasTinyMailbox) return;

        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);
        string saved = PredictionState.GetAssumedEventOption(actIndex, pt.coord.row, pt.coord.col) ?? "REST_SKIP";
        if ((saved == "REST_DIG" && !hasShovel) ||
            (saved == "REST_HEAL" && !hasDreamCatcher && !hasTinyMailbox))
        {
            saved = "REST_SKIP";
        }

        // 焚火行動の仮定選択ボタン群（デフォルトは発掘しない＝RNG非消費）
        var optButtons = new List<PlannedEventChoiceOption>
        {
            new PlannedEventChoiceOption("REST_SKIP", "発掘しない", saved == "REST_SKIP")
        };
        if (hasShovel)
        {
            optButtons.Add(new PlannedEventChoiceOption("REST_DIG", "発掘(ショベル)", saved == "REST_DIG"));
        }
        if (hasDreamCatcher || hasTinyMailbox)
        {
            optButtons.Add(new PlannedEventChoiceOption("REST_HEAL", "休憩", saved == "REST_HEAL"));
        }

        plannedEventChoices.Add(new PlannedEventChoiceGroup(
            actIndex,
            floorLabel,
            pt.coord.row,
            pt.coord.col,
            "焚火",
            optButtons));

        // 1. ショベル発掘プレビュー（carry を壊さずクローンで算出）
        if (hasShovel && carry.PlayerRelicBag != null)
        {
            try
            {
                var digRng = new Rng(carry.RewardRng.ToSerializable());
                var digBag = RelicGrabBag.FromSerializable(carry.PlayerRelicBag.ToSerializable());
                RelicRarity rarity = RelicFactory.RollRarity(digRng);
                RelicModel? dug = digBag.PullFromFront(rarity, player.RunState) ?? RelicFactory.FallbackRelic;
                if (dug != null)
                {
                    string mark = saved == "REST_DIG" ? "★ " : "・";
                    string line = $"    {mark}発掘(ショベル): {UiFormatHelper.FormatRelicBbCode(dug, iconSize: 20)}";
                    RelicPickupOutcome nested = AncientRelicPredictor.PredictRelicPickup(
                        player, dug, digRng, carry.RarityOdds, carry.PotionOdds, digBag);
                    if (nested.HasAnyResult && nested.SummaryLinesBbCode.Count > 0)
                    {
                        line += $"  [color=#9FB6D4]({string.Join(" / ", nested.SummaryLinesBbCode)})[/color]";
                    }
                    sb.AppendLine(line);
                }
            }
            catch { }
        }

        // 2. 休憩プレビュー（ドリームキャッチャー／小さなポスト）
        if (hasDreamCatcher || hasTinyMailbox)
        {
            try
            {
                var healRng = new Rng(carry.RewardRng.ToSerializable());
                var healCtx = carry.RelicCtx.Clone();
                var parts = new List<string>();
                if (hasDreamCatcher)
                {
                    List<CardModel> dcCards = GenerateDreamCatcherCardsSafe(player, healRng, healCtx, carry.RarityOdds, out _);
                    if (dcCards.Count > 0)
                    {
                        parts.Add($"ドリームキャッチャー: {Esc(CombatSimulator.FormatCardModels(dcCards))}");
                    }
                }
                if (hasTinyMailbox)
                {
                    var pots = new List<string>();
                    for (int p = 0; p < 2; p++)
                    {
                        PotionModel? pot = PotionFactory.CreateRandomPotionOutOfCombat(player, healRng);
                        if (pot != null) pots.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 18));
                    }
                    if (pots.Count > 0)
                    {
                        parts.Add($"小さなポスト: {string.Join(" / ", pots)}");
                    }
                }
                if (parts.Count > 0)
                {
                    string mark = saved == "REST_HEAL" ? "★ " : "・";
                    sb.AppendLine($"    {mark}休憩: {string.Join(" | ", parts)}");
                }
            }
            catch { }
        }

        string skipMark = saved == "REST_SKIP" ? "★ " : "・";
        sb.AppendLine($"    {skipMark}発掘しない（鍛冶/他・RNG消費なし）");

        // 仮定選択に応じて後続フロアの carry を進める
        if (saved != "REST_SKIP")
        {
            AdvanceCarryForRestSite(player, carry, saved);
        }
    }

    private static void AdvanceCarryForRestSite(Player player, CrossActCarryState carry, string assumedChoice)
    {
        if (assumedChoice == "REST_DIG" && carry.RelicCtx.HasShovel && carry.PlayerRelicBag != null)
        {
            try
            {
                RelicRarity rarity = RelicFactory.RollRarity(carry.RewardRng);
                RelicModel? dug = carry.PlayerRelicBag.PullFromFront(rarity, player.RunState) ?? RelicFactory.FallbackRelic;
                if (dug != null)
                {
                    AncientRelicPredictor.AdvanceCarryStateForAssumedRelic(player, dug, carry);
                }
            }
            catch { }
        }
        else if (assumedChoice == "REST_HEAL")
        {
            try
            {
                if (carry.RelicCtx.HasDreamCatcher)
                {
                    GenerateDreamCatcherCardsSafe(player, carry.RewardRng, carry.RelicCtx, carry.RarityOdds, out float nextRarity);
                    carry.RarityOdds = nextRarity;
                }
                if (carry.RelicCtx.HasTinyMailbox)
                {
                    PotionFactory.CreateRandomPotionOutOfCombat(player, carry.RewardRng);
                    PotionFactory.CreateRandomPotionOutOfCombat(player, carry.RewardRng);
                }
            }
            catch { }
        }
    }

    private static List<CardModel> GenerateDreamCatcherCardsSafe(
        Player player,
        Rng rng,
        SimulatedRelicContext relicCtx,
        float currentRarityOdds,
        out float nextRarityOdds)
    {
        nextRarityOdds = currentRarityOdds;
        var rarityProp = HarmonyLib.AccessTools.Property(typeof(CardRarityOdds), nameof(CardRarityOdds.CurrentValue));
        float savedRarity = player.PlayerOdds?.CardRarity?.CurrentValue ?? currentRarityOdds;
        try
        {
            if (player.PlayerOdds?.CardRarity != null)
            {
                rarityProp?.SetValue(player.PlayerOdds.CardRarity, currentRarityOdds);
            }
            List<CardModel> cards = CombatSimulator.GenerateSingleCardRewardBundle(
                player, RoomType.Monster, rng, relicCtx, isFromCombat: false, triggerLastingCandy: false, out _);
            if (player.PlayerOdds?.CardRarity != null)
            {
                nextRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
            }
            return cards;
        }
        finally
        {
            try
            {
                if (player.PlayerOdds?.CardRarity != null)
                {
                    rarityProp?.SetValue(player.PlayerOdds.CardRarity, savedRarity);
                }
            }
            catch { }
        }
    }

    private static void AppendCombatRewardDetails(
        StringBuilder sb,
        CombatSimResult sim,
        RoomType roomType,
        int combatCount,
        int floorLabel,
        string roomLabel,
        List<RoutePotionDropEntry> routePotionDrops)
    {
        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);
        sb.AppendLine($"    👉 カード: {Esc(CombatSimulator.FormatCards(sim.Cards))}");
        if (sim.ExtraCardRewards != null)
        {
            foreach (List<CardModel> extra in sim.ExtraCardRewards)
            {
                sb.AppendLine($"    👉 追加カード報酬: {Esc(CombatSimulator.FormatCardModels(extra))}");
            }
        }
        if (roomType == RoomType.Elite && sim.EliteRelic != null)
        {
            sb.AppendLine($"    レリック: {UiFormatHelper.FormatRelicBbCode(sim.EliteRelic, iconSize: 22)}");
        }
        if (sim.ExtraRelics != null && sim.ExtraRelics.Count > 0)
        {
            string extraRelBb = string.Join(" / ", sim.ExtraRelics.Select(r => UiFormatHelper.FormatRelicBbCode(r, iconSize: 22)));
            sb.AppendLine($"    追加レリック: {extraRelBb}");
        }
        AppendCombatPotionLine(sb, sim, combatCount, floorLabel, roomLabel, routePotionDrops);
    }

    private static void AppendCombatPotionLine(
        StringBuilder sb,
        CombatSimResult sim,
        int combatCount,
        int floorLabel,
        string roomLabel,
        List<RoutePotionDropEntry> routePotionDrops)
    {
        if (sim.PotionDropped && sim.DroppedPotion != null)
        {
            routePotionDrops.Add(new RoutePotionDropEntry
            {
                CombatNumber = combatCount,
                FloorNumber = floorLabel,
                RoomLabel = roomLabel,
                Potion = sim.DroppedPotion,
                IsPostRouteProjection = false
            });
            sb.AppendLine($"    ポーション: {UiFormatHelper.FormatPotionBbCode(sim.DroppedPotion, iconSize: 20)}");
        }
        else
        {
            int nextPct = (int)Math.Round(Math.Clamp(sim.NextPotionOdds, 0f, 1f) * 100f);
            sb.AppendLine($"    ポーション: なし（次戦確率 {nextPct}%）");
        }
    }

    private static RoomType ResolveRoomType(MapPoint pt, MapPoint? prevPoint, UnknownRoomSimulator? unknownSim, out bool wasUnknown)
    {
        wasUnknown = (pt.PointType == MapPointType.Unknown);
        if (wasUnknown && unknownSim != null)
        {
            bool prevWasShop = (prevPoint != null && prevPoint.PointType == MapPointType.Shop);
            return unknownSim.RollNext(pt, prevWasShop);
        }

        return pt.PointType switch
        {
            MapPointType.Monster => RoomType.Monster,
            MapPointType.Elite => RoomType.Elite,
            MapPointType.Boss => RoomType.Boss,
            MapPointType.Treasure => RoomType.Treasure,
            MapPointType.Shop => RoomType.Shop,
            MapPointType.RestSite => RoomType.RestSite,
            MapPointType.Ancient => RoomType.Event,
            _ => RoomType.Event
        };
    }

    private static string PickEncounterName(IReadOnlyList<EncounterModel> list, ref int cursor)
    {
        if (list.Count == 0) return "不明";
        EncounterModel enc = list[cursor % list.Count];
        cursor++;
        return ActForecastService.GetSafeEncounterTitle(enc);
    }

    public static Rng CreateBaseRng(Player player, bool assumePendingTreasure)
    {
        Rng baseRng = player?.PlayerRng?.Rewards != null
            ? new Rng(player.PlayerRng.Rewards.ToSerializable())
            : new Rng();

        if (assumePendingTreasure)
        {
            TreasureSimulator.AdvanceRewardRngForGold(player, baseRng);
        }
        return baseRng;
    }
}
