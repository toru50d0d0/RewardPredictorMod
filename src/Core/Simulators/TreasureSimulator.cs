using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public sealed class TreasureSimulationResult
{
    public IReadOnlyList<string> RelicNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<RelicModel> Relics { get; init; } = Array.Empty<RelicModel>();
    public bool IsBlitz { get; init; }
    public int PlayerCount { get; init; }
    public bool ConsumedRewardRngForGold { get; init; }
}

public sealed class TreasureSimulator
{
    private readonly IRunState _runState;
    private readonly Rng _treasureRelicsRng;
    private readonly RelicGrabBag _sharedGrabBag;

    private TreasureSimulator(IRunState runState, Rng treasureRelicsRng, RelicGrabBag sharedGrabBag)
    {
        _runState = runState;
        _treasureRelicsRng = treasureRelicsRng;
        _sharedGrabBag = sharedGrabBag;
    }

    public static TreasureSimulator? FromRunState(IRunState? runState)
    {
        if (runState?.Rng?.TreasureRoomRelics == null || runState.SharedRelicGrabBag == null)
        {
            return null;
        }

        try
        {
            var clonedRng = new Rng(runState.Rng.TreasureRoomRelics.ToSerializable());
            var clonedBag = RelicGrabBag.FromSerializable(runState.SharedRelicGrabBag.ToSerializable());
            return new TreasureSimulator(runState, clonedRng, clonedBag);
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[TreasureSimulator] 初期化に失敗: {ex.Message}");
            return null;
        }
    }

    public TreasureSimulator Clone()
    {
        return new TreasureSimulator(
            _runState,
            new Rng(_treasureRelicsRng.ToSerializable()),
            RelicGrabBag.FromSerializable(_sharedGrabBag.ToSerializable())
        );
    }

    /// <summary>
    /// OneOffSynchronizer.DoTreasureRoomRewards に準拠したローカルプレイヤーの報酬RNG消費（ゴールド抽選）。
    /// ブリッツモード時はゴールド抽選を行わないため消費 0。
    /// </summary>
    public static bool AdvanceRewardRngForGold(Player? localPlayer, Rng? rewardRng)
    {
        if (localPlayer?.RunState == null || rewardRng == null) return false;
        if (localPlayer.RunState.GameMode == GameMode.Blitz) return false;
        if (!Hook.ShouldGenerateTreasure(localPlayer.RunState, localPlayer)) return false;

        rewardRng.NextInt(42, 53);
        return true;
    }

    /// <summary>
    /// TreasureRoomRelicSynchronizer.BeginRelicPicking に準拠して宝箱の中身レリックを抽選・消費する。
    /// </summary>
    public TreasureSimulationResult RollNextChest(Player? localPlayer, Rng? rewardRng)
    {
        bool consumedGoldRng = AdvanceRewardRngForGold(localPlayer, rewardRng);
        bool isBlitz = _runState.GameMode == GameMode.Blitz;
        int playerCount = _runState.Players?.Count ?? 0;
        var relics = new List<string>();
        var relicModels = new List<RelicModel>();

        if (_runState.Players != null)
        {
            // ラウンド1: 各プレイヤーに対して Hook.ShouldGenerateTreasure を確認して抽選
            foreach (Player p in _runState.Players)
            {
                if (p == null) continue;
                if (!Hook.ShouldGenerateTreasure(_runState, p)) continue;

                RelicRarity rarity = RelicFactory.RollRarity(_treasureRelicsRng);
                RelicModel? relic = _sharedGrabBag.PullFromFront(rarity, _runState) ?? RelicFactory.FallbackRelic;
                relics.Add(FormatRelicName(relic));
                if (relic != null) relicModels.Add(relic);
            }

            // ブリッツモード時はラウンド2としてプレイヤー人数分の追加レリックを抽選
            if (isBlitz)
            {
                for (int i = 0; i < _runState.Players.Count; i++)
                {
                    RelicRarity rarity = RelicFactory.RollRarity(_treasureRelicsRng);
                    RelicModel? relic = _sharedGrabBag.PullFromFront(rarity, _runState) ?? RelicFactory.FallbackRelic;
                    relics.Add(FormatRelicName(relic));
                    if (relic != null) relicModels.Add(relic);
                }
            }
        }

        return new TreasureSimulationResult
        {
            RelicNames = relics,
            Relics = relicModels,
            IsBlitz = isBlitz,
            PlayerCount = playerCount,
            ConsumedRewardRngForGold = consumedGoldRng
        };
    }

    public static string FormatChestSummary(TreasureSimulationResult? result)
    {
        if (result == null)
        {
            return "宝箱（レリック予測不可）";
        }

        string blitzTag = result.IsBlitz ? "［ブリッツ仕様］" : string.Empty;
        string contents = result.RelicNames.Count > 0
            ? string.Join(" / ", result.RelicNames)
            : "レリックなし";

        return $"宝箱{blitzTag}（{contents}）";
    }

    public static string FormatChestSummaryBbCode(TreasureSimulationResult? result)
    {
        if (result == null)
        {
            return "宝箱（レリック予測不可）";
        }

        string blitzTag = result.IsBlitz ? "［ブリッツ仕様］" : string.Empty;
        string contents;
        if (result.Relics.Count > 0)
        {
            contents = string.Join(" / ", result.Relics.Select(r => UiFormatHelper.FormatRelicBbCode(r)));
        }
        else if (result.RelicNames.Count > 0)
        {
            contents = string.Join(" / ", result.RelicNames.Select(UiFormatHelper.EscapeBbCode));
        }
        else
        {
            contents = "レリックなし";
        }

        return $"宝箱{blitzTag}（{contents}）";
    }

    private static string FormatRelicName(RelicModel? relic)
    {
        if (relic == null) return "不明なレリック";
        try
        {
            return StringHelper.StripBbCode(relic.Title.GetFormattedText()).Trim();
        }
        catch
        {
            return relic.Id.Entry;
        }
    }
}
