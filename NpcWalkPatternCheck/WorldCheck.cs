using System.Numerics;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Player;
using NpcWalkPattern;
using NpcWalkPattern.Game;
using NpcWalkPattern.Pure;

/// <summary>
/// Small offline worlds (MiningLimits pattern: hand-made race, open ground, the game's real MovementSystem and PlayerSystem) with NPC Walk Pattern's
/// two steps registered as the game registers systems, and the PathSpeed postfix applied for real.
/// </summary>
static partial class WorldCheck
{
    const int PlayerFaction = 1, NpcFaction = 2;

    static readonly BodyPartTemplate Head = new() { StringId = "32-t", Name = "Head", Type = BodyPartType.Head, Collapses = true, Vital = true, Severance = true, CollapsePart = 1, AffectsSkills = 0.6f, KoMult = 2 };
    static readonly BodyPartTemplate Chest = new() { StringId = "101-t", Name = "Chest", Type = BodyPartType.Torso, Collapses = true, Vital = true, CollapsePart = 1, KoMult = 1 };
    static readonly BodyPartTemplate Stomach = new() { StringId = "100-t", Name = "Stomach", Type = BodyPartType.Torso, Collapses = true, Vital = true, Severance = true, CollapsePart = 1, AffectsMoveSpeed = 0.3f, KoMult = 1 };
    static readonly BodyPartTemplate LeftArm = new() { StringId = "28-t", Name = "Left Arm", Type = BodyPartType.Arm, Collapses = true, Severance = true, CollapsePart = 4, AffectsSkills = 0.25f, KoMult = 0.5f };
    static readonly BodyPartTemplate RightArm = new() { StringId = "29-t", Name = "Right Arm", Type = BodyPartType.Arm, Collapses = true, Severance = true, CollapsePart = 2, AffectsSkills = 1, KoMult = 0.5f };
    static readonly BodyPartTemplate LeftLeg = new() { StringId = "30-t", Name = "Left Leg", Type = BodyPartType.Leg, Collapses = true, Severance = true, CollapsePart = 32, KoMult = 0.5f };
    static readonly BodyPartTemplate RightLeg = new() { StringId = "31-t", Name = "Right Leg", Type = BodyPartType.Leg, Collapses = true, Severance = true, CollapsePart = 16, KoMult = 0.5f };
    static readonly RaceData Human = new()
    {
        StringId = "17-t", Name = "Greenlander", StatMultipliers = RaceData.BuildStatMap([4, 12, 13], [0]),
        Anatomy = [new AnatomyEntry(RightLeg, 80, 100), new AnatomyEntry(LeftArm, 80, 100), new AnatomyEntry(LeftLeg, 80, 100), new AnatomyEntry(Head, 80, 100),
            new AnatomyEntry(Stomach, 140, 100), new AnatomyEntry(RightArm, 40, 100), new AnatomyEntry(Chest, 140, 100)],
    };

    /// <summary>Runs queued actions in a serial step, as the game's own systems change the world.</summary>
    sealed class StepSystem : ITickSystem
    {
        public readonly Queue<Action<World>> Due = new();
        public void SlowWorld(World world) { while (Due.TryDequeue(out var a)) a(world); }
    }

    sealed class Rig
    {
        public readonly StepSystem Step = new();
        public readonly World World;
        public readonly FormationStep Formation;
        public readonly PaceStep Pace;
        public readonly TalkStep Talk;
        public readonly RecordingSpeech Speech = new();

