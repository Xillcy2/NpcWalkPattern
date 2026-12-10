using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Population;
using NpcWalkPattern.Pure;

namespace NpcWalkPattern.Game;

/// <summary>Where the lines go: the game's speech bubbles, or a recorder in the offline checks.</summary>
internal interface ISpeech
{
    /// <summary>Whether <paramref name="who"/> is free to talk (no line on show, in no conversation).</summary>
    bool Free(CharacterId who);

    /// <summary>Says the turns in order, each speaker turning to the one it talks to.</summary>
    void Chain(World world, IReadOnlyList<(CharacterId Speaker, string Text, CharacterId Facing)> turns);
}

/// <summary>The game's speech bubbles (DialogueSystem, docs/modding.md "Speech bubbles"): background talk that never holds a character from the
/// game's own conversations, and is never written to the dialogue log.</summary>
internal sealed class GameSpeech(DialogueSystem dialogue) : ISpeech
{
    public bool Free(CharacterId who) => !dialogue.IsSpeaking(who) && !dialogue.IsInConversation(who);

    public void Chain(World world, IReadOnlyList<(CharacterId Speaker, string Text, CharacterId Facing)> turns) =>
        dialogue.StartChain(world, [.. turns.Select(t => new SpeechTurn(t.Speaker, t.Text)
        {
            Options = new SpeechOptions { Facing = t.Facing, Holds = false },
            PauseAfter = 0.3f,
        })]);
}

/// <summary>
/// Ideas 14 and 21 (2026-12-07). Every half second, for each qualifying NPC group: the leader calls out when someone falls far behind ("Keep up!",
/// and the straggler answers), when it stops after a long walk, and when it moves off after standing a while; and two groups whose leaders pass
/// close greet each other (comrades, friends, strangers, or a cold word between enemies; a much lower rank speaks first, politely). Display only:
/// nothing is saved; who speaks and when comes from the world and the groups' seeds, never from chance or time. Nobody talks in a fight, while
/// fleeing or chasing, or while in a conversation.
/// </summary>
internal sealed class TalkStep : ITickSystem
{
    internal static volatile TalkStep? Current;

    /// <summary>False when the game is not in English (the lines are English).</summary>
    internal static volatile bool English = true;

    internal const int Every = 15;

    /// <summary>Ticks a group keeps quiet after it said something (45 s), and after a halt or move-off line (90 s).</summary>
    internal const long QuietAfterCall = 1350, QuietAfterStop = 2700;

    /// <summary>A halt line only after walking this long (20 s) and standing this long (2 s); a move-off line only after standing 15 s.</summary>
    internal const long LongWalk = 600, StoodStill = 60, LongStand = 450;

    /// <summary>Two groups whose leaders come this close (8 m) while closing in greet each other; the same two not again for 5 minutes.</summary>
    internal const float GreetRange = 80;
    internal const long PairQuiet = 9000;

    /// <summary>At most this many lines start in one step (so a crowded town does not burst into talk at once).</summary>
    internal const int MostPerStep = 2;

    internal volatile string StatusText = "talk: no groups yet";

    /// <summary>Microseconds the last step took.</summary>
    internal long LastStepMicros;
    internal int KeepUps, Halts, MoveOffs, Greetings, Meetings, Alerts;

    readonly PopulationData? _data;
    readonly ISpeech? _speech;
    readonly KindCache _kinds;
    Options _options = Options.Current;
    long _nextTick;
    readonly Dictionary<int, GroupTalk> _groups = [];
    readonly Dictionary<(int, int), long> _pairs = [];

    sealed class GroupTalk
    {
        public long MovingSince = -1, StandingSince = -1, LastLine = long.MinValue / 2, LastWalk, AlertHandled = -1;
        public bool Waiting, HaltSaid = true, MoveSaid = true;
    }

    public TalkStep(PopulationData? data, ISpeech? speech, KindCache? kinds = null)
    {
        _data = data;
        _speech = speech;
        _kinds = kinds ?? new KindCache();
        Current = this;
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands) => _options = Options.Current;

    public void SlowWorld(World world)
    {
        if (world.Tick < _nextTick) return;
        _nextTick = world.Tick + Every;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { Step(world); }
        finally { LastStepMicros = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1_000_000 / System.Diagnostics.Stopwatch.Frequency; }
    }

