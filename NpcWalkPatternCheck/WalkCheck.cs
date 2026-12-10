using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Player;
using NpcWalkPattern.Pure;

/// <summary>
/// Mode "walk": NPC squads walking on open ground in the game's real MovementSystem, every follower on task Follow, the leader at walking speed.
/// The same squad is walked in the game's own RANDOM and MILITARY layouts (no mod places) and in each of the mod's shapes (places sent as
/// FormationStep sends them), and the follower stretch (leader to farthest follower) and length-to-width are measured as the live probe does.
/// Live runs 2026-12-07 found the shapes made following groups LONGER; this is the same question without a town, other mods or chance.
/// </summary>
static class WalkCheck
{
    const int NpcFaction = 2;
    const float Radius = 4;          // a Greenlander's pathfind footprint radius (RACE 17), the probe's body radius
    const float WalkSpeed = 15;      // a Greenlander's walk speed

    static readonly RaceData Human = new() { StringId = "17-walk", Name = "Greenlander", StatMultipliers = RaceData.BuildStatMap([4, 12, 13], [0]) };

    sealed class StepSystem : ITickSystem
    {
        public readonly Queue<Action<World>> Due = new();
        public void SlowWorld(World world) { while (Due.TryDequeue(out var a)) a(world); }
    }

    /// <summary>What a walk measured: medians over the samples while walking straight, and the largest stretch after a 90 degree turn.</summary>
    internal readonly record struct Walked(float Stretch, float LengthToWidth, float TurnStretch, int Following);