        public Rig(IWalkability? ground = null, IThreats? threats = null)
        {
            var kinds = new KindCache { Override = s => (s.Faction == NpcFaction ? 2 : 4, false) };   // NPC faction: MILITARY
            var walk = ground ?? new OpenGroundWalkability((_, _) => 300);
            Formation = new FormationStep(null, kinds, threats, Speech);
            Pace = new PaceStep(null, kinds);
            Talk = new TalkStep(null, Speech, kinds);
            World = new World(new WorldSettings { Seed = 5, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk,
                [new PlayerSystem(), new MovementSystem(new PathService(walk, true)), Formation, Pace, Talk, Step]);
            World.Player.Faction = PlayerFaction;
        }

        public Squad Squad(int faction)
        {
            var s = new Squad { Id = World.Squads.NextId(), TemplateId = $"tpl-{faction}", Faction = faction };
            World.Squads.Add(s);
            return s;
        }

        public CharacterId Add(Squad squad, string name, Vector3 at, float top = 40, byte mode = SpeedMode.Walk, CharacterTask task = CharacterTask.Idle)
        {
            var cold = new CharacterCold
            {
                Name = name, RecordId = "rec-" + name, Race = Human, Stats = new CharacterStats(), Medical = MedicalState.Create(Human, 50),
                Inventory = new Inventory(), IsPlayer = squad.Faction == PlayerFaction, Faction = squad.Faction, SquadId = squad.Id,
            };
            var id = World.Characters.Spawn(new CharacterHot { Position = at, MaxSpeed = top, WalkSpeed = 15, Mode = mode, Task = (byte)task },
                cold, 0);
            squad.Members.Add(id);
            if (squad.Leader.IsNone) squad.Leader = id;
            return id;
        }

        public float Speed(CharacterId id)
        {
            var v = World.Characters.Previous[id.Slot].Velocity;
            return new Vector2(v.X, v.Z).Length();
        }
    }

    /// <summary>Mode "world": formation places, squeeze, pace. Returns nothing; reports through <paramref name="check"/>.</summary>
    public static void Run(Action<bool, string> check)
    {
        Options.Current = new Options(Shapes: true);
        var harmony = new Harmony("npcwalkpattern.worldcheck");
        bool patched = Hooks.Problem(Hooks.All[0]) is null;
        if (patched) harmony.Patch(Hooks.All[0].Find()!, postfix: Hooks.All[0].Postfix);
        check(patched, "world: PathSpeed postfix applied for the world check");
        try
        {
            ShapesOnByDefault(check);
            Formations(check);
            SqueezeGap(check);
            Pace(check, patched);
            Ideas(check, patched);
            ShapesChecks(check);
        }
        finally
        {
            harmony.UnpatchAll("npcwalkpattern.worldcheck");
        }
    }

    /// <summary>The shipped defaults (1.2.0): shapes on, so an NPC squad of 8 whose 7 members follow gets 7 mod places.</summary>
    static void ShapesOnByDefault(Action<bool, string> check)
    {
        var saved = Options.Current;
        Options.Current = new Options();
        try
        {
            var rig = new Rig();
            var npc = rig.Squad(NpcFaction);
            for (int k = 0; k < 8; k++)
                rig.Add(npc, $"Soldier{k}", new Vector3(1000 + 20 * k, 300, 1000), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow);
            rig.World.RunTicks(90);
            int n = npc.ModFormationSlots?.Count ?? 0;
            check(Options.Current.Shapes && n == 7, $"world: shapes on by default, the NPC squad of 8 has 7 mod places ({n})");
        }
        finally { Options.Current = saved; }
    }

    static void Formations(Action<bool, string> check)
    {
        var savedOptions = Options.Current;
        Options.Current = Options.Current with { Living = false };   // compare places with the layout as laid (idea 9 moves them)
        try { FormationsLaid(check); }
        finally { Options.Current = savedOptions; }
    }

