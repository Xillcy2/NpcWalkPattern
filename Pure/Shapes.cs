using System.Numerics;
using Meitou.Simulation.Movement.Formations;

namespace NpcWalkPattern.Pure;

/// <summary>
/// The shapes. <see cref="TwoAbreast"/> and <see cref="File"/> are the squeeze's (narrow places): two wide and one wide whatever the group's size.
/// </summary>
public enum ShapeKind { Pairs, ColumnOfThree, Square, Wedge, Clusters, LooseCrowd, CaravanColumn, File, TwoAbreast }

/// <param name="Places">One per follower, in the input order. X behind the leader, Y across, world units.</param>
/// <param name="DesignedRatio">Length over width of the laid-out places with the leader (Geometry.BoxRatio).</param>
public readonly record struct Layout(Vector2[] Places, float DesignedRatio);

/// <summary>
/// Followers → places round the leader, laid as the engine lays a player squad on the march (<see cref="FollowSlots"/>): compact, bodies
/// <see cref="FollowSlots.Gap"/> apart (times <c>spacing</c>), the leader in the middle of the front row. People take the shape; animals, then
/// slaves, walk behind in rows of two (a caravan puts its animals in a column of two with people on its flanks).
/// <para>
/// Version 2 (2026-12-07). Version 1 hung every follower in rows BEHIND the leader with a gap of 10 (the faction MILITARY layout's standing step),
/// loose shapes 1.4 to 1.5 steps apart, and pairs two wide at any size. Walked by the game's own movement (check mode "walk") its groups trailed up
/// to 2.7 times as far as the game's own RANDOM layout and pairs of 15 were 5 times as long as wide; live at The Hub following groups were 70%
/// longer (npc-formations/m3/report-after.md). Now no shape trails further than RANDOM, and none (bar the squeeze's two abreast and single file)
/// is more than about twice as long as wide: a column widens once it would be more than one row deeper than wide. Orderly shapes (pairs,
/// columns, square, wedge, caravan) are led from the front, as a squad marches; the crowd shapes (clusters, loose crowd) gather round their
/// leader, as the game's own RANDOM layout does.
/// </para>
/// </summary>
public static class Shapes
{
    /// <summary>The least gap kept between two bodies, whatever the spacing (they never touch).</summary>
    const float MinGap = 1;

    /// <summary>The gap between two bodies at <paramref name="spacing"/> (never under <see cref="MinGap"/>).</summary>
    public static float GapFor(float spacing) => MathF.Max(MinGap, FollowSlots.Gap * spacing);

    /// <summary>The centre-to-centre step of two people side by side: two of the largest person's (or the leader's) radius plus the gap.</summary>
    public static float StepFor(IReadOnlyList<Member> members, float leaderRadius, float spacing) =>
        2 * MathF.Max(leaderRadius, members.Where(m => !m.Animal && !m.Slave).Select(m => m.Radius).DefaultIfEmpty(0).Max()) + GapFor(spacing);

    public static Layout Layout(ShapeKind kind, IReadOnlyList<Member> members, float leaderRadius, float spacing, ulong seed)
    {
        var places = new Vector2[members.Count];
        if (members.Count == 0) return new(places, 1);

        var rng = new Rng(seed);
        var people = Indices(members, m => !m.Animal && !m.Slave);
        var animals = Indices(members, m => m.Animal && !m.Slave);
        var slaves = Indices(members, m => m.Slave);
        float gap = GapFor(spacing);
        var pack = new Packer(members, leaderRadius, gap);
        int m = people.Count + 1;   // with the leader

        switch (kind)
        {
            case ShapeKind.Pairs: Grid(pack, people, Files(m, 2), ref rng); break;
            case ShapeKind.ColumnOfThree: Grid(pack, people, Files(m, 3), ref rng); break;
            case ShapeKind.Square: Grid(pack, people, (int)MathF.Ceiling(MathF.Sqrt(m)), ref rng); break;
            case ShapeKind.TwoAbreast: Grid(pack, people, 2, ref rng); break;
            case ShapeKind.File: Grid(pack, people, 1, ref rng); break;
            case ShapeKind.Wedge: Wedge(pack, people, ref rng); break;
            case ShapeKind.Clusters: Clusters(pack, people, ref rng); break;
            case ShapeKind.LooseCrowd: Loose(pack, people, ref rng); break;
            case ShapeKind.CaravanColumn when animals.Count > 0: Caravan(pack, people, animals, ref rng); break;
            default: Grid(pack, people, Files(m, 2), ref rng); break;   // a caravan without animals walks in pairs
        }

        if (!(kind == ShapeKind.CaravanColumn && animals.Count > 0)) Behind(pack, animals, 2);
        Behind(pack, slaves, 2);
        pack.Finish(places);
        float r = MathF.Max(leaderRadius, members.Max(x => x.Radius));
        return new(places, Geometry.BoxRatio(places, r));
    }

