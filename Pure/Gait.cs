namespace NpcWalkPattern.Pure;

/// <summary>
/// Idea 17 (2026-12-07): everyone walks a little differently. Each walker gets its own walking pace, 88% to 100% of the game's (a cap can only
/// slow someone down), and now and then someone who walks alone slows to a stroll for a few seconds. Only walking is touched: anyone the game
/// sends faster than a walk (jogging, running, fleeing, chasing) keeps the game's speed.
/// </summary>
public static class Gait
{
    /// <summary>The slowest walking pace, as a share of the game's.</summary>
    public const float Slowest = 0.88f;

    /// <summary>A stroll, as a share of the game's walking pace.</summary>
    public const float Stroll = 0.15f;

    /// <summary>How long a stroll lasts: 3 s at 30 ticks a second.</summary>
    public const int StrollTicks = 90;

    /// <summary>A stroll comes once every 4 to 8 minutes for each walker (ticks).</summary>
    public const int ShortestWait = 7200, LongestWait = 14400;

    /// <summary>A speed counts as walking up to this share over the walker's walking speed.</summary>
    public const float WalkingShare = 1.05f;

    /// <summary>The walker's own pace (share of the game's walking speed) from its seed.</summary>
    public static float Pace(ulong walkerSeed) => 1 - (1 - Slowest) * Buddies.Unit(Buddies.Mix(walkerSeed ^ 0x47616974UL));

    /// <summary>When the walker's strolls come: once every <c>Period</c> ticks, starting <c>Phase</c> ticks into it.</summary>
    public static (int Period, int Phase) Strolls(ulong walkerSeed)
    {
        var rng = new Rng(walkerSeed ^ 0x5374726F6C6CUL);
        int period = ShortestWait + (int)(rng.Unit() * (LongestWait - ShortestWait));
        return (period, (int)(rng.Unit() * period));
    }

    /// <summary>Whether a stroll is on at <paramref name="tick"/>.</summary>
    public static bool Strolling(int period, int phase, long tick) => period > 0 && (tick + phase) % period < StrollTicks;

    /// <summary>
    /// The speed a walker takes: <paramref name="speed"/> (the game's, after any pace cap) times its pace, or times <see cref="Stroll"/> while it
    /// strolls (only if it may); unchanged when <paramref name="speed"/> is faster than walking.
    /// </summary>
    public static float Apply(float speed, float walkSpeed, float pace, bool mayStroll, int period, int phase, long tick)
    {
        if (walkSpeed <= 0 || speed > walkSpeed * WalkingShare) return speed;
        return speed * (mayStroll && Strolling(period, phase, tick) ? Stroll : pace);
    }

    /// <summary>
    /// A walker's seed: its record and name (what most NPCs keep for life, written by the game into the save) mixed with its body (strength,
    /// dexterity, toughness rounded down, and size), so two NPCs with the same generic name ("Dust Bandit") still walk differently. Nothing is
    /// written to the save; a walker whose stats cross a whole level gets a new pace (rare).
    /// </summary>
    public static ulong WalkerSeed(string? recordId, string? name, float strength, float dexterity, float toughness, float scale)
    {
        ulong h = Seeds.Of(recordId ?? "", name ?? "", "walker");
        h = Buddies.Mix(h ^ (ulong)(uint)(int)MathF.Floor(strength));
        h = Buddies.Mix(h ^ ((ulong)(uint)(int)MathF.Floor(dexterity) << 16));
        h = Buddies.Mix(h ^ ((ulong)(uint)(int)MathF.Floor(toughness) << 32));
        return Buddies.Mix(h ^ BitConverter.SingleToUInt32Bits(scale));
    }
}
