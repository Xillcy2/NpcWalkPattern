using System.Numerics;

namespace NpcWalkPattern.Pure;

/// <summary>
/// A standing layout (idea 12): the places (as <see cref="Layout"/>, X behind the leader, Y across) and, per follower, the point it looks at in the
/// same frame, or null for one that is not turned (animals, slaves).
/// </summary>
public readonly record struct StopLayout(Vector2[] Places, Vector2?[] Look, string Name);

/// <summary>
/// Idea 12 (1.4.0): how a group stands once its leader has stopped. Travellers gather in chat circles, bandits in looser circles, soldiers stand
/// in a rank behind their leader facing its way, a caravan parks its beasts in a block with its people round them looking out. Animals and slaves
/// (but a caravan's animals) stand behind in rows of two and are not turned.
/// </summary>
public static class Stops
{
    /// <summary>People in one chat circle at most (the leader counts in the first).</summary>
    public const int CircleSize = 6;

    /// <summary>People abreast in a soldiers' rank.</summary>
    public const int RankWidth = 7;

    /// <summary>How far ahead (units) a soldier's or a caravan guard's look point lies.</summary>
    const float LookFar = 100;

    public static StopLayout Layout(GroupKind kind, IReadOnlyList<Member> members, float leaderRadius, float spacing)
    {
        var places = new Vector2[members.Count];
        var look = new Vector2?[members.Count];
        var people = Enumerable.Range(0, members.Count).Where(i => !members[i].Animal && !members[i].Slave).ToList();
        var animals = Enumerable.Range(0, members.Count).Where(i => members[i].Animal && !members[i].Slave).ToList();
        var slaves = Enumerable.Range(0, members.Count).Where(i => members[i].Slave).ToList();
        float step = Shapes.StepFor(members, leaderRadius, spacing);
        string name;

        switch (kind)
        {
            case GroupKind.Soldiers:
                Rank(people, places, look, step);
                name = "Rank";
                break;
            case GroupKind.Caravan when animals.Count > 0:
                Park(people, animals, members, places, look, step, Shapes.GapFor(spacing));
                animals.Clear();
                name = "Parked";
                break;
            default:
                Circles(people, places, look, kind == GroupKind.Bandits ? 1.3f * step : step);
                name = kind == GroupKind.Bandits ? "LooseCircles" : "Circles";
                break;
        }

        // Rows of two behind everyone placed so far: each row as far back as clears every body already placed (its radius, the row's and the gap).
        float gap = Shapes.GapFor(spacing);
        var placed = new List<int>(people);
        if (kind == GroupKind.Caravan && name == "Parked") placed.AddRange(Enumerable.Range(0, members.Count).Where(i => members[i].Animal && !members[i].Slave));
        float rear = leaderRadius;
        foreach (int i in placed) rear = MathF.Max(rear, places[i].X + members[i].Radius);
        foreach (var block in new[] { animals, slaves })
            for (int k = 0; k < block.Count; k += 2)
            {
                int n = Math.Min(2, block.Count - k);
                float radius = Enumerable.Range(k, n).Max(j => members[block[j]].Radius);
                float x = rear + radius + gap;
                for (int j = 0; j < n; j++) places[block[k + j]] = new Vector2(x, (j - (n - 1) / 2f) * (2 * radius + gap));
                rear = x + radius;
            }
        return new StopLayout(places, look, name);
    }

    /// <summary>Soldiers: ranks of up to <see cref="RankWidth"/> abreast, the first one step behind the leader, all looking the leader's way (-X).
    /// Returns the last rank's X.</summary>
    static float Rank(List<int> people, Vector2[] places, Vector2?[] look, float step)
    {
        float x = 0;
        for (int k = 0; k < people.Count; k += RankWidth)
        {
            x += step;
            int n = Math.Min(RankWidth, people.Count - k);
            for (int j = 0; j < n; j++)
            {
                int i = people[k + j];
                places[i] = new Vector2(x, (j - (n - 1) / 2f) * step);
                look[i] = places[i] + new Vector2(-LookFar, 0);
            }
        }
        return x;
    }

