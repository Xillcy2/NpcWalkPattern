using System.Globalization;
using System.Numerics;
using System.Reflection;
using Meitou.Data.Gameplay.Ai;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using NpcWalkPattern.Pure;

namespace NpcWalkPatternProbe;

/// <summary>
/// TEST ONLY, never shipped. Every second logs one WTPROBE line per NPC group of 3+ loaded members whose leader is within 3,000 units of The Hub,
/// and one WTPROBE-TICK line with the average tick time. Format: npc-formations/scan/probe_report.py. Reads NPC Walk Pattern's public Status by name
/// when that mod is loaded (no reference).
/// </summary>
public sealed class ProbeMod : IMod
{
    internal static ModContext? Context;

    public void Initialize(ModContext c)
    {
        Context = c;
        var timer = new TickTimer();
        c.AddSystem("wtprobe-start", _ => new TickStart(timer), SystemAnchor.Before(StandardParts.Population));
        c.AddSystem("wtprobe", b => new Probe(b.Data, timer), SystemAnchor.End);
        c.AddConsoleCommand("wtprobe", "wtprobe", "NPC Walk Pattern probe status", _ => Probe.Current?.Text ?? "wtprobe: no world");
        c.Log("ready (test-only probe)");
    }
}

/// <summary>Wall time from the first system's Inputs to the last system's SlowWorld (everything but the publish).</summary>
internal sealed class TickTimer
{
    public long Started;
    public double SumMs;
    public int Count;
}

internal sealed class TickStart(TickTimer timer) : ITickSystem
{
    public void Inputs(World world, IReadOnlyList<SimCommand> commands) => timer.Started = System.Diagnostics.Stopwatch.GetTimestamp();
}

internal sealed class Probe : ITickSystem
{
    internal static volatile Probe? Current;
    internal volatile string Text = "wtprobe: starting";

    const float HubRange = 3000;
    readonly PopulationData? _data;
    readonly TickTimer _timer;
    Vector2? _hub;
    bool _hubLogged, _statusLooked, _statusError;
    Func<IReadOnlyDictionary<int, (string, float, bool)>>? _shapes;
    Func<long>? _micros;
    static Func<World, int, byte, CharacterCold, bool>? s_threat;
    static bool s_threatLooked;

    public Probe(PopulationData? data, TickTimer timer)
    {
        _data = data;
        _timer = timer;
        Current = this;
        if (data?.Sites.FirstOrDefault(s => s.Record.Id == "18919-Newwworld.mod") is { } hub) _hub = new Vector2(hub.Position.X, hub.Position.Z);
    }

