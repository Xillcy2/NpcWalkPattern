using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using NpcWalkPattern.Pure;

namespace NpcWalkPattern.Game;

/// <summary>
/// Design 6.4: every 10 ticks works out each qualifying group's leader speed limit and publishes them as one immutable table, read without locks by
/// the PathSpeed postfix in the parallel Move step. Followers keep the game's catch-up rule.
/// </summary>
internal sealed class PaceStep : ITickSystem
{
    internal static volatile PaceStep? Current;

    /// <summary>False when the speed hook or MoveThreat is missing in this game (pace off, shapes on).</summary>
    internal static volatile bool On = true;

    internal const int Every = 10;
    static readonly IReadOnlyDictionary<CharacterId, float> EmptyCaps = new Dictionary<CharacterId, float>();

    /// <summary>Leader → speed limit (world units a second). Replaced whole in SlowWorld only; never changed after it is published.</summary>
    internal volatile IReadOnlyDictionary<CharacterId, float> Caps = EmptyCaps;

    /// <summary>One walker's pace (idea 17): its share of the game's walking speed and when its strolls come.</summary>
    internal readonly record struct GaitEntry(float Pace, int Period, int Phase, bool MayStroll);

    static readonly IReadOnlyDictionary<CharacterId, GaitEntry> EmptyGaits = new Dictionary<CharacterId, GaitEntry>();

    /// <summary>Every loaded NPC → its pace. Replaced whole every <see cref="GaitEvery"/> ticks; read without locks by the PathSpeed postfix.</summary>
    internal volatile IReadOnlyDictionary<CharacterId, GaitEntry> Gaits = EmptyGaits;

    /// <summary>Ticks between rebuilds of <see cref="Gaits"/> (3 s).</summary>
    internal const int GaitEvery = 90;

    readonly Dictionary<CharacterId, (float Pace, int Period, int Phase)> _gaitCache = [];
    long _nextGait;

    internal volatile string StatusText = "pace: no groups yet";
    internal long LastStepMicros;

    readonly PopulationData? _data;
    readonly KindCache _kinds;
    Options _options = Options.Current;
    long _nextTick;

    public PaceStep(PopulationData? data, KindCache? kinds = null)
    {
        _data = data;
        _kinds = kinds ?? new KindCache();
        Current = this;
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands) => _options = Options.Current;

    public void SlowWorld(World world)
    {
        if (world.Tick < _nextTick) return;
        _nextTick = world.Tick + Every;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();

        bool paceOn = On && _options.Enabled && _options.Pace != PaceMode.Off;
        bool gaitOn = On && _options.Enabled && _options.VariedPace;
        bool gaitDue = world.Tick >= _nextGait;
        if (gaitDue) _nextGait = world.Tick + GaitEvery;

        var caps = paceOn ? new Dictionary<CharacterId, float>() : null;
        var leading = gaitOn && gaitDue ? new HashSet<CharacterId>() : null;   // leaders with walkers: they never stroll (the group would stop)
        int waiting = 0;
        var prev = world.Characters.Previous;
        if (caps is not null || leading is not null)
            foreach (var g in Groups.Qualifying(world, _data, _options, _kinds))
            {
                if (leading is not null && FormationStep.Walking(world, g) is not null) leading.Add(g.Head);
                if (caps is null) continue;
                bool reason = Groups.Reason(world, g);
                float? lagger = SlowestLaggerTop(world, g);
                float walk = prev[g.HeadSlot].WalkSpeed;
                if (walk <= 0) continue;
                if (PaceRules.LeaderCap(_options.Pace, reason, walk, lagger) is { } cap)
                {
                    caps[g.Head] = cap;
                    if (lagger is not null) waiting++;
                }
            }

        Caps = caps is { Count: > 0 } ? caps : EmptyCaps;
        if (!gaitOn) { Gaits = EmptyGaits; _gaitCache.Clear(); }
        else if (leading is not null) Gaits = BuildGaits(world, leading);

        LastStepMicros = Micros(started);
        string pace = !On ? "pace OFF (hook missing)" : caps is null ? "pace off (setting)"
            : $"pace on ({_options.Pace}): {caps.Count} leaders held, {waiting} waiting for stragglers";
        string gait = !On ? "" : gaitOn ? $", varied pace for {Gaits.Count} walkers" : ", varied pace off";
        StatusText = $"{pace}{gait}, last step {LastStepMicros} µs";
    }

