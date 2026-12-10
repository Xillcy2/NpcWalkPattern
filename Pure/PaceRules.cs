namespace NpcWalkPattern.Pure;

public enum PaceMode { Walk, KeepSpeed, Off }

public static class PaceRules
{
    /// <summary>Distance behind its place at which a member counts as far behind: 12 m.</summary>
    public const float FarBehind = 120;
    /// <summary>The game's own town-trip rule: 90% of the slowest member's top speed.</summary>
    public const float SlowerShare = 0.9f;

    /// <summary>The leader's speed limit (world units a second), or null for none. <paramref name="slowestLaggerTop"/> is the lowest top speed
    /// among members more than <see cref="FarBehind"/> from their places, null when nobody is.</summary>
    public static float? LeaderCap(PaceMode mode, bool reason, float walkSpeed, float? slowestLaggerTop)
    {
        if (mode == PaceMode.Off || reason) return null;
        float? wait = slowestLaggerTop is { } top ? top * SlowerShare : null;
        if (mode == PaceMode.KeepSpeed) return wait;
        return wait is { } w ? MathF.Min(walkSpeed, w) : walkSpeed;
    }
}
