using System.Text.Json;
using System.Text.Json.Nodes;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Localisation;
using UweFixes.Core;
using UweFixesCheck;

// Usage: UweFixesCheck <mode> --inputs <folder> [--kenshi <Kenshi folder>] [--uwe <UWE .mod>]
//   modes: parse, equal, exact, breaks, translation, kuo, all. The inputs folder holds fixes.json, "UWE Bug Fixes.mod", "UWE Bug Fixes - Text.mod"
//   (1.0's two files from meitou-version/baseline-1.0) and kuo-predicted.json. Exit code = number of failures.
var opts = Options.Read(args);
int failures = 0;
void Fail(string what) { failures++; Console.WriteLine("FAIL " + what); }
void Pass(string what) => Console.WriteLine("ok   " + what);
void Check(bool ok, string what) { if (ok) Pass(what); else Fail(what); }

var fixesText = File.ReadAllText(Path.Combine(opts.Inputs, "fixes.json"));
var file = FixFile.Parse(fixesText);
var main = file.Fixes.Where(f => f.Group == FixGroup.Main).ToList();
var text = file.Fixes.Where(f => f.Group == FixGroup.Text).ToList();
var meitou = file.Fixes.Where(f => f.Group == FixGroup.Meitou).ToList();
int textLines = text.Sum(f => f.Edits.Count);
Console.WriteLine($"fixes.json: {main.Count} main fixes, {text.Count} text fixes ({textLines} lines), {meitou.Count} Meitou-only fixes; UWE {file.Uwe[..12]}");

// T22 (Meitou only, inside people-01): the attack classes are not in 1.0's files.
string[] classed = ["8000", "8001", "8002", "8003", "8004"];
var allowedInEqual = classed.Select(n => (n + "-UWE Bug Fixes.mod", "s meitou class"))
    .Concat(new[] { "5060358", "5064030", "5054439", "5064035" }.Select(n => (n + "-Universal Wasteland Expansion.mod", "s meitou class"))).ToHashSet();

string[] modes = opts.Mode == "all" ? ["parse", "hooks", "equal", "exact", "breaks", "translation", "kuo"] : [opts.Mode];
foreach (var mode in modes)
{
    Console.WriteLine($"== {mode}");
    switch (mode)
    {
        case "parse": ParseMode(); break;
        case "hooks": HooksMode(); break;
        case "equal": EqualMode(); break;
        case "exact": ExactMode(); break;
        case "breaks": BreaksMode(); break;
        case "translation": TranslationMode(); break;
        case "kuo": KuoMode(); break;
        default: Fail($"no mode {mode}"); break;
    }
    GC.Collect();
}
Console.WriteLine(failures == 0 ? "all passed" : $"{failures} failure(s)");
return failures;

// ---------------------------------------------------------------- modes
void ParseMode()
{
    Check(file.Fixes.Count == main.Count + text.Count + meitou.Count && file.Fixes.All(f => f.Edits.Count > 0), "the real file reads, every fix has edits");
    void Refused(string why, string expect, Action<JsonObject> spoil)
    {
        var root = JsonNode.Parse(fixesText)!.AsObject();
        spoil(root);
        try { FixFile.Parse(root.ToJsonString()); Fail($"{why}: was read"); }
        catch (FormatException e) { Check(e.Message.Contains(expect), $"{why}: refused ({e.Message})"); }
    }
    JsonObject FirstEdit(JsonObject r, string op) => r["fixes"]!.AsArray().SelectMany(f => f!["edits"]!.AsArray()).First(e => (string?)e!["op"] == op)!.AsObject();
    try { FixFile.Parse(fixesText[..(fixesText.Length / 2)]); Fail("a cut file was read"); }
    catch (FormatException e) { Pass($"a cut file: refused ({e.Message.Split('.')[0]})"); }
    Refused("another format", "format", r => r["format"] = "uwe-fixes/9");
    Refused("an unknown op", "no op 'swap'", r => FirstEdit(r, "set")["op"] = "swap");
    Refused("an unknown kind", "no kind 'x'", r => FirstEdit(r, "set")["kind"] = "x");
    Refused("a decimal given as text", "isn't a decimal", r => { var e = r["fixes"]!.AsArray().SelectMany(f => f!["edits"]!.AsArray()).First(e => (string?)e!["kind"] == "f")!; e["new"] = "0.5"; });
    Refused("an entry of two numbers", "three whole numbers", r => FirstEdit(r, "add")["new"] = new JsonArray(1, 2));
    Refused("a fix twice", "twice", r => r["fixes"]!.AsArray().Add(r["fixes"]![0]!.DeepClone()));
    Refused("an unknown group", "no group", r => r["fixes"]![0]!["group"] = "extra");
    Refused("an edit without old", "no 'old'", r => FirstEdit(r, "set").Remove("old"));
    Refused("a fix without edits", "has no edits", r => r["fixes"]![0]!["edits"] = new JsonArray());
    Refused("a list entry that isn't a number", "isn't a whole number", r => FirstEdit(r, "remove")["old"] = new JsonArray(1, 2.5, 3));
}

