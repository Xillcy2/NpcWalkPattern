using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using NpcWalkPattern.Pure;

namespace NpcWalkPattern.Game;

/// <summary>
/// Design 6 and 7: about once a second, gives each qualifying NPC group the places of its shape (SquadFormationSlots) when its layout key changes;
/// nothing new while it fights; null when it stops qualifying.
/// </summary>
internal sealed class FormationStep : ITickSystem
{
    /// <summary>The step of the world now running (a new world makes a new one).</summary>
    internal static volatile FormationStep? Current;

    /// <summary>Ticks between steps (30 ticks a second).</summary>
    internal const int Every = 30;

    internal volatile string StatusText = "no groups yet";

    readonly PopulationData? _data;
    readonly KindCache _kinds;
    Options _options = Options.Current;
    /// <summary>Squad id → its places (squad ids are never reused within a world): the squads we have given places.</summary>
    readonly Dictionary<int, Placed> _placed = [];
    readonly HashSet<int> _seen = [];
    readonly Dictionary<int, SqueezeState> _squeeze = [];
    readonly Dictionary<int, (string Shape, float Ratio, bool Squeezed)> _last = [];
    readonly Dictionary<int, (string Shape, float Ratio, bool Squeezed)> _published = [];
    readonly IThreats? _threats;
    readonly ISpeech? _speech;
    readonly Dictionary<int, GroupState> _states = [];
    readonly Dictionary<int, long> _alertStarts = [];
    bool _alertStartsChanged;
    int _stopSerial;
    long _squeezeTicks, _alertTicks, _stopTicks;
    static long Us(long ticks) => ticks * 1_000_000 / System.Diagnostics.Stopwatch.Frequency;
    long _nextTick;

    /// <summary>Shape, designed ratio and squeeze state per squad id, replaced whole at the end of each step (window thread and the probe read it).</summary>
    internal volatile IReadOnlyDictionary<int, (string Shape, float Ratio, bool Squeezed)> PublishedCopy =
        new Dictionary<int, (string, float, bool)>();

    /// <summary>One line per shaped group for <c>npcwalk dump</c>.</summary>
    internal volatile string DumpText = "no groups yet";

    /// <summary>Microseconds the last step took.</summary>
    internal long LastStepMicros;

    public FormationStep(PopulationData? data, KindCache? kinds = null, IThreats? threats = null, ISpeech? speech = null)
    {
        _data = data;
        _kinds = kinds ?? new KindCache();
        _threats = threats;
        _speech = speech;
        Current = this;
    }

    /// <summary>A group's stop (idea 12) and alert (idea 6) state, by squad id.</summary>
    internal sealed class GroupState
    {
        /// <summary>The tick the leader stood still with no path since, or -1; and where it stood then.</summary>
        public long StandSince = -1;
        public Vector2 StandAt;

        /// <summary>The last tick the group had walkers (the state is kept 10 s through a moment with fewer than 2: town guards come and go).</summary>
        public long SeenAt;

        /// <summary>This tick the group has walkers again after ticks without.</summary>
        public bool Returning;

        /// <summary>The leader's last walking direction (unit), or zero.</summary>
        public Vector2 LastWay;

        /// <summary>The stop layout in force, or null.</summary>
        public StopPlan? Stop;

        /// <summary>This stop was looked at and its layout did not fit (walls): the walking shape stays until the leader moves.</summary>
        public CharacterId[]? NoRoomFor;

        public bool Alert;
        public long LastSeen = -1;
    }

    /// <summary>
    /// A stop layout laid once in the world (idea 12, review of 1.4.0): places and look points in the frame of <see cref="Heading"/> (the leader's
    /// last walking way), one per walker of <see cref="Ids"/>. Each walker is sent its place turned back by its own heading, so all of them
    /// agree on one layout though their headings differ.
    /// </summary>
    internal sealed class StopPlan
    {
        public required Vector2 Heading;
        public required CharacterId[] Ids;
        public required Vector2[] Places;
        public required Vector2?[] Look;
        public required string Name;
        public required int Serial;
        public readonly HashSet<CharacterId> Turned = [];
    }

    /// <summary>Stop and alert state by squad id (offline checks; the step's own thread only).</summary>
    internal IReadOnlyDictionary<int, GroupState> StatesNow => _states;

