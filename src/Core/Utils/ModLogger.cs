using MegaCrit.Sts2.Core.Logging;

namespace RewardPredictorMod;

public static class ModLogger
{
    private const string Tag = "[RewardPredictorMod]";

    public static void Info(string message)
    {
        Log.Info($"{Tag} {message}");
    }

    public static void Warn(string message)
    {
        Log.Warn($"{Tag} {message}");
    }

    public static void Error(string message)
    {
        Log.Error($"{Tag} {message}");
    }
}