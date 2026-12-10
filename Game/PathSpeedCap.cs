using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Movement;

namespace NpcWalkPattern.Game;

/// <summary>
/// Postfix on the private MovementSystem.PathSpeed(World world, int i, in CharacterHot p, in CharacterHot n, CharacterCold cold): the smaller of the
/// game's speed and our cap, unless the game's threat check says this walker runs (design 6.4), then times the walker's own pace while it walks
/// (idea 17, 1.3.0). Runs in the PARALLEL Move step: reads only the published tables and slot i. Two dictionary reads, no allocation; MoveThreat
/// is asked only when a cap exists.
/// </summary>
internal static class PathSpeedCap
{
    /// <summary>Meitou.Simulation.Ai.MoveThreat.Runs(World, int, byte, CharacterCold) (internal), or null.</summary>
    internal static Func<World, int, byte, CharacterCold, bool>? MoveThreatRuns;

    internal static MethodBase? Target() =>
        AccessTools.Method(typeof(MovementSystem), "PathSpeed",
            [typeof(World), typeof(int), typeof(CharacterHot).MakeByRefType(), typeof(CharacterHot).MakeByRefType(), typeof(CharacterCold)]);

    /// <summary>Binds MoveThreat; returns the missing member's name or null.</summary>
    internal static string? Missing()
    {
        var type = AccessTools.TypeByName("Meitou.Simulation.Ai.MoveThreat");
        var runs = type is null ? null : AccessTools.Method(type, "Runs", [typeof(World), typeof(int), typeof(byte), typeof(CharacterCold)]);
        if (runs is null || runs.ReturnType != typeof(bool)) return "Meitou.Simulation.Ai.MoveThreat.Runs(World, int, byte, CharacterCold)";
        MoveThreatRuns = (Func<World, int, byte, CharacterCold, bool>)Delegate.CreateDelegate(typeof(Func<World, int, byte, CharacterCold, bool>), runs);
        return null;
    }

    public static void Postfix(World world, int i, CharacterCold cold, ref float __result)
    {
        if (cold.IsPlayer || PaceStep.Current is not { } pace) return;
        var caps = pace.Caps;
        var gaits = pace.Gaits;
        if (caps.Count == 0 && gaits.Count == 0) return;
        var id = world.Characters.IdOf(i);

        if (caps.Count > 0 && caps.TryGetValue(id, out float cap) && cap < __result
            && MoveThreatRuns?.Invoke(world, i, world.Characters.Next[i].Task, cold) != true)
            __result = cap;

        // Idea 17: each walker's own pace, and the odd stroll. Only someone the game has WALKING (walk mode, or following its leader) at walking
        // speed: never anyone running, fleeing, fighting, carrying or in a squad told to hurry, even when its top speed is below the walk (an
        // injured or crawling NPC on the run), and never someone the game's threat check makes run.
        if (gaits.Count > 0 && gaits.TryGetValue(id, out var g) && Walking(world, i, cold))
        {
            ref readonly var n = ref world.Characters.Next[i];
            bool stroll = g.MayStroll && n.Task != (byte)CharacterTask.Follow;   // the published flag is up to 3 s old; the task is this tick's
            __result = Pure.Gait.Apply(__result, world.Characters.Previous[i].WalkSpeed, g.Pace, stroll, g.Period, g.Phase, world.Tick);
        }
    }

    /// <summary>True when the game moves slot i at a walk: no sandbox override, walk mode or a follower, not carrying, not in combat, its squad
    /// not forced faster, and the threat check not making it run. The engine's own order of these (MovementSystem.PathSpeed).</summary>
    static bool Walking(World world, int i, CharacterCold cold)
    {
        ref readonly var n = ref world.Characters.Next[i];
        if (cold.ModeOverride is not null || cold.SpeedOverride > 0 || cold.InCombat || !cold.Carrying.IsNone) return false;
        if (n.Task != (byte)CharacterTask.Follow && n.Mode != SpeedMode.Walk) return false;
        if (cold.Ai?.Squad is { ForceSpeed: < Squad.NoForceSpeed } forcing && forcing.ForceSpeed > SpeedMode.Walk) return false;
        return MoveThreatRuns?.Invoke(world, i, n.Task, cold) != true;
    }
}
