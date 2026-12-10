using System.Reflection;
using HarmonyLib;
using Meitou.Modding;
using NpcWalkPattern;

// Offline checks of NPC Walk Pattern against the game it was built for (see NpcWalkPatternCheck.csproj). Exit code = the number of failures.
string gameDir = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GameDir")?.Value ?? "";
Console.WriteLine($"game: {gameDir}");

// The game DLLs this check references are copied beside it; anything they need in turn (Silk.NET, Bepu...) comes from the game folder.
AppDomain.CurrentDomain.AssemblyResolve += (_, e) => FromGame(gameDir, e.Name);

int failures = 0;
string mode = args.FirstOrDefault() ?? "all";

if (mode is "all" or "hooks") CheckHooks();
if (mode is "all" or "settings") CheckSettings();
if (mode is "all" or "unit") CheckUnit();
if (mode is "all" or "unit" or "ideas") IdeasCheck.Unit(Check);
if (mode is "all" or "unit" or "shapes") ShapesCheck.Unit(Check);
if (mode is "stretch")
{
    NpcWalkPattern.Options.Current = new NpcWalkPattern.Options(Shapes: true);
    var harmony = new Harmony("npcwalkpattern.stretch");
    harmony.Patch(Hooks.All[0].Find()!, postfix: Hooks.All[0].Postfix);
    foreach (var (v, l) in new[] { (false, false), (true, false), (false, true), (true, true) })
        Console.WriteLine($"stretch varied={v} living={l}: {WorldCheck.Stretch(v, l):0.0}");
    harmony.UnpatchAll("npcwalkpattern.stretch");
}
if (mode is "all" or "world") WorldCheck.Run(Check);
if (mode is "all" or "walk") WalkCheck.Run(Check);
if (mode is "kinds-data") KindsData.Run(Check);
if (mode is "bounds-table") BoundsTable();
if (mode is "frame") FrameTable();   // diagnostic: the probe's length/width of a perfectly held layout vs its designed ratio   // not in "all": loads the owner's whole mod list (slow)

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures;

void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
    if (!ok) failures++;
}

void CheckHooks()
{
    var harmony = new Harmony("npcwalkpattern.check");
    foreach (var hook in Hooks.All)
    {
        string? problem = Hooks.Problem(hook);
        Check(problem is null, $"{hook.Name}: {problem ?? Describe(hook.Find()!)}");
        if (problem is not null) continue;

        try
        {
            harmony.Patch(hook.Find()!, hook.Prefix, hook.Postfix);
            Check(true, $"{hook.Name}: patch applied");
        }
        catch (Exception e)
        {
            Check(false, $"{hook.Name}: patch refused: {e.GetBaseException().Message}");
        }
    }

    harmony.UnpatchAll("npcwalkpattern.check");
}

void CheckSettings()
{
    // The game builds the group with an internal constructor (ModSettingsGroup(modId, name, target)); it throws on a setting it refuses.
    try
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object?[] arguments = ["NpcWalkPattern", "NPC Walk Pattern", new NpcWalkPatternSettings()];
        var group = (ModSettingsGroup)Activator.CreateInstance(typeof(ModSettingsGroup), flags, null, arguments, null)!;
        var shown = group.Settings.Select(s => $"{s.Label} [{s.Kind}]");
        Check(true, $"settings: {group.Settings.Count} accepted: {string.Join(" | ", shown)}");
    }
    catch (Exception e)
    {
        Check(false, $"settings refused: {e.GetBaseException().Message}");
    }

    var modes = NpcWalkPatternSettings.PaceChoices.Select(c => new NpcWalkPatternSettings { Pace = c }.ToOptions().Pace).ToArray();
    Check(modes.SequenceEqual([NpcWalkPattern.Pure.PaceMode.Walk, NpcWalkPattern.Pure.PaceMode.KeepSpeed, NpcWalkPattern.Pure.PaceMode.Off]),
        $"settings: the three pace choices map to {string.Join(", ", modes)}");
    var d = new NpcWalkPatternSettings().ToOptions();
    Check(d == new Options(), $"settings: defaults are {d.Describe()}");
    Check(new NpcWalkPatternSettings { Spacing = 150 }.ToOptions().Spacing == 1.5f, "settings: spacing 150% is a factor of 1.5");
}