void EqualMode()
{
    Report? report = null;
    var a = GameDatabase.Load(Order(), db =>
    {
        var t = new DatabaseTarget(db);
        report = Applier.Apply(file, t, f => f.Group != FixGroup.Meitou);
        t.Merge();
    });
    Console.WriteLine("     A: " + report!.Summary);
    Check(report.Fixes.Where(f => f.Fix.Group == FixGroup.Main).All(f => f.Whole), $"every main fix applied ({main.Count})");
    Check(report.Fixes.Where(f => f.Fix.Group == FixGroup.Text).Sum(f => f.Applied) == textLines, $"every text line applied ({textLines})");
    var b = GameDatabase.Load(Order(("UWE Bug Fixes.mod", Input("UWE Bug Fixes.mod")), ("UWE Bug Fixes - Text.mod", Input("UWE Bug Fixes - Text.mod"))));
    var diffs = Compare.Differences(a, b);
    var allowed = diffs.Where(d => allowedInEqual.Contains((d.Sid, d.Key))).ToList();
    var other = diffs.Except(allowed).ToList();
    foreach (var d in other.Take(20)) Console.WriteLine("     " + d);
    Check(other.Count == 0, $"A = base + UWE + 1.0's two .mod files, record by record ({a.Records.Count} records; {other.Count} other differences)");
    Check(allowed.Count == allowedInEqual.Count, $"the only differences are T22's {allowedInEqual.Count} attack classes ({allowed.Count} seen)");
    var defined = b.Records.Values.Where(r => r.DefinedBy == "UWE Bug Fixes.mod").Select(r => (r.StringId, (int)r.Type)).ToHashSet();
    var added = file.Fixes.Where(f => f.Group != FixGroup.Meitou).SelectMany(f => f.Edits).Where(e => e.Op == EditOp.New).Select(e => (e.Sid, e.TypeCode)).ToHashSet();
    Check(defined.SetEquals(added), $"the new records have 1.0's ids and types ({added.Count}), so saves from 1.0 find them");
}

