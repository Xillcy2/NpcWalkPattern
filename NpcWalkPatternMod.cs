using Meitou.Modding;
using Meitou.Simulation;

namespace NpcWalkPattern;

/// <summary>
/// NPC Walk Pattern: NPC groups walk in shapes that suit them, squeeze in narrow places, and walk unless there is a reason to run. See README.txt.
/// </summary>
/// <remarks>
/// Meitou makes this class (meitou.json "entry") and calls <see cref="Initialize"/> once per game session, on a background thread, after the game
/// data is loaded and before the first world exists. Registering (systems, settings, UI, F10 rows, patches) only works inside Initialize. If it
/// throws, the game drops everything the mod registered and removes its patches, so a missing game member must switch a part off, never throw.
/// </remarks>
public sealed class NpcWalkPatternMod : IMod
{
    /// <summary>
    /// The context, for code on other threads (keys, console) that queues commands or logs.
    /// </summary>
    internal static ModContext? Context;

    /// <summary>
    /// Registers everything and logs one "ready" line saying which parts are on.
    /// </summary>
    public void Initialize(ModContext c)
    {
        Context = c;
        var on = new List<string>();
        var off = new List<string>();

        // Settings: one group under Esc > Settings > Mods. One bad setting refuses the whole mod: NpcWalkPatternCheck builds the group offline.
        var settings = new NpcWalkPatternSettings();
        var group = c.AddSettings(settings);
        Options.Current = settings.ToOptions();
        group.Changed += _ => Options.Current = settings.ToOptions();

        // Systems: made again for every world (each new game and load). They save nothing (design 6.6).
        // 1.4.0: the formation step reads the game's senses (idea 6) and leaves speaking characters unturned (idea 12).
        c.AddSystem("npcwalkpattern-formation", b => new Game.FormationStep(b.Data, null,
            b.Find<Meitou.Simulation.Aggro.AggroSystem>() is { } aggro ? new Game.GameThreats(aggro) : null,
            b.Find<Meitou.Simulation.Dialogue.DialogueSystem>() is { } talk ? new Game.GameSpeech(talk) : null), SystemAnchor.End);
        c.AddSystem("npcwalkpattern-pace", b => new Game.PaceStep(b.Data), SystemAnchor.End);
        c.AddSystem("npcwalkpattern-talk", b => new Game.TalkStep(b.Data,
            b.Find<Meitou.Simulation.Dialogue.DialogueSystem>() is { } dialogue ? new Game.GameSpeech(dialogue) : null), SystemAnchor.End);

        // The lines are English: in another language the mod keeps quiet (the Talk setting stays as it is).
        Game.TalkStep.English = c.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        if (!Game.TalkStep.English) off.Add($"talk (the game is in {c.Language}; the lines are English)");

        // Show shapes (idea 20): drawn on the game's frame; its key is offered unbound under Controls.
        c.AddFrame(Game.ShapeView.Frame);
        try
        {
            c.AddKeyAction("show-shapes", "NPC Walk Pattern: show shapes", _ => Game.ShapeView.Flip());
            on.Add("show-shapes key");
        }
        catch (Exception e)
        {
            off.Add($"show-shapes key ({e.GetBaseException().Message})");
        }

        // Patches: each hook is a part. A member this game version lacks leaves the part off with a reason; the game goes on.
        foreach (var hook in Hooks.All)
        {
            if (Hooks.Problem(hook) is { } problem)
            {
                off.Add($"{hook.Name} ({problem})");
                if (hook.Name == "pace") Game.PaceStep.On = false;
                continue;
            }

            try
            {
                c.Harmony.Patch(hook.Find()!, hook.Prefix, hook.Postfix);
                on.Add(hook.Name);
            }
            catch (Exception e)
            {
                off.Add($"{hook.Name} (patch refused: {e.GetBaseException().Message})");
                if (hook.Name == "pace") Game.PaceStep.On = false;
            }
        }

        // F10 rows: the mod's state in game, and a way to try it by hand.
        c.AddDebugCommand("NPC Walk Pattern: status", _ => Status());
        // The console command, so a script can drive the mod: the agent channel (MeitouClient --control-dir) runs each line through the dev console,
        // and F10 rows cannot be scripted. Runs on the window thread: reads only what the systems published.
        c.AddConsoleCommand("npcwalk", "npcwalk status | npcwalk dump | npcwalk show", "NPC Walk Pattern: shaped groups, squeezes, held leaders, talk; show flips the shape view", RunConsole);

        c.Log($"ready {c.Manifest.Version}: {Options.Current.Describe()}; on: {Join(on)}; off: {Join(off)}");
    }

    /// <summary>
    /// The status line (F10 row and the console command). Window thread: reads only what the system published.
    /// </summary>
    internal static string Status() =>
        Game.FormationStep.Current is { } f
            ? $"NPC Walk Pattern {(Options.Current.Enabled ? "on" : "OFF")}: {f.StatusText}; {Game.PaceStep.Current?.StatusText ?? "pace: no world"}; " +
              $"{Game.TalkStep.Current?.StatusText ?? "talk: no world"}{(Game.ShapeView.Visible ? "; showing shapes" : "")}"
            : "NPC Walk Pattern: no world yet";

    /// <summary>
    /// <c>npcwalk status</c> and <c>npcwalk dump</c>.
    /// </summary>
    static string RunConsole(ConsoleCommandContext d)
    {
        string verb = d.Arguments.Count > 0 ? d.Arguments[0].ToLowerInvariant() : "status";
        return verb switch
        {
            "status" => Status(),
            "dump" => Dump(),
            "show" => Game.ShapeView.Flip(),
            _ => "npcwalk: status | dump | show",
        };
    }

    /// <summary>
    /// One line per shaped group (window thread).
    /// </summary>
    internal static string Dump() => Game.FormationStep.Current?.DumpText ?? "NPC Walk Pattern: no world yet";

    static string Join(List<string> parts) => parts.Count == 0 ? "none" : string.Join(", ", parts);
}
