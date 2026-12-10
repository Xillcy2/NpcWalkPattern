using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using NpcWalkPattern.Pure;

namespace NpcWalkPattern.Game;

/// <summary>A group's squeeze state, owned by <see cref="FormationStep"/> (one per squad id).</summary>
internal sealed class SqueezeState
{
    /// <summary>Walking as a column of two or single file now.</summary>
    public bool Squeezed;

    /// <summary>The squeeze shape while squeezed.</summary>
    public ShapeKind Shape = ShapeKind.TwoAbreast;

    /// <summary>The tick the way became wide enough again, or -1.</summary>
    public long OpenSince = -1;

    /// <summary>The tick the leader stopped while squeezed, or -1.</summary>
    public long StandingSince = -1;

    /// <summary>The last reading (for `npcwalk dump`): free width ahead, picked shape's width, column of two's width, walkable samples per line.</summary>
    public string LastReading = "-";

    /// <summary>Idea 7: how far along the way the narrowest line of the last reading lay, and whether the lines followed the leader's path.</summary>
    public float NarrowAt;
    public bool AlongPath;
}

/// <summary>
/// Design 6.3: a group walking through a passage narrower than its shape squeezes into a column of two or single file. The passage is measured
/// across the way on lines from the leader on (idea 7, 1.4.0: along the leader's path, see <see cref="PathAhead"/>; without a path, straight
/// ahead at 0, 20 and 40 units): from the line's centre outwards to the first wall on each side. A line whose centre is itself a wall is skipped
/// (live run 2026-12-07: reading a wall ahead as a gap put 99 of 136 Hub groups in single file).
/// </summary>
internal static class Squeeze
{
    /// <summary>Leader speed (units/s) above which the group counts as moving.</summary>
    internal const float MovingSpeed = 5;

    /// <summary>Distance between samples across the way (units).</summary>
    internal const float Step_ = 2.5f;

    /// <summary>Offline checks and timing runs only: false measures straight ahead as 1.3.x did (the control that shows the path lines matter).</summary>
    internal static bool UsePath = Environment.GetEnvironmentVariable("NPCWALK_STRAIGHT") != "1";   // the env switch: timing runs only

    internal static bool Narrow(World world, GroupView g, ShapeKind picked, float spacing, SqueezeState state, out ShapeKind squeezed)
    {
        var hot = world.Characters.Previous[g.HeadSlot];
        var velocity = new Vector2(hot.Velocity.X, hot.Velocity.Z);
        var lines = UsePath && velocity.Length() > MovingSpeed ? LinesAhead(world, g.HeadSlot, velocity) : null;   // a standing leader reads no lines
        return Step(world.Walkability, hot.Position, velocity, world.Tick, g.Members, Groups.Radius(world.Characters.Cold(g.HeadSlot)), g.Seed,
            picked, spacing, state, out squeezed, lines);
    }

    /// <summary>
    /// Idea 7: the lines along the leader's path, or null (the straight lines) when it has none. Read in SlowWorld, where the path (replaced
    /// whole in a serial phase) and this tick's cursor and flags belong together, so from <c>Next</c>.
    /// </summary>
    internal static WayLine[]? LinesAhead(World world, int headSlot, Vector2 velocity)
    {
        ref readonly var n = ref world.Characters.Next[headSlot];
        // A path is current only while no new one is wanted or asked for: GoTo keeps the old HasPath while NeedPath is set (review 1.4.0).
        if ((n.Flags & (ushort)MoveFlags.AnyPath) != (ushort)MoveFlags.HasPath || world.Characters.Cold(headSlot) is not { } cold) return null;
        var path = cold.Path;
        if (n.PathCursor < 0 || n.PathCursor >= path.Length) return null;
        float speed = velocity.Length();
        var heading = speed > 0.1f ? velocity / speed : Vector2.Zero;
        var lines = PathAhead.Along(n.Position, heading, new ArraySegment<Vector3>(path, n.PathCursor, path.Length - n.PathCursor), PathAhead.Reach(speed));
        return lines.Length > 0 ? lines : null;
    }

