using System.Numerics;

namespace NpcWalkPattern.Pure;

public readonly record struct GroupShape(float Stretch, float Median, float LengthToWidth);

public static class Metrics
{
    /// <summary>
    /// <paramref name="leader"/> and <paramref name="members"/> in world X/Z. Stretch = farthest member from the leader; Median = median member
    /// distance; LengthToWidth = extent along the group's main axis over extent across it (each at least 2 x <paramref name="bodyRadius"/>).
    /// </summary>
    public static GroupShape Of(Vector2 leader, IReadOnlyList<Vector2> members, float bodyRadius)
    {
        if (members.Count == 0) return new(0, 0, 1);

        var d = members.Select(m => Vector2.Distance(m, leader)).OrderBy(x => x).ToArray();
        float median = d.Length % 2 == 1 ? d[d.Length / 2] : 0.5f * (d[d.Length / 2 - 1] + d[d.Length / 2]);

        var all = members.Append(leader).ToArray();
        var c = all.Aggregate(Vector2.Zero, (s, p) => s + p) / all.Length;
        float sxx = 0, syy = 0, sxy = 0;
        foreach (var p in all) { var q = p - c; sxx += q.X * q.X; syy += q.Y * q.Y; sxy += q.X * q.Y; }

        // Main axis of [[sxx, sxy], [sxy, syy]]: eigenvector of the larger eigenvalue.
        float tr = sxx + syy, det = sxx * syy - sxy * sxy;
        float l1 = tr / 2 + MathF.Sqrt(MathF.Max(tr * tr / 4 - det, 0));
        var axis = MathF.Abs(sxy) > 1e-6f ? Vector2.Normalize(new Vector2(l1 - syy, sxy))
            : (sxx >= syy ? Vector2.UnitX : Vector2.UnitY);
        var across = new Vector2(-axis.Y, axis.X);

        float aMin = float.MaxValue, aMax = float.MinValue, bMin = float.MaxValue, bMax = float.MinValue;
        foreach (var p in all)
        {
            float a = Vector2.Dot(p - c, axis), b = Vector2.Dot(p - c, across);
            aMin = MathF.Min(aMin, a); aMax = MathF.Max(aMax, a); bMin = MathF.Min(bMin, b); bMax = MathF.Max(bMax, b);
        }
        float length = aMax - aMin + 2 * bodyRadius, width = MathF.Max(bMax - bMin + 2 * bodyRadius, 2 * bodyRadius);
        return new(d[^1], median, length / width);
    }
}
