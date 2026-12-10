using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Random;

namespace RewardPredictorMod;

[HarmonyPatch]
public static class RngConsumptionPatch
{
    /// <summary>
    /// 予測シミュレーション実行中の再入・無限再帰を防止するガードカウンタ。
    /// 0 より大きい間は Rng.Next* の Postfix による自動再計算を抑止する。
    /// </summary>
    public static int SuppressDepth { get; set; }

    // _counter++ を行う8つのコアメソッドを対象にする
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextBool));
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextInt), new[] { typeof(int) });
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextInt), new[] { typeof(int), typeof(int) });
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextUnsignedInt), new[] { typeof(uint), typeof(uint) });
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextUnsignedLong), System.Type.EmptyTypes);
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextUnsignedLong), new[] { typeof(ulong), typeof(ulong) });
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextFloat), new[] { typeof(float), typeof(float) });
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextDouble), System.Type.EmptyTypes);
        yield return AccessTools.Method(typeof(Rng), nameof(Rng.NextDouble), new[] { typeof(double), typeof(double) });
    }

    [HarmonyPostfix]
    public static void Postfix(Rng __instance, MethodBase __originalMethod)
    {
        if (SuppressDepth > 0) return;

        // PredictionManager 側にインスタンスとメソッド名を渡して判定・処理を任せる
        PredictionManager.CheckAndHandleRewardsRngConsumption(__instance, __originalMethod.Name);
    }
}