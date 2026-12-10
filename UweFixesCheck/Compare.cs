using Meitou.Data;
using UweFixes.Core;

namespace UweFixesCheck;

/// <summary>A difference between two databases: the record, a key ("record", "type", "name", "b field", "list name", "instances") and what differs.</summary>
readonly record struct Difference(string Sid, string Key, string Text)
{
    public override string ToString() => $"{Sid}: {Key}: {Text}";
}

static class Compare
{
    /// <summary>Every difference between <paramref name="a"/> and <paramref name="b"/> in records, types, names, fields, list entries (with their
    /// order) and placed parts. Which file defined or changed a record is not compared.</summary>
    public static List<Difference> Differences(GameDatabase a, GameDatabase b)
    {
        var d = new List<Difference>();
        foreach (var id in a.Records.Keys.Union(b.Records.Keys).Order(StringComparer.Ordinal))
        {
            var x = a.Find(id);
            var y = b.Find(id);
            if (x is null || y is null) { d.Add(new(id, "record", x is null ? "only in the second" : "only in the first")); continue; }
            if (x.Type != y.Type) d.Add(new(id, "type", $"{x.Type} / {y.Type}"));
            if (x.Name != y.Name || x.BaseName != y.BaseName) d.Add(new(id, "name", $"{x.Name} / {y.Name}"));
            Table(d, id, "b", x.Bools, y.Bools);
            Table(d, id, "f", x.Floats, y.Floats);
            Table(d, id, "i", x.Ints, y.Ints);
            Table(d, id, "v3", x.Vector3S, y.Vector3S);
            Table(d, id, "v4", x.Vector4S, y.Vector4S);
            Table(d, id, "s", x.Strings, y.Strings);
            Table(d, id, "fn", x.Filenames, y.Filenames);
            foreach (var list in x.ReferenceLists.Union(y.ReferenceLists).Order(StringComparer.Ordinal))
            {
                var p = x.GetReferences(list);
                var q = y.GetReferences(list);
                if (!p.SequenceEqual(q)) d.Add(new(id, "list " + list, $"{Show(p)} / {Show(q)}"));
            }
            if (!SameInstances(x, y)) d.Add(new(id, "instances", $"{x.Instances.Count} / {y.Instances.Count}"));
        }
        return d;
    }

    static void Table<T>(List<Difference> d, string id, string kind, IReadOnlyDictionary<string, T> x, IReadOnlyDictionary<string, T> y)
    {
        foreach (var key in x.Keys.Union(y.Keys).Order(StringComparer.Ordinal))
        {
            object? p = x.TryGetValue(key, out var v) ? v : null;
            object? q = y.TryGetValue(key, out var w) ? w : null;
            if (!Applier.Same(p, q)) d.Add(new(id, $"{kind} {key}", $"{FixFile.Show(p)} / {FixFile.Show(q)}"));
        }
    }

    static bool SameInstances(GameRecord x, GameRecord y)
    {
        if (x.Instances.Count != y.Instances.Count) return false;
        foreach (var (key, i) in x.Instances)
        {
            if (!y.Instances.TryGetValue(key, out var j)) return false;
            if (i.Target != j.Target || i.Position != j.Position || i.Rotation != j.Rotation || !i.States.SequenceEqual(j.States)) return false;
        }
        return true;
    }

    static string Show(IReadOnlyList<GameReference> refs) =>
        refs.Count > 6 ? $"{refs.Count} entries" : "[" + string.Join(", ", refs.Select(r => $"{r.TargetStringId} {r.Values.Value0},{r.Values.Value1},{r.Values.Value2}")) + "]";
}