    /// <summary>
    /// Circles of up to <see cref="CircleSize"/> bodies, as even as can be, each person looking at its circle's centre. The first circle holds the
    /// leader at its front (the leader at (0, 0), the centre behind it); further circles stand beside it, right then left, then further back.
    /// Returns the largest X used.
    /// </summary>
    static float Circles(List<int> people, Vector2[] places, Vector2?[] look, float step)
    {
        int total = people.Count + 1;
        int count = (total + CircleSize - 1) / CircleSize;
        float span = 2 * Radius(CircleSize, step) + step;   // centre to centre of two full circles side by side
        float firstRadius = Radius(total / count + (total % count > 0 ? 1 : 0), step);
        int k = 0;
        float last = 0;
        for (int c = 0; c < count; c++)
        {
            int around = total / count + (c < total % count ? 1 : 0);   // bodies on this circle (the leader is one of the first's)
            float radius = Radius(around, step);
            var centre = c == 0 ? new Vector2(firstRadius, 0)
                : new Vector2(firstRadius + (c - 1) / 2 * span, ((c - 1) % 2 == 0 ? 1 : -1) * span);
            for (int s = c == 0 ? 1 : 0; s < around; s++)
            {
                // The front of the circle (towards -X) is angle 0: the leader's place in the first; the others spread evenly round.
                float a = 2 * MathF.PI * s / around;
                var at = centre + new Vector2(-CoreMathSharp.StrictMathF.Cos(a), CoreMathSharp.StrictMathF.Sin(a)) * radius;
                int i = people[k++];
                places[i] = at;
                look[i] = centre;
                last = MathF.Max(last, at.X);
            }
        }
        return last;
    }

    /// <summary>The radius of a circle of <paramref name="n"/> bodies one <paramref name="step"/> apart round its rim.</summary>
    static float Radius(int n, float step) => n <= 2 ? step / 2 : step / (2 * CoreMathSharp.StrictMathF.Sin(MathF.PI / n));

    /// <summary>
    /// A caravan at a stop: its beasts in a block two wide, one step behind the leader; its people on a ring round the block (an ellipse a body
    /// and a gap outside it, wider when they would stand closer than a step), each looking away from the block's middle. Returns the largest X
    /// used.
    /// </summary>
    static float Park(List<int> people, List<int> animals, IReadOnlyList<Member> members, Vector2[] places, Vector2?[] look, float step, float gap)
    {
        float beastStep = 2 * animals.Max(i => members[i].Radius) + gap;
        int rows = (animals.Count + 1) / 2;
        float start = step + beastStep / 2;
        for (int k = 0; k < animals.Count; k++)
        {
            int row = k / 2, col = k % 2;
            int inRow = Math.Min(2, animals.Count - row * 2);
            places[animals[k]] = new Vector2(start + row * beastStep, inRow == 2 ? (col - 0.5f) * beastStep : 0);
        }
        var middle = new Vector2(start + (rows - 1) * beastStep / 2, 0);
        float halfLength = rows * beastStep / 2 + step;
        float halfWidth = beastStep + step;
        // Spread the people evenly by angle round an ellipse a body and a gap outside the block, its front point the leader's place; grow it
        // until the nearest two on the ring (the leader counted) stand at least a step apart. Equal angles are not equal arcs on an ellipse, so the
        // spacing is measured, not worked out.
        float grow = 1;
        Vector2[] ring = [];
        for (int round = 0; round < 8; round++)
        {
            float hl = halfLength * grow, hw = halfWidth * grow;
            var mid = new Vector2(hl, 0);
            ring = new Vector2[people.Count + 1];
            for (int k = 0; k <= people.Count; k++)
            {
                float a = 2 * MathF.PI * k / (people.Count + 1);
                ring[k] = mid + new Vector2(-CoreMathSharp.StrictMathF.Cos(a) * hl, CoreMathSharp.StrictMathF.Sin(a) * hw);   // k = 0: (0, 0), the leader
            }
            float nearest = float.MaxValue;
            for (int k = 0; k < ring.Length; k++)
                for (int q = k + 1; q < ring.Length; q++) nearest = MathF.Min(nearest, Vector2.Distance(ring[k], ring[q]));
            if (ring.Length < 2 || nearest >= step) { middle = mid; break; }
            grow *= 1.05f * step / nearest;
            middle = mid;
        }
        float shift = middle.X - (start + (rows - 1) * beastStep / 2);
        for (int k = 0; k < animals.Count; k++) places[animals[k]] += new Vector2(shift, 0);
        float last = 0;
        for (int k = 0; k < people.Count; k++)
        {
            var at = ring[k + 1];
            int i = people[k];
            places[i] = at;
            look[i] = at + Vector2.Normalize(at - middle) * LookFar;
            last = MathF.Max(last, at.X);
        }
        foreach (int i in animals) last = MathF.Max(last, places[i].X);
        return last;
    }
}
