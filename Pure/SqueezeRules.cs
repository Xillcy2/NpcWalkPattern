namespace NpcWalkPattern.Pure;

/// <summary>The squeeze decision (design 6.3): the way ahead against the widths of the picked shape and of a column of two.</summary>
public static class SqueezeRules
{
    /// <summary>Ticks of open ground before a squeezed group spreads out again (3 s at 30 ticks a second).</summary>
    public const long OpenTicks = 90;

    /// <summary>Most ticks a squeezed group waits on open ground before it spreads out (8 s).</summary>
    public const long MostOpenTicks = 240;

    /// <summary>
    /// Idea 7 (1.4.0): ticks of open ground before a squeezed group walking at <paramref name="speed"/> spreads out: long enough for a shape
    /// <paramref name="squeezedLength"/> long to walk its length and 20 more past the narrow place (the tail is out of it), at least
    /// <see cref="OpenTicks"/>, at most <see cref="MostOpenTicks"/>.
    /// </summary>
    public static long OpenWait(float squeezedLength, float speed) =>
        Math.Clamp((long)MathF.Ceiling((squeezedLength + 20) / MathF.Max(speed, 1) * 30), OpenTicks, MostOpenTicks);

    /// <summary>Null when <paramref name="span"/> holds the picked shape, <see cref="ShapeKind.TwoAbreast"/> when it holds a column of two, else
    /// <see cref="ShapeKind.File"/>. All widths in world units.</summary>
    public static ShapeKind? Decide(float span, float pickedWidth, float pairsWidth)
    {
        if (span >= pickedWidth) return null;
        return span >= pairsWidth ? ShapeKind.TwoAbreast : ShapeKind.File;
    }
}