    /// <summary>
    /// Files for a column of at least <paramref name="least"/> files holding <paramref name="count"/> people (leader included): the fewest that keep
    /// it never more than one row deeper than it is wide. Two files take up to 6 people, as the engine's own column
    /// (<see cref="FormationShapes.TwoFiles"/>); a bigger group widens rather than lengthens.
    /// </summary>
    public static int Files(int count, int least)
    {
        int f = Math.Max(1, least);
        while ((count + f - 1) / f > f + 1) f++;
        return f;
    }

    static List<int> Indices(IReadOnlyList<Member> m, Func<Member, bool> keep) =>
        Enumerable.Range(0, m.Count).Where(i => keep(m[i])).ToList();

    /// <summary>
    /// Rows of <paramref name="files"/> across, the leader in the middle of the front row (on a seeded side of it when the row is even), a short last
    /// row centred.
    /// </summary>
    static void Grid(Packer pack, List<int> people, int files, ref Rng rng)
    {
        int m = people.Count + 1, k = 0;
        int front = Math.Min(files, m);
        int leaderAt = (front - 1) / 2 + (front % 2 == 0 && rng.Unit() < 0.5f ? 1 : 0);
        var row = new List<int>();
        for (int j = 0; j < front; j++) row.Add(j == leaderAt ? Packer.Leader : people[k++]);
        pack.Row(row, pack.Step(people));
        while (k < people.Count)
        {
            int n = Math.Min(files, people.Count - k);
            pack.Row(people.GetRange(k, n), pack.Step(people));
            k += n;
        }
    }

    /// <summary>
    /// The leader at the point, then rows one wider each behind it, each row in the gaps of the one in front; a last row of one joins the row
    /// in front of it. A group of more than 10 has a blunt point (the leader with one beside it on each side), so it widens rather than lengthens.
    /// </summary>
    static void Wedge(Packer pack, List<int> people, ref Rng rng)
    {
        int m = people.Count + 1;
        var widths = new List<int>();
        for (int w = Math.Min(m <= 10 ? 1 : 3, m), left = m; left > 0; w++)
        {
            widths.Add(Math.Min(w, left));
            left -= widths[^1];
        }
        if (widths.Count >= 3 && widths[^1] == 1)
        {
            widths[^2] += widths[^1];
            widths.RemoveAt(widths.Count - 1);
        }

        int front = widths[0], k = 0;
        int leaderAt = (front - 1) / 2 + (front % 2 == 0 && rng.Unit() < 0.5f ? 1 : 0);
        var row = new List<int>();
        for (int j = 0; j < front; j++) row.Add(j == leaderAt ? Packer.Leader : people[k++]);
        pack.Row(row, pack.Step(people));
        foreach (int n in widths.Skip(1))
        {
            pack.Row(people.GetRange(k, n), pack.Step(people));
            k += n;
        }
    }

    /// <summary>
    /// A crowd round its leader, as the game's own RANDOM layout gathers one (the leader inside it, not at its front): the places of a staggered
    /// lattice (every other row in the gaps of the one in front) nearest the leader, the edge made ragged by a seeded score, about one place in
    /// seven left empty, each person slid a little sideways and back.
    /// </summary>
    static void Loose(Packer pack, List<int> people, ref Rng rng)
    {
        float cell = 1.1f * pack.Step(people);
        var chosen = Crowd(people.Count, cell, ragged: 0.9f, spare: 0.15f, ref rng);
        LayCrowd(pack, people, chosen, cell, ref rng, jitterAcross: 0.06f, jitterBack: 0.12f, runs: false);
    }