    /// <summary>Idea 12: the leader stands (speed at most this; a leader nudged by its own group is still standing: live-like offline checks
    /// had a leader pushed 6 units while its group closed up) with no path ...</summary>
    internal const float StopSpeed = 1;

    /// <summary>... for this long (12 s) before the group gathers: a wanderer's pause at a path end (3 to 10 s) is not a stop.</summary>
    internal const long StopAfterTicks = 360;

    /// <summary>A leader found this far from where it started standing has made another stop.</summary>
    internal const float MovedFrom = 5;

    /// <summary>A follower is turned only within this of its place and while the leader moves at most <see cref="StillLeader"/>. The engine keeps a
    /// written facing only while the follower's follow speed is 0, and beside a standing leader a follower at a mod's place walks on until it is
    /// within 2 of it (MovementSystem.ModSlotSpeed), so settled followers rest just under 2 away: the follow speed of 0 is the real test.</summary>
    internal const float FaceWithin = 2.5f, StillLeader = 0.1f;

    /// <summary>Turned only when this far off (radians); counted as facing its look point within <see cref="FacingOkAngle"/>.</summary>
    internal const float TurnOff = 0.3f, FacingOkAngle = 0.5236f;

    internal int StopStarts, StopJoins, StopNoRoom, AlertStarts, Turns, ReTurns;

    /// <summary>Stopped followers settled on their place at a step (summed over steps), and those of them already facing their look point
    /// (counted before the step turns anyone).</summary>
    internal long Settled, FacingOk;

    /// <summary>Squad id → the tick its last alert started (for TalkStep's line), replaced whole when it changes.</summary>
    internal volatile IReadOnlyDictionary<int, long> AlertStartsNow = new Dictionary<int, long>();

    /// <summary>One shaped squad's places: the layout handed out to the walkers (ideas 8 and 10), and what was last sent (idea 9 moves them).</summary>
    internal sealed class Placed
    {
        public ulong Key;
        public Vector2[] Base = [];
        public ulong[] Seeds = [];
        public float Gap;
        public Vector2[]? Sent;
        public int Pairs, Together;
    }

    /// <summary>For the debug view (idea 20): leaders and walkers of shaped groups, replaced whole each step; empty unless the view is on.</summary>
    internal readonly record struct Shown(CharacterId Id, GroupKind Kind, ShownRole Role, Vector3 At);

    internal enum ShownRole : byte { Leader, SqueezedLeader, OnPlace, OffPlace }

    /// <summary>A walker more than this far (units) from where its place is now counts as off its place in the debug view.</summary>
    internal const float OffPlaceDistance = 12;

    internal volatile Shown[] ShownNow = [];

    /// <summary>Places sent (for the shape view and checks): squad id → the last places sent per follower id.</summary>
    internal IReadOnlyDictionary<int, Placed> PlacedNow => _placed;