void ExactMode()
{
    var before = GameDatabase.Load(Order());
    Report? report = null;
    var after = GameDatabase.Load(Order(), db => { var t = new DatabaseTarget(db); report = Applier.Apply(file, t, conflict: f => UweFixes.Game.TownCycleGuard.OverrideConflict(db, f)); t.Merge(); });
    Console.WriteLine("     " + report!.Summary);
    Check(report.Fixes.All(f => f.Whole), "every edit of every group applied on base + UWE");
    UweFixes.Game.ResearchLookup.Data = after;
    var beds = UweFixes.Game.ResearchLookup.Answer("Beds");
    Check(beds.Contains("Fabric Manufacture", StringComparison.OrdinalIgnoreCase), "research lookup shows the prerequisite path for Beds");
    var expected = new HashSet<(string, string)>();
    var wrong = new List<string>();
    foreach (var fix in file.Fixes)
        foreach (var e in fix.Edits)
        {
            var r = after.Find(e.Sid);
            switch (e.Op)
            {
                case EditOp.New:
                    expected.Add((e.Sid, "record"));
                    if (r is null || (int)r.Type != e.TypeCode || r.Name != e.Name) { wrong.Add($"{fix.Id}: {e.Sid} not made as written"); break; }
                    foreach (var (kind, field, value) in e.Fields)
                        if (!Applier.Same(Field(r, kind, field), value)) wrong.Add($"{fix.Id}: {e.Sid} {field} is {FixFile.Show(Field(r, kind, field))}");
                    foreach (var (list, entries) in e.Refs)
                        if (!r.GetReferences(list).Select(x => new FcsReference(x.TargetStringId, x.Values.Value0, x.Values.Value1, x.Values.Value2)).SequenceEqual(entries))
                            wrong.Add($"{fix.Id}: {e.Sid} {list} differs");
                    if (r.Instances.Count != e.Instances.Count ||
                        e.Instances.Any(x => !r.Instances.TryGetValue(x.Id, out var actual) ||
                            actual.Target != x.Target || actual.Position != x.Position || actual.Rotation != x.Rotation))
                        wrong.Add($"{fix.Id}: {e.Sid} placed parts differ");
                    break;
                case EditOp.Set:
                    expected.Add((e.Sid, e.IsName ? "name" : $"{e.Kind} {e.Field}"));
                    var now = e.IsName ? r?.Name : r is null ? null : Field(r, e.Kind, e.Field);
                    if (!Applier.Same(now, e.New)) wrong.Add($"{fix.Id}: {e.Sid} {e.Field} is {FixFile.Show(now)}");
                    break;
                default:
                    expected.Add((e.Sid, "list " + e.List));
                    var entry = r?.GetReferences(e.List).Where(x => x.TargetStringId == e.Target).Select(x => (Triple?)new Triple(x.Values.Value0, x.Values.Value1, x.Values.Value2)).FirstOrDefault();
                    if (entry != (e.Op == EditOp.Add ? e.NewEntry : null)) wrong.Add($"{fix.Id}: {e.Sid} {e.List} {e.Target} is {entry}");
                    break;
            }
        }
    foreach (var w in wrong.Take(20)) Console.WriteLine("     " + w);
    Check(wrong.Count == 0, $"every edited value is its new value ({file.Fixes.Sum(f => f.Edits.Count)} edits)");
    var diffs = Compare.Differences(after, before);
    var stray = diffs.Where(d => !expected.Contains((d.Sid, d.Key))).ToList();
    foreach (var d in stray.Take(20)) Console.WriteLine("     " + d);
    Check(stray.Count == 0, $"nothing else in the database changed ({diffs.Count} differences, all named by an edit)");
    var seen = diffs.Select(d => (d.Sid, d.Key)).ToHashSet();
    var silent = expected.Where(x => !seen.Contains(x)).ToList();
    foreach (var s in silent.Take(10)) Console.WriteLine($"     no change: {s}");
    Check(silent.Count == 0, $"every edited field, list and record shows a change ({expected.Count})");
    var townFix = file.Fixes.Single(f => f.Id == "politics-04");
    Change(after, townFix.Edits[0].Sid, r => r.Bools["synthetic override"] = true);
    Check(UweFixes.Game.TownCycleGuard.OverrideConflict(after, townFix) is not null,
        "town gate yields to another mod touching the owner record");
}

