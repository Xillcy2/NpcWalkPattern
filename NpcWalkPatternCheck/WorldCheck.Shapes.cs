using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using NpcWalkPattern;
using NpcWalkPattern.Game;
using NpcWalkPattern.Pure;

/// <summary>1.4.0 world checks: idea 7 (squeeze along the leader's path), 12 (stops), 6 (danger).</summary>
static partial class WorldCheck
{
    static void ShapesChecks(Action<bool, string> check)
    {
        PathLines(check);
        SqueezeBendPure(check);
        SqueezeBendWorld(check);
        OpenAfterTail(check);
        StalePath(check);
        StopsAndDanger(check);
    }

    /// <summary>
    /// A building from z 480 to 560 across all x with a gate 12 wide at x 24..36. A walker coming along the building's face from the east (z 470)
    /// turns north into the gate at x 30: the way bends into the gate, so straight-ahead lines run along the wall and never into the gate.
    /// Line of sight is blocked by the building, so the game's walker cannot cut the corner.
    /// </summary>
    sealed class BendWalk : IWalkability
    {
        public const float GateZ = 480, BackZ = 560, FaceZ = 470, GateX = 30;
        public bool IsWalkable(float x, float z) => !(z >= GateZ && z <= BackZ && (x < 24 || x > 36));
        public float GroundHeight(float x, float z) => 300;
        public bool TryStand(float x, float z, float nearY, out float y) { y = 300; return IsWalkable(x, z); }
        public Vector2 Slide(Vector3 from, Vector2 step, float radius) => step;

        public bool LineOfSight(Vector3 from, Vector3 to)
        {
            float d = Vector2.Distance(new Vector2(from.X, from.Z), new Vector2(to.X, to.Z));
            for (float t = 0; t <= d; t += 2)
            {
                var p = Vector3.Lerp(from, to, d > 0 ? t / d : 0);
                if (!IsWalkable(p.X, p.Z)) return false;
            }
            return true;
        }

        public PathResult FindPath(Vector3 from, Vector3 to)
        {
            // The game's paths start with the walker's own spot (MovementSystem.TakePath skips it).
            if (!(from.Z < GateZ && to.Z > BackZ)) return new PathResult([from, to]);
            return new PathResult([from, new Vector3(GateX, 300, MathF.Min(from.Z, FaceZ + 5)), new Vector3(GateX, 300, BackZ + 10), to]);
        }

        /// <summary>The path's length from a point on the building's face (east of the gate) to the gate's mouth at (30, 480).</summary>
        public static float ToGate(Vector3 at) => MathF.Abs(GateX - at.X) + MathF.Max(0, GateZ - at.Z);
    }

    /// <summary>Pure: lines along an L-shaped path follow its bend, stop at its end, and fall back to nothing for an empty path.</summary>
    static void PathLines(Action<bool, string> check)
    {
        var at = new Vector3(0, 300, 440);
        var path = new[] { new Vector3(0, 300, 470), new Vector3(30, 300, 470), new Vector3(30, 310, 570) };
        var lines = PathAhead.Along(at, new Vector2(0, 1), path, 60);
        string text = string.Join(" ", lines.Select(l => $"{l.Distance:0}@({l.Centre.X:0},{l.Centre.Y:0})h({l.Heading.X:0},{l.Heading.Y:0})"));
        bool Has(float x, float z, float hx, float hz) => lines.Any(l => l.Centre == new Vector2(x, z) && l.Heading == new Vector2(hx, hz));
        bool bend = lines.Length == 7 && lines[0].Centre == new Vector2(0, 440) && Has(0, 455, 0, 1)
                    && Has(0, 470, 0, 1) && Has(0, 470, 1, 0) && Has(15, 470, 1, 0) && Has(30, 470, 1, 0) && Has(30, 470, 0, 1);
        check(bend, $"path lines: every 15 units along the bend, and at each bend square to both legs ({text})");
        var up = PathAhead.Along(new Vector3(30, 300, 470), new Vector2(0, 1), path.Skip(2).ToArray(), 60);
        check(up.Length == 5 && MathF.Abs(up[2].Y - 303) < 0.01f, $"path lines: each line at the path's own height there ({string.Join(",", up.Select(l => l.Y.ToString("0.0")))})");
        var shortPath = PathAhead.Along(at, new Vector2(0, 1), [new Vector3(0, 300, 460)], 60);
        check(shortPath.Length == 3 && shortPath[^1].Distance == 20, $"path lines: a path ending 20 ahead is measured to its end only ({shortPath.Length} lines)");
        check(PathAhead.Along(at, new Vector2(0, 1), [at], 60).Length == 0, "path lines: a path of no length gives no lines (the straight ones are used)");
        check(PathAhead.Reach(15) == 52.5f && PathAhead.Reach(5) == 40 && PathAhead.Reach(40) == 60, "path lines: the reach is 3.5 s of walking, 40 to 60");
    }