    void Step(World world)
    {
        if (_speech is null) { StatusText = "talk OFF (no speech bubbles in this game)"; return; }
        if (!_options.Enabled || !_options.Talk) { StatusText = "talk off (setting)"; return; }
        if (!English) { StatusText = "talk off (the game is not in English)"; return; }

        long tick = world.Tick;
        int budget = MostPerStep;
        var prev = world.Characters.Previous;
        var leaders = new List<(GroupView G, Vector2 At, Vector2 V, int Rank)>();
        var seen = new HashSet<int>();

        foreach (var g in Groups.Qualifying(world, _data, _options, _kinds))
        {
            seen.Add(g.Squad.Id);
            var st = _groups.TryGetValue(g.Squad.Id, out var found) ? found : _groups[g.Squad.Id] = new GroupTalk();
            var head = prev[g.HeadSlot];
            var v = new Vector2(head.Velocity.X, head.Velocity.Z);
            bool moving = v.Length() > Squeeze.MovingSpeed;

            if (moving)
            {
                if (st.MovingSince < 0) st.MovingSince = tick;
                if (st.StandingSince >= 0 && tick - st.StandingSince >= LongStand) st.MoveSaid = false;   // a long stand just ended
                st.StandingSince = -1;
                st.HaltSaid = true;
            }
            else
            {
                if (st.StandingSince < 0)
                {
                    st.StandingSince = tick;
                    st.LastWalk = st.MovingSince >= 0 ? tick - st.MovingSince : 0;
                    st.HaltSaid = st.LastWalk < LongWalk;   // only a stop after a long walk earns a halt line
                    st.MoveSaid = true;
                }
                st.MovingSince = -1;
            }

            if (Groups.Reason(world, g)) { st.Waiting = false; continue; }   // fighting, fleeing, chasing, alarms: no talk
            var rank = Rank.Of(g.FactionType, false, g.Kind == GroupKind.Soldiers);
            leaders.Add((g, new Vector2(head.Position.X, head.Position.Z), v, rank));

            // Idea 6 (1.4.0): the group just closed up near an enemy; the leader may say so. Decided once per alert, said or not.
            if (FormationStep.Current?.AlertStartsNow is { Count: > 0 } alerts && alerts.TryGetValue(g.Squad.Id, out long alertAt)
                && alertAt > st.AlertHandled)
            {
                st.AlertHandled = alertAt;
                if (budget > 0 && tick - alertAt <= Every * 2 && tick - st.LastLine >= QuietAfterCall && Chance(g.Seed, alertAt, 0.6f)
                    && _speech.Free(g.Head))
                {
                    _speech.Chain(world, [(g.Head, Lines.Pick(Lines.Alert(g.Kind), g.Seed ^ (ulong)alertAt), CharacterId.None)]);
                    st.LastLine = tick; Alerts++; budget--;
                    continue;
                }
            }
            if (budget == 0) continue;

            // "Keep up!": someone fell far behind and the pace part holds the leader for it.
            var lagger = moving && _options.Pace != PaceMode.Off ? PaceStep.FarthestLagger(world, g) : null;
            bool startsWaiting = lagger is not null && !st.Waiting;
            st.Waiting = lagger is not null;
            if (startsWaiting && tick - st.LastLine >= QuietAfterCall && Chance(g.Seed, tick, 0.7f) && _speech.Free(g.Head) && _speech.Free(lagger!.Value))
            {
                ulong h = g.Seed ^ (ulong)tick;
                _speech.Chain(world, [(g.Head, Lines.Pick(Lines.KeepUp(g.Kind), h), lagger.Value), (lagger.Value, Lines.Pick(Lines.Coming, h >> 7), g.Head)]);
                st.LastLine = tick; KeepUps++; budget--;
                continue;
            }

            // A halt after a long walk, once the leader has stood 2 s.
            if (!st.HaltSaid && st.StandingSince >= 0 && tick - st.StandingSince >= StoodStill)
            {
                st.HaltSaid = true;
                if (tick - st.LastLine >= QuietAfterStop && Chance(g.Seed, st.StandingSince, 0.6f) && _speech.Free(g.Head))
                {
                    _speech.Chain(world, [(g.Head, Lines.Pick(Lines.Halt(g.Kind), g.Seed ^ (ulong)st.StandingSince), CharacterId.None)]);
                    st.LastLine = tick; Halts++; budget--;
                    continue;
                }
            }

            // Moving off after a long stand, once the leader has walked 2 s.
            if (!st.MoveSaid && st.MovingSince >= 0 && tick - st.MovingSince >= StoodStill)
            {
                st.MoveSaid = true;
                if (tick - st.LastLine >= QuietAfterStop && Chance(g.Seed, st.MovingSince, 0.6f) && _speech.Free(g.Head))
                {
                    _speech.Chain(world, [(g.Head, Lines.Pick(Lines.MoveOff(g.Kind), g.Seed ^ (ulong)st.MovingSince), CharacterId.None)]);
                    st.LastLine = tick; MoveOffs++; budget--;
                }
            }
        }

        Greet(world, leaders, ref budget);

        foreach (int id in _groups.Keys.Where(id => !seen.Contains(id)).ToList()) _groups.Remove(id);
        foreach (var key in _pairs.Where(p => tick - p.Value >= PairQuiet).Select(p => p.Key).ToList()) _pairs.Remove(key);
        StatusText = $"talk on: {KeepUps} keep-ups, {Halts} halts, {MoveOffs} move-offs, {Greetings} greetings of {Meetings} meetings, {Alerts} warnings";
    }