    public void SlowWorld(World world)
    {
        if (_timer.Started != 0)
        {
            _timer.SumMs += (System.Diagnostics.Stopwatch.GetTimestamp() - _timer.Started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _timer.Count++;
        }
        if (world.Tick % 30 != 0) return;
        var log = ProbeMod.Context;
        if (log is null) return;
        if (!_hubLogged)
        {
            _hubLogged = true;
            log.Log(_hub is { } h ? $"WTPROBE-HUB,{F(h.X)},{F(h.Y)}" : "WTPROBE-ERROR,no hub site 18919-Newwworld.mod");
        }
        if (_timer.Count > 0) log.Log($"WTPROBE-TICK,{world.Tick},{F((float)(_timer.SumMs / _timer.Count))}");
        _timer.SumMs = 0;
        _timer.Count = 0;
        if (_hub is not { } hub) return;
        LookForStatus(log);
        var shapes = _shapes?.Invoke();
        string micros = _micros is null ? "-" : _micros().ToString(CultureInfo.InvariantCulture);

        var table = world.Characters;
        int groups = 0;
        foreach (var squad in world.Squads.All)
        {
            if (squad.Dead || squad.Leader.IsNone || squad.Faction == world.Player.Faction || !table.IsAlive(squad.Leader)) continue;
            int hs = squad.Leader.Slot;
            var lh = table.Previous[hs];
            if (lh.Dormant || table.Cold(hs) is not { } lead || lead.IsPlayer) continue;
            var at = new Vector2(lh.Position.X, lh.Position.Z);
            if (Vector2.Distance(at, hub) > HubRange) continue;

            var pts = new List<Vector2>();
            var fol = new List<Vector2>();   // members whose task is Follow (the only ones that use formation places)
            bool reason = lead.InCombat || lead.Fleeing || lead.CombatRunning || !lead.Carrying.IsNone || lead.Running is { } run && RunRows.Contains(run.Row);
            foreach (var m in squad.Members)
            {
                if (m == squad.Leader || !table.IsAlive(m) || table.Previous[m.Slot].Dormant || table.Cold(m.Slot) is not { } c) continue;
                var p = table.Previous[m.Slot].Position;
                pts.Add(new Vector2(p.X, p.Z));
                if (table.Previous[m.Slot].Task == (byte)Meitou.Simulation.Movement.CharacterTask.Follow) fol.Add(new Vector2(p.X, p.Z));
                reason |= c.InCombat || c.Fleeing;
            }
            if (pts.Count < 2) continue;
            reason |= Threat()?.Invoke(world, hs, lh.Task, lead) == true;

            float speed = new Vector2(lh.Velocity.X, lh.Velocity.Z).Length();
            var shape = Metrics.Of(at, pts, Meitou.Simulation.Combat.CombatSteering.Radius(lead));
            var fshape = fol.Count >= 2 ? Metrics.Of(at, fol, Meitou.Simulation.Combat.CombatSteering.Radius(lead)) : default;
            bool hasGoal = lh.Task == (byte)Meitou.Simulation.Movement.CharacterTask.GoTo;
            bool arrived = hasGoal && Vector2.Distance(at, lh.Goal) <= 150;   // ARRIVE_UNITS in probe_report.py
            string faction = _data is not null && squad.Faction >= 0 && squad.Faction < _data.Factions.Count ? _data.Factions[squad.Faction].Name : "-";
            string sh = "-", ratio = "-", sq = "-";
            if (shapes is not null && shapes.TryGetValue(squad.Id, out var s)) (sh, ratio, sq) = (s.Item1, F(s.Item2), s.Item3 ? "1" : "0");

            log.Log(string.Join(",", "WTPROBE", world.Tick, squad.Id, Clean(squad.TemplateId), Clean(faction), pts.Count + 1, F(speed), F(lh.WalkSpeed),
                lh.Task, speed > 5 ? 1 : 0, reason ? 0 : 1, F(shape.Stretch), F(shape.Median), F(shape.LengthToWidth),
                hasGoal ? F(lh.Goal.X) : "-", hasGoal ? F(lh.Goal.Y) : "-", arrived ? 1 : 0, sh, ratio, sq, shapes is null ? "-" : micros,
                fol.Count, fol.Count >= 2 ? F(fshape.Stretch) : "-", fol.Count >= 2 ? F(fshape.LengthToWidth) : "-"));
            groups++;

            // Per follower of a walking shaped group (2026-12-07, "why do side places stay empty in town"): where it is against its place.
            // Frame = the leader's walking direction: back > 0 behind the leader, side > 0 to its right. slot* = the place as laid (heading frame),
            // at* = where the follower stands now, err* = follower minus its current aim (eased heading, one second ahead, as MovementSystem aims).
            if (speed > 5 && !reason && squad.ModFormationSlots is { } mod && SentByMod(shapes, squad.Id))
            {
                var dir = Vector2.Normalize(new Vector2(lh.Velocity.X, lh.Velocity.Z));
                var right = new Vector2(dir.Y, -dir.X);
                int k = 0;
                foreach (var (id, slot) in mod)
                {
                    if (!table.IsAlive(id) || table.Previous[id.Slot].Task != (byte)Meitou.Simulation.Movement.CharacterTask.Follow) continue;
                    var fh = table.Previous[id.Slot];
                    if (table.Cold(id.Slot) is not { } fc) continue;
                    var here = new Vector2(fh.Position.X, fh.Position.Z);
                    var heading = fc.FollowHeading == Vector2.Zero ? dir : fc.FollowHeading;
                    var aim = at + heading * speed + Meitou.Simulation.Movement.Formation.ToWorld(slot, heading);
                    var rel = here - at; var err = here - aim;
                    float fsp = new Vector2(fh.Velocity.X, fh.Velocity.Z).Length();
                    bool path = (fh.Flags & (ushort)Meitou.Simulation.Movement.MoveFlags.HasPath) != 0;
                    bool aimOk = world.Walkability.IsWalkable(aim.X, aim.Y);
                    float turn = MathF.Acos(Math.Clamp(Vector2.Dot(heading, dir), -1, 1)) * 180 / MathF.PI;
                    log.Log(string.Join(",", "WTPROBE-F", world.Tick, squad.Id, k++, F(slot.X), F(slot.Y), F(-Vector2.Dot(rel, dir)), F(Vector2.Dot(rel, right)),
                        F(-Vector2.Dot(err, dir)), F(Vector2.Dot(err, right)), F(fsp), F(fh.WalkSpeed), F(fc.FollowSpeed), F(speed), path ? 1 : 0,
                        fc.FollowPathTime > 0 ? 1 : 0, aimOk ? 1 : 0, F(turn), fh.Mode));
                }
            }
        }
        Text = $"wtprobe: tick {world.Tick}, {groups} groups near The Hub, status {(_shapes is null ? "not found" : "found")}";
    }

    static bool SentByMod(IReadOnlyDictionary<int, (string, float, bool)>? shapes, int squad) => shapes?.ContainsKey(squad) == true;

    /// <summary>NPC Walk Pattern's public Status, found by name in any load context, once; WTPROBE-ERROR when the mod is loaded but Status is not.</summary>
    void LookForStatus(ModContext log)
    {
        if (_statusLooked) return;
        _statusLooked = true;
        var asms = AppDomain.CurrentDomain.GetAssemblies();
        var type = asms.Select(a => { try { return a.GetType("NpcWalkPattern.Status", false); } catch { return null; } }).FirstOrDefault(t => t is not null);
        bool loaded = asms.Any(a => a.GetName().Name == "NpcWalkPattern");
        if (type is null)
        {
            if (loaded && !_statusError) { _statusError = true; log.Log("WTPROBE-ERROR,status not found"); }
            return;
        }
        var shapes = type.GetMethod("Shapes", BindingFlags.Public | BindingFlags.Static);
        var micros = type.GetMethod("StepMicros", BindingFlags.Public | BindingFlags.Static);
        if (shapes is null || micros is null) { log.Log("WTPROBE-ERROR,status not found"); return; }
        _shapes = () => (IReadOnlyDictionary<int, (string, float, bool)>)shapes.Invoke(null, null)!;
        _micros = () => (long)micros.Invoke(null, null)!;
        log.Log("WTPROBE-STATUS,found");
    }

    static Func<World, int, byte, CharacterCold, bool>? Threat()
    {
        if (s_threatLooked) return s_threat;
        s_threatLooked = true;
        var m = typeof(World).Assembly.GetType("Meitou.Simulation.Ai.MoveThreat")?.GetMethod("Runs", BindingFlags.Public | BindingFlags.Static,
            [typeof(World), typeof(int), typeof(byte), typeof(CharacterCold)]);
        if (m is not null) s_threat = (Func<World, int, byte, CharacterCold, bool>)Delegate.CreateDelegate(typeof(Func<World, int, byte, CharacterCold, bool>), m);
        else ProbeMod.Context?.Log("WTPROBE-ERROR,MoveThreat not found");
        return s_threat;
    }

    static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    static string Clean(string? s) => (s ?? "-").Replace(',', ';').Replace('\n', ' ');

    static readonly HashSet<TaskType> RunRows =
    [
        TaskType.MeleeAttack, TaskType.FocusedMeleeAttack, TaskType.ChooseEnemyAndAttack, TaskType.ChooseAttackerOfAlly,
        TaskType.AttackCharactersAttacker, TaskType.AttackAttackersOf, TaskType.ProtectAllies, TaskType.AttackEnemies, TaskType.Protection,
        TaskType.AttackEnemiesAndNeutrals, TaskType.AttackTown, TaskType.AttackTroubleMakers, TaskType.AttackEnemiesOfMySlavemaster,
        TaskType.Chase, TaskType.UnprovokedFocusedMeleeAttack, TaskType.ProtectOwnSquad, TaskType.HuntMyThief, TaskType.HuntBounties,
        TaskType.MeleeAttackAnimal, TaskType.DefeatSquadLimitChaseRange, TaskType.RangedAttack, TaskType.RangedAttackFocused,
        TaskType.RangedAttackFocusedUnprovoked, TaskType.ProtectAlliesStayInTown,
        TaskType.InvestigateAlarms, TaskType.InvestigateAlarmsAlliesOnly,
        TaskType.PickupIntruders, TaskType.TakeIntruderOutside, TaskType.PickupIntrudersTown, TaskType.TakeIntruderOutsideTown,
        TaskType.RunAroundTownLookingForPeople, TaskType.RunAway, TaskType.RunAwayForced, TaskType.RunAwayHometown, TaskType.RetreatHometown,
        TaskType.EscapeKidnap,
    ];
}
