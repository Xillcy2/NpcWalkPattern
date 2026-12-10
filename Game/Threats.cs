using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Perception;

namespace NpcWalkPattern.Game;

/// <summary>Idea 6 (1.4.0): whether a character senses an enemy near it. The game's senses in play; a stand-in in the offline checks.</summary>
internal interface IThreats
{
    /// <summary>True when the character in <paramref name="slot"/> saw or heard, at its last look, an enemy within <paramref name="range"/> units.</summary>
    bool Near(World world, int slot, float range);
}

/// <summary>
/// The game's own senses (<see cref="AggroSystem.SensesOf"/>, Perception/Senses.cs): an entry seen or heard at the character's last look, tagged
/// enemy, not down or dead (Ko) and not imprisoned, whose last sensed place is within the range. So the game's own rules decide who is an enemy
/// (disguises, slaves and their owners, temporary enemies) and what is sensed (sight, light, buildings). Read in SlowWorld, after the look's Act.
/// </summary>
internal sealed class GameThreats(AggroSystem aggro) : IThreats
{
    public bool Near(World world, int slot, float range)
    {
        if (aggro.SensesOf(slot) is not { Enemies: > 0 } senses || senses.NearestEnemy > range * range) return false;
        var me = world.Characters.Previous[slot].Position;
        foreach (var e in senses.Entries)
        {
            if (!e.Now || (e.Tags & SenseTag.Enemy) == 0 || (e.Tags & (SenseTag.Ko | SenseTag.Imprisoned)) != 0) continue;
            float dx = e.Place.X - me.X, dz = e.Place.Z - me.Z;
            if (dx * dx + dz * dz <= range * range) return true;
        }
        return false;
    }
}
