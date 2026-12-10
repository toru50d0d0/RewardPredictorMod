using System;
using System.Collections.Generic;
using System.Linq;

namespace RewardPredictorMod;

/// <summary>
/// 戦闘中・行動予測におけるドリフト（予測と実結果のズレ）要因分類。
/// ConfigManager.Current.DriftWarningLevel:
///   0 = オフ（表示しない）
///   1 = 主要のみ（未確定のプレイヤー選択・連鎖省略・ランダム対象の反応効果など）
///   2 = すべて（未解析の追加効果を含むすべて）
/// </summary>
public enum PredictionDriftReason
{
    None = 0,
    UnresolvedPlayerChoice = 1,
    ChainedCardEffectOmitted = 2,
    CardDrawLimitExceeded = 3,
    RandomTargetEffectOmitted = 4,
    MethodNotMirrored = 5
}

public static class PredictionDriftWarning
{
    public static bool IsMajor(PredictionDriftReason reason) => reason switch
    {
        PredictionDriftReason.UnresolvedPlayerChoice => true,
        PredictionDriftReason.ChainedCardEffectOmitted => true,
        PredictionDriftReason.CardDrawLimitExceeded => true,
        PredictionDriftReason.RandomTargetEffectOmitted => true,
        _ => false
    };

    public static bool ShouldDisplay(PredictionDriftReason reason)
    {
        if (reason == PredictionDriftReason.None) return false;
        int level = ConfigManager.Current.DriftWarningLevel;
        if (level <= 0) return false;
        if (level == 1) return IsMajor(reason);
        return true;
    }

    public static bool HasDisplayableRisk(IEnumerable<PredictionDriftReason>? reasons)
    {
        if (reasons == null) return false;
        foreach (PredictionDriftReason r in reasons)
        {
            if (ShouldDisplay(r)) return true;
        }
        return false;
    }

    public static string Describe(PredictionDriftReason reason) => reason switch
    {
        PredictionDriftReason.UnresolvedPlayerChoice => "選択次第で後続RNGが変動",
        PredictionDriftReason.ChainedCardEffectOmitted => "連鎖効果の一部を省略",
        PredictionDriftReason.CardDrawLimitExceeded => "手札上限(10枚)によりドロー打切",
        PredictionDriftReason.RandomTargetEffectOmitted => "被弾時効果/分裂等によりズレの可能性",
        PredictionDriftReason.MethodNotMirrored => "一部未解析の追加効果あり",
        _ => string.Empty
    };

    public static string? FormatWarningLineBbCode(IEnumerable<PredictionDriftReason>? reasons)
    {
        if (reasons == null) return null;
        var visible = reasons
            .Where(ShouldDisplay)
            .Distinct()
            .Select(Describe)
            .Where(s => !string.IsNullOrEmpty(s))
            .ToList();
        if (visible.Count == 0) return null;

        return $"[color=#FFD25A]* 予測ドリフト注意: {UiFormatHelper.EscapeBbCode(string.Join(" / ", visible))}[/color]";
    }
}
