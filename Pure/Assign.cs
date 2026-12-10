using System.Numerics;

namespace NpcWalkPattern.Pure;

/// <summary>
/// Idea 8 (2026-12-07): when a group's shape changes, each walker takes the new place nearest where it stands, so going from a square to single
/// file does not make people walk through each other. Idea 10: walking buddies end up side by side when that costs little.
/// </summary>
public static class Assign
{
    /// <summary>
    /// The layout's places handed out again: within each set of members that may swap (people, animals and slaves apart, bodies of about the same
    /// size), the handout with the least total squared walk from <paramref name="at"/> (each member's position in the shape's frame: X behind the
    /// leader, Y across). The same multiset of places comes back, only who stands where changes.
    /// </summary>
    public static Vector2[] Nearest(IReadOnlyList<Vector2> places, IReadOnlyList<Member> members, IReadOnlyList<Vector2> at)
    {
        var result = places.ToArray();
        foreach (var set in Sets(members))
        {
            if (set.Count < 2) continue;
            var cost = new double[set.Count, set.Count];
            for (int r = 0; r < set.Count; r++)
            for (int c = 0; c < set.Count; c++)
                cost[r, c] = Vector2.DistanceSquared(at[set[r]], places[set[c]]);
            var pick = Solve(cost);
            for (int r = 0; r < set.Count; r++) result[set[r]] = places[set[pick[r]]];
        }
        return result;
    }

    /// <summary>
    /// Moves walking buddies next to each other: for each pair (in order) that is not side by side, the buddy is swapped with whoever stands
    /// beside its partner when that adds at most two steps' worth of squared walk; a pair once side by side is not split again. Swaps stay within
    /// one swap set (<see cref="Sets"/>). Returns how many pairs end side by side.
    /// </summary>
    public static int KeepBuddies(Vector2[] places, IReadOnlyList<Member> members, IReadOnlyList<Vector2> at, IReadOnlyList<(int A, int B)> pairs,
        float step)
    {
        var setOf = new int[members.Count];
        int id = 0;
        foreach (var set in Sets(members)) { foreach (int i in set) setOf[i] = id; id++; }

        var fixedOnes = new bool[members.Count];
        float limit = 2 * step * step;
        int together = 0;
        foreach (var (a, b) in pairs)
        {
            if (Beside(places[a], places[b], step)) { fixedOnes[a] = fixedOnes[b] = true; together++; continue; }

            int bestMove = -1, bestOther = -1;
            float best = float.MaxValue;
            foreach (var (anchor, mover) in new[] { (a, b), (b, a) })
            {
                if (fixedOnes[mover]) continue;
                for (int c = 0; c < members.Count; c++)
                {
                    if (c == anchor || c == mover || fixedOnes[c] || setOf[c] != setOf[mover]) continue;
                    if (!Beside(places[c], places[anchor], step)) continue;
                    float extra = Vector2.DistanceSquared(at[mover], places[c]) + Vector2.DistanceSquared(at[c], places[mover])
                                  - Vector2.DistanceSquared(at[mover], places[mover]) - Vector2.DistanceSquared(at[c], places[c]);
                    if (extra < best) { best = extra; bestMove = mover; bestOther = c; }
                }
            }
            if (bestMove < 0 || best > limit) continue;

            (places[bestMove], places[bestOther]) = (places[bestOther], places[bestMove]);
            fixedOnes[a] = fixedOnes[b] = true;
            together++;
        }
        return together;
    }

    /// <summary>Side by side: in the same row (within 0.6 of a step front to back) and neighbours across (0.3 to 1.5 steps apart).</summary>
    public static bool Beside(Vector2 p, Vector2 q, float step)
    {
        float dx = MathF.Abs(p.X - q.X), dy = MathF.Abs(p.Y - q.Y);
        return dx <= 0.6f * step && dy >= 0.3f * step && dy <= 1.5f * step;
    }

    /// <summary>
    /// The sets of members that may swap places: same animal and slave flags and body radius rounded to the unit (a big body in a small body's
    /// place would overlap its neighbours). In the order of each set's first member.
    /// </summary>
    /// <summary>Bodies whose radii differ by less than this may swap places: a swap then loses at most this much room per contact, well under
    /// the 0.3 x gap a living shape keeps (gap 2 at spacing 50%). Rounding to whole units allowed nearly 1 (review of 1.3.0).</summary>
    public const float RadiusStep = 0.25f;

