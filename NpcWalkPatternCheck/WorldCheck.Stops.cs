using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Movement;
using NpcWalkPattern;
using NpcWalkPattern.Game;
using NpcWalkPattern.Pure;

/// <summary>A stand-in for the game's senses: enemies at fixed points, sensed by anyone within range of them.</summary>
sealed class FakeThreats : IThreats
{
    public readonly List<Vector2> Enemies = [];
    public bool Near(World world, int slot, float range)
    {
        var p = world.Characters.Previous[slot].Position;
        return Enemies.Any(e => Vector2.Distance(e, new Vector2(p.X, p.Z)) <= range);
    }
}

/// <summary>1.4.0 world checks for idea 12 (stops) and idea 6 (danger), in the game's real MovementSystem.</summary>
static partial class WorldCheck
{
    /// <summary>Faction 3: the rig's kinds read it as CIVILIAN, so its squads are travellers.</summary>
    const int TravellerFaction = 3;

    static void StopsAndDanger(Action<bool, string> check)
    {
        StopCircles(check);
        StopRankAndControls(check);
        StopNoRoomAndWaiting(check);
        DangerCloseUp(check);
    }

    /// <summary>A squad of <paramref name="n"/> standing round (1000, 1000): the leader idle, the rest following.</summary>
    static List<CharacterId> Standing(Rig rig, Squad squad, int n, string name)
    {
        var ids = new List<CharacterId>();
        for (int k = 0; k < n; k++)
            ids.Add(rig.Add(squad, $"{name}{k}", new Vector3(1000 + 12 * (k % 4), 300, 1000 - 12 * (k / 4)), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow));
        return ids;
    }

    static string Shape(Rig rig, Squad squad) => rig.Formation.PublishedCopy.TryGetValue(squad.Id, out var p) ? p.Shape : "-";