    static void FormationsLaid(Action<bool, string> check)
    {
        var rig = new Rig();
        var npc = rig.Squad(NpcFaction);
        var ids = new List<CharacterId>();
        for (int k = 0; k < 8; k++)
            ids.Add(rig.Add(npc, $"Soldier{k}", new Vector3(1000 + 20 * k, 300, 1000), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow));
        var player = rig.Squad(PlayerFaction);
        for (int k = 0; k < 4; k++) rig.Add(player, $"Me{k}", new Vector3(2000 + 20 * k, 300, 1000));
        rig.World.RunTicks(90);

        var slots = npc.ModFormationSlots;
        check(slots is { Count: 7 }, $"world: the NPC squad of 8 has 7 mod places ({slots?.Count.ToString() ?? "none"})");
        var g = Groups.Qualifying(rig.World, null, Options.Current, new KindCache { Override = s => (2, false) }).FirstOrDefault(x => x.Squad == npc);
        check(g is not null && g.Kind == GroupKind.Soldiers, $"world: the NPC squad qualifies as soldiers ({g?.Kind})");
        if (g is not null && slots is not null)
        {
            var (shape, roll) = Kinds.Pick(g.Kind, g.Seed);
            var layout = Shapes.Layout(shape, g.Members, Groups.Radius(rig.World.Characters.Cold(g.HeadSlot)), roll, g.Seed);
            // 1.3.0 (idea 8): the layout's places, handed out nearest first within each swap set: the same places, maybe to other walkers.
            var sent = g.Ids.Select(id => slots.TryGetValue(id, out var v) ? v : new Vector2(float.NaN)).ToArray();
            bool samePlaces = sent.OrderBy(p => p.X).ThenBy(p => p.Y).SequenceEqual(layout.Places.OrderBy(p => p.X).ThenBy(p => p.Y));
            bool inSet = Assign.Sets(g.Members).All(set => set.All(i => set.Any(j => layout.Places[j] == sent[i])));
            check(samePlaces && inSet, $"world: the places are Shapes.Layout's for the picked shape ({shape}, spacing {roll:0.00}), handed out within swap sets");
            bool laid = g.Ids.All(id => npc.FormationSlots.TryGetValue(id, out var v) && slots[id] == v);
            check(laid, "world: the game laid our places into the squad's formation (FormationSlots)");
        }
        check(player.ModFormationSlots is null, "world: the player's squad of 4 gets no mod places");

        // Shapes v2: only followers take places. One member goes about its own business: the others are shaped without it.
        void SetTask(IEnumerable<CharacterId> who, CharacterTask task) =>
            rig.Step.Due.Enqueue(w => { foreach (var id in who) w.Characters.Next[id.Slot].Task = (byte)task; });   // inside a tick, as a system would
        SetTask([ids[3]], CharacterTask.Idle);
        rig.World.RunTicks(90);
        var six = npc.ModFormationSlots;
        check(six is { Count: 6 } && !six.ContainsKey(ids[3]), $"world: a member not following gets no place, the 6 following do ({six?.Count.ToString() ?? "none"})");
        // All but one stop following: the squad is given back its faction formation.
        SetTask(ids.Skip(2).ToList(), CharacterTask.Idle);
        rig.World.RunTicks(90);
        check(npc.ModFormationSlots is null, $"world: with only 1 member following the places are cleared ({npc.ModFormationSlots?.Count.ToString() ?? "null"})");
        SetTask(ids.Skip(1).ToList(), CharacterTask.Follow);
        rig.World.RunTicks(90);
        check(npc.ModFormationSlots is { Count: 7 }, $"world: following again, all 7 have places again ({npc.ModFormationSlots?.Count.ToString() ?? "none"})");
        check(rig.Formation.PublishedCopy.ContainsKey(npc.Id), "world: Status publishes the NPC squad's shape");

        // Drop to one follower: no longer qualifies, places cleared.
        foreach (var id in ids.Skip(2).ToList())
        {
            npc.Members.Remove(id);
            rig.World.Characters.Cold(id.Slot)!.SquadId = -1;
        }
        rig.World.RunTicks(90);
        check(npc.ModFormationSlots is null, $"world: after dropping to 2 members the squad's places are cleared ({npc.ModFormationSlots?.Count.ToString() ?? "null"})");
    }

    /// <summary>A walkability with two blocking boxes and a 24-unit gap between them on the line x = 0 (the gap runs along Z). (Shapes v2: a square
    /// of 8 is 32 wide, so the old 30-unit gap, measured to the 2.5-unit sample, no longer squeezed it.)</summary>
    sealed class GapWalk : IWalkability
    {
        public bool IsWalkable(float x, float z) => !(z > 900 && z < 1000 && MathF.Abs(x) > 12);
        public float GroundHeight(float x, float z) => 300;
        public bool TryStand(float x, float z, float nearY, out float y) { y = 300; return IsWalkable(x, z); }
        public Vector2 Slide(Vector3 from, Vector2 step, float radius) => step;
        public bool LineOfSight(Vector3 from, Vector3 to) => true;
        public PathResult FindPath(Vector3 from, Vector3 to) => throw new NotSupportedException();
    }

