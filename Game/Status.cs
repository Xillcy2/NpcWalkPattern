using NpcWalkPattern.Game;

namespace NpcWalkPattern;

/// <summary>
/// Public read-out for the test-only probe (found by name; no compile-time reference). Window or tick thread: reads only published copies.
/// </summary>
public static class Status
{
    static readonly IReadOnlyDictionary<int, (string Shape, float Ratio, bool Squeezed)> Empty = new Dictionary<int, (string, float, bool)>();

    /// <summary>Shape, designed length-to-width ratio and squeeze state by squad id.</summary>
    public static IReadOnlyDictionary<int, (string Shape, float Ratio, bool Squeezed)> Shapes() => FormationStep.Current?.PublishedCopy ?? Empty;

    /// <summary>The three steps' average cost per tick in microseconds (each step's last time over its cadence; the talk step since 1.3.0).</summary>
    public static long StepMicros() =>
        ((FormationStep.Current?.LastStepMicros ?? 0) + (PaceStep.Current?.LastStepMicros ?? 0) * (FormationStep.Every / PaceStep.Every)
         + (TalkStep.Current?.LastStepMicros ?? 0) * (FormationStep.Every / TalkStep.Every))
        / FormationStep.Every;
}