    /// <summary>
    /// Travellers standing gather in circles: not before 10 s, then each walker reaches the world place the stop laid (one layout, though their
    /// headings differ), turns to its circle's centre and stays turned: sampled every tick for 10 s, nobody drifts off its look point and the step
    /// never has to turn anyone twice (the game does not turn them back). Walking off brings the walking shape back.
    /// </summary>
    static void StopCircles(Action<bool, string> check)
    {
        var rig = new Rig();
        var squad = rig.Squad(TravellerFaction);
        var ids = Standing(rig, squad, 8, "T");
        rig.World.RunTicks(240);
        check(!Shape(rig, squad).StartsWith("Stop-"), $"world stop: not gathered after 8 s of standing ({Shape(rig, squad)})");
        rig.World.RunTicks(210);
        string shape = Shape(rig, squad);
        check(shape == "Stop-Circles", $"world stop: travellers standing 15 s gather in circles ({shape}; {rig.Formation.StatusText})");

        // Different headings: turn half the walkers' FollowHeading by 90 degrees; each is sent its place turned back by its own heading, so the
        // places in the world stay where the stop laid them.
        rig.Step.Due.Enqueue(w =>
        {
            for (int k = 1; k < ids.Count; k += 2) w.Characters.Cold(ids[k].Slot)!.FollowHeading = new Vector2(0, 1);
        });
        rig.World.RunTicks(450);
        var plan = rig.Formation.StatesNow.TryGetValue(squad.Id, out var gs) ? gs.Stop : null;
        var lead = rig.World.Characters.Previous[ids[0].Slot].Position;
        float worst = 0;
        if (plan is not null)
            for (int k = 0; k < plan.Ids.Length; k++)
            {
                var want = new Vector2(lead.X, lead.Z) + Formation.ToWorld(plan.Places[k], plan.Heading);
                var p = rig.World.Characters.Previous[plan.Ids[k].Slot].Position;
                worst = MathF.Max(worst, Vector2.Distance(want, new Vector2(p.X, p.Z)));
            }
        check(plan is not null && worst <= 3, $"world stop: with headings 90 degrees apart every walker stands within 3 of the one layout's place (worst {worst:0.0})");

        // Facing: sample every tick for 10 s.
        long turnsBefore = rig.Formation.Turns, reBefore = rig.Formation.ReTurns;
        int samples = 0, off = 0;
        for (int t = 0; t < 300 && plan is not null; t++)
        {
            rig.World.RunTicks(1);
            var head = rig.World.Characters.Previous[ids[0].Slot].Position;
            for (int k = 0; k < plan.Ids.Length; k++)
            {
                if (plan.Look[k] is not { } lookAt) continue;
                var me = rig.World.Characters.Previous[plan.Ids[k].Slot];
                var to = new Vector2(head.X, head.Z) + Formation.ToWorld(lookAt, plan.Heading) - new Vector2(me.Position.X, me.Position.Z);
                float yaw = MathF.Atan2(to.X, to.Y), d = MathF.Abs(MathF.IEEERemainder(yaw - me.Yaw, 2 * MathF.PI));
                samples++;
                if (d > 0.5236f) off++;
            }
        }
        check(samples > 0 && off == 0, $"world stop: every walker faces its circle's centre at every tick for 10 s ({off} of {samples} samples off by more than 30 degrees)");
        check(rig.Formation.Turns > 0 && rig.Formation.ReTurns == reBefore && rig.Formation.Turns == turnsBefore,
            $"world stop: the game keeps the turn (turns {rig.Formation.Turns}, re-turns {rig.Formation.ReTurns}, none in the last 10 s)");

        // Walking off: the walking shape comes back.
        rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, ids[0].Slot, new Vector2(1000, 3000), SpeedMode.Walk));
        rig.World.RunTicks(90);
        string after = Shape(rig, squad);
        check(!after.StartsWith("Stop-"), $"world stop: the leader walking off brings the walking shape back ({after})");

        // Control: the setting off, no gathering.
        var saved = Options.Current;
        Options.Current = saved with { Gather = false };
        try
        {
            var off2 = new Rig();
            var sq2 = off2.Squad(TravellerFaction);
            Standing(off2, sq2, 8, "U");
            off2.World.RunTicks(600);
            check(!Shape(off2, sq2).StartsWith("Stop-") && off2.Formation.Turns == 0,
                $"world stop control: with Gather off the group keeps its walking shape and nobody is turned ({Shape(off2, sq2)})");
        }
        finally { Options.Current = saved; }
    }

    /// <summary>Soldiers stand in a rank facing their leader's way (the way it walked in), and are turned back to it; one member leaving or joining;
    /// an alert over a stop.</summary>
    static void StopRankAndControls(Action<bool, string> check)
    {
        var rig = new Rig();
        var squad = rig.Squad(NpcFaction);
        var ids = Standing(rig, squad, 6, "S");
        rig.World.RunTicks(30);
        rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, ids[0].Slot, new Vector2(1300, 1000), SpeedMode.Walk));   // walk east, then stop
        rig.World.RunTicks(30 * 40);
        string shape = Shape(rig, squad);
        var plan = rig.Formation.StatesNow.TryGetValue(squad.Id, out var gs) ? gs.Stop : null;
        check(shape == "Stop-Rank" && plan is not null && Vector2.Dot(plan.Heading, new Vector2(1, 0)) > 0.95f,
            $"world stop: soldiers that walked east and stopped stand in a rank laid along their way ({shape}, way {plan?.Heading.ToString() ?? "-"})");
        int facing = 0, counted = 0;
        if (plan is not null)
            for (int k = 0; k < plan.Ids.Length; k++)
            {
                float yaw = rig.World.Characters.Previous[plan.Ids[k].Slot].Yaw;
                counted++;
                if (MathF.Abs(MathF.IEEERemainder(yaw - MathF.Atan2(1, 0), 2 * MathF.PI)) < 0.5236f) facing++;
            }
        check(counted == 5 && facing == 5, $"world stop: all {counted} soldiers face east, their leader's way ({facing})");

        // The control: turned to face west, they are turned back to their leader's way (the step turns them; they did not just keep their walk).
        if (plan is not null)
        {
            rig.Step.Due.Enqueue(w => { foreach (var id in plan.Ids) w.Characters.Next[id.Slot].Yaw = MathF.Atan2(-1, 0); });
            rig.World.RunTicks(2);
            int west = plan.Ids.Count(id => MathF.Abs(MathF.IEEERemainder(rig.World.Characters.Previous[id.Slot].Yaw - MathF.Atan2(-1, 0), 2 * MathF.PI)) < 0.1f);
            rig.World.RunTicks(60);
            int back = plan.Ids.Count(id => MathF.Abs(MathF.IEEERemainder(rig.World.Characters.Previous[id.Slot].Yaw - MathF.Atan2(1, 0), 2 * MathF.PI)) < 0.5236f);
            check(west == 5 && back == 5, $"world stop: soldiers turned to face west are turned back east within 2 s ({west} west, then {back} east)");
        }

        // Someone leaves mid-stop: the others keep the same layout and places; someone joining makes a new one.
        var travellers = new Rig();
        var tsq = travellers.Squad(TravellerFaction);
        var tids = Standing(travellers, tsq, 8, "L");
        travellers.World.RunTicks(480);
        var first = travellers.Formation.StatesNow[tsq.Id].Stop;
        travellers.Step.Due.Enqueue(w => w.Characters.Next[tids[3].Slot].Task = (byte)CharacterTask.Idle);
        travellers.World.RunTicks(90);
        var after = travellers.Formation.StatesNow[tsq.Id].Stop;
        bool kept = first is not null && after is not null && after.Serial == first.Serial && after.Ids.Length == 6
                    && after.Ids.All(id => after.Places[Array.IndexOf(after.Ids, id)] == first.Places[Array.IndexOf(first.Ids, id)]);
        check(kept && travellers.Formation.StopStarts == 1, $"world stop: one leaving keeps the others' layout and places (stops {travellers.Formation.StopStarts})");
        travellers.Step.Due.Enqueue(w => w.Characters.Next[tids[3].Slot].Task = (byte)CharacterTask.Follow);
        travellers.World.RunTicks(90);
        var rejoined = travellers.Formation.StatesNow[tsq.Id].Stop;
        check(rejoined is not null && rejoined.Serial != first?.Serial && rejoined.Ids.Length == 7 && rejoined.Heading == first?.Heading
              && travellers.Formation.StopStarts == 1 && travellers.Formation.StopJoins == 1,
            $"world stop: one joining lays it again the same way round, counted as a join (stops {travellers.Formation.StopStarts}, joins {travellers.Formation.StopJoins})");

        // Live round 5: town guards at a post often drop to one walker for a moment. The stop (and an alert) must outlast that; a long absence,
        // or the leader standing somewhere else, starts over.
        foreach (int gapTicks in new[] { 90, 450 })
        {
            var gapWatch = new FakeThreats();
            var gap = new Rig(null, gapWatch);
            var gsq = gap.Squad(TravellerFaction);
            var gids = Standing(gap, gsq, 6, "G");
            gap.World.RunTicks(480);
            var stop0 = gap.Formation.StatesNow[gsq.Id].Stop;
            gap.Step.Due.Enqueue(w => { for (int k = 1; k < gids.Count; k++) w.Characters.Next[gids[k].Slot].Task = (byte)CharacterTask.Idle; });
            gap.World.RunTicks(gapTicks);
            gap.Step.Due.Enqueue(w => { for (int k = 1; k < gids.Count; k++) w.Characters.Next[gids[k].Slot].Task = (byte)CharacterTask.Follow; });
            gap.World.RunTicks(90);
            var stop1 = gap.Formation.StatesNow.TryGetValue(gsq.Id, out var st1) ? st1.Stop : null;
            if (gapTicks == 90)
                check(stop0 is not null && stop1 is not null && stop1.Serial == stop0.Serial && gap.Formation.StopStarts == 1 && Shape(gap, gsq) == "Stop-Circles",
                    $"world stop: 3 s with one walker keeps the stop (stops {gap.Formation.StopStarts}, {Shape(gap, gsq)})");
            else
                check(stop0 is not null && stop1 is null && Shape(gap, gsq) != "Stop-Circles",
                    $"world stop control: 15 s with one walker forgets it, and it must stand 12 s again ({Shape(gap, gsq)})");
        }

        var alertGap = new FakeThreats();
        var ag = new Rig(null, alertGap);
        var agsq = ag.Squad(TravellerFaction);
        var agids = Standing(ag, agsq, 6, "H");
        ag.World.RunTicks(60);
        alertGap.Enemies.Add(new Vector2(1000, 1200));
        ag.World.RunTicks(30);
        long alertsBefore = ag.Formation.AlertStarts;
        ag.Step.Due.Enqueue(w => { for (int k = 1; k < agids.Count; k++) w.Characters.Next[agids[k].Slot].Task = (byte)CharacterTask.Idle; });
        ag.World.RunTicks(90);
        ag.Step.Due.Enqueue(w => { for (int k = 1; k < agids.Count; k++) w.Characters.Next[agids[k].Slot].Task = (byte)CharacterTask.Follow; });
        ag.World.RunTicks(90);
        check(alertsBefore == 1 && ag.Formation.AlertStarts == 1 && Shape(ag, agsq).StartsWith("Alert-"),
            $"world danger: 3 s with one walker does not start the alert again ({alertsBefore} then {ag.Formation.AlertStarts}, {Shape(ag, agsq)})");

        var moved = new Rig();
        var msq = moved.Squad(TravellerFaction);
        var mids = Standing(moved, msq, 6, "M");
        moved.World.RunTicks(480);
        moved.Step.Due.Enqueue(w =>
        {
            for (int k = 1; k < mids.Count; k++) w.Characters.Next[mids[k].Slot].Task = (byte)CharacterTask.Idle;
            w.Characters.Next[mids[0].Slot].Position += new Vector3(20, 0, 0);
        });
        moved.World.RunTicks(60);
        moved.Step.Due.Enqueue(w => { for (int k = 1; k < mids.Count; k++) w.Characters.Next[mids[k].Slot].Task = (byte)CharacterTask.Follow; });
        moved.World.RunTicks(90);
        string movedShape = Shape(moved, msq);
        moved.World.RunTicks(360);
        check(movedShape != "Stop-Circles" && Shape(moved, msq) == "Stop-Circles" && moved.Formation.StopStarts == 2,
            $"world stop: a leader that moved 20 while the walkers were away makes a new stop only after standing 12 s there ({movedShape}, then {Shape(moved, msq)}, stops {moved.Formation.StopStarts})");

        // An enemy near a stopped group: it closes up (the alert wins over the stop), then gathers again once calm.
        var watch = new FakeThreats();
        var alertRig = new Rig(null, watch);
        var asq = alertRig.Squad(TravellerFaction);
        Standing(alertRig, asq, 6, "A");
        alertRig.World.RunTicks(480);
        string before = Shape(alertRig, asq);
        watch.Enemies.Add(new Vector2(1000, 1200));
        alertRig.World.RunTicks(60);
        string during = Shape(alertRig, asq);
        watch.Enemies.Clear();
        alertRig.World.RunTicks(30 * 12);
        string calm = Shape(alertRig, asq);
        check(before == "Stop-Circles" && during.StartsWith("Alert-") && calm == "Stop-Circles",
            $"world stop: an enemy near a gathered group closes it up, and it gathers again once calm ({before} -> {during} -> {calm})");
    }

    /// <summary>A stop beside a wall keeps the walking shape (no room); a leader that stands with a path (waiting, not arrived) does not gather.</summary>
    static void StopNoRoomAndWaiting(Action<bool, string> check)
    {
        // Four standing in a line at z 1000 with a wall from z 990 south: their circle (centre 8.5 behind the leader, the far side 17 behind) would
        // stand in it.
        var walled = new Rig(new FuncWalk((x, z) => z > 990));
        var sq = walled.Squad(TravellerFaction);
        Standing(walled, sq, 4, "W");
        walled.World.RunTicks(600);
        check(!Shape(walled, sq).StartsWith("Stop-") && walled.Formation.StopNoRoom == 1,
            $"world stop: beside a wall the circles do not fit and the walking shape stays ({Shape(walled, sq)}, no room {walled.Formation.StopNoRoom})");

        // A leader that cannot move (top speed 0) with a path: it stands, but it has not arrived.
        var rig = new Rig();
        var squad = rig.Squad(TravellerFaction);
        var ids = Standing(rig, squad, 6, "P");
        rig.Step.Due.Enqueue(w => { w.Characters.Next[ids[0].Slot].MaxSpeed = 0; MovementSystem.GoTo(w.Characters, ids[0].Slot, new Vector2(1000, 3000), SpeedMode.Walk); });
        rig.World.RunTicks(600);
        var flags = (MoveFlags)rig.World.Characters.Previous[ids[0].Slot].Flags;
        check((flags & MoveFlags.AnyPath) != 0 && !Shape(rig, squad).StartsWith("Stop-"),
            $"world stop: a leader standing with a path (waiting, flags {flags}) does not make the group gather ({Shape(rig, squad)})");
    }

    /// <summary>
    /// Idea 6 with a stand-in for the game's senses: travellers walking close up when an enemy is within 30 m (their walkers nearer the leader
    /// than in the same walk without one), not for one 35 m away, stay closed while it is within 40 m, and open up 10 s after it is gone; the
    /// leader may warn once per alert. Soldiers form a block. With the setting off, nothing.
    /// </summary>
    static void DangerCloseUp(Action<bool, string> check)
    {
        (string Shape, float Spread, Rig Rig, Squad Squad, FakeThreats Threats) Walk(int faction, Vector2? enemyOffset, bool closeUp = true)
        {
            var saved = Options.Current;
            Options.Current = saved with { CloseUp = closeUp, Living = false };
            try
            {
                var threats = new FakeThreats();
                var rig = new Rig(null, threats);
                var squad = rig.Squad(faction);
                var ids = Standing(rig, squad, 9, "D");
                rig.World.RunTicks(30);
                rig.Step.Due.Enqueue(w => MovementSystem.GoTo(w.Characters, ids[0].Slot, new Vector2(1000, 4000), SpeedMode.Walk));
                rig.World.RunTicks(150);
                if (enemyOffset is { } e)
                {
                    var p = rig.World.Characters.Previous[ids[0].Slot].Position;
                    threats.Enemies.Add(new Vector2(p.X, p.Z) + e + new Vector2(0, 15 * 6));   // where the leader will be in 6 s
                }
                rig.World.RunTicks(240);
                var lead = rig.World.Characters.Previous[ids[0].Slot].Position;
                float spread = ids.Skip(1).Average(id =>
                {
                    var p = rig.World.Characters.Previous[id.Slot].Position;
                    return Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(lead.X, lead.Z));
                });
                return (Shape(rig, squad), spread, rig, squad, threats);
            }
            finally { Options.Current = saved; }
        }

        var calm = Walk(TravellerFaction, null);
        var near = Walk(TravellerFaction, new Vector2(200, 0));
        var far = Walk(TravellerFaction, new Vector2(350, 0));
        check(near.Shape.StartsWith("Alert-") && near.Spread < 0.85f * calm.Spread,
            $"world danger: travellers with an enemy 20 m off close up ({near.Shape}: walkers {near.Spread:0.0} from the leader, {calm.Spread:0.0} without)");
        check(!far.Shape.StartsWith("Alert-") && far.Rig.Formation.AlertStarts == 0, $"world danger: an enemy 35 m off does not ({far.Shape})");
        var off = Walk(TravellerFaction, new Vector2(200, 0), closeUp: false);
        check(!off.Shape.StartsWith("Alert-") && off.Rig.Formation.AlertStarts == 0, $"world danger control: with Close up off nothing changes ({off.Shape})");
        var soldiers = Walk(NpcFaction, new Vector2(200, 0));
        check(soldiers.Shape == "Alert-Square", $"world danger: soldiers form a block ({soldiers.Shape})");

        // The alert ends 10 s after the enemy is gone, not before; one warning at most, from the alert lines.
        var saved = Options.Current;
        Options.Current = saved with { Living = false };
        try
        {
            var (rig, squad, threats) = (near.Rig, near.Squad, near.Threats);
            FormationStep.Current = rig.Formation;   // each rig made a step; TalkStep reads the current one
            threats.Enemies.Clear();
            rig.World.RunTicks(150);
            bool still = Shape(rig, squad).StartsWith("Alert-");
            rig.World.RunTicks(240);
            bool over = !Shape(rig, squad).StartsWith("Alert-");
            check(still && over, $"world danger: the group stays closed 5 s after the enemy is gone and opens up within 13 s ({Shape(rig, squad)})");
            var said = rig.Speech.Chains.SelectMany(c => c.Turns.Select(t => t.Text)).ToList();
            var alertLines = Lines.Alert(GroupKind.Travellers);
            int warnings = said.Count(alertLines.Contains);
            check(warnings <= 1 && rig.Talk.Alerts == warnings, $"world danger: at most one warning per alert ({warnings}: {string.Join(" / ", said)})");
        }
        finally { Options.Current = saved; }

        // Six groups standing apart, each with an enemy near: leaders warn (each at most once), from the alert lines.
        var threats6 = new FakeThreats();
        var many = new Rig(null, threats6);
        var squads = new List<Squad>();
        for (int g = 0; g < 6; g++)
        {
            var s = many.Squad(TravellerFaction);
            squads.Add(s);
            for (int k = 0; k < 4; k++)
                many.Add(s, $"M{g}-{k}", new Vector3(1000 + 1000 * g + 12 * k, 300, 1000), task: k == 0 ? CharacterTask.Idle : CharacterTask.Follow);
        }
        many.World.RunTicks(60);
        for (int g = 0; g < 6; g++) threats6.Enemies.Add(new Vector2(1000 + 1000 * g, 1150));
        many.World.RunTicks(150);
        var lines = many.Speech.Chains.SelectMany(c => c.Turns).Where(t => Lines.Alert(GroupKind.Travellers).Contains(t.Text)).ToList();
        int speakers = lines.Select(t => t.Speaker).Distinct().Count();
        check(many.Formation.AlertStarts == 6 && lines.Count >= 1 && speakers == lines.Count,
            $"world danger: of 6 groups put on alert, {lines.Count} leaders warn, each once ({string.Join(" / ", lines.Select(t => t.Text))})");
    }
}
