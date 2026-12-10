using System.Numerics;

namespace NpcWalkPattern.Pure;

/// <summary>One line the squeeze measures across the way: its centre (X/Z), the way there (unit), the height to ask walkability at, and how far
/// along the way it lies from the leader.</summary>
public readonly record struct WayLine(Vector2 Centre, Vector2 Heading, float Y, float Distance);

/// <summary>
/// Idea 7 (1.4.0): where the squeeze measures the way. Along the leader's path when it has one, so a bend into a gate is seen before the leader
/// faces it; else straight ahead along its velocity (1.3.x).
/// </summary>
public static class PathAhead
{
    /// <summary>Distance between lines along the way (units). 10 was tried (review 1.4.0: a thin wall could fall between lines), but the readings
    /// move with the leader each second and a 6-thick wall was seen at 15 too, while 10 cost half as many samples again in a busy town.</summary>
    public const float Step = 15;

    /// <summary>How far ahead the lines reach: the distance the leader walks in this time, between <see cref="MinReach"/> and <see cref="MaxReach"/>.</summary>
    public const float LookSeconds = 3.5f;
    public const float MinReach = 40, MaxReach = 60;

    /// <summary>The straight lines of 1.3.x: at the leader and 20 and 40 ahead.</summary>
    static readonly float[] Straight = [0, 20, 40];

    public static float Reach(float speed) => Math.Clamp(speed * LookSeconds, MinReach, MaxReach);

    /// <summary>The 1.3.x lines: straight ahead along <paramref name="heading"/> (unit), all at the leader's height.</summary>
    public static WayLine[] StraightLines(Vector3 at, Vector2 heading)
    {
        var lines = new WayLine[Straight.Length];
        for (int k = 0; k < Straight.Length; k++)
            lines[k] = new WayLine(new Vector2(at.X, at.Z) + heading * Straight[k], heading, at.Y, Straight[k]);
        return lines;
    }

    /// <summary>
    /// Lines every <see cref="Step"/> units along the polyline from the leader at <paramref name="at"/> through <paramref name="path"/> (the points
    /// still ahead, in order), up to <paramref name="reach"/> or the path's end, and two more at each point of the path within the reach, square to
    /// the leg into it and to the leg out of it (paths turn at gate mouths and corners: a line square to a leg that crosses a gap at an angle reads
    /// it wider than it is). Each line is at the path's height there. The line at the leader takes <paramref name="heading"/> (its way of walking)
    /// when it has one, else the first segment's. Empty when the path has no length.
    /// </summary>
    public static WayLine[] Along(Vector3 at, Vector2 heading, IReadOnlyList<Vector3> path, float reach)
    {
        var pts = new List<Vector3>(8) { at };
        float length = 0;
        foreach (var p in path)
        {
            if (length > reach) break;   // the points past the reach are not needed
            float d = DistanceXZ(pts[^1], p);
            if (d <= 0.01f) continue;
            pts.Add(p);
            length += d;
        }
        if (pts.Count < 2) return [];

        var lines = new List<WayLine>();
        float walked = 0, want = 0;
        for (int s = 0; s + 1 < pts.Count && want <= reach; s++)
        {
            var a = pts[s];
            var b = pts[s + 1];
            float len = DistanceXZ(a, b);
            var dir = new Vector2(b.X - a.X, b.Z - a.Z) / len;
            if (s > 0 && want <= walked + 1e-4f) want += Step;   // the leg's start is the last leg's end: its lines are there already
            while (want < walked + len - 1e-4f && want <= reach)
            {
                float t = Math.Clamp((want - walked) / len, 0, 1);
                var centre = new Vector2(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
                var h = want == 0 && heading.LengthSquared() > 0.5f ? heading : dir;
                lines.Add(new WayLine(centre, h, a.Y + (b.Y - a.Y) * t, want));
                want += Step;
            }
            walked += len;
            // The point the leg ends at: square to the leg into it, and to the leg out of it when there is one.
            if (walked <= reach)
            {
                var end = new Vector2(b.X, b.Z);
                lines.Add(new WayLine(end, dir, b.Y, walked));
                if (s + 2 < pts.Count && DistanceXZ(b, pts[s + 2]) > 0.01f)
                    lines.Add(new WayLine(end, new Vector2(pts[s + 2].X - b.X, pts[s + 2].Z - b.Z) / DistanceXZ(b, pts[s + 2]), b.Y, walked));
            }
        }
        return [.. lines];
    }

    static float DistanceXZ(Vector3 a, Vector3 b) => new Vector2(b.X - a.X, b.Z - a.Z).Length();
}
