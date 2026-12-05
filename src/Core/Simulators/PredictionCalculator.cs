using System.Collections.Generic;
using System.Linq;
using System.Text;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public static class PredictionCalculator
{
    public static void PrunePassedNodes(IRunState? runState, List<MapPoint> plannedRoute)
    {
        if (runState?.CurrentMapPoint == null || runState.Map == null || plannedRoute.Count == 0) return;

        int currentRow = runState.CurrentMapPoint.coord.row;
        plannedRoute.RemoveAll(pt => pt.coord.row <= currentRow && !pt.coord.Equals(runState.Map.BossMapPoint.coord));
    }

    public static string BuildPlannedRoutePredictionText(
        Player player,
        bool assumePendingTreasure,
        string triggerSource,
        List<MapPoint> plannedRoute,
        string? assumedNeowRelic = null)
    {
        IRunState runState = player.RunState;
        Rng rewardRng = CreateBaseRng(player, assumePendingTreasure);
        float potionOdds = player.PlayerOdds.PotionReward.CurrentValue;
        float rarityOdds = player.PlayerOdds.CardRarity.CurrentValue;

        var unknownSim = UnknownRoomSimulator.FromRunState(runState);
        var eventSim = EventQueueSimulator.FromRunState(runState);

        var sb = new StringBuilder();
        string statusTag = assumePendingTreasure ? " [現在地の宝箱開封済]" : "";
        sb.AppendLine($"■ 選択ルートに沿った予測（基準: {triggerSource}{statusTag}）");
        sb.AppendLine("--------------------------------------------------");

        int combatCount = 0;
        int currentFloor = runState?.ActFloor ?? 1;

        for (int i = 0; i < plannedRoute.Count; i++)
        {
            MapPoint pt = plannedRoute[i];
            string pointTypeStr = pt.PointType.ToString();
            int floorLabel = currentFloor + i;

            RoomType resolvedRoomType;
            bool wasUnknown = (pointTypeStr == "Unknown" || pointTypeStr == "Event");

            if (wasUnknown && unknownSim != null)
            {
                bool prevWasShop = (i > 0 && plannedRoute[i - 1].PointType == MapPointType.Shop);
                resolvedRoomType = unknownSim.RollNext(pt, prevWasShop);
            }
            else
            {
                resolvedRoomType = pointTypeStr switch
                {
                    "Monster" => RoomType.Monster,
                    "Elite" => RoomType.Elite,
                    "Boss" => RoomType.Boss,
                    "Treasure" => RoomType.Treasure,
                    "Shop" or "Merchant" => RoomType.Shop,
                    "RestSite" or "Rest" => RoomType.RestSite,
                    "Ancient" => RoomType.Event,
                    _ => RoomType.Event
                };
            }

            string prefix = wasUnknown ? "？マス → " : "";

            if (resolvedRoomType == RoomType.Monster)
            {
                combatCount++;
                var sim = CombatSimulator.SimulateSingleCombat(player, rewardRng, potionOdds, rarityOdds, RoomType.Monster);
                rewardRng = sim.NextRng;
                potionOdds = sim.NextPotionOdds;
                rarityOdds = sim.NextRarityOdds;

                sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}通常戦 ({combatCount}戦目)");
                sb.AppendLine($"    👉 {CombatSimulator.FormatCards(sim.Cards)}");
            }
            else if (resolvedRoomType == RoomType.Elite)
            {
                combatCount++;
                var sim = CombatSimulator.SimulateSingleCombat(player, rewardRng, potionOdds, rarityOdds, RoomType.Elite);
                rewardRng = sim.NextRng;
                potionOdds = sim.NextPotionOdds;
                rarityOdds = sim.NextRarityOdds;

                sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}エリート ({combatCount}戦目)");
                sb.AppendLine($"    👉 {CombatSimulator.FormatCards(sim.Cards)}");
            }
            else if (resolvedRoomType == RoomType.Boss)
            {
                combatCount++;
                var sim = CombatSimulator.SimulateSingleCombat(player, rewardRng, potionOdds, rarityOdds, RoomType.Boss);
                rewardRng = sim.NextRng;
                potionOdds = sim.NextPotionOdds;
                rarityOdds = sim.NextRarityOdds;

                sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}ボス戦 ({combatCount}戦目)");
                sb.AppendLine($"    👉 {CombatSimulator.FormatCards(sim.Cards)}");
            }
            else if (resolvedRoomType == RoomType.Treasure)
            {
                rewardRng.NextFloat();
                sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}宝箱（レリック抽選でRNG 1消費）");
            }
            else if (resolvedRoomType == RoomType.Shop)
            {
                sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}ショップ");
            }
            else if (resolvedRoomType == RoomType.RestSite)
            {
                sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}焚火");
            }
            else if (resolvedRoomType == RoomType.Event)
            {
                if (pointTypeStr == "Ancient")
                {
                    string ancientName = eventSim?.GetAncientName() ?? "古の彫像";
                    sb.AppendLine($"[{i + 1}] Floor {floorLabel} - 古の彫像（{ancientName}）");
                }
                else
                {
                    EventModel? nextEv = eventSim?.PullNextSimulatedEvent();
                    if (nextEv != null)
                    {
                        string evTitle = EventQueueSimulator.GetSafeEventTitle(nextEv);
                        sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}イベント【{evTitle}】");

                        var optionDescriptions = EventQueueSimulator.GetEventOptionDescriptions(nextEv);
                        for (int optIdx = 0; optIdx < optionDescriptions.Count; optIdx++)
                        {
                            sb.AppendLine($"    ・ 選択肢 {optIdx + 1}: {optionDescriptions[optIdx]}");
                        }
                    }
                    else
                    {
                        sb.AppendLine($"[{i + 1}] Floor {floorLabel} - {prefix}イベント");
                    }
                }
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static Rng CreateBaseRng(Player player, bool assumePendingTreasure)
    {
        Rng baseRng = new Rng(player.PlayerRng.Rewards.ToSerializable());
        if (assumePendingTreasure)
        {
            baseRng.NextFloat();
        }
        return baseRng;
    }
}