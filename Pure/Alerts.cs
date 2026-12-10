namespace NpcWalkPattern.Pure;

/// <summary>
/// Idea 6 (1.4.0): a group that senses an enemy near closes up. On alert from the first step a walker of the group senses one within
/// <see cref="Range"/>; calm again after <see cref="CalmTicks"/> with none within <see cref="KeepRange"/>.
/// </summary>
public static class Alerts
{
    /// <summary>An enemy this near (30 m) puts the group on alert; while on alert, one this near (40 m) keeps it there.</summary>
    public const float Range = 300, KeepRange = 400;

    /// <summary>Ticks without an enemy within <see cref="KeepRange"/> before the group is calm again (10 s).</summary>
    public const long CalmTicks = 300;

    /// <summary>
    /// The shape and spacing on alert, or null for no change (herds). Soldiers close into a block, a caravan tightens its column, travellers and
    /// bandits bunch up in their own shape. Only the gap between bodies shrinks (never under 1, <see cref="Shapes.GapFor"/>): at 0.7 x a group of
    /// travellers came only 9% closer to its leader (offline, 1.4.0), too little to see.
    /// </summary>
    public static (ShapeKind Shape, float Spacing)? Shape(GroupKind kind, ShapeKind picked, float spacing) => kind switch
    {
        GroupKind.Soldiers => (ShapeKind.Square, spacing * 0.7f),
        GroupKind.Caravan => (picked, spacing * 0.6f),
        GroupKind.Travellers or GroupKind.Bandits => (picked, spacing * 0.5f),
        _ => null,
    };

    /// <summary>
    /// One step of the alert: <paramref name="near"/> = an enemy within <see cref="Range"/>, <paramref name="kept"/> = one within
    /// <see cref="KeepRange"/>. <paramref name="lastSeen"/> is the tick an enemy last kept the group alert (-1 never). Returns whether it is on
    /// alert now.
    /// </summary>
    public static bool Step(bool wasAlert, bool near, bool kept, long tick, ref long lastSeen)
    {
        if (near || (wasAlert && kept)) lastSeen = tick;
        return near || (wasAlert && lastSeen >= 0 && tick - lastSeen < CalmTicks);
    }
}