    /// <summary>
    /// The squeeze step along the bend, fed the leader's place and the rest of its path each second: with path lines it squeezes while the
    /// leader is still well before the gate; with the straight lines of 1.3.x (the control) only once it faces into the gate.
    /// </summary>
    static void SqueezeBendPure(Action<bool, string> check)
    {
        var walk = new BendWalk();
        var members = Enumerable.Repeat(new Member(4, false, false), 7).ToArray();
        float? first(bool usePath)
        {
            var state = new SqueezeState();
            var route = new[] { new Vector3(400, 300, 470), new Vector3(30, 300, 470), new Vector3(30, 300, 570), new Vector3(30, 300, 900) };
            // Walk the route at 15 units a second, one reading a second.
            float along = 0;
            for (long tick = 0; tick < 30 * 80; tick += 30, along += 15)
            {
                var (pos, seg) = PointAt(route, along);
                var dir = Vector2.Normalize(new Vector2(route[seg + 1].X - route[seg].X, route[seg + 1].Z - route[seg].Z));
                var lines = usePath ? PathAhead.Along(pos, dir, route.Skip(seg + 1).ToArray(), PathAhead.Reach(15)) : null;
                if (Squeeze.Step(walk, pos, dir * 15, tick, members, 4, 7, ShapeKind.Square, 1f, state, out _, lines?.Length > 0 ? lines : null))
                    return BendWalk.ToGate(pos);
                if (pos.Z > BendWalk.BackZ) break;
            }
            return null;
        }
        float? withPath = first(true), straight = first(false);

        // A winding path over open ground never squeezes.
        var open = new SqueezeState();
        var zig = new[] { new Vector3(0, 300, 0), new Vector3(30, 300, 20), new Vector3(0, 300, 40), new Vector3(30, 300, 60), new Vector3(0, 300, 80) };
        bool anyOpen = false;
        for (long tick = 0; tick < 300; tick += 30)
        {
            var (pos, seg) = PointAt(zig, tick / 30f * 10);
            var dir = Vector2.Normalize(new Vector2(zig[seg + 1].X - zig[seg].X, zig[seg + 1].Z - zig[seg].Z));
            var lines = PathAhead.Along(pos, dir, zig.Skip(seg + 1).ToArray(), 60);
            anyOpen |= Squeeze.Step(new OpenGroundWalkability((_, _) => 300), pos, dir * 15, tick, members, 4, 7, ShapeKind.Square, 1f, open, out _,
                lines.Length > 0 ? lines : null);
        }
        check(!anyOpen, $"squeeze along the path: a winding path over open ground never squeezes ({open.LastReading})");
        check(withPath is >= 30, $"squeeze along the path: a square squeezes {withPath?.ToString("0") ?? "never"} units (path) before a gate round a bend");
        check(straight is null || straight < 20, $"squeeze control: straight lines (1.3.x) squeeze only {straight?.ToString("0") ?? "never"} units before it");
    }

    /// <summary>
    /// Review of 1.4.0: a leader that wants a new path (GoTo keeps the old HasPath while NeedPath is set) is measured straight ahead, not along
    /// the stale path. (A gate in a wall thinner than the line step was tried too: it is seen anyway, because the leader moves between readings
    /// and the lines land somewhere new each second, so that check could not fail and was dropped.)
    /// </summary>
    static void StalePath(Action<bool, string> check)
    {
        var rig = new Rig();
        var npc = rig.Squad(NpcFaction);
        var lead = rig.Add(npc, "Stale", new Vector3(0, 300, 0));
        rig.World.RunTicks(1);
        WayLine[]? fresh = null, stale = null;
        rig.Step.Due.Enqueue(w =>
        {
            w.Characters.Cold(lead.Slot)!.Path = [new Vector3(0, 300, 50), new Vector3(50, 300, 50)];
            ref var n = ref w.Characters.Next[lead.Slot];
            n.PathCursor = 0;
            n.Flags = (ushort)MoveFlags.HasPath;
            fresh = Squeeze.LinesAhead(w, lead.Slot, new Vector2(0, 15));
            n.Flags = (ushort)(MoveFlags.HasPath | MoveFlags.NeedPath);
            stale = Squeeze.LinesAhead(w, lead.Slot, new Vector2(0, 15));
            n.Flags = 0;
        });
        rig.World.RunTicks(1);
        check(fresh is { Length: > 0 } && stale is null,
            $"squeeze along the path: a current path gives path lines ({fresh?.Length ?? 0}), a path the leader is replacing gives none ({stale?.Length.ToString() ?? "none"})");
    }

