using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;

namespace UweFixes.Core;

/// <summary>
/// What the applier reads and writes: the merged game data as it is now, and a queue of changes merged after it returns. In the game it is the data
/// pass's context (Game/ContextTarget); the offline check uses a loaded database (UweFixesCheck/DatabaseTarget). Both queue exactly as
/// <c>ModDataContext.Edit</c> and <c>Add</c> do.
/// </summary>
public interface IDataTarget
{
    GameRecord? Find(string stringId);
    FcsRecord Edit(string stringId);
    FcsRecord Add(string stringId, FcsRecordType type, string name);
}

/// <summary>
/// Applies fixes.json. A main or Meitou fix is applied whole, and only when every value it changes is still the value UWE v32 has (another mod, a
/// translation or a UWE update may have changed it: then that wins and the fix is left out). A text fix is applied line by line, so a translated
/// line keeps its translation. Every check is made before anything is queued, against the data as it is when the pass starts.
/// </summary>
public static class Applier
{
    public static Report Apply(FixFile file, IDataTarget data, Func<Fix, bool>? include = null, Func<Fix, string?>? conflict = null)
    {
        var report = new Report();
        foreach (var fix in file.Fixes)
        {
            if (include is not null && !include(fix)) continue;
            if (conflict?.Invoke(fix) is { } reason)
            {
                report.Add(new FixOutcome(fix, 0, new Problem(fix.Edits[0], ProblemKind.Changed, reason)));
                continue;
            }
            if (fix.Group == FixGroup.Text) ApplyLines(fix, data, report);
            else ApplyWhole(fix, data, report);
        }
        return report;
    }

    static void ApplyWhole(Fix fix, IDataTarget data, Report report)
    {
        var added = fix.Edits.Where(e => e.Op == EditOp.New).Select(e => e.Sid).ToHashSet(StringComparer.Ordinal);
        foreach (var edit in fix.Edits)
        {
            if (Problem(edit, data, added) is { } problem)
            {
                report.Add(new FixOutcome(fix, 0, problem));
                return;
            }
        }
        var queued = new Dictionary<string, FcsRecord>(StringComparer.Ordinal);
        foreach (var edit in fix.Edits) Queue(edit, data, queued);
        report.Add(new FixOutcome(fix, fix.Edits.Count, null));
        report.Changes += queued.Count;
    }

    static readonly HashSet<string> NoneAdded = [];

    static void ApplyLines(Fix fix, IDataTarget data, Report report)
    {
        var queued = new Dictionary<string, FcsRecord>(StringComparer.Ordinal);
        int applied = 0;
        Problem? first = null;
        foreach (var edit in fix.Edits)
        {
            if (Problem(edit, data, NoneAdded) is { } problem)
            {
                first ??= problem;
                report.SkippedLines.Add((fix, problem));
                continue;
            }
            Queue(edit, data, queued);
            applied++;
        }
        report.Add(new FixOutcome(fix, applied, first));
        report.Changes += queued.Count;
    }

    /// <summary>Why <paramref name="edit"/> can't be applied as it is, or null. <paramref name="added"/>: the records its own fix adds.</summary>
    public static Problem? Problem(Edit edit, IDataTarget data, IReadOnlySet<string> added)
    {
        if (edit.Op == EditOp.New)
            return data.Find(edit.Sid) is { } there ? new Problem(edit, ProblemKind.AlreadyThere, $"{edit.Sid} is already loaded ({there.Name})") : null;

        var record = data.Find(edit.Sid);
        if (record is null) return new Problem(edit, ProblemKind.Missing, $"{edit.Sid} isn't loaded");
        if (edit.Op == EditOp.Set)
        {
            object? now = edit.IsName ? record.Name : Current(record, edit.Kind, edit.Field);
            if (Same(now, edit.Old)) return null;
            var kind = Same(now, edit.New) ? ProblemKind.AlreadyFixed : ProblemKind.Changed;
            return new Problem(edit, kind, $"{edit.Sid} ({record.Name}) {edit.Field} is {FixFile.Show(now)}, not {FixFile.Show(edit.Old)}");
        }

        if (!added.Contains(edit.Target) && data.Find(edit.Target) is null)
            return new Problem(edit, ProblemKind.Missing, $"{edit.Sid} {edit.List} points to {edit.Target}, which isn't loaded");
        Triple? entry = null;
        foreach (var r in record.GetReferences(edit.List))
            if (r.TargetStringId == edit.Target) entry = new Triple(r.Values.Value0, r.Values.Value1, r.Values.Value2);
        if (entry == edit.OldEntry) return null;
        bool fixedAlready = edit.Op == EditOp.Remove ? entry is null : entry == edit.NewEntry;
        return new Problem(edit, fixedAlready ? ProblemKind.AlreadyFixed : ProblemKind.Changed,
            $"{edit.Sid} ({record.Name}) {edit.List} {edit.Target} is {(entry is { } t ? t.ToString() : "not in the list")}, " +
            $"not {(edit.OldEntry is { } o ? o.ToString() : "absent")}");
    }