void BreaksMode()
{
    // (a) A field one main fix changes was changed before (another mod): only that fix is left out.
    var victim = main.First(f => f.Edits.Any(e => e.Op == EditOp.Set && !e.IsName && e.Old is not null && !f.Edits.Any(n => n.Op == EditOp.New && n.Sid == e.Sid)));
    var edit = victim.Edits.First(e => e.Op == EditOp.Set && !e.IsName && e.Old is not null);
    var r1 = Run(db => Change(db, edit.Sid, rec => Put(rec, edit.Kind, edit.Field, Other(edit.Old!))));
    var left = r1.Fixes.Where(f => !f.Whole).Select(f => f.Fix.Id).ToList();
    Check(left.SequenceEqual([victim.Id]) && r1.Fixes.First(f => f.Fix.Id == victim.Id).First!.Kind == ProblemKind.Changed,
        $"(a) {edit.Sid} {edit.Field} changed first: only {victim.Id} left out (left out: {string.Join(", ", left)})");

    // (b) One text line changed before (a translation): only that line is left out.
    var lineFix = text.First();
    var line = lineFix.Edits.First(e => e.Op == EditOp.Set && !e.IsName && e.Old is string);
    var r2 = Run(db => Change(db, line.Sid, rec => rec.Strings[line.Field] = (string)line.Old! + " (changed)"));
    Check(r2.Fixes.Where(f => f.Fix.Group != FixGroup.Text).All(f => f.Whole) && r2.SkippedLines.Count == 1 && r2.SkippedLines[0].Problem.Edit == line,
        $"(b) a text line of {line.Sid} changed first: only that line left out ({r2.SkippedLines.Count} line(s), {r2.Fixes.Where(f => f.Fix.Group == FixGroup.Text).Sum(f => f.Applied)} applied)");

    // (c) A record a fix edits was removed (REMOVED, as a mod removes one): every fix and line using it is left out, nothing else.
    var gone = victim.Edits.First(e => e.Op == EditOp.Set).Sid;
    var expectFixes = file.Fixes.Where(f => f.Group != FixGroup.Text && f.Edits.Any(e => e.Sid == gone || e.Op != EditOp.New && e.Target == gone)).Select(f => f.Id).ToHashSet();
    int expectLines = text.Sum(f => f.Edits.Count(e => e.Sid == gone));
    var r3 = Run(db => Change(db, gone, rec => rec.Bools[FcsRecord.RemovedKey] = true));
    var left3 = r3.Fixes.Where(f => f.Fix.Group != FixGroup.Text && !f.Whole).Select(f => f.Fix.Id).ToHashSet();
    Check(left3.SetEquals(expectFixes) && r3.SkippedLines.Count == expectLines,
        $"(c) {gone} removed first: left out {string.Join(", ", left3)} (expected {string.Join(", ", expectFixes)}), {r3.SkippedLines.Count} text line(s)");

    // (d) 1.0's data mod is also loaded: everything is already fixed, nothing is queued.
    Report? r4 = null; int queued = -1;
    GameDatabase.Load(Order(("UWE Bug Fixes.mod", Input("UWE Bug Fixes.mod")), ("UWE Bug Fixes - Text.mod", Input("UWE Bug Fixes - Text.mod"))), db =>
    {
        var t = new DatabaseTarget(db); r4 = Applier.Apply(file, t, f => f.Group != FixGroup.Meitou); queued = t.Count;
    });
    var kinds = r4!.Fixes.Where(f => f.First is not null).Select(f => f.First!.Kind).Concat(r4.SkippedLines.Select(x => x.Problem.Kind)).Distinct().ToList();
    Check(queued == 0 && r4.Fixes.All(f => f.Applied == 0) && kinds.All(k => k is ProblemKind.AlreadyFixed or ProblemKind.AlreadyThere),
        $"(d) with 1.0's files loaded too: nothing queued ({queued}), every fix and line 'already fixed' ({string.Join(", ", kinds)})");
}