    static void SqueezeGap(Action<bool, string> check)
    {
        var walk = new GapWalk();
        var members = Enumerable.Repeat(new Member(4, false, false), 7).ToArray();
        var state = new SqueezeState();
        var heading = new Vector2(0, 1);   // walking +Z through the gap at x = 0
        bool squeezedBefore = false, back = false;
        long passedAt = -1, backAt = -1;
        ShapeKind seen = ShapeKind.Square;
        for (long tick = 0; tick < 3000; tick += 30)
        {
            float z = 700 + tick * 15f / 30;   // 15 units a second
            var at = new Vector3(0, 300, z);
            bool sq = Squeeze.Step(walk, at, heading * 15, tick, members, 4, 7, ShapeKind.Square, 1f, state, out var shape);
            if (z < 900 && sq) { squeezedBefore = true; seen = shape; }
            if (z > 1000 + 80 && passedAt < 0) passedAt = tick;     // the whole group (well under 80 long) is past the gap
            if (passedAt >= 0 && !sq && !back) { back = true; backAt = tick; }
        }
        check(squeezedBefore && seen is ShapeKind.TwoAbreast or ShapeKind.File, $"world: a square squeezes ({seen}) before the leader reaches a 24-unit gap");
        check(back, $"world: the group spreads out again after the gap (tick {backAt}, whole group past at {passedAt})");
        check(back && backAt - passedAt >= 0, "world: not before the whole group has passed");

        // Open ground: never squeezes. Standing: keeps its state.
        var open = new SqueezeState();
        bool any = false;
        for (long t = 0; t < 900; t += 30) any |= Squeeze.Step(new OpenGroundWalkability((_, _) => 300), new Vector3(0, 300, t), heading * 15, t,
            members, 4, 7, ShapeKind.Square, 1f, open, out _);
        check(!any, "world: open ground never squeezes");
        var held = new SqueezeState { Squeezed = true, Shape = ShapeKind.File };
        Squeeze.Step(walk, new Vector3(0, 300, 0), Vector2.Zero, 30, members, 4, 7, ShapeKind.Square, 1f, held, out var kept);
        Squeeze.Step(walk, new Vector3(0, 300, 0), Vector2.Zero, 60, members, 4, 7, ShapeKind.Square, 1f, held, out kept);
        check(held.Squeezed && kept == ShapeKind.File, "world: a squeezed group that just stopped stays squeezed");
        Squeeze.Step(walk, new Vector3(0, 300, 0), Vector2.Zero, 150, members, 4, 7, ShapeKind.Square, 1f, held, out _);
        check(!held.Squeezed, "world: a squeezed group standing 3 s spreads out again");

        // A wall straight ahead (the path turns) is not a narrow place; neither is a wall on one side with open ground on the other.
        var wallAhead = new SqueezeState();
        bool sqAhead = false;
        for (long t = 0; t < 300; t += 30)
            sqAhead |= Squeeze.Step(new FuncWalk((x, z) => z < 1010), new Vector3(0, 300, 980), heading * 15, t, members, 4, 7, ShapeKind.Square, 1f, wallAhead, out _);
        check(!sqAhead, $"world: a wall ahead where the path turns does not squeeze ({wallAhead.LastReading})");
        var wallSide = new SqueezeState();
        bool sqSide = false;
        for (long t = 0; t < 300; t += 30)
            sqSide |= Squeeze.Step(new FuncWalk((x, z) => x > -3), new Vector3(0, 300, t), heading * 15, t, members, 4, 7, ShapeKind.Square, 1f, wallSide, out _);
        check(!sqSide, $"world: a wall beside the leader with room on the other side does not squeeze ({wallSide.LastReading})");
        // A corridor 20 units wide squeezes a wider shape to file or pairs.
        var corridor = new SqueezeState();
        bool sqCorr = false;
        float w = Squeeze.Width(Shapes.Layout(ShapeKind.Square, members, 4, 1f, 7), members, 4);
        for (long t = 0; t < 300; t += 30)
            sqCorr |= Squeeze.Step(new FuncWalk((x, z) => MathF.Abs(x) < 10), new Vector3(0, 300, t), heading * 15, t, members, 4, 7, ShapeKind.Square, 1f, corridor, out _);
        check(sqCorr, $"world: a 20-unit corridor squeezes a square {w:0} wide ({corridor.LastReading})");
    }

