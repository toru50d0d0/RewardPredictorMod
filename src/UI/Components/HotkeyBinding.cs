using Godot;

namespace RewardPredictorMod;

internal static class HotkeyBinding
{
    private static Key _bound = Key.F11;
    private static Key _ignoredUntilReleased = Key.None;

    public static Key Bound => _bound;
    public static string? Name => _bound == Key.None ? null : _bound.ToString();

    public static bool IsDown()
    {
        if (_bound == Key.None) return false;
        if (_ignoredUntilReleased == _bound)
        {
            if (Input.IsKeyPressed(_bound)) return false;
            _ignoredUntilReleased = Key.None;
        }
        return Input.IsKeyPressed(_bound);
    }

    public static void Set(Key key)
    {
        _bound = key;
        _ignoredUntilReleased = key;
    }
}