using System.Numerics;

namespace NpcWalkPattern.Pure;

/// <summary>
/// Smooth periodic waves from plain arithmetic (no trig), so they come out the same on every machine and thread count.
/// </summary>
public static class Wave
{
    /// <summary>A smooth wave from 0 up to 1 and back, period 1: 0 at u = 0, 1 at u = 0.5 (a smoothstep of a triangle).</summary>
    public static float Up(double u)
    {
        double f = u - Math.Floor(u);
        double tri = 1 - Math.Abs(2 * f - 1);
        return (float)(tri * tri * (3 - 2 * tri));
    }

    /// <summary>The same wave from -1 to 1.</summary>
    public static float Swing(double u) => 2 * Up(u) - 1;
}

/// <summary>
/// Idea 9 (2026-12-07): shapes that move a little, so a group walks like people and not like a parade block. The layout stretches slowly along
/// and across (never shrinks, so nobody comes closer than the layout put them) and each walker drifts a little round its place.
/// </summary>
public static class Living
{
    /// <summary>The group lengthens by up to this share and back again (a slow accordion).</summary>
    public const float Along = 0.12f;

    /// <summary>The group widens by up to this share and back again.</summary>
    public const float Across = 0.10f;

    /// <summary>
    /// Each walker drifts up to this share of the gap from its place. Two neighbours can come at most 2 x this x the gap closer, so they keep at
    /// least 0.3 x the gap between them (the layout puts bodies their radii plus the gap apart).
    /// </summary>
    public const float Sway = 0.35f;

    const double TicksPerSecond = 30;

    /// <summary>
    /// The places at <paramref name="tick"/>. <paramref name="walkerSeeds"/> line up with <paramref name="places"/>; <paramref name="gap"/> is the
    /// layout's gap between bodies (<see cref="Shapes.GapFor"/>).
    /// </summary>
    public static Vector2[] At(IReadOnlyList<Vector2> places, IReadOnlyList<ulong> walkerSeeds, ulong groupSeed, float gap, long tick)
    {
        var rng = new Rng(groupSeed ^ 0x4C6976696E67UL);
        double t = tick / TicksPerSecond;
        float along = 1 + Along * Wave.Up(t / rng.Range(9, 15) + rng.Unit());
        float across = 1 + Across * Wave.Up(t / rng.Range(7, 13) + rng.Unit());

        // Each axis swings at most 0.7 of the reach, so the drift stays inside a circle of Sway x gap (0.7 x sqrt 2 < 1).
        float reach = Sway * gap * 0.7f;
        var output = new Vector2[places.Count];
        for (int k = 0; k < places.Count; k++)
        {
            var r = new Rng(walkerSeeds[k] ^ 0x53776179UL);
            float px = r.Range(4, 9), py = r.Range(4, 9);
            var drift = new Vector2(reach * Wave.Swing(t / px + r.Unit()), reach * Wave.Swing(t / py + r.Unit()));
            output[k] = new Vector2(places[k].X * along, places[k].Y * across) + drift;
        }
        return output;
    }
}