    sealed class FuncWalk(Func<float, float, bool> ok) : IWalkability
    {
        public bool IsWalkable(float x, float z) => ok(x, z);
        public float GroundHeight(float x, float z) => 300;
        public bool TryStand(float x, float z, float nearY, out float y) { y = 300; return IsWalkable(x, z); }
        public Vector2 Slide(Vector3 from, Vector2 step, float radius) => step;
        public bool LineOfSight(Vector3 from, Vector3 to) => true;
        public PathResult FindPath(Vector3 from, Vector3 to) => new([from, to]);   // straight (a world check walks followers on it)
    }

    static void Pace(Action<bool, string> check, bool patched)
    {
        // 1. No reason: the leader walks.
        var (rig, leader, _) = Walkers(runMode: true);
        rig.World.RunTicks(150);
        float walk = rig.World.Characters.Previous[leader.Slot].WalkSpeed;
        float s1 = rig.Speed(leader);
        check(patched && s1 > 1 && s1 <= walk * 1.05f, $"world pace: no reason, leader held to walk speed ({s1:0.0} <= {walk * 1.05f:0.0})");
        check(rig.Pace.Caps.ContainsKey(leader), "world pace: the leader has a published cap");

        // Control: pace off, the same leader runs (shows the test can fail).
        Options.Current = new Options(Pace: PaceMode.Off);
        var (ctl, cl, _) = Walkers(runMode: true);
        ctl.World.RunTicks(150);
        float sc = ctl.Speed(cl);
        check(sc > walk * 1.2f, $"world pace: control with pace off, the leader runs ({sc:0.0} > {walk * 1.2f:0.0})");
        Options.Current = new Options(Shapes: true);

        // 2. A slow straggler far behind: the leader slows to 0.9 x its top.
        var (r2, l2, squad2) = Walkers(runMode: true);
        var slow = r2.Add(squad2, "Slow", new Vector3(1000, 300, 1000 - 400), top: 10, task: CharacterTask.Follow);
        r2.World.RunTicks(150);
        float s2 = r2.Speed(l2);
        check(s2 > 1 && s2 <= 0.9f * 10 * 1.05f, $"world pace: a slow straggler 400 behind, leader <= 0.9 x its top ({s2:0.0} <= {0.9f * 10 * 1.05f:0.0})");

        // 3. Fighting: no cap.
        var (r3, l3, _) = Walkers(runMode: true);
        r3.World.Characters.Cold(l3.Slot)!.InCombat = true;
        r3.World.RunTicks(150);
        float s3 = r3.Speed(l3);
        check(!r3.Pace.Caps.ContainsKey(l3) && s3 > walk * 1.2f, $"world pace: leader in a fight is not held ({s3:0.0} > {walk * 1.2f:0.0})");
    }

    /// <summary>An NPC squad of 4 in run mode, the leader given a move 3,000 units away.</summary>
    static (Rig, CharacterId Leader, Squad Squad) Walkers(bool runMode)
    {
        var rig = new Rig();
        var squad = rig.Squad(NpcFaction);
        byte mode = runMode ? SpeedMode.Run : SpeedMode.Walk;
        var leader = rig.Add(squad, "Lead", new Vector3(1000, 300, 1000), mode: mode);
        for (int k = 1; k < 4; k++) rig.Add(squad, $"F{k}", new Vector3(1000 - 15 * k, 300, 1000), mode: mode);
        rig.World.RunTicks(2);
        rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, leader.Slot, new Vector2(1000, 4000), mode));
        rig.World.RunTicks(1);
        return (rig, leader, squad);
    }
}