void CheckUnit()
{
    // Metrics: a straight file of 6 bodies 20 apart behind the leader is long and thin.
    var file = Enumerable.Range(1, 6).Select(k => new System.Numerics.Vector2(20 * k, 0)).ToArray();
    var m = NpcWalkPattern.Pure.Metrics.Of(System.Numerics.Vector2.Zero, file, bodyRadius: 4);
    Check(MathF.Abs(m.Stretch - 120) < 0.01f, $"metrics: file stretch {m.Stretch} == 120");
    Check(m.LengthToWidth > 10, $"metrics: file ratio {m.LengthToWidth} > 10");

    // A 3 x 3 block 20 apart is about square.
    var block = new List<System.Numerics.Vector2>();
    for (int r = 1; r <= 3; r++) for (int c = -1; c <= 1; c++) block.Add(new(20 * r, 20 * c));
    var bk = NpcWalkPattern.Pure.Metrics.Of(System.Numerics.Vector2.Zero, block, bodyRadius: 4);
    Check(bk.LengthToWidth is > 0.7f and < 1.6f, $"metrics: block ratio {bk.LengthToWidth} about 1");
    Check(bk.Median > 20 && bk.Median < 70, $"metrics: block median {bk.Median} between the nearest and farthest member");
    // Shapes: every kind, 1..40 followers, a mixed group; places are finite, apart, and slaves/animals behind people.
    var kinds = Enum.GetValues<NpcWalkPattern.Pure.ShapeKind>();
    foreach (var kind in kinds)
    foreach (int n in new[] { 1, 2, 3, 5, 9, 14, 25, 40 })
    {
        var members = Enumerable.Range(0, n).Select(k => new NpcWalkPattern.Pure.Member(
            Radius: k % 7 == 6 ? 9 : 4, Animal: k % 7 == 6, Slave: k % 9 == 8)).ToArray();
    foreach (float spacing in new[] { 0.4f, 1f, 1.8f })
    foreach (ulong seed in new ulong[] { 1, 12345, 0xDEADBEEF, 987654321987 })
    {
        var a = NpcWalkPattern.Pure.Shapes.Layout(kind, members, leaderRadius: 4, spacing: spacing, seed: seed);
        var b = NpcWalkPattern.Pure.Shapes.Layout(kind, members, leaderRadius: 4, spacing: spacing, seed: seed);
        Check(a.Places.Length == n, $"shapes {kind} n={n}: one place each");
        Check(a.Places.SequenceEqual(b.Places), $"shapes {kind} n={n}: same seed, same places");
        Check(a.Places.All(p => float.IsFinite(p.X) && float.IsFinite(p.Y)), $"shapes {kind} n={n}: finite");
        bool apart = true;
        for (int i = 0; i < n; i++)
        {
            if (a.Places[i].Length() < members[i].Radius + 4) apart = false; // clear of the leader
            for (int j = i + 1; j < n; j++)
                if (System.Numerics.Vector2.Distance(a.Places[i], a.Places[j]) < members[i].Radius + members[j].Radius) apart = false;
        }
        Check(apart, $"shapes {kind} n={n}: nobody overlaps");
        var people = Enumerable.Range(0, n).Where(i => !members[i].Animal && !members[i].Slave).ToArray();
        var rear = Enumerable.Range(0, n).Where(i => members[i].Animal || members[i].Slave).ToArray();
        if (people.Length > 0 && rear.Length > 0 && kind != NpcWalkPattern.Pure.ShapeKind.CaravanColumn)
            Check(rear.Min(i => a.Places[i].X) > people.Max(i => a.Places[i].X), $"shapes {kind} n={n}: animals and slaves behind people");
        bool crowd = kind is NpcWalkPattern.Pure.ShapeKind.Clusters or NpcWalkPattern.Pure.ShapeKind.LooseCrowd;
        if (!crowd) Check(a.Places.All(p => p.X >= -0.001f), $"shapes {kind} n={n}: nobody ahead of the leader (led from the front)");
        Check(Enumerable.Range(0, n).All(i => a.Places[i].Length() >= 4 + members[i].Radius - 0.001f), $"shapes {kind} n={n}: nobody on the leader");
        Check(a.DesignedRatio > 0 && float.IsFinite(a.DesignedRatio), $"shapes {kind} n={n}: designed ratio set");
    }
    }
    // A caravan whose guards are bigger than its pack animals: nobody overlaps.
    var bigGuards = new[] { new NpcWalkPattern.Pure.Member(4, false, false), new(4, false, false), new(4, false, false), new(4, false, false),
        new(20, false, false), new(22, false, false), new(6, true, false), new(6, true, false) };
    var cv = NpcWalkPattern.Pure.Shapes.Layout(NpcWalkPattern.Pure.ShapeKind.CaravanColumn, bigGuards, 4, 1f, 3);
    bool cvApart = true;
    for (int i = 0; i < bigGuards.Length; i++) for (int j = i + 1; j < bigGuards.Length; j++)
        if (System.Numerics.Vector2.Distance(cv.Places[i], cv.Places[j]) < bigGuards[i].Radius + bigGuards[j].Radius) cvApart = false;
    Check(cvApart, "shapes: caravan with big guards, nobody overlaps");
    // Width limits: pairs are at most 2 wide, a file 1 wide.
    var eight = Enumerable.Repeat(new NpcWalkPattern.Pure.Member(4, false, false), 8).ToArray();
    Check(NpcWalkPattern.Pure.Shapes.Layout(NpcWalkPattern.Pure.ShapeKind.TwoAbreast, eight.Take(7).ToArray(), 4, 1f, 1).Places.Append(default).Select(p => p.Y).Distinct().Count() == 2,
        "shapes: the squeeze's two abreast is two wide (leader + 7)");
    var five = eight.Take(5).ToArray();
    Check(NpcWalkPattern.Pure.Shapes.Layout(NpcWalkPattern.Pure.ShapeKind.Pairs, five, 4, 1f, 1).Places.Append(default).Select(p => p.Y).Distinct().Count() == 2,
        "shapes: pairs of 6 (leader + 5) are two wide");
    Check(NpcWalkPattern.Pure.Shapes.Layout(NpcWalkPattern.Pure.ShapeKind.Pairs, eight, 4, 1f, 1).Places.Append(default).Select(p => p.Y).Distinct().Count() == 3,
        "shapes: pairs of 9 widen to three files (no deeper than 2 x files - 1 rows)");
    Check(NpcWalkPattern.Pure.Shapes.Files(6, 2) == 2 && NpcWalkPattern.Pure.Shapes.Files(7, 2) == 3 && NpcWalkPattern.Pure.Shapes.Files(12, 3) == 3
        && NpcWalkPattern.Pure.Shapes.Files(13, 3) == 4 && NpcWalkPattern.Pure.Shapes.Files(21, 2) == 5,
        "shapes: files 6→2, 7→3 (the engine's two files up to 6), 12 in threes→3, 13→4, 21→5 (never more than one row deeper than wide)");
    Check(NpcWalkPattern.Pure.Shapes.Layout(NpcWalkPattern.Pure.ShapeKind.File, eight, 4, 1f, 1).Places.All(p => p.Y == 0), "shapes: file is one wide");
    Bounds();
    // Spacing scales the layout.
    var tight = NpcWalkPattern.Pure.Shapes.Layout(NpcWalkPattern.Pure.ShapeKind.Square, eight, 4, 1f, 1);
    var wide = NpcWalkPattern.Pure.Shapes.Layout(NpcWalkPattern.Pure.ShapeKind.Square, eight, 4, 1.5f, 1);
    Check(wide.Places.Max(p => p.X) > tight.Places.Max(p => p.X), "shapes: spacing 150% is longer than 100%");
    // Seeds: stable across calls and processes (hard-coded expected value), different for different leaders.
    ulong s1 = NpcWalkPattern.Pure.Seeds.Of("123-gamedata.base", "456-gamedata.base", "Beep");
    Check(s1 == NpcWalkPattern.Pure.Seeds.Of("123-gamedata.base", "456-gamedata.base", "Beep"), "seeds: same input, same seed");
    Check(s1 != NpcWalkPattern.Pure.Seeds.Of("123-gamedata.base", "456-gamedata.base", "Boop"), "seeds: another leader, another seed");
    Check(s1 == 0xE61F6E5486EE19D4UL, "seeds: the known value (same in every process and on every machine)");

    // Kinds.
    static NpcWalkPattern.Pure.GroupKind K(int factionType, bool isTrader, int people, int animals) =>
        NpcWalkPattern.Pure.Kinds.Classify(factionType, isTrader, people, animals);
    Check(K(factionType: 2, isTrader: false, people: 6, animals: 0) == NpcWalkPattern.Pure.GroupKind.Soldiers, "kinds: military → soldiers");
    Check(K(1, false, 6, 0) == NpcWalkPattern.Pure.GroupKind.Soldiers, "kinds: law enforcement → soldiers");
    Check(K(3, false, 6, 2) == NpcWalkPattern.Pure.GroupKind.Caravan, "kinds: trader faction → caravan");
    Check(K(0, true, 6, 0) == NpcWalkPattern.Pure.GroupKind.Caravan, "kinds: trader squad of no fighting faction → caravan");
    Check(K(8, false, 6, 3) == NpcWalkPattern.Pure.GroupKind.Bandits, "kinds: bandits with dogs stay bandits");
    Check(K(4, false, 5, 0) == NpcWalkPattern.Pure.GroupKind.Travellers, "kinds: civilians → travellers");
    Check(K(0, false, 5, 0) == NpcWalkPattern.Pure.GroupKind.Travellers, "kinds: no type → travellers");
    Check(K(8, false, 0, 6) == NpcWalkPattern.Pure.GroupKind.Herd, "kinds: all animals → herd");
    Check(K(8, true, 30, 0) == NpcWalkPattern.Pure.GroupKind.Bandits, "kinds: a bandit squad that can sell stays bandits");
    Check(K(2, true, 14, 0) == NpcWalkPattern.Pure.GroupKind.Soldiers, "kinds: a military squad that can sell stays soldiers");
    Check(K(4, true, 11, 14) == NpcWalkPattern.Pure.GroupKind.Caravan, "kinds: civilian traders (merchant nomads) → caravan");

    // Picks: every kind gives allowed shapes and spacing in [0.8, 1.2]; over 2,000 seeds the soldier weights are near 45/30/15/10.
    var counts = new Dictionary<NpcWalkPattern.Pure.ShapeKind, int>();
    for (ulong s = 1; s <= 2000; s++)
    {
        var (shape, sp) = NpcWalkPattern.Pure.Kinds.Pick(NpcWalkPattern.Pure.GroupKind.Soldiers, s * 0x9E3779B97F4A7C15UL);
        counts[shape] = counts.GetValueOrDefault(shape) + 1;
        if (sp is < 0.8f or > 1.2f) Check(false, $"kinds: spacing {sp} out of range");
    }
    Check(counts.GetValueOrDefault(NpcWalkPattern.Pure.ShapeKind.Square) is > 800 and < 1000, $"kinds: square share {counts.GetValueOrDefault(NpcWalkPattern.Pure.ShapeKind.Square)}/2000 near 45%");
    Check(counts.Keys.All(k => k is NpcWalkPattern.Pure.ShapeKind.Square or NpcWalkPattern.Pure.ShapeKind.Pairs
        or NpcWalkPattern.Pure.ShapeKind.ColumnOfThree or NpcWalkPattern.Pure.ShapeKind.Wedge), "kinds: soldiers only get soldier shapes");
    Check(NpcWalkPattern.Pure.Kinds.Pick(NpcWalkPattern.Pure.GroupKind.Caravan, 7).Shape == NpcWalkPattern.Pure.ShapeKind.CaravanColumn, "kinds: caravan column");
    static float? P(NpcWalkPattern.Pure.PaceMode mode, bool reason, float walkSpeed, float? slowestLaggerTop) =>
        NpcWalkPattern.Pure.PaceRules.LeaderCap(mode, reason, walkSpeed, slowestLaggerTop);
    Check(P(NpcWalkPattern.Pure.PaceMode.Walk, reason: false, walkSpeed: 15, slowestLaggerTop: null) == 15f, "pace: no reason → walk speed");
    Check(P(NpcWalkPattern.Pure.PaceMode.Walk, false, 15, slowestLaggerTop: 10) == 9f, "pace: a slow straggler far behind → 0.9 x its top");
    Check(P(NpcWalkPattern.Pure.PaceMode.Walk, false, 15, slowestLaggerTop: 60) == 15f, "pace: a fast straggler is not waited for");
    Check(P(NpcWalkPattern.Pure.PaceMode.Walk, reason: true, 15, 10) is null, "pace: a reason lifts every limit");
    Check(P(NpcWalkPattern.Pure.PaceMode.KeepSpeed, false, 15, null) is null, "pace: keep speed, nobody behind → no limit");
    Check(P(NpcWalkPattern.Pure.PaceMode.KeepSpeed, false, 15, 10) == 9f, "pace: keep speed still waits for a slow straggler");
    Check(P(NpcWalkPattern.Pure.PaceMode.Off, false, 15, 10) is null, "pace: off → no limit");

    // Squeeze decision (Task 9): open way → no squeeze, a column of two fits → pairs, else single file.
    static NpcWalkPattern.Pure.ShapeKind? D(float span, float pickedWidth, float pairsWidth) =>
        NpcWalkPattern.Pure.SqueezeRules.Decide(span, pickedWidth, pairsWidth);
    Check(D(span: 80, pickedWidth: 60, pairsWidth: 30) is null, "squeeze: wide enough → keep the shape");
    Check(D(40, 60, 30) == NpcWalkPattern.Pure.ShapeKind.TwoAbreast, "squeeze: room for two → two abreast");
    Check(D(20, 60, 30) == NpcWalkPattern.Pure.ShapeKind.File, "squeeze: room for one → file");
}