void TranslationMode()
{
    // The game applies the core translation right after the core files (so UWE's lines stay English) and a mod's translation after every mod:
    // that one can reach our lines. This writes a small mod translation that translates three of our text lines, renames one record a text fix
    // renames, and translates one text field a main fix edits (if there is one), then loads both where the game does.
    var plain = GameDatabase.Load(Order());
    var lines = text.SelectMany(f => f.Edits).Where(e => e.Op == EditOp.Set && !e.IsName && e.Kind == "s").Take(3).ToList();
    var renamed = text.SelectMany(f => f.Edits).FirstOrDefault(e => e.IsName);
    var mainText = main.FirstOrDefault(f => f.Edits.Any(e => e.Op == EditOp.Set && e.Kind == "s" && !e.IsName && e.Old is string && plain.Find(e.Sid) is not null));
    var tf = new FcsFile();
    FcsRecord Translated(string sid) { var r = plain.Find(sid)!; var c = new FcsRecord { StringId = sid, RecordType = r.Type, Name = r.Name, Flags = 1 }; tf.Records.Add(c); return c; }
    foreach (var e in lines) Translated(e.Sid).Strings[e.Field] = "(перевод) " + (string)e.Old!;
    if (renamed is not null) { var c = Translated(renamed.Sid); c.Name = "Переведённое имя"; c.Flags |= 2; }
    if (mainText is not null) { var e = mainText.Edits.First(x => x.Op == EditOp.Set && x.Kind == "s" && !x.IsName && x.Old is string); Translated(e.Sid).Strings[e.Field] = "(перевод)"; }
    var modTranslation = Path.GetFullPath(Input("test-mod.translation"));
    using (var fs = File.Create(modTranslation)) FcsWriter.Write(tf, fs);
    plain = null;
    Check(lines.Count == 3 && renamed is not null, $"test translation written: 3 lines, a rename ({renamed?.Sid}), a main fix's text ({mainText?.Id ?? "none"})");

    var order = Order();
    var ru = Path.Combine(opts.Kenshi, "locale", "ru_RU", "ru_RU.translation");
    typeof(LoadOrder).GetProperty(nameof(LoadOrder.Language))!.SetValue(order, new GameLanguage("ru_RU", false, null, null, ru, modTranslation));
    Report? report = null;
    var translated = new List<Edit>();
    var keptBefore = new Dictionary<Edit, object?>();
    var db = GameDatabase.Load(order, d =>
    {
        foreach (var e in text.SelectMany(f => f.Edits))
        {
            var r = d.Find(e.Sid);
            object? now = r is null ? null : e.IsName ? r.Name : Field(r, e.Kind, e.Field);
            if (!Applier.Same(now, e.Old)) { translated.Add(e); keptBefore[e] = now; }
        }
        var t = new DatabaseTarget(d); report = Applier.Apply(file, t, conflict: f => UweFixes.Game.TownCycleGuard.OverrideConflict(d, f)); t.Merge();
    });
    Check(db.Translations.Count == 2, $"both translations loaded ({string.Join(", ", db.Translations)})");
    var overwritten = translated.Where(e => { var r = db.Find(e.Sid); var now = r is null ? null : e.IsName ? r.Name : Field(r, e.Kind, e.Field); return !Applier.Same(now, keptBefore[e]); }).ToList();
    Console.WriteLine($"     {report!.Summary}; {translated.Count} of our text lines were translated or changed before the fixes");
    Check(overwritten.Count == 0, $"no translated line was replaced ({overwritten.Count})");
    Check(translated.Count == lines.Count + 1, $"our translated lines were seen as translated ({translated.Count} of {lines.Count + 1})");
    Check(report.SkippedLines.Count == translated.Count && report.SkippedLines.All(x => translated.Contains(x.Problem.Edit)),
        $"exactly the translated lines were left out ({report.SkippedLines.Count})");
    var r = db.Find(renamed!.Sid)!;
    Check(r.Name == "Переведённое имя" && r.BaseName == (string)renamed.Old!, $"the translated name stays ({r.Name}; English {r.BaseName})");
    if (mainText is not null)
        Check(report.Fixes.Single(f => f.Fix == mainText) is { Applied: 0 } && report.Fixes.Count(f => f.Fix.Group == FixGroup.Main && !f.Whole) == 1,
            $"the main fix with a translated text ({mainText.Id}) is left out whole, no other");
}

void KuoMode()
{
    var kuo = Path.Combine(opts.Kenshi, "mods", "Kenshi Ultimate Overhaul", "Kenshi Ultimate Overhaul.mod");
    Report? report = null;
    GameDatabase.Load(Order(("Kenshi Ultimate Overhaul.mod", kuo)), db =>
    {
        var t = new DatabaseTarget(db);
        report = Applier.Apply(file, t, conflict: f => UweFixes.Game.TownCycleGuard.OverrideConflict(db, f));
    });
    var fixes = report!.Fixes.Where(f => f.Fix.Group != FixGroup.Text && !f.Whole).Select(f => f.Fix.Id).Order(StringComparer.Ordinal).ToList();
    var lines = report.SkippedLines.Select(x => $"{x.Problem.Edit.Sid}|{x.Problem.Edit.Field}").Order(StringComparer.Ordinal).ToList();
    Console.WriteLine($"     {report.Summary}");
    Console.WriteLine($"     left out: {string.Join(", ", fixes)}");
    var predicted = JsonNode.Parse(File.ReadAllText(Input("kuo-predicted.json")))!;
    var pf = predicted["fixes"]!.AsArray().Select(x => (string)x!).Order(StringComparer.Ordinal).ToList();
    var pl = predicted["lines"]!.AsArray().Select(x => (string)x!).Order(StringComparer.Ordinal).ToList();
    foreach (string town in new[] { "politics-04", "politics-06", "politics-09" })
    {
        Check(report.Fixes.Single(f => f.Fix.Id == town).First?.Text.Contains("Kenshi Ultimate Overhaul") == true,
            $"{town} leaves KUO's override owner in control");
        if (!pf.Contains(town)) pf.Add(town);
    }
    pf.Sort(StringComparer.Ordinal);
    Check(fixes.SequenceEqual(pf), $"the fixes left out with KUO equal the Python prediction ({fixes.Count} / {pf.Count}: only here {string.Join(", ", fixes.Except(pf))}; only there {string.Join(", ", pf.Except(fixes))})");
    Check(lines.SequenceEqual(pl), $"the text lines left out equal the prediction ({lines.Count} / {pl.Count})");
    Check(fixes.Contains("people-01"), "people-01 is left out (KUO 3.4.1+ makes the same animals' attacks with classes of its own)");
}