    static (Vector3 At, int Segment) PointAt(Vector3[] route, float along)
    {
        for (int s = 0; s + 1 < route.Length; s++)
        {
            float len = Vector3.Distance(route[s], route[s + 1]);
            if (along <= len) return (Vector3.Lerp(route[s], route[s + 1], along / len), s);
            along -= len;
        }
        return (route[^1], route.Length - 2);
    }

    /// <summary>
    /// The real world: a soldier group of 8 walks to a point beyond the gate along the game's path (the walkability's own route). With path lines
    /// the formation step squeezes it while the leader is at least 30 units (along the way) from the gate; with Squeeze.UsePath off (1.3.x) not
    /// before 20.
    /// </summary>
    static void SqueezeBendWorld(Action<bool, string> check)
    {
        (float? At, string Reading, int Starts) Run(bool usePath)
        {
            bool saved = Squeeze.UsePath;
            Squeeze.UsePath = usePath;
            try
            {
                var rig = new Rig(new BendWalk());
                var npc = rig.Squad(NpcFaction);
                var ids = new List<CharacterId>();
                for (int k = 0; k < 8; k++)
                    ids.Add(rig.Add(npc, $"B{k}", new Vector3(400 + 10 * (k / 3), 300, 470 - 8 * (k % 3)), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow));
                rig.World.RunTicks(60);
                rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, ids[0].Slot, new Vector2(30, 900), SpeedMode.Walk));
                for (int t = 0; t < 30 * 60; t++)   // every tick, so the squeeze is seen at the step that made it
                {
                    rig.World.RunTicks(1);
                    var p = rig.World.Characters.Previous[ids[0].Slot].Position;
                    if (rig.Formation.PublishedCopy.TryGetValue(npc.Id, out var pub) && pub.Squeezed)
                        return (BendWalk.ToGate(p), rig.Formation.DumpText, rig.Formation.SqueezeStartsPath);
                    if (p.Z > BendWalk.GateZ) break;
                }
                return (null, rig.Formation.DumpText, 0);
            }
            finally { Squeeze.UsePath = saved; }
        }
        var withPath = Run(true);
        var straight = Run(false);
        check(withPath.At is >= 30 && withPath.Starts >= 1,
            $"world squeeze: a group walking the game's path squeezes {withPath.At?.ToString("0") ?? "never"} units before a gate round a bend ({withPath.Starts} along a path; {withPath.Reading.Split('\n')[0]})");
        check(straight.At is null || straight.At < 20,
            $"world squeeze control: measuring straight ahead (1.3.x) it squeezes only {straight.At?.ToString("0") ?? "never"} units before");
    }

    /// <summary>
    /// A square of 8 squeezed through a 24-unit gap: it spreads out only after its squeezed length past the gap (idea 7), where 1.3.x spread it
    /// 3 s (45 units) after the leader's lines read open.
    /// </summary>
    static void OpenAfterTail(Action<bool, string> check)
    {
        var walk = new GapWalk();
        var members = Enumerable.Repeat(new Member(4, false, false), 7).ToArray();
        var state = new SqueezeState();
        var heading = new Vector2(0, 1);
        long openFromLeader = -1, backAt = -1;
        ShapeKind squeezedAs = ShapeKind.Square;
        for (long tick = 0; tick < 3000; tick += 30)
        {
            float z = 700 + tick * 15f / 30;
            bool sq = Squeeze.Step(walk, new Vector3(0, 300, z), heading * 15, tick, members, 4, 7, ShapeKind.Square, 1f, state, out var shape);
            if (sq) squeezedAs = shape;
            if (z > 1000 && openFromLeader < 0) openFromLeader = tick;   // the leader's lines (0, 20, 40 ahead) all past the gap
            if (openFromLeader >= 0 && !sq) { backAt = tick; break; }
        }
        float length = Squeeze.Length(Shapes.Layout(squeezedAs, members, 4, 1f, 7), members, 4);
        float walked = (backAt - openFromLeader) / 30f * 15;
        check(backAt > 0 && walked >= length + 10,   // 1.3.x opened after 3 s (45 units): a shape 44 long would pass "its length" alone
            $"squeeze open: a squeezed group ({squeezedAs}, {length:0} long) spreads after walking {walked:0} past the open readings (its length or more)");
        check(SqueezeRules.OpenWait(length, 15) <= SqueezeRules.MostOpenTicks && SqueezeRules.OpenWait(10, 15) == SqueezeRules.OpenTicks,
            "squeeze open: the wait is at least 3 s and at most 8 s");
    }
}
