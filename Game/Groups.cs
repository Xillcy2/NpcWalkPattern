using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using NpcWalkPattern.Pure;

namespace NpcWalkPattern.Game;

/// <summary>
/// One NPC group as the steps see it. <paramref name="Ids"/> and <paramref name="Members"/> line up (followers only, in slot order);
/// <paramref name="Head"/> is the leader, who keeps (0, 0). <paramref name="WalkerSeeds"/> line up with the members (<see cref="Gait.WalkerSeed"/>).
/// <paramref name="FactionType"/> is the squad faction's fundamental type (0 when unknown).
/// </summary>
internal sealed record GroupView(Squad Squad, CharacterId Head, int HeadSlot, Member[] Members, CharacterId[] Ids, ulong Seed, GroupKind Kind,
    bool Fighting, bool Fleeing, ulong[] WalkerSeeds, int FactionType);

/// <summary>Reads the world: which squads qualify, their members, seed inputs and kind. No decisions beyond design 6.1's filter.</summary>
internal static class Groups
{
    /// <summary>
    /// Design 6.1 + facts: an NPC squad whose leader is alive and loaded (not dormant), not the player's, not driven by another mod, not on a
    /// campaign (its members walk on their own, facts Q3), with at least 2 followers the faction formation already slots (only those can take a
    /// mod place, facts Q3): 3 or more members with the leader. An all-animal group (a herd) only with the setting. Squads come in id order
    /// (deterministic).
    /// </summary>
    internal static IEnumerable<GroupView> Qualifying(World world, PopulationData? data, Options o, KindCache kinds)
    {
        var table = world.Characters;
        foreach (var squad in world.Squads.All)
        {
            if (squad.Dead || squad.Leader.IsNone || squad.Faction == world.Player.Faction) continue;
            if (!table.IsAlive(squad.Leader)) continue;
            int headSlot = squad.Leader.Slot;
            if (table.Previous[headSlot].Dormant || table.Cold(headSlot) is not { } head || head.IsPlayer) continue;
            if (ModDriven(world, squad) || OnCampaign(world, squad)) continue;

            var ids = new List<CharacterId>();
            foreach (var id in squad.FormationSlots.Keys)
                // A live member can lack its cold record for a moment (live run 2026-12-07: SquadRegistry.IsAnimal threw on one at tick 24120).
                if (id != squad.Leader && table.IsAlive(id) && !table.Previous[id.Slot].Dormant && table.Cold(id.Slot) is not null) ids.Add(id);
            if (ids.Count < 2) continue;
            ids.Sort((a, b) => a.Slot.CompareTo(b.Slot));

            var members = new Member[ids.Count];
            var walkerSeeds = new ulong[ids.Count];
            int people = SquadRegistry.IsAnimal(head) ? 0 : 1, animals = 0;
            bool fighting = head.InCombat, fleeing = head.Fleeing;
            for (int k = 0; k < ids.Count; k++)
            {
                var c = table.Cold(ids[k].Slot)!;
                bool animal = SquadRegistry.IsAnimal(c);
                bool slave = c.Role == (int)SquadRole.Slave || c.SlaveState == 1;
                members[k] = new Member(Radius(c), animal, slave);
                walkerSeeds[k] = WalkerSeed(c);
                if (animal) animals++; else if (!slave) people++;
                fighting |= c.InCombat;
                fleeing |= c.Fleeing;
            }

            var kind = kinds.Of(data, squad, people, animals);
            if (kind == GroupKind.Herd && !o.IncludeHerds) continue;

            ulong seed = Seeds.Of(squad.TemplateId ?? "", head.RecordId ?? "", head.Name ?? "");
            yield return new GroupView(squad, squad.Leader, headSlot, members, ids.ToArray(), seed, kind, fighting, fleeing, walkerSeeds,
                kinds.DataFacts(data, squad).FactionType);
        }
    }

    /// <summary>A character's walker seed (<see cref="Gait.WalkerSeed"/>): record, name and body; nothing written to the save.</summary>
    internal static ulong WalkerSeed(CharacterCold c) =>
        c.Stats is { } s ? Gait.WalkerSeed(c.RecordId, c.Name, s.Strength, s.Dexterity, s.Toughness, s.Scale) : Gait.WalkerSeed(c.RecordId, c.Name, 0, 0, 0, 1);

    /// <summary>A body's radius in world units: the race's pathfind footprint x the body's size (the game's shape and steering radius).</summary>
    internal static float Radius(CharacterCold? c) => Meitou.Simulation.Combat.CombatSteering.Radius(c);

    /// <summary>Facts Q2: squads a code mod drives (autonomy, dormancy, its own formation slots, held or spawned platoons).</summary>
    internal static bool ModDriven(World world, Squad s) =>
        s.Autonomous || s.AutonomyOwner != null || s.Independent || s.Dormant
        || (s.ModFormationSlots is { Count: > 0 } && !FormationStep.SentBySelf(s))
        || (s.PlatoonId >= 0 && world.Platoons.Find(s.PlatoonId) is { } p && (p.Held || p.HoldOwner != null || p.ModSpawned));