    /// <summary>True when the squad's mod places are ours (so <see cref="Groups.ModDriven"/> does not count them as another mod's).</summary>
    internal static bool SentBySelf(Squad s) => Current?._placed.ContainsKey(s.Id) == true;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands) => _options = Options.Current;

    public void SlowWorld(World world)
    {
        if (world.Tick < _nextTick) return;
        _nextTick = world.Tick + Every;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        _seen.Clear();
        _published.Clear();
        int shaped = 0, squeezed = 0, sends = 0, pairs = 0, together = 0, standing = 0, gathered = 0, alerted = 0;
        _squeezeTicks = _alertTicks = _stopTicks = 0;
        var dump = new System.Text.StringBuilder();
        bool show = Game.ShapeView.Visible;
        var shown = show ? new List<Shown>() : null;

        foreach (var all in Groups.Qualifying(world, _data, _options, _kinds))
        {
            _seen.Add(all.Squad.Id);
            if (all.Fighting)
            {
                if (_last.TryGetValue(all.Squad.Id, out var kept)) _published[all.Squad.Id] = kept;   // keeps the places it had (design 6.1)
                continue;
            }
            if (!_options.Enabled || !_options.Shapes) { Clear(world, all.Squad.Id); continue; }

            // Only the members walking with the leader take the shape (shapes v2): the game moves only followers to formation places, and round
            // The Hub most members are at jobs or in buildings (13% followed at a time, live 2026-12-07); their places were holes that pushed the
            // walkers back. Fewer than 2 following: the faction formation, as for a group that does not qualify.
            if (Walking(world, all) is not { } g) { Clear(world, all.Squad.Id, keepState: true); continue; }

            var gs = _states.TryGetValue(g.Squad.Id, out var found) ? found : _states[g.Squad.Id] = new GroupState();
            gs.Returning = gs.SeenAt > 0 && world.Tick - gs.SeenAt > Every;
            gs.SeenAt = world.Tick;
            var headHot = world.Characters.Previous[g.HeadSlot];
            var headVelocity = new Vector2(headHot.Velocity.X, headHot.Velocity.Z);
            float headSpeed = headVelocity.Length();
            if (headSpeed > Squeeze.MovingSpeed) gs.LastWay = headVelocity / headSpeed;

            var (shape, roll) = Kinds.Pick(g.Kind, g.Seed);
            float spacing = roll * _options.Spacing;
            var state = _squeeze.TryGetValue(g.Squad.Id, out var st) ? st : _squeeze[g.Squad.Id] = new SqueezeState();
            bool wasSqueezed = state.Squeezed;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            bool squeeze = Squeeze.Narrow(world, g, shape, spacing, state, out var squeezedShape);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            _squeezeTicks += t1 - t0;
            if (squeeze) { shape = squeezedShape; squeezed++; }
            if (squeeze && !wasSqueezed) SqueezeStarted(world, g, state);

            // Idea 6: near an enemy the group closes up (a narrow place still wins: it is a wall, not a choice).
            bool alert = UpdateAlert(world, g, gs);
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            _alertTicks += t2 - t1;
            string mode = "";
            if (alert) alerted++;
            if (alert && !squeeze && Alerts.Shape(g.Kind, shape, spacing) is { } closed)
            {
                (shape, spacing) = closed;
                mode = "Alert-";
            }

            // Idea 12: a group whose leader has stopped gathers (never squeezed or on alert).
            var stop = UpdateStop(world, g, gs, headSpeed, squeeze || alert);
            _stopTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t2;
            if (gs.StandSince >= 0) standing++;
            if (stop is not null) gathered++;

            ulong key = stop is not null ? Seeds.Of("stop", stop.Serial.ToString(System.Globalization.CultureInfo.InvariantCulture), "")
                : Key(g, shape, spacing) ^ (alert ? 0xA1E27UL : 0);
            bool fresh = !_placed.TryGetValue(g.Squad.Id, out var placed) || placed.Key != key;
            if (fresh)
            {
                float headRadius = Groups.Radius(world.Characters.Cold(g.HeadSlot));
                if (stop is not null)
                {
                    placed = _placed[g.Squad.Id] = new Placed { Key = key, Base = stop.Places, Seeds = g.WalkerSeeds, Gap = Shapes.GapFor(spacing) };
                    float r = MathF.Max(headRadius, g.Members.Max(m => m.Radius));
                    _last[g.Squad.Id] = ("Stop-" + stop.Name, Geometry.BoxRatio(stop.Places, r), false);
                }
                else
                {
                    // A new layout (new shape, a squeeze starting or ending, someone joining or leaving): each walker takes the place nearest where it
                    // stands (idea 8), then buddies are put side by side where that costs little (idea 10).
                    var layout = Shapes.Layout(shape, g.Members, headRadius, spacing, g.Seed);
                    var at = Frame(world, g);
                    var places = Assign.Nearest(layout.Places, g.Members, at);
                    var buddies = Buddies.Pairs(g.WalkerSeeds, g.Members);
                    int side = Assign.KeepBuddies(places, g.Members, at, buddies, Shapes.StepFor(g.Members, headRadius, spacing));
                    placed = _placed[g.Squad.Id] = new Placed
                    {
                        Key = key, Base = places, Seeds = g.WalkerSeeds, Gap = Shapes.GapFor(spacing), Pairs = buddies.Count, Together = side,
                    };
                    _last[g.Squad.Id] = (mode + shape, layout.DesignedRatio, squeeze);
                }
            }

            // Shapes that move a little (idea 9); never while squeezed (a narrow place wants the tight shape as laid) or stopped (a place that moves
            // makes a standing follower walk). A stop's places are turned back by each walker's own heading, every step (its heading can change).
            var now = stop is not null ? SlotsFor(world, g, stop)
                : squeeze || !_options.Living ? placed!.Base : Living.At(placed!.Base, placed.Seeds, g.Seed, placed.Gap, world.Tick);
            if (fresh || placed!.Sent is null || g.Squad.ModFormationSlots is null || Moved(placed.Sent, now, 0.5f))
            {
                var slots = new Dictionary<CharacterId, Vector2>(g.Ids.Length);
                for (int k = 0; k < g.Ids.Length; k++) slots[g.Ids[k]] = now[k];
                world.Defer(new SquadFormationSlots(g.Squad.Id, slots) { Tick = world.Tick + 1 });
                placed!.Sent = now;
                sends++;
            }
            if (stop is not null) Face(world, g, stop, now);
            pairs += placed.Pairs;
            together += placed.Together;
            if (shown is not null) Show(world, g, now, squeeze, shown);

            _published[g.Squad.Id] = _last[g.Squad.Id];
            shaped++;
            if (dump.Length < 16_000)
                dump.Append($"squad {g.Squad.Id} {g.Squad.TemplateId} {g.Kind} {(stop is not null ? "Stop-" + stop.Name : mode + shape)} spacing {spacing:0.00}" +
                            $"{(squeeze ? " squeezed" : "")}{(alert ? " alert" : "")} [{state.LastReading}]" +
                            $" at {world.Characters.Previous[g.HeadSlot].Position.X:0} {world.Characters.Previous[g.HeadSlot].Position.Z:0}" +
                            $" v {new System.Numerics.Vector2(world.Characters.Previous[g.HeadSlot].Velocity.X, world.Characters.Previous[g.HeadSlot].Velocity.Z).Length():0}" +
                            $" cap {(PaceStep.Current?.Caps.TryGetValue(g.Head, out var cap) == true ? cap.ToString("0.0") : "-")}\n");
        }

        foreach (int id in _placed.Keys.Where(id => !_seen.Contains(id)).ToList()) Clear(world, id);
        foreach (int id in _states.Where(e => world.Tick - e.Value.SeenAt > KeepStateTicks || world.Squads.Find(e.Key) is null).Select(e => e.Key).ToList())
            Forget(id);
        if (_alertStartsChanged)
        {
            AlertStartsNow = new Dictionary<int, long>(_alertStarts);
            _alertStartsChanged = false;
        }
        ShownNow = shown is null ? [] : [.. shown];

        LastStepMicros = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1_000_000 / System.Diagnostics.Stopwatch.Frequency;
        PublishedCopy = _published.ToDictionary(p => p.Key, p => (p.Value.Shape, p.Value.Ratio, p.Value.Squeezed));
        DumpText = dump.Length > 0 ? dump.ToString().TrimEnd() : "no groups shaped";
        StatusText = $"{shaped} groups shaped, {squeezed} squeezed (starts {SqueezeStarts}: {SqueezeStartsAhead} ahead, {SqueezeStartsPath} along a path), " +
                     $"{standing} standing, {gathered} gathered (stops {StopStarts}, joins {StopJoins}, no room {StopNoRoom}; facing ok {FacingOk}/{Settled}, turns {Turns}, " +
                     $"re-turns {ReTurns}), {alerted} on alert (starts {AlertStarts}), " +
                     $"{sends} sent, buddies side by side {together}/{pairs}, last step {LastStepMicros} µs " +
                     $"(squeeze {Us(_squeezeTicks)}, alert {Us(_alertTicks)}, stop {Us(_stopTicks)})";
        if ((shaped > 0 && !_loggedFirst) || world.Tick >= _nextLog)
        {
            _loggedFirst |= shaped > 0;
            _nextLog = world.Tick + (LogShapes ? 900 : 5400);   // every 3 minutes at 30 ticks a second (30 s with the shape log on)
            NpcWalkPatternMod.Context?.Log($"status at tick {world.Tick}: {StatusText}; {PaceStep.Current?.StatusText}; {TalkStep.Current?.StatusText}");
        }
    }

    bool _loggedFirst;
    long _nextLog;

    /// <summary>Squeezes started, those whose narrowest line lay at least <see cref="AheadDistance"/> along the way (idea 7), and those measured
    /// along the leader's path.</summary>
    internal int SqueezeStarts, SqueezeStartsAhead, SqueezeStartsPath;

    /// <summary>A squeeze counts as started ahead of the narrow place when its narrowest line lay at least this far along the way.</summary>
    internal const float AheadDistance = 15;

    /// <summary>Extra log lines for the live checks (NPCWALK_LOG_SHAPES=1; off in play).</summary>
    internal static readonly bool LogShapes = Environment.GetEnvironmentVariable("NPCWALK_LOG_SHAPES") == "1";

    void SqueezeStarted(World world, GroupView g, SqueezeState state)
    {
        SqueezeStarts++;
        if (state.NarrowAt >= AheadDistance) SqueezeStartsAhead++;
        if (state.AlongPath) SqueezeStartsPath++;
        if (LogShapes)
            NpcWalkPatternMod.Context?.Log($"squeeze start {g.Squad.Id} at {world.Tick} narrow {state.NarrowAt:0} ahead ({(state.AlongPath ? "path" : "straight")}) {state.Shape}");
    }

    /// <summary>
    /// Idea 6: one step of the group's alert. On when the leader or a walker senses an enemy within <see cref="Alerts.Range"/>; kept while one is
    /// within <see cref="Alerts.KeepRange"/>; off <see cref="Alerts.CalmTicks"/> after the last. Off with the setting, for herds and without senses.
    /// </summary>
    bool UpdateAlert(World world, GroupView g, GroupState gs)
    {
        bool was = gs.Alert;
        if (_threats is null || !_options.CloseUp || g.Kind == GroupKind.Herd)
        {
            gs.Alert = false;
            gs.LastSeen = -1;
            if (was) AlertLog(world, g, "end (setting)");
            return false;
        }
        bool near = AnyNear(world, g, Alerts.Range);
        bool kept = !near && was && AnyNear(world, g, Alerts.KeepRange);
        gs.Alert = Alerts.Step(was, near, kept, world.Tick, ref gs.LastSeen);
        if (gs.Alert && !was)
        {
            AlertStarts++;
            _alertStarts[g.Squad.Id] = world.Tick;
            _alertStartsChanged = true;
            AlertLog(world, g, "start");
        }
        else if (!gs.Alert && was) AlertLog(world, g, "end");
        return gs.Alert;
    }

    bool AnyNear(World world, GroupView g, float range)
    {
        if (_threats!.Near(world, g.HeadSlot, range)) return true;
        foreach (var id in g.Ids)
            if (_threats.Near(world, id.Slot, range)) return true;
        return false;
    }

    void AlertLog(World world, GroupView g, string what)
    {
        if (LogShapes) NpcWalkPatternMod.Context?.Log($"alert {what} {g.Squad.Id} {g.Kind} at {world.Tick}");
    }

    /// <summary>
    /// Idea 12: the stop layout to use now, or null. The leader must have stood (speed at most <see cref="StopSpeed"/>) with no path for
    /// <see cref="StopAfterTicks"/>; a group squeezed or on alert, a herd, or the setting off gets none (the standing time still counts). The
    /// layout is laid once per stop in the world, turned by the leader's last walking way, each walker given the place nearest it; it is used
    /// only when every place is walkable at the leader's height (decided once per stop and set of walkers).
    /// </summary>
    StopPlan? UpdateStop(World world, GroupView g, GroupState gs, float headSpeed, bool blocked)
    {
        ref readonly var headNext = ref world.Characters.Next[g.HeadSlot];
        bool still = headSpeed <= StopSpeed && (headNext.Flags & (ushort)MoveFlags.AnyPath) == 0;
        var leadNow = new Vector2(world.Characters.Previous[g.HeadSlot].Position.X, world.Characters.Previous[g.HeadSlot].Position.Z);
        // The leader moved while the group had too few walkers to be looked at: this is another stop (only then: a leader is nudged a little
        // by its own group gathering, and that is the same stop).
        if (still && gs.Returning && gs.StandSince >= 0 && Vector2.Distance(leadNow, gs.StandAt) > MovedFrom) still = false;
        if (!still)
        {
            if (gs.Stop is not null) StopLog(world, g, $"end ({gs.Stop.Name})");
            gs.StandSince = -1;
            gs.Stop = null;
            gs.NoRoomFor = null;
            return null;
        }
        if (gs.StandSince < 0) { gs.StandSince = world.Tick; gs.StandAt = leadNow; }
        if (blocked || !_options.Gather || g.Kind == GroupKind.Herd) { gs.Stop = null; return null; }
        if (world.Tick - gs.StandSince < StopAfterTicks) return null;
        if (gs.Stop is { } plan)
        {
            if (plan.Ids.SequenceEqual(g.Ids)) return plan;
            // Someone left (to a job, a shop): the others keep their places; only a newcomer makes a new layout (review of 1.4.0).
            if (g.Ids.All(plan.Ids.Contains))
            {
                var keep = g.Ids.Select(id => Array.IndexOf(plan.Ids, id)).ToArray();
                var kept = new StopPlan
                {
                    Heading = plan.Heading, Ids = g.Ids, Places = keep.Select(i => plan.Places[i]).ToArray(), Look = keep.Select(i => plan.Look[i]).ToArray(),
                    Name = plan.Name, Serial = plan.Serial,
                };
                foreach (var id in plan.Turned) if (g.Ids.Contains(id)) kept.Turned.Add(id);
                return gs.Stop = kept;
            }
        }
        if (gs.NoRoomFor is { } tried && tried.SequenceEqual(g.Ids)) return null;
        // A layout is laid (or laid again) only while the leader is truly still: the engine turns followers' headings whenever the leader moves
        // at all, and the places are turned back through those headings (review of 1.4.0).
        if (headSpeed > StillLeader) return gs.Stop;

        var head = world.Characters.Previous[g.HeadSlot];
        var joined = gs.Stop;   // a stop in force that someone joined: laid again the same way round
        var heading = joined?.Heading ?? (gs.LastWay != Vector2.Zero ? gs.LastWay
            : new Vector2(CoreMathSharp.StrictMathF.Sin(head.Yaw), CoreMathSharp.StrictMathF.Cos(head.Yaw)));
        float headRadius = Groups.Radius(world.Characters.Cold(g.HeadSlot));
        var layout = Stops.Layout(g.Kind, g.Members, headRadius, Kinds.Pick(g.Kind, g.Seed).Spacing * _options.Spacing);

        // Each walker takes the place nearest where it stands, in the stop's own frame.
        var lead = new Vector2(head.Position.X, head.Position.Z);
        var at = new Vector2[g.Ids.Length];
        for (int k = 0; k < g.Ids.Length; k++)
        {
            var p = world.Characters.Previous[g.Ids[k].Slot].Position;
            at[k] = ToFrame(new Vector2(p.X, p.Z) - lead, heading);
        }
        var places = Assign.Nearest(layout.Places, g.Members, at);
        var look = new Vector2?[places.Length];
        for (int k = 0; k < places.Length; k++)
        {
            int from = Array.IndexOf(layout.Places, places[k]);   // Assign hands out the layout's own places, so an exact match
            look[k] = from >= 0 ? layout.Look[from] : null;
        }

        for (int k = 0; k < places.Length; k++)
        {
            var w = lead + Formation.ToWorld(places[k], heading);
            if (!world.Walkability.IsWalkable(w.X, w.Y, head.Position.Y))
            {
                gs.NoRoomFor = g.Ids;
                gs.Stop = null;
                StopNoRoom++;
                StopLog(world, g, $"start {layout.Name} (no room)");
                return null;
            }
        }
        gs.Stop = new StopPlan { Heading = heading, Ids = g.Ids, Places = places, Look = look, Name = layout.Name, Serial = ++_stopSerial };
        if (joined is null) { StopStarts++; StopLog(world, g, $"start {layout.Name} (room ok)"); }
        else { StopJoins++; StopLog(world, g, $"join {layout.Name}"); }
        return gs.Stop;
    }

    void StopLog(World world, GroupView g, string what)
    {
        if (LogShapes) NpcWalkPatternMod.Context?.Log($"stop {what} {g.Squad.Id} {g.Kind} at {world.Tick}");
    }

    /// <summary>The stop's places as each walker is sent them: the world place turned back by that walker's own heading.</summary>
    static Vector2[] SlotsFor(World world, GroupView g, StopPlan stop)
    {
        var slots = new Vector2[g.Ids.Length];
        for (int k = 0; k < g.Ids.Length; k++)
            slots[k] = ToFrame(Formation.ToWorld(stop.Places[k], stop.Heading), PlaceHeading(world.Characters.Cold(g.Ids[k].Slot)));
        return slots;
    }

    /// <summary>
    /// Idea 12: turns each walker settled on its stop place to its look point (its circle's centre, the leader's way, or outwards). Only while the
    /// leader stands still and the walker stands within <see cref="FaceWithin"/> of its place with a follow speed of 0 (the engine keeps a written
    /// facing only then), is still following, not fighting and not speaking; its slot looked up again with its generation. Counts the settled
    /// walkers already facing their point before turning anyone, and walkers it had to turn again in the same stop.
    /// </summary>
    void Face(World world, GroupView g, StopPlan stop, Vector2[] slots)
    {
        var table = world.Characters;
        var prev = table.Previous;
        var head = prev[g.HeadSlot];
        if (new Vector2(head.Velocity.X, head.Velocity.Z).Length() > StillLeader) return;
        var lead = new Vector2(head.Position.X, head.Position.Z);
        for (int k = 0; k < g.Ids.Length; k++)
        {
            if (stop.Look[k] is not { } lookAt) continue;
            var id = g.Ids[k];
            if (!table.TryResolveNext(id, out int slot) || slot != id.Slot) continue;
            if (table.Cold(slot) is not { } cold || cold.InCombat || cold.FollowSpeed > 0) continue;
            ref readonly var p = ref prev[slot];
            if (p.Task != (byte)CharacterTask.Follow || new Vector2(p.Velocity.X, p.Velocity.Z).Length() > 0.5f) continue;
            var here = new Vector2(p.Position.X, p.Position.Z);
            var place = lead + Formation.ToWorld(slots[k], PlaceHeading(cold));
            if (Vector2.Distance(here, place) > FaceWithin) continue;
            if (_speech is not null && !_speech.Free(id)) continue;
            var to = lead + Formation.ToWorld(lookAt, stop.Heading) - here;
            if (to.LengthSquared() < 1) continue;
            float want = CoreMathSharp.StrictMathF.Atan2(to.X, to.Y);
            ref var n = ref table.Next[slot];
            float off = MathF.Abs(Wrap(want - n.Yaw));
            Settled++;
            if (off <= FacingOkAngle) FacingOk++;
            if (off > TurnOff)
            {
                n.Yaw = want;
                Turns++;
                if (!stop.Turned.Add(id)) ReTurns++;
            }
        }
    }

    /// <summary>An angle brought into -pi..pi.</summary>
    static float Wrap(float a) => MathF.IEEERemainder(a, 2 * MathF.PI);

    /// <summary>A world offset in the frame of a place turned by <paramref name="h"/>: the inverse of <see cref="Formation.ToWorld"/>.</summary>
    internal static Vector2 ToFrame(Vector2 w, Vector2 h) => new(-Vector2.Dot(w, h), Vector2.Dot(w, new Vector2(h.Y, -h.X)));

    /// <summary>The group cut to the members whose task is Follow (in the same order), or null when fewer than 2 are.</summary>
    internal static GroupView? Walking(World world, GroupView g)
    {
        var table = world.Characters;
        var keep = Enumerable.Range(0, g.Ids.Length)
            .Where(k => table.Previous[g.Ids[k].Slot].Task == (byte)Meitou.Simulation.Movement.CharacterTask.Follow).ToArray();
        if (keep.Length < 2) return null;
        return keep.Length == g.Ids.Length ? g : g with
        {
            Ids = keep.Select(k => g.Ids[k]).ToArray(), Members = keep.Select(k => g.Members[k]).ToArray(),
            WalkerSeeds = keep.Select(k => g.WalkerSeeds[k]).ToArray(),
        };
    }

    /// <summary>
    /// The heading the game turns a follower's place by: its own <c>FollowHeading</c> (eased towards the leader's way while the leader moves), or
    /// -X before it ever followed a moving leader (MovementSystem.FormationAim).
    /// </summary>
    internal static Vector2 PlaceHeading(CharacterCold? follower) =>
        follower is not null && follower.FollowHeading != Vector2.Zero ? follower.FollowHeading : -Vector2.UnitX;

    /// <summary>Where the game aims a follower at its place <paramref name="slot"/>: one second ahead of a moving leader plus the place turned by
    /// the follower's heading (MovementSystem.FormationAim).</summary>
    internal static Vector2 AimOf(World world, int headSlot, CharacterId follower, Vector2 slot)
    {
        var head = world.Characters.Previous[headSlot];
        var v = new Vector2(head.Velocity.X, head.Velocity.Z);
        var h = PlaceHeading(world.Characters.Cold(follower.Slot));
        return new Vector2(head.Position.X, head.Position.Z) + h * v.Length() + Formation.ToWorld(slot, h);
    }

    /// <summary>
    /// Each follower's position in the shape's frame (X behind the leader, Y across), turned back by the heading the game turns its place by, in
    /// the group's order. Measured from the leader's aim point (one second ahead of a moving leader), as the game aims followers.
    /// </summary>
    internal static Vector2[] Frame(World world, GroupView g)
    {
        var prev = world.Characters.Previous;
        var head = prev[g.HeadSlot];
        float speed = new Vector2(head.Velocity.X, head.Velocity.Z).Length();
        var at = new Vector2[g.Ids.Length];
        for (int k = 0; k < g.Ids.Length; k++)
        {
            var h = PlaceHeading(world.Characters.Cold(g.Ids[k].Slot));
            var across = new Vector2(h.Y, -h.X);
            var p = prev[g.Ids[k].Slot].Position;
            var w = new Vector2(p.X, p.Z) - (new Vector2(head.Position.X, head.Position.Z) + h * speed);
            at[k] = new Vector2(-Vector2.Dot(w, h), Vector2.Dot(w, across));
        }
        return at;
    }

    /// <summary>True when any place moved more than <paramref name="by"/> units.</summary>
    static bool Moved(Vector2[] before, Vector2[] now, float by)
    {
        if (before.Length != now.Length) return true;
        for (int k = 0; k < now.Length; k++)
            if (Vector2.DistanceSquared(before[k], now[k]) > by * by) return true;
        return false;
    }

    /// <summary>The group's leader and walkers for the debug view, each walker marked on or off the place it has now.</summary>
    static void Show(World world, GroupView g, Vector2[] places, bool squeezed, List<Shown> into)
    {
        var prev = world.Characters.Previous;
        into.Add(new Shown(g.Head, g.Kind, squeezed ? ShownRole.SqueezedLeader : ShownRole.Leader, prev[g.HeadSlot].Position));
        for (int k = 0; k < g.Ids.Length; k++)
        {
            var p = prev[g.Ids[k].Slot].Position;
            // The place itself, not the aim: the game aims a follower one second ahead and a walking follower settles that far behind its aim
            // (its speed is its distance to the aim), so against the aim every walker read off its place (1.3.1).
            var head = prev[g.HeadSlot].Position;
            var place = new Vector2(head.X, head.Z) + Formation.ToWorld(places[k], PlaceHeading(world.Characters.Cold(g.Ids[k].Slot)));
            bool on = Vector2.Distance(new Vector2(p.X, p.Z), place) <= OffPlaceDistance;
            into.Add(new Shown(g.Ids[k], g.Kind, on ? ShownRole.OnPlace : ShownRole.OffPlace, p));
        }
    }

    /// <summary>Forgets a squad's stop and alert state.</summary>
    void Forget(int squadId)
    {
        _states.Remove(squadId);
        if (_alertStarts.Remove(squadId)) _alertStartsChanged = true;
    }

    /// <summary>A group's stop and alert state outlives a moment with fewer than 2 walkers by this long (10 s; live round 5: town guard ranks
    /// were laid again about every 30 s, and their alert started again, when the state was dropped at once).</summary>
    internal const long KeepStateTicks = 300;

    /// <summary>Gives the squad back the faction formation (sends null) and forgets it (its stop and alert state only after KeepStateTicks
    /// when keepState).</summary>
    void Clear(World world, int squadId, bool keepState = false)
    {
        _last.Remove(squadId);
        _squeeze.Remove(squadId);
        _published.Remove(squadId);
        if (!keepState) Forget(squadId);
        if (!_placed.Remove(squadId)) return;
        if (world.Squads.Find(squadId) is null) return;   // gone: Meitou removed it with its formation
        world.Defer(new SquadFormationSlots(squadId, null) { Tick = world.Tick + 1 });
    }

    /// <summary>Members (ids with generation), shape and spacing; never string or CharacterId.GetHashCode (per process).</summary>
    static ulong Key(GroupView g, ShapeKind shape, float spacing)
    {
        ulong h = Seeds.Of(shape.ToString(), spacing.ToString("R", System.Globalization.CultureInfo.InvariantCulture), "");
        foreach (var id in g.Ids) h = (h ^ ((uint)id.Slot | ((ulong)(uint)id.Generation << 32))) * 0x100000001B3UL;
        foreach (var m in g.Members) h = (h ^ (ulong)BitConverter.SingleToUInt32Bits(m.Radius) ^ (m.Slave ? 1UL << 40 : 0)) * 0x100000001B3UL;
        return h;
    }
}
