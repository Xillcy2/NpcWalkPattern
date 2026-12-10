using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using NpcWalkPattern.Pure;

namespace NpcWalkPattern.Game;

/// <summary>
/// Idea 20 (2026-12-07): see the shapes. Each shaped group's leader glows in its group's colour, its walkers on their place glow dimmer, walkers
/// away from their place glow white. Display only, on the game's frame (host thread): it reads only what <see cref="FormationStep"/> published and
/// never touches the world. On with the setting "Show shapes", or flipped by its key (Controls) or <c>npcwalk show</c>.
/// </summary>
internal static class ShapeView
{
    /// <summary>Flipped by the key and the console command (the setting stays as the player left it).</summary>
    internal static volatile bool Flipped;

    /// <summary>Whether the view is on now (read by the formation step to publish its list).</summary>
    internal static bool Visible => Options.Current.Enabled && (Options.Current.ShowShapes ^ Flipped);

    /// <summary>The game allows 256 glowing targets at once; the nearest to the camera are shown.</summary>
    internal const int MostShown = 240;

    /// <summary>Glows are renewed this often (seconds of frame time) and last <see cref="GlowSeconds"/>, so a walker that drops off fades out.</summary>
    const double Every = 0.4;
    /// <summary>Game seconds a glow lasts: long enough that renewals every 0.4 real seconds keep it lit up to game speed 5.</summary>
    const float GlowSeconds = 2.5f;
    /// <summary>Real seconds since the view started: ModFrame.Seconds is the time since the LAST frame, not a clock (review of 1.3.0).</summary>
    static double _clock;

    static double _next;
    static FormationStep? _of;
    static readonly HashSet<CharacterId> Lit = [];

    internal static Vector3 Colour(GroupKind kind) => kind switch
    {
        GroupKind.Soldiers => new(0.3f, 0.5f, 1f),
        GroupKind.Caravan => new(1f, 0.8f, 0.2f),
        GroupKind.Travellers => new(0.3f, 1f, 0.4f),
        GroupKind.Bandits => new(1f, 0.25f, 0.25f),
        _ => new(0.7f, 0.5f, 0.3f),
    };

    /// <summary>Strength and colour of one shown character.</summary>
    internal static (Vector3 Colour, float Strength) Look(FormationStep.Shown s) => s.Role switch
    {
        FormationStep.ShownRole.Leader => (Colour(s.Kind), 2f),
        FormationStep.ShownRole.SqueezedLeader => (Colour(s.Kind), 3.5f),
        FormationStep.ShownRole.OnPlace => (Colour(s.Kind), 0.8f),
        _ => (Vector3.One, 0.8f),
    };

    /// <summary>The frame hook (ModContext.AddFrame).</summary>
    internal static void Frame(ModFrame frame)
    {
        var context = NpcWalkPatternMod.Context;
        if (context is null) return;
        var step = FormationStep.Current;
        if (!ReferenceEquals(step, _of)) { Lit.Clear(); _of = step; }   // a new world drops every glow itself

        if (!Visible || step is null)
        {
            if (Lit.Count > 0)
            {
                foreach (var id in Lit) context.StopGlow(GlowTarget.Character(id));
                Lit.Clear();
            }
            return;
        }
        _clock += Math.Max(0, frame.Seconds);
        if (_clock < _next) return;
        _next = _clock + Every;

        var eye = frame.CameraTarget;
        var shown = step.ShownNow;
        var nearest = shown.Length <= MostShown ? shown
            : [.. shown.OrderBy(s => Vector3.DistanceSquared(s.At, eye)).Take(MostShown)];
        Lit.Clear();
        foreach (var s in nearest)
        {
            var (colour, strength) = Look(s);
            if (context.Glow(GlowTarget.Character(s.Id), colour, GlowSeconds, strength)) Lit.Add(s.Id);
        }
    }

    /// <summary>The key action and <c>npcwalk show</c>: flips the view; returns the new state as words.</summary>
    internal static string Flip()
    {
        Flipped = !Flipped;
        return Visible ? "NPC Walk Pattern: showing shapes (leaders blue soldiers, yellow caravans, green travellers, red bandits; white = off its place)"
            : "NPC Walk Pattern: shapes hidden";
    }
}
