namespace NpcWalkPattern.Pure;

public enum GroupKind { Soldiers, Caravan, Travellers, Bandits, Herd }

/// <summary>Design 6.2's table. Faction types are CharacterTypeEnum values (fcs.def): 1 LAW_ENFORCEMENT, 2 MILITARY, 3 TRADER, 4 CIVILIAN,
/// 5 DIPLOMAT, 6 SLAVE, 7 SLAVER, 8 BANDIT, 9 ADVENTURER.</summary>
public static class Kinds
{
    /// <remarks>
    /// Correction 2026-12-06 (kinds-data on the owner's data): a template's <c>is trader</c> means the squad can SELL (bar shops, vendors,
    /// Dust Bandits, Black Dragon ninjas, a Manhunter patrol), not that it is a caravan. So the faction's type decides; <c>is trader</c> makes a
    /// caravan only of a squad whose faction is not a fighting type (law enforcement, military, slaver, bandit).
    /// </remarks>
    public static GroupKind Classify(int factionType, bool isTrader, int people, int animals)
    {
        if (people == 0) return GroupKind.Herd;
        bool fighting = factionType is 1 or 2 or 7 or 8;
        if (factionType == 3 || (isTrader && !fighting)) return GroupKind.Caravan;
        return factionType switch
        {
            1 or 2 => GroupKind.Soldiers,
            7 or 8 => GroupKind.Bandits,
            _ => GroupKind.Travellers,
        };
    }

    static readonly (ShapeKind Shape, int Weight)[] SoldierShapes =
        [(ShapeKind.Square, 45), (ShapeKind.Pairs, 30), (ShapeKind.ColumnOfThree, 15), (ShapeKind.Wedge, 10)];
    static readonly (ShapeKind Shape, int Weight)[] TravellerShapes =
        [(ShapeKind.Pairs, 45), (ShapeKind.Clusters, 40), (ShapeKind.LooseCrowd, 15)];
    static readonly (ShapeKind Shape, int Weight)[] BanditShapes =
        [(ShapeKind.LooseCrowd, 60), (ShapeKind.Clusters, 40)];

    /// <summary>The group's shape and spacing roll (0.8 to 1.2), from its lasting seed only.</summary>
    public static (ShapeKind Shape, float Spacing) Pick(GroupKind kind, ulong seed)
    {
        var rng = new Rng(seed);
        float spacing = rng.Range(0.8f, 1.2f);
        var table = kind switch
        {
            GroupKind.Soldiers => SoldierShapes,
            GroupKind.Bandits => BanditShapes,
            GroupKind.Caravan => [(ShapeKind.CaravanColumn, 1)],
            GroupKind.Herd => [(ShapeKind.LooseCrowd, 1)],
            _ => TravellerShapes,
        };
        int total = table.Sum(t => t.Weight), roll = (int)(rng.Unit() * total);
        foreach (var (shape, weight) in table)
        {
            if (roll < weight) return (shape, spacing);
            roll -= weight;
        }
        return (table[^1].Shape, spacing);
    }
}