// Shapes v2 (2026-12-07): no shape trails further than the game's own RANDOM layout of the same squad, and none (bar the squeeze's single file)
// is more than 2.2 times as long as wide. RANDOM = Meitou's Formation.Layout, which most factions round The Hub use: its farthest follower from
// the leader, median over 31 draws. People only, radius 4 (a Greenlander), every spacing roll (0.8 to 1.2) at Spacing 100%, 4 seeds.
void Bounds()
{
    var kinds = Enum.GetValues<NpcWalkPattern.Pure.ShapeKind>()
        .Where(k => k is not (NpcWalkPattern.Pure.ShapeKind.File or NpcWalkPattern.Pure.ShapeKind.TwoAbreast)).ToArray();   // the squeeze's: long on purpose
    int bad = 0;
    var worst = new Dictionary<NpcWalkPattern.Pure.ShapeKind, (float Share, int N)>();
    for (int n = 2; n <= 40; n++)   // a group needs 2 followers to be shaped
    {
        float random = RandomFarthest(n);
        var members = Enumerable.Repeat(new NpcWalkPattern.Pure.Member(4, false, false), n).ToArray();
        foreach (var kind in kinds)
        foreach (float roll in new[] { 0.8f, 1f, 1.2f })
        foreach (ulong seed in new ulong[] { 1, 12345, 0xDEADBEEF, 987654321987 })
        {
            var a = NpcWalkPattern.Pure.Shapes.Layout(kind, members, 4, roll, seed);
            float far = a.Places.Max(p => p.Length());
            float share = far / random;
            if (!worst.TryGetValue(kind, out var w) || share > w.Share) worst[kind] = (share, n);
            if (far > random || a.DesignedRatio > 2.2f)
            {
                if (bad++ < 20) Check(false, $"bounds {kind} n={n} roll {roll} seed {seed}: farthest {far:0.0} (RANDOM {random:0.0}), length/width {a.DesignedRatio:0.00}");
            }
        }
    }
    Check(bad == 0, $"bounds: every shape, 2 to 40 followers, no further than the game's RANDOM layout and at most 2.2 times as long as wide ({bad} over)");
    foreach (var (kind, (share, n)) in worst)
        Console.WriteLine($"bounds: {kind,-13} farthest follower at most {share:P0} of RANDOM's (worst at {n} followers)");
}

