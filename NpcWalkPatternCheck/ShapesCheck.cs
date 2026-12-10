using System.Numerics;
using NpcWalkPattern.Pure;

/// <summary>1.4.0 pure checks: idea 12's standing layouts and idea 6's alert choices.</summary>
static class ShapesCheck
{
    public static void Unit(Action<bool, string> check)
    {
        StopLayouts(check);
        AlertChoices(check);
    }

    static Member[] Group(int people, int animals, int slaves, float radius = 4) =>
        [.. Enumerable.Repeat(new Member(radius, false, false), people), .. Enumerable.Repeat(new Member(8, true, false), animals),
         .. Enumerable.Repeat(new Member(radius, false, true), slaves)];

    static void StopLayouts(Action<bool, string> check)
    {
        const float leader = 4, spacing = 1f;
        float gap = Shapes.GapFor(spacing);
        int layouts = 0, apartBad = 0, lookBad = 0;
        string firstBad = "";
        foreach (var kind in new[] { GroupKind.Travellers, GroupKind.Bandits, GroupKind.Soldiers, GroupKind.Caravan })
        foreach (int people in new[] { 1, 2, 3, 5, 6, 7, 11, 15, 19 })
        foreach (int animals in new[] { 0, 1, 2, 5 })
        foreach (int slaves in new[] { 0, 2 })
        {
            var members = Group(people, animals, slaves);
            var a = Stops.Layout(kind, members, leader, spacing);
            var b = Stops.Layout(kind, members, leader, spacing);
            layouts++;
            bool same = a.Places.SequenceEqual(b.Places) && a.Name == b.Name;
            // Bodies apart: every two (the leader at (0, 0) included) at least their radii plus 0.9 x the gap.
            var bodies = members.Select((m, i) => (At: a.Places[i], m.Radius)).Append((At: Vector2.Zero, Radius: leader)).ToList();
            for (int i = 0; i < bodies.Count; i++)
            for (int j = i + 1; j < bodies.Count; j++)
            {
                float need = bodies[i].Radius + bodies[j].Radius + 0.9f * gap, d = Vector2.Distance(bodies[i].At, bodies[j].At);
                if (!(d >= need) || !same)
                {
                    apartBad++;
                    if (firstBad.Length == 0) firstBad = $"{kind} {people}p {animals}a {slaves}s {a.Name}: {i}-{j} {d:0.0} < {need:0.0}{(same ? "" : " (not the same twice)")}";
                }
            }
            for (int i = 0; i < members.Length; i++)
            {
                bool turned = a.Look[i] is not null;
                bool shouldTurn = !members[i].Animal && !members[i].Slave;
                if (turned != shouldTurn) lookBad++;
            }
        }
        check(apartBad == 0, $"stops: {layouts} layouts (4 kinds, 1-19 people, animals, slaves) keep every two bodies apart and come out the same twice {firstBad}");
        check(lookBad == 0, $"stops: people are turned, animals and slaves are not ({lookBad} wrong)");

        // Travellers: circles of at most 6, each person on its circle round the point it looks at, the leader at the front of the first.
        var t = Stops.Layout(GroupKind.Travellers, Group(11, 0, 0), leader, spacing);
        var centres = t.Look.Where(l => l is not null).Select(l => l!.Value).Distinct().ToList();
        bool circles = centres.Count == 2 && centres.All(c => t.Look.Count(l => l == c) <= Stops.CircleSize)
                       && Enumerable.Range(0, 11).GroupBy(i => t.Look[i]!.Value).All(g =>
                       {
                           var r = g.Select(i => Vector2.Distance(t.Places[i], g.Key)).ToList();
                           return r.Max() - r.Min() < 0.01f;
                       })
                       && centres.Any(c => MathF.Abs(c.Y) < 0.01f && c.X > 0);
        check(circles, $"stops: 12 travellers stand in 2 circles of at most 6, each person on its circle, the leader's circle behind it ({string.Join(" ", centres.Select(c => $"({c.X:0},{c.Y:0})"))})");
        check(t.Name == "Circles" && Stops.Layout(GroupKind.Bandits, Group(5, 0, 0), leader, spacing).Name == "LooseCircles", "stops: travellers circle, bandits circle looser");

        // Soldiers: a rank (or ranks of 7) behind the leader, all looking its way.
        var s = Stops.Layout(GroupKind.Soldiers, Group(9, 0, 0), leader, spacing);
        bool rank = s.Name == "Rank" && s.Places.Take(7).All(p => MathF.Abs(p.X - s.Places[0].X) < 0.01f) && s.Places.All(p => p.X > 0)
                    && Enumerable.Range(0, 9).All(i => s.Look[i]!.Value.X < s.Places[i].X - 50 && MathF.Abs(s.Look[i]!.Value.Y - s.Places[i].Y) < 0.01f);
        check(rank, $"stops: 10 soldiers stand in a rank of 7 and a rank behind, all looking forward ({string.Join(" ", s.Places.Select(p => $"({p.X:0},{p.Y:0})"))})");

        // Caravan: beasts in a block inside the ring of people, who look out.
        var c = Stops.Layout(GroupKind.Caravan, Group(6, 4, 0), leader, spacing);
        var beasts = Enumerable.Range(6, 4).Select(i => c.Places[i]).ToList();
        var mid = new Vector2(beasts.Average(p => p.X), beasts.Average(p => p.Y));
        float beastFar = beasts.Max(p => Vector2.Distance(p, mid)), peopleNear = Enumerable.Range(0, 6).Min(i => Vector2.Distance(c.Places[i], mid));
        bool outwards = Enumerable.Range(0, 6).All(i => Vector2.Dot(c.Look[i]!.Value - c.Places[i], c.Places[i] - mid) > 0);
        check(c.Name == "Parked" && peopleNear > beastFar && outwards,
            $"stops: a caravan parks its 4 beasts inside the ring of its 6 people, who look out (beasts within {beastFar:0}, people from {peopleNear:0})");
        check(Stops.Layout(GroupKind.Caravan, Group(4, 0, 0), leader, spacing).Name == "Circles", "stops: a caravan without beasts gathers in a circle");
    }

    static void AlertChoices(Action<bool, string> check)
    {
        check(Alerts.Shape(GroupKind.Soldiers, ShapeKind.Pairs, 1) == (ShapeKind.Square, 0.7f) && Alerts.Shape(GroupKind.Travellers, ShapeKind.Clusters, 1) == (ShapeKind.Clusters, 0.5f)
              && Alerts.Shape(GroupKind.Caravan, ShapeKind.CaravanColumn, 1) == (ShapeKind.CaravanColumn, 0.6f) && Alerts.Shape(GroupKind.Herd, ShapeKind.LooseCrowd, 1) is null,
            "alerts: soldiers a block, the others their own shape tighter, herds unchanged");
        long seen = -1;
        bool a = Alerts.Step(false, false, true, 0, ref seen);             // only within the keep range, not on alert yet: stays calm
        bool b = Alerts.Step(false, true, true, 30, ref seen);             // within 30 m: on
        bool c = Alerts.Step(true, false, true, 200, ref seen);            // within 40 m: kept, and the clock starts again
        bool d = Alerts.Step(true, false, false, 200 + 299, ref seen);     // 299 ticks with none: still on
        bool e = Alerts.Step(true, false, false, 200 + 300, ref seen);     // 300: calm
        check(!a && b && c && d && !e, $"alerts: on within 30 m, kept within 40 m, calm 10 s after the last ({a} {b} {c} {d} {e})");
    }
}
