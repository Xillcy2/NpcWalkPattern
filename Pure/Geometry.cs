using System.Numerics;

namespace NpcWalkPattern.Pure;

/// <summary>One follower as the layout sees it. <paramref name="Radius"/> in world units (10 cm).</summary>
public readonly record struct Member(float Radius, bool Animal, bool Slave);

/// <summary>SplitMix64: deterministic, fast, no allocations. Never seeded from time.</summary>
public struct Rng
{
    ulong _state;
    public Rng(ulong seed) => _state = seed;

    public ulong Next()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Uniform in [0, 1).</summary>
    public float Unit() => (Next() >> 40) / 16777216f;

    public float Range(float a, float b) => a + Unit() * (b - a);
}

public static class Geometry
{
    /// <summary>Length (along X, leader at 0 included) over width (along Y), width at least 2 x <paramref name="radius"/>.</summary>
    public static float BoxRatio(IReadOnlyList<Vector2> places, float radius)
    {
        float minX = 0, maxX = 0, minY = 0, maxY = 0;
        foreach (var p in places)
        {
            minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X);
            minY = MathF.Min(minY, p.Y); maxY = MathF.Max(maxY, p.Y);
        }
        float length = maxX - minX + 2 * radius;
        float width = MathF.Max(maxY - minY + 2 * radius, 2 * radius);
        return length / width;
    }
}