    /// <summary>
    /// Little clusters of 2 or 3 in a crowd round the leader: the crowd's rows cut into runs of 2 or 3 side by side, the runs a little apart, the rows
    /// a little apart. The leader walks in one of the middle clusters.
    /// </summary>
    static void Clusters(Packer pack, List<int> people, ref Rng rng)
    {
        float cell = pack.Step(people);
        var chosen = Crowd(people.Count, cell, ragged: 0.3f, spare: 0, ref rng);
        LayCrowd(pack, people, chosen, cell, ref rng, jitterAcross: 0, jitterBack: 0.1f, runs: true);
    }

    /// <summary>
    /// <paramref name="count"/> lattice places (row, column) round the leader's (0, 0): the nearest by distance plus a seeded 0 to
    /// <paramref name="ragged"/> cells, then <paramref name="spare"/> more of them of which a seeded <paramref name="count"/> are kept (holes).
    /// </summary>
    static List<(int Row, int Col)> Crowd(int count, float cell, float ragged, float spare, ref Rng rng)
    {
        int reach = (int)MathF.Ceiling(MathF.Sqrt(count + 1)) + 2;
        var cells = new List<(int Row, int Col, float Score)>();
        for (int row = -reach; row <= reach; row++)
        for (int col = -reach; col <= reach; col++)
        {
            if (row == 0 && col == 0) continue;
            var at = LatticeAt(row, col, cell);
            cells.Add((row, col, at.Length() + rng.Unit() * ragged * cell));
        }
        var pool = cells.OrderBy(c => c.Score).Take((int)MathF.Ceiling(count * (1 + spare))).ToList();
        for (int j = pool.Count - 1; j > 0; j--)                     // Fisher-Yates with the seeded Rng
        {
            int t = (int)(rng.Unit() * (j + 1));
            (pool[j], pool[t]) = (pool[t], pool[j]);
        }
        return pool.Take(count).Select(c => (c.Row, c.Col)).ToList();
    }

    /// <summary>A lattice place in the crowd frame: rows 0.866 cell apart along X, odd rows half a cell across.</summary>
    static Vector2 LatticeAt(int row, int col, float cell) => new(row * 0.866f * cell, (col + ((row & 1) != 0 ? 0.5f : 0)) * cell);

    /// <summary>
    /// The chosen places row by row, front to back, people in squad order (front rows first); the leader at its own place in row 0. With
    /// <paramref name="runs"/> each row is cut into runs of 2 or 3 pushed a little apart and the rows are kept a little apart.
    /// </summary>
    static void LayCrowd(Packer pack, List<int> people, List<(int Row, int Col)> chosen, float cell, ref Rng rng, float jitterAcross, float jitterBack,
        bool runs)
    {
        var owner = new Dictionary<(int, int), int> { [(0, 0)] = Packer.Leader };
        var order = chosen.OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
        for (int j = 0; j < people.Count; j++) owner[order[j]] = people[j];
        foreach (var row in owner.Keys.GroupBy(k => k.Item1).OrderBy(g => g.Key))
        {
            var places = row.OrderBy(k => k.Item2).ToList();
            var who = places.Select(k => owner[k]).ToList();
            var ys = new List<float>(places.Count);
            foreach (var k in places)
                ys.Add(LatticeAt(k.Item1, k.Item2, cell).Y + (owner[k] == Packer.Leader ? 0 : rng.Range(-jitterAcross, jitterAcross) * cell));
            if (runs)
            {
                int run = 0, left = places.Count, at = 0;
                var runOf = new int[places.Count];
                while (left > 0)
                {
                    int n = Math.Min(left, rng.Unit() < 0.5f ? 2 : 3);
                    if (left - n == 1) n = n == 3 ? 2 : Math.Min(3, left);   // nobody alone at a row's end
                    for (int q = 0; q < n; q++) runOf[at + q] = run;
                    at += n; left -= n; run++;
                }
                for (int q = 0; q < ys.Count; q++) ys[q] += (runOf[q] - (run - 1) / 2f) * 0.4f * cell;
            }
            pack.RowAt(who, ys, extra: runs ? 0.35f * cell : 0, jitter: jitterBack * cell, jitterSeed: rng.Next());
        }
    }