    /// <summary>
    /// The squeeze step without the world: the leader at <paramref name="at"/> moving at <paramref name="velocity"/> (X/Z) at
    /// <paramref name="tick"/>. A narrower reading takes effect at once; a wider one only after <see cref="SqueezeRules.OpenTicks"/> of moving on
    /// ground that wide. A leader standing for <see cref="SqueezeRules.OpenTicks"/> spreads the group out (the next move measures again).
    /// </summary>
    internal static bool Step(IWalkability walk, Vector3 at, Vector2 velocity, long tick, IReadOnlyList<Member> members, float headRadius,
        ulong seed, ShapeKind picked, float spacing, SqueezeState state, out ShapeKind squeezed, WayLine[]? lines = null)
    {
        if (velocity.Length() <= MovingSpeed)
        {
            if (state.Squeezed)
            {
                if (state.StandingSince < 0) state.StandingSince = tick;
                else if (tick - state.StandingSince >= SqueezeRules.OpenTicks) Open(state);
            }
            squeezed = state.Shape;
            return state.Squeezed;
        }
        state.StandingSince = -1;

        float pickedWidth = Width(Shapes.Layout(picked, members, headRadius, spacing, seed), members, headRadius);
        float pairsWidth = Width(Shapes.Layout(ShapeKind.TwoAbreast, members, headRadius, spacing, seed), members, headRadius);
        state.AlongPath = lines is not null;
        var way = lines ?? PathAhead.StraightLines(at, Vector2.Normalize(velocity));
        float span = Span(walk, way, pickedWidth, out string read, out state.NarrowAt);
        state.LastReading = $"span {span:0} picked {pickedWidth:0} pairs {pairsWidth:0} {(lines is null ? "straight" : "path")} {read}";

        ShapeKind? want = SqueezeRules.Decide(span, pickedWidth, pairsWidth);   // null = the picked shape fits
        int now = Rank(state.Squeezed ? state.Shape : null), wanted = Rank(want);
        if (wanted < now)
        {
            state.Squeezed = true;
            state.Shape = want!.Value;
            state.OpenSince = -1;
        }
        else if (wanted > now)
        {
            if (state.OpenSince < 0) state.OpenSince = tick;
            // Idea 7: wait until the squeezed shape has walked its own length past the narrow place, so its tail is out of it.
            float length = Length(Shapes.Layout(state.Shape, members, headRadius, spacing, seed), members, headRadius);
            if (tick - state.OpenSince >= SqueezeRules.OpenWait(length, velocity.Length()))
            {
                if (want is { } w) { state.Shape = w; state.OpenSince = -1; }
                else Open(state);
            }
        }
        else state.OpenSince = -1;

        squeezed = state.Shape;
        return state.Squeezed;
    }

    /// <summary>File 0, pairs 1, the picked shape (null) 2.</summary>
    static int Rank(ShapeKind? s) => s switch { null => 2, ShapeKind.File => 0, _ => 1 };

    static void Open(SqueezeState state)
    {
        state.Squeezed = false;
        state.Shape = ShapeKind.TwoAbreast;
        state.OpenSince = -1;
        state.StandingSince = -1;
    }

    /// <summary>Width across (Y) of a layout with the leader, bodies included.</summary>
    internal static float Width(Layout layout, IReadOnlyList<Member> members, float headRadius)
    {
        float min = -headRadius, max = headRadius;
        for (int k = 0; k < layout.Places.Length; k++)
        {
            min = MathF.Min(min, layout.Places[k].Y - members[k].Radius);
            max = MathF.Max(max, layout.Places[k].Y + members[k].Radius);
        }
        return max - min;
    }

    /// <summary>Length along X (front to back) of a layout with the leader, bodies included.</summary>
    internal static float Length(Layout layout, IReadOnlyList<Member> members, float headRadius)
    {
        float min = -headRadius, max = headRadius;
        for (int k = 0; k < layout.Places.Length; k++)
        {
            min = MathF.Min(min, layout.Places[k].X - members[k].Radius);
            max = MathF.Max(max, layout.Places[k].X + members[k].Radius);
        }
        return max - min;
    }

    /// <summary>
    /// The narrowest free width across the way (units) over the straight lines at the leader and 20 and 40 ahead (1.3.x), each measured from the
    /// line's centre to the first wall on each side, up to <paramref name="width"/> on each side. Lines whose centre is a wall are skipped; with
    /// none left, the way counts as open (the path turns, the group follows it).
    /// </summary>
    internal static float Span(IWalkability walk, Vector3 at, Vector2 heading, float width) =>
        Span(walk, PathAhead.StraightLines(at, heading), width, out _, out _);

    /// <summary>The narrowest free width over <paramref name="lines"/> (see the overload above); <paramref name="narrowAt"/>: how far along the way
    /// the narrowest line lies (-1 when every line was a wall).</summary>
    internal static float Span(IWalkability walk, IReadOnlyList<WayLine> lines, float width, out string read, out float narrowAt)
    {
        var sb = new System.Text.StringBuilder();
        float narrowest = float.MaxValue;
        narrowAt = -1;
        int reach = (int)MathF.Ceiling(width / Step_);
        foreach (var line in lines)
        {
            var across = new Vector2(line.Heading.Y, -line.Heading.X);
            if (!walk.IsWalkable(line.Centre.X, line.Centre.Y, line.Y)) { sb.Append("wall/"); continue; }
            // The second side only needs what the first left short of the width (the span is capped at the width): on open ground one side.
            float left = Side(walk, line.Centre, across, reach, line.Y);
            int rest = (int)MathF.Ceiling(MathF.Max(0, width - left) / Step_);
            float free = left + (rest > 0 ? Side(walk, line.Centre, -across, rest, line.Y) : 0);
            sb.Append(free.ToString("0")).Append('/');
            if (free < narrowest) { narrowest = free; narrowAt = line.Distance; }
        }
        read = sb.ToString();
        return narrowest == float.MaxValue ? width : MathF.Min(narrowest, width);
    }

    /// <summary>Free distance from <paramref name="centre"/> along <paramref name="dir"/> to the first unwalkable sample (at most reach steps).</summary>
    static float Side(IWalkability walk, Vector2 centre, Vector2 dir, int reach, float nearY)
    {
        for (int k = 1; k <= reach; k++)
        {
            var p = centre + dir * (k * Step_);
            if (!walk.IsWalkable(p.X, p.Y, nearY)) return (k - 0.5f) * Step_;
        }
        return reach * Step_;
    }
}
