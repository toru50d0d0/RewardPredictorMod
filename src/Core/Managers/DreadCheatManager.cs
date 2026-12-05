// 注意: ゲーム側の型定義に起因する不要な null 参照警告 (CS8602) をファイル全体で抑制しています。
#pragma warning disable CS8602

using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;

namespace RewardPredictorMod;

public static class DreadCheatManager
{
    public static void SetWinStreak(ModelId characterId, bool isMultiplayer, int streak, bool updateBest = true)
    {
        var progress = SaveManager.Instance?.Progress;
        if (progress == null) return;

        var stats = progress.GetStatsForCharacter(characterId);
        if (stats == null) return;

        int clampedStreak = System.Math.Max(0, streak);

        if (isMultiplayer)
        {
            stats.CurrentMultiplayerDreadWinStreak = clampedStreak;
            if (updateBest)
            {
                stats.BestMultiplayerDreadWinStreakThisVersion = clampedStreak;
                stats.BestMultiplayerDreadWinStreakOldVersion = clampedStreak;
            }
            progress.PendingMultiplayerDreadWinStreakResult = null;
        }
        else
        {
            stats.CurrentSingleplayerDreadWinStreak = clampedStreak;
            if (updateBest)
            {
                stats.BestSingleplayerDreadWinStreakThisVersion = clampedStreak;
                stats.BestSingleplayerDreadWinStreakOldVersion = clampedStreak;
            }
            progress.PendingSingleplayerDreadWinStreakResult = null;
        }

        SaveManager.Instance.SaveProgressFile();
        ModLogger.Info($"[DreadCheat] {(isMultiplayer ? "マルチ" : "シングル")}の連勝数と最高記録を {characterId} に対して {clampedStreak} に設定しました。");
    }

    public static (int current, int bestThis, int bestOld) GetWinStreaksDetail(ModelId characterId, bool isMultiplayer)
    {
        var progress = SaveManager.Instance?.Progress;
        if (progress == null) return (0, 0, 0);

        var stats = progress.GetStatsForCharacter(characterId);
        if (stats == null) return (0, 0, 0);

        if (isMultiplayer)
        {
            return (
                stats.CurrentMultiplayerDreadWinStreak,
                stats.BestMultiplayerDreadWinStreakThisVersion,
                stats.BestMultiplayerDreadWinStreakOldVersion
            );
        }
        else
        {
            return (
                stats.CurrentSingleplayerDreadWinStreak,
                stats.BestSingleplayerDreadWinStreakThisVersion,
                stats.BestSingleplayerDreadWinStreakOldVersion
            );
        }
    }
}