    /// <summary>Facts Q3: a war or raid platoon (its members walk to the campaign point on their own and keep the campaign's pace).</summary>
    internal static bool OnCampaign(World world, Squad s) =>
        s.PlatoonId >= 0 && !s.Pinned && !s.Wild && world.Platoons.Find(s.PlatoonId)?.Campaign is not null;

    /// <summary>The Hub's centre (town record 18919-Newwworld.mod), or null when the data has no such town.</summary>
    internal static Vector3? HubCentre(PopulationData? data) =>
        data?.Sites.FirstOrDefault(s => s.Record.Id == "18919-Newwworld.mod") is { } site ? site.Position : null;

    /// <summary>Design 6.4 reasons the step can see (MoveThreat is asked by the speed postfix itself): fighting, fleeing, carrying someone, or a
    /// leader task that chases, attacks, answers an alarm, guards against intruders or carries someone out of town.</summary>
    internal static bool Reason(World world, GroupView g)
    {
        if (g.Fighting || g.Fleeing) return true;
        var head = world.Characters.Cold(g.HeadSlot);
        if (head is null) return false;
        if (!head.Carrying.IsNone || head.CombatRunning) return true;
        return head.Running is { } run && RunRows.Contains(run.Row);
    }

    /// <summary>Running rows that move on purpose at speed (facts Q7).</summary>
    static readonly HashSet<TaskType> RunRows =
    [
        TaskType.MeleeAttack, TaskType.FocusedMeleeAttack, TaskType.ChooseEnemyAndAttack, TaskType.ChooseAttackerOfAlly,
        TaskType.AttackCharactersAttacker, TaskType.AttackAttackersOf, TaskType.ProtectAllies, TaskType.AttackEnemies, TaskType.Protection,
        TaskType.AttackEnemiesAndNeutrals, TaskType.AttackTown, TaskType.AttackTroubleMakers, TaskType.AttackEnemiesOfMySlavemaster,
        TaskType.Chase, TaskType.UnprovokedFocusedMeleeAttack, TaskType.ProtectOwnSquad, TaskType.HuntMyThief, TaskType.HuntBounties,
        TaskType.MeleeAttackAnimal, TaskType.DefeatSquadLimitChaseRange, TaskType.RangedAttack, TaskType.RangedAttackFocused,
        TaskType.RangedAttackFocusedUnprovoked, TaskType.ProtectAlliesStayInTown,
        TaskType.InvestigateAlarms, TaskType.InvestigateAlarmsAlliesOnly,
        TaskType.PickupIntruders, TaskType.TakeIntruderOutside, TaskType.PickupIntrudersTown, TaskType.TakeIntruderOutsideTown,
        TaskType.RunAroundTownLookingForPeople, TaskType.RunAway, TaskType.RunAwayForced, TaskType.RunAwayHometown, TaskType.RetreatHometown,
        TaskType.EscapeKidnap,
    ];
}

/// <summary>Template facts straight from the game data (offline check "kinds-data"; the running game reads the squad's own faction instead).</summary>
internal static class TemplateFacts
{
    /// <summary>
    /// The template's first <c>faction</c> → its FACTION <c>fundamental type</c>; <c>is trader</c>; people = the most of <c>leader</c>, <c>squad</c>
    /// and <c>squad2</c> (max of each entry's two counts) plus random characters; animals = the most of <c>animals</c> and <c>animals2</c>.
    /// </summary>
    internal static (int FactionType, bool IsTrader, int People, int Animals) DataFacts(Meitou.Data.GameDatabase db, Meitou.Data.GameRecord template)
    {
        int type = 0;
        if (template.GetReferences("faction") is { Count: > 0 } f && db.Find(f[0].TargetStringId) is { } faction) type = faction.GetInt("fundamental type");
        int Most(string list) => template.GetReferences(list).Sum(r => Math.Max(r.Values.Value0, r.Values.Value1));
        int people = Most("leader") + Most("squad") + Most("squad2")
            + Math.Max(template.GetInt("num random chars"), template.GetInt("num random chars max"));
        return (type, template.GetBool("is trader"), people, Most("animals") + Most("animals2"));
    }
}

/// <summary>Group kinds from the data (design 6.2), cached per (template, faction): the data never changes during a world.</summary>
internal sealed class KindCache
{
    readonly Dictionary<(string, int), (int Type, bool Trader)> _facts = [];

    /// <summary>For the offline check: the faction type and trader flag of a squad without game data.</summary>
    internal Func<Squad, (int FactionType, bool IsTrader)>? Override;

    internal GroupKind Of(PopulationData? data, Squad squad, int people, int animals)
    {
        var (type, trader) = DataFacts(data, squad);
        return Kinds.Classify(type, trader, people, animals);
    }

    internal (int FactionType, bool IsTrader) DataFacts(PopulationData? data, Squad squad)
    {
        if (Override is { } o) return o(squad);
        var key = (squad.TemplateId ?? "", squad.Faction);
        if (_facts.TryGetValue(key, out var f)) return f;
        int type = data is not null && squad.Faction >= 0 && squad.Faction < data.Factions.Count ? (int)data.Factions[squad.Faction].FundamentalType : 0;
        bool trader = data?.Db.Find(key.Item1) is { } r && r.GetBool("is trader");
        return _facts[key] = (type, trader);
    }
}