    /// <summary>
    /// One squad of <paramref name="people"/> (leader included) walks north 25 s, then turns east and walks 15 s. Places: null = the faction
    /// formation <paramref name="factionFormation"/> (0 RANDOM, 2 MILITARY); else the mod's places for the followers in squad order.
    /// </summary>
    internal static Walked Walk(int people, int factionFormation, Func<IReadOnlyList<Member>, Vector2[]?> places, ulong worldSeed)
    {
        var walk = new OpenGroundWalkability((_, _) => 300);
        var step = new StepSystem();
        var world = new World(new WorldSettings { Seed = worldSeed, Threads = 1, PublishSnapshots = false, MinPartitionSize = 1 }, walk,
            [new PlayerSystem(), new MovementSystem(new PathService(walk, true)), step]);
        world.Player.Faction = 1;
        world.FactionFormations = [0, 0, factionFormation];
        var squad = new Squad { Id = world.Squads.NextId(), TemplateId = "tpl-walk", Faction = NpcFaction };
        world.Squads.Add(squad);

        var ids = new List<CharacterId>();
        for (int k = 0; k < people; k++)
        {
            var cold = new CharacterCold
            {
                Name = $"W{k}", RecordId = $"rec-W{k}", Race = Human, Stats = new CharacterStats(), Medical = MedicalState.Create(Human, 50),
                Inventory = new Inventory(), Faction = NpcFaction, SquadId = squad.Id, FootprintRadius = Radius,
            };
            // Followers start in a loose cluster behind the leader (as a squad stands in town), every one on task Follow.
            var at = new Vector3(1000 + (k % 4) * 15, 300, 1000 - (k / 4) * 15 - (k > 0 ? 20 : 0));
            var id = world.Characters.Spawn(new CharacterHot
            {
                Position = at, MaxSpeed = 40, WalkSpeed = WalkSpeed, Mode = SpeedMode.Walk,
                Task = (byte)(k == 0 ? CharacterTask.Idle : CharacterTask.Follow),
            }, cold, 0);
            squad.Members.Add(id);
            if (squad.Leader.IsNone) squad.Leader = id;
            ids.Add(id);
        }
        world.RunTicks(2);

        var members = Enumerable.Repeat(new Member(Radius, false, false), people - 1).ToArray();
        if (places(members) is { } laid)
        {
            var slots = new Dictionary<CharacterId, Vector2>();
            for (int k = 1; k < people; k++) slots[ids[k]] = laid[k - 1];
            step.Due.Enqueue(w => w.Defer(new SquadFormationSlots(squad.Id, slots) { Tick = w.Tick + 1 }));
            world.RunTicks(2);
        }

        var leader = ids[0];
        step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, leader.Slot, new Vector2(1000, 1000 + 25 * WalkSpeed), SpeedMode.Walk));
        world.RunTicks(1);

        var straight = new List<GroupShape>();
        for (int t = 0; t < 25 * 30; t += 30)
        {
            world.RunTicks(30);
            if (t >= 12 * 30) straight.Add(Measure(world, ids));   // after 12 s of walking: the squad has formed up
        }
        var corner = new Vector2(world.Characters.Previous[leader.Slot].Position.X, world.Characters.Previous[leader.Slot].Position.Z);
        step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, leader.Slot, corner + new Vector2(15 * WalkSpeed, 0), SpeedMode.Walk));
        float turn = 0;
        for (int t = 0; t < 15 * 30; t += 30)
        {
            world.RunTicks(30);
            turn = MathF.Max(turn, Measure(world, ids).Stretch);
        }
        int following = ids.Skip(1).Count(id => world.Characters.Previous[id.Slot].Task == (byte)CharacterTask.Follow);
        return new(Median(straight.Select(s => s.Stretch)), Median(straight.Select(s => s.LengthToWidth)), turn, following);
    }

    static GroupShape Measure(World world, List<CharacterId> ids)
    {
        var table = world.Characters;
        Vector2 At(CharacterId id) => new(table.Previous[id.Slot].Position.X, table.Previous[id.Slot].Position.Z);
        return Metrics.Of(At(ids[0]), ids.Skip(1).Select(At).ToList(), Radius);
    }

    static float Median(IEnumerable<float> values)
    {
        var v = values.OrderBy(x => x).ToArray();
        return v.Length == 0 ? float.NaN : v.Length % 2 == 1 ? v[v.Length / 2] : 0.5f * (v[v.Length / 2 - 1] + v[v.Length / 2]);
    }

    static readonly int[] Sizes = [4, 6, 8, 11, 15];
    static readonly ulong[] Seeds = [3, 11, 29];

    /// <summary>The game's RANDOM layout walked by the same squad: the median over <see cref="Seeds"/> (its layout is drawn per world).</summary>
    internal static Walked GameRandom(int people) => MedianOf(Seeds.Select(s => Walk(people, 0, _ => null, s)));

    static Walked MedianOf(IEnumerable<Walked> runs)
    {
        var r = runs.ToArray();
        return new(Median(r.Select(x => x.Stretch)), Median(r.Select(x => x.LengthToWidth)), Median(r.Select(x => x.TurnStretch)), r.Min(x => x.Following));
    }

    /// <summary>
    /// Table of every shape (spacing roll 1.0 and the largest roll 1.2) against the game's RANDOM and MILITARY layouts, and the check: walking
    /// straight, no shape trails further than the game's RANDOM layout of the same squad; no shape (bar the squeeze's two) is more than
    /// 2.2 times as long as wide; and every follower is still following at the end.
    /// </summary>
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("walk: people | layout | stretch | length/width | largest stretch after a 90 degree turn");
        foreach (int n in Sizes)
        {
            var random = GameRandom(n);
            var military = MedianOf(Seeds.Select(s => Walk(n, 2, _ => null, s)));
            Console.WriteLine($"walk: {n,2} | game RANDOM   | {random.Stretch,6:0.0} | {random.LengthToWidth,4:0.00} | {random.TurnStretch,6:0.0}");
            Console.WriteLine($"walk: {n,2} | game MILITARY | {military.Stretch,6:0.0} | {military.LengthToWidth,4:0.00} | {military.TurnStretch,6:0.0}");
            check(random.Following == n - 1, $"walk {n}: every follower still follows in the game's own layout ({random.Following})");
            foreach (var shape in Enum.GetValues<ShapeKind>())
            foreach (float roll in new[] { 1f, 1.2f })
            {
                var w = MedianOf(Seeds.Select(s => Walk(n, 0, m => Shapes.Layout(shape, m, Radius, roll, s * 7919).Places, s)));
                Console.WriteLine($"walk: {n,2} | {shape,-13} x{roll:0.0} | {w.Stretch,6:0.0} | {w.LengthToWidth,4:0.00} | {w.TurnStretch,6:0.0}");
                check(w.Following == n - 1, $"walk {n} {shape} x{roll}: every follower still follows ({w.Following})");
                if (shape is ShapeKind.File or ShapeKind.TwoAbreast) continue;   // the squeeze's single file and two abreast are long on purpose
                check(w.Stretch <= random.Stretch, $"walk {n} {shape} x{roll}: trails no further than the game's RANDOM layout ({w.Stretch:0.0} <= {random.Stretch:0.0})");
                check(w.LengthToWidth <= 2.2f, $"walk {n} {shape} x{roll}: at most 2.2 times as long as wide while walking ({w.LengthToWidth:0.00})");
            }
        }
    }
}
