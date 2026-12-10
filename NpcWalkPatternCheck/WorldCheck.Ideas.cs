using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Movement;
using NpcWalkPattern;
using NpcWalkPattern.Game;
using NpcWalkPattern.Pure;

/// <summary>Lines said in an offline world: every chain the talk step starts, in order.</summary>
sealed class RecordingSpeech : ISpeech
{
    public readonly List<(long Tick, (CharacterId Speaker, string Text, CharacterId Facing)[] Turns)> Chains = [];
    public readonly HashSet<CharacterId> Busy = [];
    public bool Free(CharacterId who) => !Busy.Contains(who);
    public void Chain(World world, IReadOnlyList<(CharacterId Speaker, string Text, CharacterId Facing)> turns) => Chains.Add((world.Tick, [.. turns]));
}

/// <summary>1.3.0 (the small ideas) in small offline worlds with the game's real MovementSystem.</summary>
static partial class WorldCheck
{
    static void Ideas(Action<bool, string> check, bool patched)
    {
        LivingPlaces(check);
        Gaits(check, patched);
        KeepUp(check);
        Greetings(check);
        ShowList(check);
    }

    /// <summary>Idea 9: a walking NPC group's places move over time (sent again), and stay apart.</summary>
    static void LivingPlaces(Action<bool, string> check)
    {
        var rig = new Rig();
        var npc = rig.Squad(NpcFaction);
        for (int k = 0; k < 8; k++)
            rig.Add(npc, $"Liv{k}", new Vector3(1000 + 20 * k, 300, 1000), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow);
        rig.World.RunTicks(90);
        var first = npc.ModFormationSlots?.ToDictionary(p => p.Key, p => p.Value);
        bool apart = true, moved = false;
        for (int s = 0; s < 10; s++)
        {
            rig.World.RunTicks(60);
            var now = npc.ModFormationSlots;
            if (now is null || first is null) { apart = false; break; }
            moved |= now.Any(p => first.TryGetValue(p.Key, out var f) && Vector2.Distance(f, p.Value) > 0.5f);
            var places = now.Values.ToArray();
            for (int i = 0; i < places.Length; i++)
            {
                if (places[i].Length() < 8) apart = false;   // two radii of 4: never on the leader
                for (int j = i + 1; j < places.Length; j++) if (Vector2.Distance(places[i], places[j]) < 8) apart = false;
            }
        }
        check(first is { Count: 7 } && moved, $"world living: the group's places move over 20 s ({first?.Count.ToString() ?? "none"} places)");
        check(apart, "world living: the moving places never overlap each other or the leader");
    }