    /// <summary>
    /// Every loaded NPC (not the player's faction) → its pace (idea 17). Seeds are worked out once per character while it stays loaded; a leader
    /// with walkers, or someone walking with a leader, never strolls.
    /// </summary>
    IReadOnlyDictionary<CharacterId, GaitEntry> BuildGaits(World world, HashSet<CharacterId> leading)
    {
        var table = world.Characters;
        var prev = table.Previous;
        var gaits = new Dictionary<CharacterId, GaitEntry>();
        var seen = new HashSet<CharacterId>();
        int playerFaction = world.Player.Faction;
        // Anyone some loaded character follows never strolls either (herds, a leader with one follower, a squad other code drives): the review
        // of 1.3.0 found leaders the shaped-group list misses.
        var followed = new HashSet<CharacterId>();
        for (int slot = 0; slot < prev.Length; slot++)
            if (prev[slot].Alive && !prev[slot].Dormant && prev[slot].Task == (byte)CharacterTask.Follow && table.Cold(slot) is { } f && !f.FollowOrder.IsNone)
                followed.Add(f.FollowOrder);
        for (int slot = 0; slot < prev.Length; slot++)
        {
            if (!prev[slot].Alive || prev[slot].Dormant) continue;
            if (table.Cold(slot) is not { } cold || cold.IsPlayer || cold.Faction == playerFaction) continue;
            var id = table.IdOf(slot);
            if (!_gaitCache.TryGetValue(id, out var c))
            {
                ulong seed = Groups.WalkerSeed(cold);
                var (period, phase) = Gait.Strolls(seed);
                _gaitCache[id] = c = (Gait.Pace(seed), period, phase);
            }
            seen.Add(id);
            bool mayStroll = !leading.Contains(id) && !followed.Contains(id) && prev[slot].Task != (byte)CharacterTask.Follow;
            gaits[id] = new GaitEntry(c.Pace, c.Period, c.Phase, mayStroll);
        }
        foreach (var gone in _gaitCache.Keys.Where(k => !seen.Contains(k)).ToList()) _gaitCache.Remove(gone);
        return gaits.Count == 0 ? EmptyGaits : gaits;
    }

    /// <summary>The member farthest from its formation aim and more than <see cref="PaceRules.FarBehind"/> from it, or null (idea 14's
    /// "Keep up!").</summary>
    internal static CharacterId? FarthestLagger(World world, GroupView g)
    {
        var prev = world.Characters.Previous;
        CharacterId? far = null;
        float most = PaceRules.FarBehind;
        foreach (var id in g.Ids)
        {
            // Only someone walking with the leader can fall behind it (1.3.0): a member at a job or in a shop is not a straggler.
            if (prev[id.Slot].Task != (byte)CharacterTask.Follow) continue;
            if (!g.Squad.FormationSlots.TryGetValue(id, out var slot)) continue;
            var p = prev[id.Slot];
            float d = Vector2.Distance(new Vector2(p.Position.X, p.Position.Z), FormationStep.AimOf(world, g.HeadSlot, id, slot));
            if (d > most) { most = d; far = id; }
        }
        return far;
    }

    /// <summary>The lowest top speed among following members more than <see cref="PaceRules.FarBehind"/> from where the game aims them, or null.</summary>
    internal static float? SlowestLaggerTop(World world, GroupView g)
    {
        var prev = world.Characters.Previous;
        float? slowest = null;
        foreach (var id in g.Ids)
        {
            // Only someone walking with the leader can fall behind it (1.3.0): a member at a job or in a shop is not a straggler.
            if (prev[id.Slot].Task != (byte)CharacterTask.Follow) continue;
            if (!g.Squad.FormationSlots.TryGetValue(id, out var slot)) continue;
            var aim = FormationStep.AimOf(world, g.HeadSlot, id, slot);   // where the game aims it (1.3.0; before: the leader's facing, no lead)
            var p = prev[id.Slot];
            if (Vector2.Distance(new Vector2(p.Position.X, p.Position.Z), aim) <= PaceRules.FarBehind) continue;
            float top = world.Characters.Cold(id.Slot)?.StatsTopSpeed ?? p.MaxSpeed;
            if (top <= 0) top = p.MaxSpeed;
            slowest = slowest is { } s ? MathF.Min(s, top) : top;
        }
        return slowest;
    }

    static long Micros(long started) => (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1_000_000 / System.Diagnostics.Stopwatch.Frequency;
}