    public static List<List<int>> Sets(IReadOnlyList<Member> members)
    {
        var order = new List<(bool, bool, int)>();
        var sets = new Dictionary<(bool, bool, int), List<int>>();
        for (int i = 0; i < members.Count; i++)
        {
            var key = (members[i].Animal, members[i].Slave, (int)MathF.Floor(members[i].Radius / RadiusStep));
            if (!sets.TryGetValue(key, out var list)) { sets[key] = list = []; order.Add(key); }
            list.Add(i);
        }
        return order.Select(k => sets[k]).ToList();
    }

    /// <summary>
    /// The least-cost handout of an n x n cost table (rows to columns): the Hungarian method with potentials, O(n^3). Ties go the same way every
    /// time (fixed loop order).
    /// </summary>
    public static int[] Solve(double[,] cost)
    {
        int n = cost.GetLength(0);
        var u = new double[n + 1];
        var v = new double[n + 1];
        var p = new int[n + 1];
        var way = new int[n + 1];
        var minv = new double[n + 1];
        var used = new bool[n + 1];
        for (int i = 1; i <= n; i++)
        {
            p[0] = i;
            int j0 = 0;
            Array.Fill(minv, double.PositiveInfinity);
            Array.Fill(used, false);
            do
            {
                used[j0] = true;
                int i0 = p[j0], j1 = 0;
                double delta = double.PositiveInfinity;
                for (int j = 1; j <= n; j++)
                {
                    if (used[j]) continue;
                    double cur = cost[i0 - 1, j - 1] - u[i0] - v[j];
                    if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
                    if (minv[j] < delta) { delta = minv[j]; j1 = j; }
                }
                for (int j = 0; j <= n; j++)
                {
                    if (used[j]) { u[p[j]] += delta; v[j] -= delta; }
                    else minv[j] -= delta;
                }
                j0 = j1;
            } while (p[j0] != 0);
            do
            {
                int j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            } while (j0 != 0);
        }
        var answer = new int[n];
        for (int j = 1; j <= n; j++) answer[p[j] - 1] = j - 1;
        return answer;
    }
}

/// <summary>
/// Idea 10 (2026-12-07): walking buddies. Pairs of people in a group who walk side by side, from the people's own seeds (so the same two pair up
/// whatever order the squad lists them in); about one person in four walks without a buddy.
/// </summary>
public static class Buddies
{
    /// <summary>Share of people who keep no buddy.</summary>
    public const float Loners = 0.25f;

    /// <summary>
    /// Pairs (indices into <paramref name="members"/>) of people (not animals, not slaves): every two candidates get an affinity from their two
    /// seeds (order-free), and pairs are taken highest affinity first.
    /// </summary>
    public static List<(int A, int B)> Pairs(IReadOnlyList<ulong> seeds, IReadOnlyList<Member> members)
    {
        var people = Enumerable.Range(0, members.Count)
            .Where(i => !members[i].Animal && !members[i].Slave && Unit(Mix(seeds[i] ^ 0x4C6F6E6572UL)) >= Loners).ToList();
        var all = new List<(ulong Score, int A, int B)>();
        for (int x = 0; x < people.Count; x++)
        for (int y = x + 1; y < people.Count; y++)
        {
            int a = people[x], b = people[y];
            ulong lo = Math.Min(seeds[a], seeds[b]), hi = Math.Max(seeds[a], seeds[b]);
            all.Add((Mix(lo * 0x9E3779B97F4A7C15UL ^ hi), a, b));
        }
        all.Sort((p, q) => p.Score != q.Score ? q.Score.CompareTo(p.Score) : p.A != q.A ? p.A.CompareTo(q.A) : p.B.CompareTo(q.B));

        var taken = new HashSet<int>();
        var pairs = new List<(int, int)>();
        foreach (var (_, a, b) in all)
        {
            if (taken.Contains(a) || taken.Contains(b)) continue;
            taken.Add(a);
            taken.Add(b);
            pairs.Add((a, b));
        }
        return pairs;
    }

    internal static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    internal static float Unit(ulong z) => (z >> 40) / 16777216f;
}