void HooksMode()
{
    // The guard patch (people-25): every member found, the patch applied for real by Harmony (it refuses a patch whose parameters don't match),
    // then removed. And the settings group the game would build (one refused setting refuses the whole mod).
    var missing = UweFixes.Game.GuardsLeavePlayerBuildings.Missing();
    Check(missing is null, $"guard patch: members {(missing is null ? "all found" : "MISSING " + missing)}");
    if (missing is null)
    {
        var harmony = new HarmonyLib.Harmony("uwe-fixes.check");
        try
        {
            var target = UweFixes.Game.GuardsLeavePlayerBuildings.Target()!;
            harmony.Patch(target, UweFixes.Game.GuardsLeavePlayerBuildings.PrefixMethod, UweFixes.Game.GuardsLeavePlayerBuildings.PostfixMethod);
            var info = HarmonyLib.Harmony.GetPatchInfo(target);
            Check(info?.Prefixes.Count == 1 && info.Postfixes.Count == 1, $"guard patch: applied to {target.DeclaringType!.Name}.{target.Name}");
        }
        catch (Exception e) { Fail($"guard patch refused: {e.GetBaseException().Message}"); }
        finally { harmony.UnpatchAll("uwe-fixes.check"); }
    }
    try
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object?[] arguments = ["uwe-fixes", "fixed everything wrong with UWE", new UweFixes.UweFixesSettings()];
        var group = (Meitou.Modding.ModSettingsGroup)Activator.CreateInstance(typeof(Meitou.Modding.ModSettingsGroup), flags, null, arguments, null)!;
        Check(group.Settings.Count == 2, $"settings: {group.Settings.Count} of 2 accepted ({string.Join(" | ", group.Settings.Select(x => x.Label))})");
    }
    catch (Exception e) { Fail($"settings refused: {e.GetBaseException().Message}"); }
    var populationHarmony = new HarmonyLib.Harmony("uwe-fixes.check.population");
    try
    {
        var data = new Dictionary<string, Dictionary<string, int[]>>
        {
            ["synthetic-town"] = new() { ["new-patrol"] = [4, 0, 0], ["changed-by-stack"] = [4, 0, 0] }
        };
        File.WriteAllText(Input("roaming-additions.json"), JsonSerializer.Serialize(data));
        UweFixes.Game.RoamingPopulationPatch.Install(populationHarmony, opts.Inputs);
        Check(populationHarmony.GetPatchedMethods().Any(), "population: Harmony accepted PoolWeights hook");
        List<(Meitou.Data.Gameplay.RecordLink Entry, float Weight)> Weights() =>
            [(new("new-patrol", 4, 0, 0), 3), (new("vanilla-patrol", 3, 0, 0), 3), (new("changed-by-stack", 5, 0, 0), 5)];
        foreach (var (percent, budgetFull, expectedWeight, expectedTotal) in new[] { (100, true, 3, 11), (50, false, 1, 9), (50, true, 0, 8), (0, true, 0, 8) })
        {
            var weights = Weights();
            float total = 11;
            UweFixes.Game.RoamingPopulationPatch.Percent = percent;
            UweFixes.Game.RoamingPopulationPatch.ReduceWeights("synthetic-town", data["synthetic-town"], percent, budgetFull, ref total, weights);
            Check(total == expectedTotal && weights.Where(x => x.Entry.Id == "new-patrol").Sum(x => x.Weight) == expectedWeight
                && weights.Single(x => x.Entry.Id == "vanilla-patrol").Weight == 3
                && weights.Single(x => x.Entry.Id == "changed-by-stack").Weight == 5,
                $"population {percent}% (budget full {budgetFull}): counts a saved squad and preserves base and edited entries");
        }
    }
    catch (Exception e) { Fail($"population patch refused: {e.GetBaseException().Message}"); }
    finally
    {
        populationHarmony.UnpatchAll("uwe-fixes.check.population");
        UweFixes.Game.RoamingPopulationPatch.Percent = 100;
    }
    var cycleHarmony = new HarmonyLib.Harmony("uwe-fixes.check.towns");
    try
    {
        UweFixes.Game.TownCycleGuard.Install(cycleHarmony);
        Check(cycleHarmony.GetPatchedMethods().Any(), "town cycles: Harmony accepted the selector hook");
        Meitou.Data.Gameplay.TownData Town(string id) => new() { Id = id, Name = id };
        var a = Town("version-a");
        var b = Town("version-b");
        var c = Town("version-c");
        Check(UweFixes.Game.TownCycleGuard.ReturnsTo(a, b, t => t.Id == b.Id ? c : a),
            "town cycles: blocks a three-version cycle under the same states");
        Check(!UweFixes.Game.TownCycleGuard.ReturnsTo(a, b, t => t.Id == b.Id ? c : null),
            "town cycles: permits the same first step once it leads to a valid successor");
    }
    catch (Exception e) { Fail($"town cycle hook refused: {e.GetBaseException().Message}"); }
    finally { cycleHarmony.UnpatchAll("uwe-fixes.check.towns"); }
    Check(UweFixes.UweFixesMod.Answer([]) == UweFixes.UweFixesMod.NoPass || Report.Last is not null, "console: answers before any data pass");
}

