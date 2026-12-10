using Meitou.Modding;
using NpcWalkPattern.Pure;

namespace NpcWalkPattern;

/// <summary>
/// The settings group on Esc > Settings > Mods. The game's rules (docs/modding.md "Settings"): public get/set properties marked [Setting], in
/// declaration order; bool = Off/On switch, int/float/double = slider (Min and Max required), enum or string with Options = a list. One bad
/// setting refuses the whole mod, so NpcWalkPatternCheck builds this group offline. The player's values live in meitou.user.json (not the mod folder), so
/// a Workshop update keeps them; the values below are the defaults. The page sets a property on the window thread and raises Changed.
/// </summary>
public sealed class NpcWalkPatternSettings
{
    /// <summary>The pace choices (the attribute repeats them: attribute arguments are constants).</summary>
    internal static readonly string[] PaceChoices = ["Walk unless there's a reason", "Keep speed, stay together", "Off"];

    /// <summary>The whole mod on or off.</summary>
    [Setting("NPC Walk Pattern", Hint = "Off: the mod does nothing (it stays loaded).")]
    public bool Enabled { get; set; } = true;

    /// <summary>How fast NPC group leaders go.</summary>
    [Setting("Pace", Options = ["Walk unless there's a reason", "Keep speed, stay together", "Off"],
        Hint = "Walk: leaders walk unless they fight, flee, chase or answer an alarm. Keep speed: the game's speed, but leaders wait for slow members.")]
    public string Pace { get; set; } = PaceChoices[0];

    /// <summary>Formation shapes on or off (on by default since 1.2.0, owner's choice 2026-12-07; see Kenshi Modding/MeitouClient Notes/npc-formations/SHAPES-HANDOFF.md).</summary>
    [Setting("Shapes (experimental)", Hint = "On by default. NPC groups walk close together in pairs, columns, squares, wedges or loose clusters. In testing groups came out shorter, but in town they rarely keep the full shape.")]
    public bool Shapes { get; set; } = true;

    /// <summary>Space between walkers, percent.</summary>
    [Setting("Spacing", Min = 50, Max = 150, Step = 10, Hint = "Space between the walkers of a group, in percent. 150% shows the shapes most clearly.")]
    public int Spacing { get; set; } = 100;

    /// <summary>Idea 12 (1.4.0): standing groups gather.</summary>
    [Setting("Gather when they stop", Hint = "When a group's leader stops for a while, travellers gather in small circles facing each other, soldiers stand in a rank facing their leader's way, and a caravan parks its beasts with its people round them looking out. Needs Shapes on.")]
    public bool Gather { get; set; } = true;

    /// <summary>Idea 6 (1.4.0): groups close up near enemies.</summary>
    [Setting("Close up near enemies", Hint = "A group that sees or hears an enemy nearby closes up: soldiers form a block, caravans and travellers walk tighter. Needs Shapes on.")]
    public bool CloseUp { get; set; } = true;

    /// <summary>Animal herds too.</summary>
    [Setting("Include animal herds", Hint = "Groups made only of animals walk in a loose crowd too.")]
    public bool IncludeHerds { get; set; }

    /// <summary>Ideas 14 and 21 (1.3.0): leaders call out, groups greet each other.</summary>
    [Setting("Talk", Hint = "Group leaders call out when someone falls behind, when they stop and when they move off, and groups greet each other in passing. Only when the game is in English.")]
    public bool Talk { get; set; } = true;

    /// <summary>Idea 17 (1.3.0): everyone walks at a slightly different pace.</summary>
    [Setting("Varied walking pace", Hint = "Everyone walks at a slightly different pace (up to 12% slower), and people walking on their own now and then slow to a stroll for a few seconds. Running is never slowed.")]
    public bool VariedPace { get; set; } = true;

    /// <summary>Idea 20 (1.3.0): the debug view.</summary>
    [Setting("Show shapes", Hint = "See the shapes: leaders glow in their group's colour (blue soldiers, yellow caravans, green travellers, red bandits, brown herds), walkers on their place glow dimmer, walkers away from their place glow white. A key for it can be set under Controls.")]
    public bool ShowShapes { get; set; }

    /// <summary>The settings as the mod reads them.</summary>
    internal Options ToOptions() => new(
        Enabled: Enabled,
        Pace: Array.IndexOf(PaceChoices, Pace) switch { 1 => PaceMode.KeepSpeed, 2 => PaceMode.Off, _ => PaceMode.Walk },
        Shapes: Shapes,
        Spacing: Math.Clamp(Spacing, 50, 150) / 100f,
        IncludeHerds: IncludeHerds,
        Talk: Talk,
        VariedPace: VariedPace,
        ShowShapes: ShowShapes,
        Gather: Gather,
        CloseUp: CloseUp);
}

/// <summary>
/// The settings as the mod reads them: one immutable object, replaced whole when a setting changes, read anywhere through <see cref="Current"/>.
/// </summary>
/// <param name="Living">Shapes that move a little (idea 9). Not a setting: the offline checks turn it off to compare places with the layout.</param>
internal sealed record Options(bool Enabled = true, PaceMode Pace = PaceMode.Walk, bool Shapes = true, float Spacing = 1f, bool IncludeHerds = false,
    bool Talk = true, bool VariedPace = true, bool ShowShapes = false, bool Living = true, bool Gather = true, bool CloseUp = true)
{
    /// <summary>
    /// The settings now (set at Initialize and on every change).
    /// </summary>
    internal static volatile Options Current = new();

    /// <summary>
    /// One line for the log.
    /// </summary>
    internal string Describe() =>
        Enabled ? $"on, pace {Pace}, shapes {(Shapes ? "on" : "off")}, spacing {Spacing * 100:0}%, herds {(IncludeHerds ? "on" : "off")}, " +
                  $"talk {(Talk ? "on" : "off")}, varied pace {(VariedPace ? "on" : "off")}, show shapes {(ShowShapes ? "on" : "off")}, " +
                  $"gather {(Gather ? "on" : "off")}, close up {(CloseUp ? "on" : "off")}" : "off";
}