    /// <summary>
    /// Live round 3 found walking groups 16% longer with 1.3.0. A walking squad of 7 (shapes on), measured with each new part on and off: the
    /// farthest follower from the leader, median over 30 s of walking.
    /// </summary>
    internal static float Stretch(bool varied, bool living)
    {
        var saved = Options.Current;
        Options.Current = Options.Current with { VariedPace = varied, Living = living, Talk = false };
        try
        {
            var rig = new Rig();
            var npc = rig.Squad(NpcFaction);
            var ids = new List<CharacterId>();
            for (int k = 0; k < 7; k++)
                ids.Add(rig.Add(npc, $"Str{k}", new Vector3(1000 + 8 * (k % 3), 300, 1000 - 8 * (k / 3)), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow));
            rig.World.RunTicks(30);
            rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, ids[0].Slot, new Vector2(1000, 20000), SpeedMode.Walk));
            rig.World.RunTicks(300);
            var samples = new List<float>();
            for (int s = 0; s < 30; s++)
            {
                rig.World.RunTicks(30);
                var head = rig.World.Characters.Previous[ids[0].Slot].Position;
                float most = 0;
                foreach (var id in ids.Skip(1))
                {
                    var p = rig.World.Characters.Previous[id.Slot].Position;
                    most = MathF.Max(most, Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(head.X, head.Z)));
                }
                samples.Add(most);
            }
            samples.Sort();
            return samples[samples.Count / 2];
        }
        finally { Options.Current = saved; }
    }

    /// <summary>Idea 17: an NPC walking alone takes its own pace (88% to 100% of the walk); with the setting off it walks at the game's speed; a
    /// run is untouched; the player's character is untouched.</summary>
    static void Gaits(Action<bool, string> check, bool patched)
    {
        float Walked(bool varied, bool player, byte mode, out float pace, out bool strolling, float? top = null)
        {
            var saved = Options.Current;
            Options.Current = Options.Current with { VariedPace = varied, Pace = PaceMode.Off };
            try
            {
                var rig = new Rig();
                var squad = rig.Squad(player ? PlayerFaction : NpcFaction);
                var id = top is { } t ? rig.Add(squad, "Solo", new Vector3(1000, 300, 1000), mode: mode, top: t)
                    : rig.Add(squad, "Solo", new Vector3(1000, 300, 1000), mode: mode);
                rig.World.RunTicks(2);
                rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, id.Slot, new Vector2(1000, 5000), mode));
                rig.World.RunTicks(180);
                ulong seed = Groups.WalkerSeed(rig.World.Characters.Cold(id.Slot)!);
                pace = Gait.Pace(seed);
                var (period, phase) = Gait.Strolls(seed);
                strolling = Enumerable.Range(-15, 31).Any(d => Gait.Strolling(period, phase, rig.World.Tick + d));
                return rig.Speed(id);
            }
            finally { Options.Current = saved; }
        }

        float plain = Walked(varied: false, player: false, SpeedMode.Walk, out _, out _);
        float varied = Walked(varied: true, player: false, SpeedMode.Walk, out float pace, out bool strolling);
        check(patched && plain > 1, $"world gait: control, the setting off, an NPC walks at the game's speed ({plain:0.00})");
        bool ok = strolling ? varied <= plain * Gait.Stroll * 1.1f || MathF.Abs(varied - plain * pace) < plain * 0.03f
            : MathF.Abs(varied - plain * pace) < plain * 0.03f;
        check(ok, $"world gait: with varied pace it walks at its own pace {pace:0.000} x {plain:0.00} = {plain * pace:0.00} ({varied:0.00}{(strolling ? ", near a stroll" : "")})");
        float run = Walked(varied: true, player: false, SpeedMode.Run, out _, out _);
        float runControl = Walked(varied: false, player: false, SpeedMode.Run, out _, out _);
        check(runControl > plain * 1.2f && MathF.Abs(run - runControl) < 0.05f, $"world gait: a run is untouched ({run:0.00} = {runControl:0.00})");
        // Review of 1.3.0: someone running with a top speed BELOW the walk (injured, crawling, overloaded) is not walking and keeps its speed.
        float hurt = plain * 0.6f;
        float limp = Walked(varied: true, player: false, SpeedMode.Free, out _, out _, top: hurt);
        float limpControl = Walked(varied: false, player: false, SpeedMode.Free, out _, out _, top: hurt);
        check(limpControl > 1 && MathF.Abs(limp - limpControl) < 0.05f, $"world gait: an injured NPC running at under walking speed is untouched ({limp:0.00} = {limpControl:0.00})");
        float me = Walked(varied: true, player: true, SpeedMode.Walk, out _, out _);
        check(MathF.Abs(me - plain) < 0.05f, $"world gait: the player's character is untouched ({me:0.00} = {plain:0.00})");
    }

    /// <summary>
    /// Idea 14: a straggler walking with the group falls far behind: the leader calls out once, facing it, and the straggler answers. A member
    /// far away on its own business (not following) is no straggler: no call, and the leader is not held for it.
    /// </summary>
    static void KeepUp(Action<bool, string> check)
    {
        foreach (bool follows in new[] { true, false })
        {
            var (rig, leader, squad) = Walkers(runMode: true);
            var slow = rig.Add(squad, "Slow", new Vector3(1000, 300, 1000 - 400), top: 10, task: follows ? CharacterTask.Follow : CharacterTask.Idle);
            rig.World.RunTicks(600);
            var calls = rig.Speech.Chains.Where(c => c.Turns[0].Speaker == leader && c.Turns.Length == 2).ToList();
            if (follows)
            {
                bool one = calls.Count == 1 && calls[0].Turns[0].Facing == slow && calls[0].Turns[1].Speaker == slow
                           && Lines.Coming.Contains(calls[0].Turns[1].Text) && Lines.KeepUp(GroupKind.Soldiers).Contains(calls[0].Turns[0].Text);
                check(one, $"world talk: a straggler far behind gets one call, facing it, and answers ({string.Join(" / ", calls.SelectMany(c => c.Turns.Select(t => t.Text)))})");
            }
            else
            {
                check(calls.Count == 0, $"world talk: a member away on its own business gets no call ({calls.Count})");
                float s = rig.Speed(leader);
                check(s > 0.9f * 10 * 1.1f, $"world pace: the leader is not held for a member that is not following ({s:0.0} > {0.9f * 10 * 1.1f:0.0})");
            }
        }

        // Busy (a line on show or in a conversation): no call.
        var (r2, l2, sq2) = Walkers(runMode: true);
        var s2 = r2.Add(sq2, "Slow", new Vector3(1000, 300, 600), top: 10, task: CharacterTask.Follow);
        r2.Speech.Busy.Add(l2);
        r2.World.RunTicks(600);
        check(r2.Speech.Chains.Count == 0, "world talk: a leader already talking does not call out");

        // A fight: no talk at all.
        var (r3, l3, sq3) = Walkers(runMode: true);
        r3.Add(sq3, "Slow", new Vector3(1000, 300, 600), top: 10, task: CharacterTask.Follow);
        r3.World.Characters.Cold(l3.Slot)!.InCombat = true;
        r3.World.RunTicks(600);
        check(r3.Speech.Chains.Count == 0, "world talk: nobody talks in a fight");
    }

    /// <summary>
    /// Idea 21: pairs of NPC groups walking towards each other on parallel lanes. Leaders that meet greet each other at most once, the answer
    /// facing back; groups that pass far apart do not.
    /// </summary>
    static void Greetings(Action<bool, string> check)
    {
        var rig = new Rig();
        var leaders = new List<(CharacterId A, CharacterId B, bool Near)>();
        for (int lane = 0; lane < 8; lane++)
        {
            bool near = lane < 6;
            float x = 1000 + lane * 600, offset = near ? 20 : 400;   // near lanes pass 2 m apart, far ones 40 m
            CharacterId Group(float z, float goal, float side, int k)
            {
                var squad = rig.Squad(NpcFaction);
                var head = rig.Add(squad, $"G{lane}-{k}", new Vector3(x + side, 300, z), task: CharacterTask.Idle);
                for (int f = 1; f < 3; f++) rig.Add(squad, $"G{lane}-{k}-{f}", new Vector3(x + side, 300, z + (goal > z ? -15 : 15) * f), task: CharacterTask.Follow);
                rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, head.Slot, new Vector2(x + side, goal), SpeedMode.Walk));
                return head;
            }
            leaders.Add((Group(1000, 3000, 0, 0), Group(2000, 0, offset, 1), near));
        }
        rig.World.RunTicks(2400);

        var chains = rig.Speech.Chains;
        int nearGreet = leaders.Where(l => l.Near).Count(l => chains.Any(c => Pair(c.Turns, l.A, l.B)));
        int farGreet = leaders.Where(l => !l.Near).Count(l => chains.Any(c => Pair(c.Turns, l.A, l.B)));
        int twice = leaders.Count(l => chains.Count(c => Pair(c.Turns, l.A, l.B)) > 1);
        bool facing = chains.Where(c => c.Turns.Length == 2 && c.Turns[0].Facing == c.Turns[1].Speaker && c.Turns[1].Facing == c.Turns[0].Speaker).Count()
                      == chains.Count(c => c.Turns.Length == 2 && leaders.Any(l => Pair(c.Turns, l.A, l.B)));
        check(rig.Talk.Meetings == 6, $"world talk: the 6 pairs that pass close meet once each, the far ones never ({rig.Talk.Meetings} meetings)");
        check(nearGreet >= 2, $"world talk: groups meeting greet each other ({nearGreet} of 6 pairs, comrades at 70%)");
        check(farGreet == 0, $"world talk: groups passing 40 m apart do not ({farGreet})");
        check(twice == 0, "world talk: a pair greets at most once per meeting");
        check(facing, "world talk: each speaker faces the other");
        var texts = chains.Where(c => leaders.Any(l => Pair(c.Turns, l.A, l.B))).SelectMany(c => c.Turns.Select(t => t.Text)).Distinct();
        Console.WriteLine($"world talk: greetings heard: {string.Join(" / ", texts)}");

        static bool Pair((CharacterId Speaker, string Text, CharacterId Facing)[] turns, CharacterId a, CharacterId b) =>
            turns.Length == 2 && ((turns[0].Speaker == a && turns[1].Speaker == b) || (turns[0].Speaker == b && turns[1].Speaker == a));
    }

    /// <summary>Idea 20: with the view on, the formation step lists the leader and every walker; off, nothing.</summary>
    static void ShowList(Action<bool, string> check)
    {
        bool flipped = ShapeView.Flipped;
        try
        {
            foreach (bool on in new[] { true, false })
            {
                ShapeView.Flipped = on ^ Options.Current.ShowShapes;
                var rig = new Rig();
                var npc = rig.Squad(NpcFaction);
                for (int k = 0; k < 6; k++)
                    rig.Add(npc, $"Sh{k}", new Vector3(1000 + 20 * k, 300, 1000), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow);
                rig.World.RunTicks(240);
                var shown = rig.Formation.ShownNow;
                if (on)
                    check(shown.Length == 6 && shown.Count(s => s.Role is FormationStep.ShownRole.Leader or FormationStep.ShownRole.SqueezedLeader) == 1
                          && shown.All(s => s.Kind == GroupKind.Soldiers),
                        $"world show: the view lists the leader and 5 walkers ({shown.Length}: {string.Join(", ", shown.Select(s => s.Role))})");
                else check(shown.Length == 0, $"world show: with the view off nothing is listed ({shown.Length})");
            }

            // 1.3.1: walking, the followers are on their places too (1.3.0 measured against the aim, a second ahead: all read off their place).
            ShapeView.Flipped = !Options.Current.ShowShapes;
            var walk = new Rig();
            var team = walk.Squad(NpcFaction);
            var ids = new List<CharacterId>();
            for (int k = 0; k < 6; k++)
                ids.Add(walk.Add(team, $"Sw{k}", new Vector3(1000 + 8 * (k % 3), 300, 1000 - 8 * (k / 3)), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow));
            walk.World.RunTicks(30);
            walk.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, ids[0].Slot, new Vector2(1000, 20000), SpeedMode.Walk));
            walk.World.RunTicks(450);
            var moving = walk.Formation.ShownNow;
            float speed = walk.Speed(ids[0]);
            int onPlace = moving.Count(s => s.Role == FormationStep.ShownRole.OnPlace);
            check(speed > 5 && onPlace >= 4, $"world show: walking at {speed:0.0}, the walkers read on their place ({onPlace} of 5: {string.Join(", ", moving.Select(s => s.Role))})");
        }
        finally { ShapeView.Flipped = flipped; }
    }
}
