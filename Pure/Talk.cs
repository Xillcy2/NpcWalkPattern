namespace NpcWalkPattern.Pure;

/// <summary>
/// Idea 3's rule (2026-12-07): who ranks above whom when two groups meet. Used now by the greetings (who speaks first, and in what tone); who
/// steps aside comes with the bump reactions (idea 1). Faction types as in <see cref="Kinds"/>.
/// </summary>
public static class Rank
{
    /// <summary>
    /// 0 a slave; 1 commoners (civilians, slave factions, no type); 2 travellers, traders, diplomats, adventurers and bandits; 3 soldiers, law
    /// enforcement and slavers; one more for someone who leads soldiers.
    /// </summary>
    public static int Of(int factionType, bool slave, bool leadsSoldiers)
    {
        if (slave) return 0;
        int rank = factionType switch
        {
            1 or 2 or 7 => 3,
            3 or 5 or 8 or 9 => 2,
            _ => 1,
        };
        return rank + (leadsSoldiers && factionType is 1 or 2 ? 1 : 0);
    }

    /// <summary>A gap this big makes the lower one speak first, politely, and the higher one answer curtly.</summary>
    public const int Deference = 2;
}

/// <summary>What two meeting groups are to each other.</summary>
public enum Standing { Comrades, Friends, Neutral, Hostile }

/// <summary>
/// Ideas 14 and 21 (2026-12-07): the lines. Plain, short, no faction names (they suit any mod list). English only: the mod says nothing when
/// the game runs in another language.
/// </summary>
public static class Lines
{
    public static readonly string[] Coming = ["Coming!", "Right behind you!", "Wait for me!", "I'm coming, I'm coming.", "Coming, coming."];

    public static string[] KeepUp(GroupKind kind) => kind switch
    {
        GroupKind.Soldiers => ["Keep up!", "Close up back there!", "Stay in formation!", "No stragglers!"],
        GroupKind.Bandits => ["Move it, slug!", "Keep up or get left!", "Oi! Catch up!", "Faster, back there!"],
        GroupKind.Caravan => ["Keep the beasts moving!", "Stay with the caravan!", "Don't fall behind the cargo!"],
        _ => ["Keep up, will you?", "Don't fall behind.", "Hurry up back there.", "Stay close."],
    };

    public static string[] Halt(GroupKind kind) => kind switch
    {
        GroupKind.Soldiers => ["Halt.", "Squad, halt.", "Hold here."],
        GroupKind.Bandits => ["Stop here.", "Hold up.", "Right. We stop."],
        GroupKind.Caravan => ["Easy. Let the beasts rest.", "Hold the caravan.", "We stop here."],
        _ => ["Let's rest a moment.", "Here will do.", "Wait a moment."],
    };

    public static string[] MoveOff(GroupKind kind) => kind switch
    {
        GroupKind.Soldiers => ["Move out.", "Forward.", "Squad, march."],
        GroupKind.Bandits => ["Move.", "Come on, let's go.", "Get moving."],
        GroupKind.Caravan => ["Get the beasts moving.", "Caravan, move out.", "On we go."],
        _ => ["Let's go.", "Come on, then.", "Onward."],
    };

    /// <summary>Idea 6 (1.4.0): the leader of a group that closes up near an enemy.</summary>
    public static string[] Alert(GroupKind kind) => kind switch
    {
        GroupKind.Soldiers => ["Close ranks!", "On guard.", "Eyes up. Enemies.", "Form up!"],
        GroupKind.Bandits => ["We've got company.", "Easy, lads.", "Stay sharp."],
        GroupKind.Caravan => ["Guard the beasts!", "Watch the cargo.", "Keep the caravan tight."],
        _ => ["Stay close.", "Trouble. Keep together.", "Don't wander off."],
    };

    /// <summary>Opening line and answer for two meeting groups. <paramref name="deferential"/>: the first speaker ranks well below the other.</summary>
    public static (string[] First, string[] Answer) Greeting(Standing standing, bool deferential) => (standing, deferential) switch
    {
        (Standing.Hostile, _) => (["Keep walking.", "Eyes front.", "Don't try anything."], ["Or what?", "Watch yourself.", "We're going."]),
        (_, true) => (["Good day.", "Greetings.", "Pardon us."], ["Move along.", "Mm.", "Carry on."]),
        (Standing.Comrades, _) => (["All quiet?", "Anything ahead?", "Long walk?"], ["All quiet.", "Nothing worth telling.", "Too long."]),
        (Standing.Friends, _) => (["Safe travels.", "Watch the roads.", "Well met."], ["And you.", "Always.", "Well met."]),
        _ => (["Hello.", "Travellers.", "Peace."], ["Hm.", "Hello.", "Peace."]),
    };

    /// <summary>One line of <paramref name="lines"/>, the same for the same <paramref name="hash"/>.</summary>
    public static string Pick(string[] lines, ulong hash) => lines[(int)(Buddies.Mix(hash) % (ulong)lines.Length)];
}