// ---------------------------------------------------------------- helpers
LoadOrder Order(params (string Name, string Path)[] more)
{
    var order = new LoadOrder();
    foreach (var name in LoadOrder.BaseFiles) order.Entries.Add(new LoadOrderEntry(name, Path.Combine(opts.Kenshi, "data", name)));
    order.Entries.Add(new LoadOrderEntry("Universal Wasteland Expansion.mod", opts.Uwe));
    foreach (var (name, path) in more) order.Entries.Add(new LoadOrderEntry(name, path));
    return order;
}

string Input(string name) => Path.Combine(opts.Inputs, name);

Report Run(Action<GameDatabase> first)
{
    Report? report = null;
    GameDatabase.Load(Order(), db => { first(db); var t = new DatabaseTarget(db); report = Applier.Apply(file, t); });
    return report!;
}

static void Change(GameDatabase db, string sid, Action<FcsRecord> fill)
{
    var r = db.Find(sid)!;
    var c = new FcsRecord { StringId = sid, RecordType = r.Type, Name = r.Name, Flags = 1 };
    fill(c);
    db.Change(c, "another mod.mod");
}

static object Other(object v) => v switch
{
    bool b => !b, int i => i + 1, float f => f + 1, string s => s + " (changed)",
    System.Numerics.Vector3 x => x + System.Numerics.Vector3.One, System.Numerics.Vector4 x => x + System.Numerics.Vector4.One,
    _ => throw new ArgumentException("no kind"),
};

static void Put(FcsRecord r, string kind, string field, object value)
{
    switch (kind)
    {
        case "b": r.Bools[field] = (bool)value; break;
        case "f": r.Floats[field] = (float)value; break;
        case "i": r.Ints[field] = (int)value; break;
        case "v3": r.Vector3S[field] = (System.Numerics.Vector3)value; break;
        case "v4": r.Vector4S[field] = (System.Numerics.Vector4)value; break;
        case "s": r.Strings[field] = (string)value; break;
        default: r.Filenames[field] = (string)value; break;
    }
}

static object? Field(GameRecord r, string kind, string field) => kind switch
{
    "b" => r.Bools.TryGetValue(field, out var b) ? b : null,
    "f" => r.Floats.TryGetValue(field, out var f) ? f : null,
    "i" => r.Ints.TryGetValue(field, out var i) ? i : null,
    "v3" => r.Vector3S.TryGetValue(field, out var v3) ? v3 : null,
    "v4" => r.Vector4S.TryGetValue(field, out var v4) ? v4 : null,
    "s" => r.Strings.TryGetValue(field, out var s) ? s : null,
    _ => r.Filenames.TryGetValue(field, out var fn) ? fn : null,
};

sealed record Options(string Mode, string Inputs, string Kenshi, string Uwe)
{
    public static Options Read(string[] a)
    {
        string Value(string key, string fallback) { int i = Array.IndexOf(a, key); return i >= 0 && i + 1 < a.Length ? a[i + 1] : fallback; }
        return new Options(a.Length > 0 && !a[0].StartsWith("--") ? a[0] : "all", Value("--inputs", "inputs"),
            Value("--kenshi", @"E:\SteamLibrary\steamapps\common\Kenshi"),
            Value("--uwe", @"E:\SteamLibrary\steamapps\workshop\content\233860\2142406806\Universal Wasteland Expansion.mod"));
    }
}
