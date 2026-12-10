using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using NpcWalkPattern.Game;
using NpcWalkPattern.Pure;

/// <summary>
/// Mode "kinds-data": the kind of every squad type that spawns round The Hub (Border Zone roaming lists + The Hub's bar squads and residents), on
/// the owner's REAL merged data: Meitou's own loader over the install's data/mods.cfg (read only).
/// </summary>
static class KindsData
{
    public static void Run(Action<bool, string> check)
    {
        string kenshi = Environment.GetEnvironmentVariable("KENSHI_PATH") ?? @"E:\SteamLibrary\steamapps\common\Kenshi";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var order = LoadOrder.FromInstall(GameInstall.Open(kenshi));
        var db = GameDatabase.Load(order);
        Console.WriteLine($"kinds-data: {order.Entries.Count} files loaded in {watch.Elapsed.TotalSeconds:0} s");

        var rows = new List<(string Source, GameRecord Template)>();
        foreach (var biome in db.OfType(FcsRecordType.BiomeGroup).Where(b => b.Name.StartsWith("border zone", StringComparison.OrdinalIgnoreCase)))
            foreach (var r in biome.GetReferences("homeless spawns"))
                if (db.Find(r.TargetStringId) is { } t) rows.Add(("roam:" + biome.Name, t));
        if (db.Find("18919-Newwworld.mod") is { } hub)
            foreach (string list in new[] { "bar squads", "residents", "default resident" })
                foreach (var r in hub.GetReferences(list))
                    if (db.Find(r.TargetStringId) is { } t) rows.Add(("hub:" + list, t));

        var kinds = new Dictionary<string, (GameRecord T, GroupKind Kind, int People, int Animals)>();
        foreach (var (_, t) in rows)
        {
            if (kinds.ContainsKey(t.StringId)) continue;
            var (type, trader, people, animals) = TemplateFacts.DataFacts(db, t);
            kinds[t.StringId] = (t, Kinds.Classify(type, trader, people, animals), people, animals);
        }

        check(rows.Count > 0, $"kinds-data: {rows.Count} spawn entries, {kinds.Count} squad types round The Hub");
        foreach (var g in kinds.Values.GroupBy(k => k.Kind).OrderBy(g => g.Key))
            Console.WriteLine($"  {g.Key}: {g.Count()} types, {g.Count(x => x.People >= 6)} can be 6+ people; e.g. " +
                              string.Join("; ", g.OrderByDescending(x => x.People).Take(4).Select(x => $"{x.T.Name} ({x.People})")));
        if (Environment.GetEnvironmentVariable("WT_LIST") is { } listKind)
            foreach (var k in kinds.Values.Where(k => k.Kind.ToString() == listKind).OrderByDescending(k => k.People))
            {
                var (type, trader, _, _) = TemplateFacts.DataFacts(db, k.T);
                var fac = k.T.GetReferences("faction") is { Count: > 0 } f ? db.Find(f[0].TargetStringId)?.Name : "-";
                Console.WriteLine($"    {k.T.Name} | {fac} type {type} | is trader {trader} | people {k.People} animals {k.Animals}");
            }
        check(kinds.Values.All(k => Enum.IsDefined(k.Kind)), "kinds-data: every squad type gets a kind");
        foreach (var want in new[] { GroupKind.Soldiers, GroupKind.Caravan, GroupKind.Travellers, GroupKind.Bandits })
            check(kinds.Values.Any(k => k.Kind == want), $"kinds-data: at least one {want} type");
        Named(check, kinds.Values, "Order Army Force (bz)", GroupKind.Soldiers);
        Named(check, kinds.Values.Where(k => k.T.GetReferences("faction").Any(f => db.Find(f.TargetStringId)?.Name == "Traders Guild")), "Caravan",
            GroupKind.Caravan);
    }

    static void Named(Action<bool, string> check, IEnumerable<(GameRecord T, GroupKind Kind, int People, int Animals)> all, string name, GroupKind want)
    {
        var hit = all.Where(k => k.T.Name == name).ToList();
        check(hit.Count > 0 && hit.All(k => k.Kind == want),
            $"kinds-data: '{name}' is {want} ({(hit.Count == 0 ? "not found" : string.Join(", ", hit.Select(h => h.Kind)))})");
    }
}
