using System.Numerics;
using NpcWalkPattern.Pure;

/// <summary>
/// 1.3.0 (2026-12-07, Kenshi Modding/MeitouClient Notes/npc-formations/ideas-2026-12-07.md, the small ideas): the pure parts. Nearest places (8),
/// living shapes (9), buddies (10), the rank rule (3), the lines (14, 21) and gaits (17). Each check can fail: brute force, overlap and
/// determinism checks over every shape, size, spacing and several seeds.
/// </summary>
static class IdeasCheck
{
    static readonly ulong[] SeedList = [1, 12345, 0xDEADBEEF, 987654321987];

    public static void Unit(Action<bool, string> check)
    {
        Solve(check);
        Nearest(check);
        Buddy(check);
        LivingShapes(check);
        Gaits(check);
        RankAndLines(check);
    }

    /// <summary>The Hungarian solve gives the least total of every handout (brute force over all permutations up to 7).</summary>
    static void Solve(Action<bool, string> check)
    {
        var rng = new Rng(42);
        int bad = 0, cases = 0;
        for (int n = 1; n <= 7; n++)
        for (int c = 0; c < 60; c++)
        {
            var cost = new double[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) cost[i, j] = Math.Round(rng.Unit() * 100, c % 3 == 0 ? 0 : 3);   // ties too
            var pick = Assign.Solve(cost);
            double got = Enumerable.Range(0, n).Sum(i => cost[i, pick[i]]);
            bool perm = pick.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, n));
            double best = Permutations(n).Min(p => Enumerable.Range(0, n).Sum(i => cost[i, p[i]]));
            cases++;
            if (!perm || got > best + 1e-9) { if (bad++ < 5) check(false, $"assign: n={n} case {c}: got {got} best {best} perm {perm}"); }
        }
        check(bad == 0, $"assign: the Hungarian handout is the least total in {cases} random tables up to 7 x 7 (brute force), ties included");
    }

    static IEnumerable<int[]> Permutations(int n)
    {
        var a = Enumerable.Range(0, n).ToArray();
        IEnumerable<int[]> Rec(int k)
        {
            if (k == n) { yield return (int[])a.Clone(); yield break; }
            for (int i = k; i < n; i++)
            {
                (a[k], a[i]) = (a[i], a[k]);
                foreach (var p in Rec(k + 1)) yield return p;
                (a[k], a[i]) = (a[i], a[k]);
            }
        }
        return Rec(0);
    }

    static Member[] Mix(int n) => Enumerable.Range(0, n).Select(k => new Member(Radius: k % 7 == 6 ? 9 : 4, Animal: k % 7 == 6, Slave: k % 9 == 8)).ToArray();

    /// <summary>
    /// Reshapes (every shape to every other, 3 to 25 followers, standing on the old places): the new places are the layout's, each within its
    /// swap set, nobody overlaps, the total walk is never more than handing out in squad order, and paths cross less (idea 8's point).
    /// </summary>
    static void Nearest(Action<bool, string> check)
    {
        var kinds = Enum.GetValues<ShapeKind>();
        int cases = 0, worse = 0, badSet = 0, overlaps = 0, crossOrder = 0, crossNear = 0;
        foreach (int n in new[] { 3, 6, 10, 16, 25 })
        {
            var members = Mix(n);
            foreach (var from in kinds)
            foreach (var to in kinds)
            {
                if (from == to) continue;
                ulong seed = (ulong)(n * 131 + (int)from * 17 + (int)to);
                var old = Assign.Nearest(Shapes.Layout(from, members, 4, 1f, seed).Places, members, Shapes.Layout(from, members, 4, 1f, seed).Places);
                var layout = Shapes.Layout(to, members, 4, 1f, seed);
                var near = Assign.Nearest(layout.Places, members, old);
                cases++;
                double walkNear = near.Select((p, i) => Vector2.DistanceSquared(old[i], p)).Sum();
                double walkOrder = layout.Places.Select((p, i) => Vector2.DistanceSquared(old[i], p)).Sum();
                if (walkNear > walkOrder + 1e-3) worse++;
                foreach (var set in Assign.Sets(members))
                    if (!set.All(i => set.Any(j => layout.Places[j] == near[i])) || set.Select(i => near[i]).Distinct().Count() != set.Count) badSet++;
                for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (Vector2.Distance(near[i], near[j]) < members[i].Radius + members[j].Radius) overlaps++;
                crossOrder += Crossings(old, layout.Places);
                crossNear += Crossings(old, near);
            }
        }
        check(worse == 0, $"nearest: in {cases} reshapes the walk is never longer than handing out in squad order ({worse} longer)");
        check(badSet == 0, $"nearest: everyone gets one of its own swap set's places, each place once ({badSet} wrong)");
        check(overlaps == 0, $"nearest: nobody overlaps after a handout ({overlaps})");
        check(crossNear < crossOrder / 2, $"nearest: crossing paths {crossNear} vs {crossOrder} in squad order (at most half)");
    }

    /// <summary>Pairs of walks (old place to new place) that cross each other.</summary>
    static int Crossings(IReadOnlyList<Vector2> from, IReadOnlyList<Vector2> to)
    {
        int count = 0;
        for (int i = 0; i < from.Count; i++)
        for (int j = i + 1; j < from.Count; j++)
            if (Cross(from[i], to[i], from[j], to[j])) count++;
        return count;
    }

    static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float O(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        float o1 = O(a, b, c), o2 = O(a, b, d), o3 = O(c, d, a), o4 = O(c, d, b);
        return o1 * o2 < -1e-6f && o3 * o4 < -1e-6f;
    }

    /// <summary>Buddies: only people, each in one pair, the same pairs whatever order the squad lists them, about a quarter alone; and the buddy
    /// pass puts more pairs side by side without breaking the handout.</summary>
    static void Buddy(Action<bool, string> check)
    {
        var rng = new Rng(7);
        int orderBad = 0, shapeBad = 0, people = 0, paired = 0;
        for (int c = 0; c < 200; c++)
        {
            int n = 3 + c % 20;
            var members = Mix(n);
            var seeds = Enumerable.Range(0, n).Select(_ => rng.Next()).ToArray();
            var pairs = Buddies.Pairs(seeds, members);
            var flat = pairs.SelectMany(p => new[] { p.A, p.B }).ToList();
            if (flat.Distinct().Count() != flat.Count || flat.Any(i => members[i].Animal || members[i].Slave)) shapeBad++;
            people += members.Count(m => !m.Animal && !m.Slave);
            paired += flat.Count;

            // The same people listed in another order pair up the same way.
            var order = Enumerable.Range(0, n).Reverse().ToArray();
            var again = Buddies.Pairs(order.Select(i => seeds[i]).ToArray(), order.Select(i => members[i]).ToArray());
            var a = pairs.Select(p => (Math.Min(seeds[p.A], seeds[p.B]), Math.Max(seeds[p.A], seeds[p.B]))).OrderBy(x => x).ToList();
            var b = again.Select(p => (Math.Min(seeds[order[p.A]], seeds[order[p.B]]), Math.Max(seeds[order[p.A]], seeds[order[p.B]]))).OrderBy(x => x).ToList();
            if (!a.SequenceEqual(b)) orderBad++;
        }
        check(shapeBad == 0, "buddies: people only, nobody in two pairs");
        check(orderBad == 0, "buddies: the same pairs whatever order the squad lists its members");
        float alone = 1 - paired / (float)people;
        check(alone is > 0.2f and < 0.45f, $"buddies: {alone:P0} of people walk without a buddy (a quarter by design, plus odd ones out)");

        // The pass: starting from a scatter, more buddies side by side, the handout still the layout's places within swap sets.
        int before = 0, after = 0, total = 0, broken = 0;
        foreach (var kind in new[] { ShapeKind.Pairs, ShapeKind.Square, ShapeKind.ColumnOfThree, ShapeKind.Wedge, ShapeKind.Clusters, ShapeKind.LooseCrowd })
        foreach (int n in new[] { 4, 7, 11, 16, 22 })
        foreach (ulong seed in SeedList)
        {
            var members = Mix(n);
            var r = new Rng(seed);
            var seeds = Enumerable.Range(0, n).Select(_ => r.Next()).ToArray();
            var layout = Shapes.Layout(kind, members, 4, 1f, seed);
            var at = Enumerable.Range(0, n).Select(_ => new Vector2(r.Range(0, 60), r.Range(-30, 30))).ToArray();
            var places = Assign.Nearest(layout.Places, members, at);
            var pairs = Buddies.Pairs(seeds, members);
            float step = Shapes.StepFor(members, 4, 1f);
            before += pairs.Count(p => Assign.Beside(places[p.A], places[p.B], step));
            int together = Assign.KeepBuddies(places, members, at, pairs, step);
            after += pairs.Count(p => Assign.Beside(places[p.A], places[p.B], step));
            total += pairs.Count;
            if (together != pairs.Count(p => Assign.Beside(places[p.A], places[p.B], step))) broken++;
            foreach (var set in Assign.Sets(members))
                if (!set.All(i => set.Any(j => layout.Places[j] == places[i])) || set.Select(i => places[i]).Distinct().Count() != set.Count) broken++;
        }
        check(broken == 0, "buddies: the pass keeps every place the layout's, within swap sets, and counts the pairs side by side right");
        check(after > before, $"buddies: side by side {before} of {total} before the pass, {after} after");
    }

    /// <summary>
    /// Living shapes: over 20 s at every shape, size and spacing, nobody comes within 0.25 x the gap of a neighbour or the leader (by design 0.3),
    /// nobody drifts further than the reach from its stretched place, places do move, and the same tick gives the same places.
    /// </summary>
    static void LivingShapes(Action<bool, string> check)
    {
        int tooClose = 0, tooFar = 0, frozen = 0, unsteady = 0, groups = 0;
        foreach (var kind in Enum.GetValues<ShapeKind>())
        foreach (int n in new[] { 2, 3, 6, 11, 20, 40 })
        foreach (float spacing in new[] { 0.5f, 1f, 1.5f })
        foreach (ulong seed in SeedList)
        {
            var members = Mix(n);
            var layout = Shapes.Layout(kind, members, 4, spacing, seed);
            var seeds = Enumerable.Range(0, n).Select(k => seed * 31 + (ulong)k).ToArray();
            float gap = Shapes.GapFor(spacing);
            float moved = 0;
            Vector2[]? first = null;
            groups++;
            for (long tick = 0; tick <= 600; tick += 23)
            {
                var p = Living.At(layout.Places, seeds, seed, gap, tick);
                if (!p.SequenceEqual(Living.At(layout.Places, seeds, seed, gap, tick))) unsteady++;
                first ??= p;
                moved = MathF.Max(moved, p.Zip(first, (x, y) => Vector2.Distance(x, y)).Max());
                for (int i = 0; i < n; i++)
                {
                    if (p[i].Length() < members[i].Radius + 4 + 0.25f * gap) tooClose++;
                    for (int j = i + 1; j < n; j++)
                        if (Vector2.Distance(p[i], p[j]) < members[i].Radius + members[j].Radius + 0.25f * gap) tooClose++;
                }
            }
            for (long tick = 0; tick <= 600; tick += 23)
            {
                // Drift: the place minus the layout stretched at most the full stretch can be no more than the reach plus the stretch itself.
                var p = Living.At(layout.Places, seeds, seed, gap, tick);
                for (int i = 0; i < n; i++)
                {
                    var b = layout.Places[i];
                    float allowed = Living.Sway * gap + MathF.Abs(b.X) * Living.Along + MathF.Abs(b.Y) * Living.Across + 1e-3f;
                    if (Vector2.Distance(p[i], b) > allowed) tooFar++;
                }
            }
            if (moved < 0.5f) frozen++;
        }
        check(tooClose == 0, $"living: in {groups} groups over 20 s nobody comes within 0.25 x the gap of another walker or the leader ({tooClose})");
        check(tooFar == 0, $"living: nobody drifts further than the sway plus the stretch ({tooFar})");
        check(frozen == 0, $"living: every group's places move over 20 s ({frozen} frozen)");
        check(unsteady == 0, "living: the same tick gives the same places");

        bool waveOk = Wave.Up(0) == 0 && MathF.Abs(Wave.Up(0.5) - 1) < 1e-6f && MathF.Abs(Wave.Up(0.25) - Wave.Up(1.25)) < 1e-6f
                      && Enumerable.Range(0, 1000).All(k => Wave.Up(k / 997.0) is >= 0 and <= 1)
                      && Enumerable.Range(0, 999).All(k => MathF.Abs(Wave.Up((k + 1) / 1000.0) - Wave.Up(k / 1000.0)) < 0.01f);
        check(waveOk, "living: the wave runs 0 to 1 and back, smoothly, once per period");
    }

    /// <summary>Gaits: 88% to 100% of the game's walk, spread out, the same for the same walker, never touching a run, strolls about 3 s every
    /// 4 to 8 minutes and only for those who may.</summary>
    static void Gaits(Action<bool, string> check)
    {
        var paces = Enumerable.Range(1, 10000).Select(k => Gait.Pace((ulong)k * 0x9E3779B97F4A7C15UL)).ToArray();
        check(paces.All(p => p is >= Gait.Slowest and <= 1f), $"gait: every pace between {Gait.Slowest:P0} and 100% ({paces.Min():0.000} to {paces.Max():0.000})");
        float mean = paces.Average();
        check(mean is > 0.92f and < 0.96f, $"gait: paces spread out (mean {mean:0.000}, a tenth under 0.90: {paces.Count(p => p < 0.9f) / 10000f:P0})");
        ulong w1 = Gait.WalkerSeed("rec-1", "Dust Bandit", 12.4f, 8.9f, 15.1f, 1f), w2 = Gait.WalkerSeed("rec-1", "Dust Bandit", 14.2f, 8.9f, 15.1f, 1f);
        check(w1 == Gait.WalkerSeed("rec-1", "Dust Bandit", 12.9f, 8.1f, 15.9f, 1f), "gait: the same walker (same whole stat levels) keeps its seed");
        check(w1 != w2, "gait: two NPCs with the same generic name but other stats get other seeds");
        check(Gait.Apply(40, 15, 0.9f, true, 9000, 0, 30) == 40, "gait: a run (40 against a walk of 15) is never touched");
        check(MathF.Abs(Gait.Apply(15, 15, 0.9f, false, 9000, 0, 30) - 13.5f) < 1e-4f, "gait: a walk of 15 at pace 0.9 is 13.5");
        check(Gait.Apply(9, 15, 0.9f, false, 9000, 0, 30) == 9 * 0.9f, "gait: a held leader (9) is slowed by its pace too");
        check(Gait.Apply(15, 0, 0.9f, true, 9000, 0, 30) == 15, "gait: no walking speed known, no change");

        int strolls = 0, mayNot = 0;
        var (period, phase) = Gait.Strolls(77);
        for (long t = 0; t < 200_000; t++)
        {
            if (Gait.Strolling(period, phase, t)) strolls++;
            if (Gait.Apply(15, 15, 1, false, period, phase, t) != 15) mayNot++;
        }
        float share = strolls / 200_000f, expected = Gait.StrollTicks / (float)period;
        check(period is >= Gait.ShortestWait and <= Gait.LongestWait && MathF.Abs(share - expected) < 0.002f,
            $"gait: strolls every {period / 30 / 60.0:0.0} min for 3 s ({share:P2} of the time, expected {expected:P2})");
        check(mayNot == 0, "gait: someone who may not stroll never does");
        var stroll = Enumerable.Range(0, 20000).First(t => Gait.Strolling(period, phase, t));
        check(MathF.Abs(Gait.Apply(15, 15, 1, true, period, phase, stroll) - 15 * Gait.Stroll) < 1e-4f, "gait: a stroll is 15% of the walk");
    }

    static void RankAndLines(Action<bool, string> check)
    {
        check(Rank.Of(2, slave: true, leadsSoldiers: true) == 0, "rank: a slave is 0 whatever its faction");
        check(Rank.Of(4, false, false) == 1 && Rank.Of(0, false, false) == 1 && Rank.Of(6, false, false) == 1, "rank: civilians, no type and slave factions 1");
        check(Rank.Of(3, false, false) == 2 && Rank.Of(8, false, false) == 2 && Rank.Of(9, false, false) == 2, "rank: traders, bandits, adventurers 2");
        check(Rank.Of(2, false, false) == 3 && Rank.Of(1, false, false) == 3 && Rank.Of(7, false, false) == 3, "rank: military, law, slavers 3");
        check(Rank.Of(2, false, true) == 4 && Rank.Of(8, false, true) == 2, "rank: leading soldiers adds one; leading bandits does not");

        bool all = true;
        foreach (var kind in Enum.GetValues<GroupKind>())
            all &= Lines.KeepUp(kind).Length > 0 && Lines.Halt(kind).Length > 0 && Lines.MoveOff(kind).Length > 0;
        foreach (var standing in Enum.GetValues<Standing>())
        foreach (bool deferential in new[] { false, true })
        {
            var (first, answer) = Lines.Greeting(standing, deferential);
            all &= first.Length > 0 && answer.Length > 0 && first.Concat(answer).All(l => l.Length is > 1 and < 40);
        }
        check(all && Lines.Coming.Length > 0, "lines: every kind and meeting has short lines");
        var picks = Enumerable.Range(0, 1000).Select(k => Lines.Pick(Lines.Coming, (ulong)k)).ToArray();
        check(picks.Distinct().Count() == Lines.Coming.Length && Lines.Pick(Lines.Coming, 5) == Lines.Pick(Lines.Coming, 5),
            "lines: picks use every line and repeat for the same hash");
    }
}