    /// <summary>Idea 21: leaders of two groups passing close (and closing in) greet each other, once per 5 minutes per pair.</summary>
    void Greet(World world, List<(GroupView G, Vector2 At, Vector2 V, int Rank)> leaders, ref int budget)
    {
        long tick = world.Tick;
        for (int i = 0; i < leaders.Count && budget > 0; i++)
        for (int j = i + 1; j < leaders.Count && budget > 0; j++)
        {
            var (a, b) = (leaders[i], leaders[j]);
            var gap = b.At - a.At;
            if (gap.LengthSquared() > GreetRange * GreetRange) continue;
            bool anyMoving = a.V.Length() > Squeeze.MovingSpeed || b.V.Length() > Squeeze.MovingSpeed;
            if (!anyMoving || Vector2.Dot(gap, b.V - a.V) >= 0) continue;   // not closing in
            var key = (a.G.Squad.Id, b.G.Squad.Id);
            if (_pairs.ContainsKey(key)) continue;
            _pairs[key] = tick;   // decided once per meeting, said or not
            Meetings++;

            var sa = _groups[a.G.Squad.Id];
            var sb = _groups[b.G.Squad.Id];
            if (tick - sa.LastLine < QuietAfterCall || tick - sb.LastLine < QuietAfterCall) continue;

            var standing = StandingOf(a.G, b.G);
            float chance = standing switch { Standing.Comrades => 0.7f, Standing.Friends => 0.6f, Standing.Hostile => 0.5f, _ => 0.3f };
            if (!Chance(a.G.Seed ^ b.G.Seed, tick, chance)) continue;

            // Who speaks first: a much lower rank, politely; else the one the seed picks.
            bool deferential = standing != Standing.Hostile && Math.Abs(a.Rank - b.Rank) >= Rank.Deference;
            var (first, second) = deferential ? (a.Rank < b.Rank ? (a, b) : (b, a)) : (Chance(a.G.Seed ^ b.G.Seed, tick + 1, 0.5f) ? (a, b) : (b, a));
            if (!_speech!.Free(first.G.Head) || !_speech.Free(second.G.Head)) continue;

            var (opening, answer) = Lines.Greeting(standing, deferential);
            ulong h = a.G.Seed ^ (b.G.Seed << 1) ^ (ulong)tick;
            _speech.Chain(world, [(first.G.Head, Lines.Pick(opening, h), second.G.Head), (second.G.Head, Lines.Pick(answer, h >> 9), first.G.Head)]);
            sa.LastLine = sb.LastLine = tick;
            Greetings++;
            budget--;
        }
    }

    /// <summary>Same faction: comrades; allied (the game's relation 50 or more): friends; enemies by the game's rule: hostile; else strangers.</summary>
    internal Standing StandingOf(GroupView a, GroupView b)
    {
        int fa = a.Squad.Faction, fb = b.Squad.Faction;
        if (fa == fb && fa >= 0) return Standing.Comrades;
        if (_data?.Relations is not { } r || !r.Contains(fa) || !r.Contains(fb)) return Standing.Neutral;
        if (AggroSystem.IsEnemy(r, fa, fb) || AggroSystem.IsEnemy(r, fb, fa)) return Standing.Hostile;
        return r.IsAlly(fa, fb) ? Standing.Friends : Standing.Neutral;
    }

    /// <summary>A yes with probability <paramref name="share"/>, the same for the same seed and moment.</summary>
    static bool Chance(ulong seed, long moment, float share) => Buddies.Unit(Buddies.Mix(seed ^ (ulong)moment * 0x9E3779B97F4A7C15UL)) < share;
}