    /// <summary>
    /// The leader and up to three people in a column of two in front; the animals in a column of two behind them with the other people on their
    /// flanks, one each side per row of animals; anyone left over in rows of two at the back.
    /// </summary>
    static void Caravan(Packer pack, List<int> people, List<int> animals, ref Rng rng)
    {
        var front = people.Take(Math.Min(3, people.Count)).ToList();
        var flank = people.Skip(front.Count).ToList();
        Grid(pack, front, 2, ref rng);

        float animalStep = pack.Step(animals), flankRadius = flank.Count > 0 ? flank.Max(pack.RadiusOf) : 0;
        int f = 0;
        for (int a = 0; a < animals.Count; a += 2)
        {
            int n = Math.Min(2, animals.Count - a);
            var row = animals.GetRange(a, n);
            var ys = n == 2 ? new List<float> { -animalStep / 2, animalStep / 2 } : new List<float> { 0 };
            float half = n == 2 ? animalStep / 2 : 0;
            float aside = half + row.Max(pack.RadiusOf) + pack.Gap + flankRadius;
            for (int s = 0; s < 2 && f < flank.Count; s++, f++)
            {
                row.Add(flank[f]);
                ys.Add(s == 0 ? -aside : aside);
            }
            pack.RowAt(row, ys, extra: 0);
        }
        if (f < flank.Count) Behind(pack, flank.Skip(f).ToList(), 2);
    }

    /// <summary>Rows of <paramref name="perRow"/> centred, behind everyone placed so far.</summary>
    static void Behind(Packer pack, List<int> block, int perRow)
    {
        for (int k = 0; k < block.Count; k += perRow)
            pack.Row(block.GetRange(k, Math.Min(perRow, block.Count - k)), pack.Step(block));
    }

    /// <summary>
    /// Lays rows front to back in a frame centred across: each row as close behind everyone placed so far as keeps every two bodies at least their
    /// radii plus the gap apart (so a row sits in the gaps of the one in front when it can), and never in front of the row before it. At the end
    /// the frame moves so the leader is at (0, 0).
    /// </summary>
    sealed class Packer(IReadOnlyList<Member> members, float leaderRadius, float gap)
    {
        /// <summary>The leader's index in a row.</summary>
        public const int Leader = -1;

        public float Gap => gap;
        readonly List<(int Who, Vector2 At)> _placed = [];
        float _lastRowX = float.NegativeInfinity;

        public float RadiusOf(int i) => i == Leader ? leaderRadius : members[i].Radius;

        /// <summary>Centre-to-centre step of a block side by side: two of its largest bodies (the leader's counted) and the gap.</summary>
        public float Step(IEnumerable<int> block) => 2 * MathF.Max(leaderRadius, block.Select(RadiusOf).DefaultIfEmpty(0).Max()) + gap;

        /// <summary>A row of <paramref name="row"/> centred across, <paramref name="step"/> apart.</summary>
        public void Row(IReadOnlyList<int> row, float step) =>
            RowAt(row, row.Select((_, j) => (j - (row.Count - 1) / 2f) * step).ToList(), extra: 0);

        /// <summary>
        /// A row at the given offsets across; <paramref name="extra"/> more room in front of it than bodies need; each body then slid back a seeded
        /// 0 to <paramref name="jitter"/>.
        /// </summary>
        public void RowAt(IReadOnlyList<int> row, IReadOnlyList<float> ys, float extra, float jitter = 0, ulong jitterSeed = 0)
        {
            if (row.Count == 0) return;
            float x = _placed.Count == 0 ? 0 : _lastRowX;
            foreach (var (who, at) in _placed)
                for (int j = 0; j < row.Count; j++)
                {
                    float need = RadiusOf(who) + RadiusOf(row[j]) + gap + extra, dy = MathF.Abs(at.Y - ys[j]);
                    if (dy < need) x = MathF.Max(x, at.X + MathF.Sqrt(need * need - dy * dy));
                }
            _lastRowX = x;
            var rng = new Rng(jitterSeed);
            for (int j = 0; j < row.Count; j++)
                _placed.Add((row[j], new Vector2(x + (jitter > 0 && row[j] != Leader ? rng.Unit() * jitter : 0), ys[j])));
        }

        /// <summary>Writes each follower's place relative to the leader.</summary>
        public void Finish(Vector2[] places)
        {
            var origin = _placed.FirstOrDefault(p => p.Who == Leader).At;
            foreach (var (who, at) in _placed)
                if (who != Leader) places[who] = at - origin;
        }
    }
}
