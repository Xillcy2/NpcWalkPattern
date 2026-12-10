using System.Reflection;
using HarmonyLib;

namespace NpcWalkPattern;

/// <summary>
/// One Harmony patch and the game members it needs.
/// </summary>
/// <param name="Name">For the log's on/off list.</param>
/// <param name="Wanted">The members, as a person would look them up in the source (said when one is missing).</param>
/// <param name="Find">The method to patch, or null when this game lacks it.</param>
/// <param name="Prefix">Runs before the method (may skip it).</param>
/// <param name="Postfix">Runs after the method (may change its result).</param>
/// <param name="Also">The other members the patch reads, null when all are there, else the first missing one.</param>
internal sealed record Hook(string Name, string Wanted, Func<MethodBase?> Find, HarmonyMethod? Prefix = null, HarmonyMethod? Postfix = null,
    Func<string?>? Also = null);

/// <summary>
/// Everything the mod patches, found BY NAME, in one place.
/// </summary>
/// <remarks>
/// A by-name lookup that finds nothing fails SILENTLY: no compile error, no exception, the patch just never runs. Game updates rename and move
/// members often (0.17.2 split PlayerInterface into part classes and renamed fields and enum members; 0.17.3 moved more). So Initialize turns a
/// missing member into an "off" part with a log line, and NpcWalkPatternCheck resolves and applies every hook offline against each game you support.
/// Patch methods big enough not to be inlined: a patch on an inlined method silently does nothing.
/// </remarks>
internal static class Hooks
{
    /// <summary>
    /// The hooks, in the order Initialize applies them.
    /// </summary>
    internal static readonly Hook[] All =
    [
        new("pace", "Meitou.Simulation.Movement.MovementSystem.PathSpeed(World, int, in CharacterHot, in CharacterHot, CharacterCold)",
            Game.PathSpeedCap.Target, Postfix: new HarmonyMethod(typeof(Game.PathSpeedCap), nameof(Game.PathSpeedCap.Postfix)),
            Also: Game.PathSpeedCap.Missing),
    ];

    /// <summary>
    /// Why a hook cannot be applied in this game, or null when it can.
    /// </summary>
    internal static string? Problem(Hook hook)
    {
        if (hook.Find() is null) return $"not in this game: {hook.Wanted}";

        return hook.Also?.Invoke() is { } missing ? $"not in this game: {missing}" : null;
    }
}