    static object? Current(GameRecord r, string kind, string field) => kind switch
    {
        "b" => r.Bools.TryGetValue(field, out var b) ? b : null,
        "f" => r.Floats.TryGetValue(field, out var f) ? f : null,
        "i" => r.Ints.TryGetValue(field, out var i) ? i : null,
        "v3" => r.Vector3S.TryGetValue(field, out var v3) ? v3 : null,
        "v4" => r.Vector4S.TryGetValue(field, out var v4) ? v4 : null,
        "s" => r.Strings.TryGetValue(field, out var s) ? s : null,
        "fn" => r.Filenames.TryGetValue(field, out var fn) ? fn : null,
        _ => throw new ArgumentException($"no kind {kind}"),
    };

    /// <summary>Equal as the game stores them: decimals compared bit for bit (as 32-bit numbers), text exactly.</summary>
    public static bool Same(object? a, object? b) => (a, b) switch
    {
        (null, null) => true,
        (float x, float y) => Bits(x) == Bits(y),
        (Vector3 x, Vector3 y) => Bits(x.X) == Bits(y.X) && Bits(x.Y) == Bits(y.Y) && Bits(x.Z) == Bits(y.Z),
        (Vector4 x, Vector4 y) => Bits(x.X) == Bits(y.X) && Bits(x.Y) == Bits(y.Y) && Bits(x.Z) == Bits(y.Z) && Bits(x.W) == Bits(y.W),
        (string x, string y) => string.Equals(x, y, StringComparison.Ordinal),
        (null, _) or (_, null) => false,
        _ => a.Equals(b),
    };

    static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

    static void Queue(Edit edit, IDataTarget data, Dictionary<string, FcsRecord> queued)
    {
        if (edit.Op == EditOp.New)
        {
            var created = data.Add(edit.Sid, (FcsRecordType)edit.TypeCode, edit.Name);
            foreach (var (kind, field, value) in edit.Fields) Put(created, kind, field, value);
            foreach (var (list, entries) in edit.Refs) created.References[list] = [.. entries];
            created.Instances.AddRange(edit.Instances);
            queued[edit.Sid] = created;
            return;
        }
        if (!queued.TryGetValue(edit.Sid, out var change)) queued[edit.Sid] = change = data.Edit(edit.Sid);
        switch (edit.Op)
        {
            case EditOp.Set when edit.IsName:
                change.Name = (string)edit.New!;
                change.Flags |= 2;                                // 2: the game renames the record
                break;
            case EditOp.Set:
                Put(change, edit.Kind, edit.Field, edit.New!);
                break;
            case EditOp.Add:
                List(change, edit.List).Add(new FcsReference(edit.Target, edit.NewEntry!.Value.A, edit.NewEntry.Value.B, edit.NewEntry.Value.C));
                break;
            case EditOp.Remove:
                List(change, edit.List).Add(FcsReference.Removed(edit.Target));
                break;
        }
    }

    static List<FcsReference> List(FcsRecord change, string list)
    {
        if (!change.References.TryGetValue(list, out var entries)) change.References[list] = entries = [];
        return entries;
    }

    static void Put(FcsRecord r, string kind, string field, object value)
    {
        switch (kind)
        {
            case "b": r.Bools[field] = (bool)value; break;
            case "f": r.Floats[field] = (float)value; break;
            case "i": r.Ints[field] = (int)value; break;
            case "v3": r.Vector3S[field] = (Vector3)value; break;
            case "v4": r.Vector4S[field] = (Vector4)value; break;
            case "s": r.Strings[field] = (string)value; break;
            case "fn": r.Filenames[field] = (string)value; break;
            default: throw new ArgumentException($"no kind {kind}");
        }
    }
}