void BoundsTable()
{
    var kinds = Enum.GetValues<NpcWalkPattern.Pure.ShapeKind>();
    Console.WriteLine("n | RANDOM | " + string.Join(" | ", kinds));
    foreach (int n in new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 15, 20, 25, 30, 40 })
    {
        float random = RandomFarthest(n);
        var members = Enumerable.Repeat(new NpcWalkPattern.Pure.Member(4, false, false), n).ToArray();
        var cells = kinds.Select(kind =>
        {
            float far = 0, ratio = 0;
            foreach (float roll in new[] { 0.8f, 1f, 1.2f }) foreach (ulong seed in new ulong[] { 1, 12345, 0xDEADBEEF, 987654321987 })
            {
                var a = NpcWalkPattern.Pure.Shapes.Layout(kind, members, 4, roll, seed);
                far = MathF.Max(far, a.Places.Max(p => p.Length())); ratio = MathF.Max(ratio, a.DesignedRatio);
            }
            return $"{far:0}/{ratio:0.0}";
        });
        Console.WriteLine($"{n} | {random:0} | " + string.Join(" | ", cells));
    }
}

static float RandomFarthest(int followers)
{
    var far = new List<float>();
    for (uint s = 1; s <= 31; s++)
    {
        uint state = s * 2654435761u;
        float Draw() { state = state * 1664525u + 1013904223u; return (state >> 8) / 16777216f; }
        var head = new Meitou.Simulation.Movement.FormationMember(new Meitou.Simulation.CharacterId(0, 1), 1, false, 6);
        var others = Enumerable.Range(1, followers)
            .Select(i => new Meitou.Simulation.Movement.FormationMember(new Meitou.Simulation.CharacterId(i, 1), 1, false, 6)).ToList();
        var slots = Meitou.Simulation.Movement.Formation.Layout(Meitou.Simulation.Movement.SquadFormation.Random, head, others, [], Draw);
        far.Add(slots.Where(kv => kv.Key != head.Id).Max(kv => kv.Value.Length()));
    }
    far.Sort();
    return far[far.Count / 2];
}

static string Describe(MethodBase method)
{
    var parameters = method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}");
    return $"found {method.DeclaringType?.FullName}.{method.Name}({string.Join(", ", parameters)})";
}

static Assembly? FromGame(string gameDir, string name)
{
    string file = Path.Combine(gameDir, new AssemblyName(name).Name + ".dll");
    return File.Exists(file) ? Assembly.LoadFrom(file) : null;
}


/// <summary>Diagnostic (2026-12-07): each shape laid perfectly, measured by the probe's Metrics.Of (main-axis length/width), against the designed
/// ratio (length along the walking direction over width). If a perfect layout already reads over 1.5 x designed, live mark 4 measures the
/// measure, not the walking.</summary>
static void FrameTable()
{
    foreach (var kind in Enum.GetValues<NpcWalkPattern.Pure.ShapeKind>())
    {
        if (kind is NpcWalkPattern.Pure.ShapeKind.File or NpcWalkPattern.Pure.ShapeKind.TwoAbreast) continue;
        var line = new System.Text.StringBuilder($"{kind,-14}");
        int over = 0, all = 0;
        for (int n = 4; n <= 10; n++)
        {
            var members = Enumerable.Repeat(new NpcWalkPattern.Pure.Member(4, false, false), n).ToArray();
            for (ulong seed = 1; seed <= 4; seed++)
            {
                var lay = NpcWalkPattern.Pure.Shapes.Layout(kind, members, 4, 1f, seed);
                float measured = NpcWalkPattern.Pure.Metrics.Of(System.Numerics.Vector2.Zero, lay.Places, 4).LengthToWidth;
                all++; if (measured > 1.5f * lay.DesignedRatio) over++;
                if (seed == 1) line.Append($"  n{n} des {lay.DesignedRatio:0.00} meas {measured:0.00}");
            }
        }
        Console.WriteLine($"{line}  | perfect layouts read > 1.5 x designed: {over}/{all}");
    }
}
