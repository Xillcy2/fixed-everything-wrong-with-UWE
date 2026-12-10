using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Meitou.Data.Fcs;

namespace UweFixes.Core;

/// <summary>Which part of the mod a fix belongs to: the bug fixes, the text fixes (applied line by line), or fixes only Meitou can use.</summary>
public enum FixGroup { Main, Text, Meitou }

public enum EditOp { Set, Add, Remove, New }

/// <summary>Three numbers of a list entry, as a data file stores them.</summary>
public readonly record struct Triple(int A, int B, int C)
{
    public override string ToString() => $"[{A}, {B}, {C}]";
}

/// <summary>
/// One change of a fix, with the value it expects to find. Set: <see cref="Kind"/> (b f i v3 v4 s fn) <see cref="Field"/>, <see cref="Old"/> (null =
/// not set) and <see cref="New"/>; field "name" is the record's name. Add: list entry <see cref="Target"/> in <see cref="List"/>, <see cref="OldEntry"/>
/// (null = not in the list) and <see cref="NewEntry"/>. Remove: the entry must hold <see cref="OldEntry"/>. New: a whole record.
/// </summary>
public sealed class Edit
{
    public EditOp Op { get; init; }
    public string Sid { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Field { get; init; } = "";
    public object? Old { get; init; }
    public object? New { get; init; }
    public string List { get; init; } = "";
    public string Target { get; init; } = "";
    public Triple? OldEntry { get; init; }
    public Triple? NewEntry { get; init; }
    public int TypeCode { get; init; }
    public string TypeName { get; init; } = "";
    public string Name { get; init; } = "";
    public IReadOnlyList<(string Kind, string Field, object Value)> Fields { get; init; } = [];
    public IReadOnlyList<(string List, IReadOnlyList<FcsReference> Entries)> Refs { get; init; } = [];

    public IReadOnlyList<FcsInstance> Instances { get; init; } = [];

    public bool IsName => Op == EditOp.Set && Field == "name";
}

public sealed record Fix(string Id, string Task, FixGroup Group, string Why, IReadOnlyList<Edit> Edits);

/// <summary>fixes.json (format uwe-fixes/1, written by uwe-fixes/mod/build.py export).</summary>
public sealed record FixFile(string Uwe, IReadOnlyList<Fix> Fixes)
{
    public const string Format = "uwe-fixes/1";
    static readonly string[] Kinds = ["b", "f", "i", "v3", "v4", "s", "fn"];

    /// <summary>Reads the file; anything it doesn't expect throws <see cref="FormatException"/> naming the fix and edit.</summary>
    public static FixFile Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { throw new FormatException($"fixes.json isn't valid JSON: {e.Message}", e); }
        using (doc)
        {
            var root = Object(doc.RootElement, "the file");
            if (Text(root, "format", "the file") != Format) throw new FormatException($"fixes.json isn't format {Format}");
            string uwe = Text(root, "uwe", "the file");
            var fixes = new List<Fix>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in Array(root, "fixes", "the file"))
            {
                Object(f, "a fix");
                string id = Text(f, "id", "a fix");
                if (!ids.Add(id)) throw new FormatException($"fix {id} is in fixes.json twice");
                string where = $"fix {id}";
                var group = Text(f, "group", where) switch
                {
                    "main" => FixGroup.Main, "text" => FixGroup.Text, "meitou" => FixGroup.Meitou,
                    var g => throw new FormatException($"{where}: there is no group '{g}'"),
                };
                var edits = new List<Edit>();
                int n = 0;
                foreach (var e in Array(f, "edits", where)) edits.Add(ParseEdit(e, $"{where} edit {++n}"));
                if (edits.Count == 0) throw new FormatException($"{where} has no edits");
                fixes.Add(new Fix(id, Text(f, "task", where), group, Text(f, "why", where), edits));
            }
            return new FixFile(uwe, fixes);
        }
    }

    static Edit ParseEdit(JsonElement e, string where)
    {
        Object(e, where);
        string op = Text(e, "op", where), sid = Text(e, "sid", where);
        switch (op)
        {
            case "set":
            {
                string kind = Text(e, "kind", where), field = Text(e, "field", where);
                if (!Kinds.Contains(kind)) throw new FormatException($"{where}: there is no kind '{kind}'");
                if (field == "name" && kind != "s") throw new FormatException($"{where}: a record's name has kind s");
                var old = Member(e, "old", where);
                return new Edit
                {
                    Op = EditOp.Set, Sid = sid, Kind = kind, Field = field,
                    Old = old.ValueKind == JsonValueKind.Null ? null : Value(kind, old, where),
                    New = Value(kind, Member(e, "new", where), where),
                };
            }
            case "add":
            {
                var old = Member(e, "old", where);
                return new Edit
                {
                    Op = EditOp.Add, Sid = sid, List = Text(e, "list", where), Target = Text(e, "target", where),
                    OldEntry = old.ValueKind == JsonValueKind.Null ? null : Entry(old, where), NewEntry = Entry(Member(e, "new", where), where),
                };
            }
            case "remove":
                return new Edit
                {
                    Op = EditOp.Remove, Sid = sid, List = Text(e, "list", where), Target = Text(e, "target", where),
                    OldEntry = Entry(Member(e, "old", where), where),
                };
            case "new":
            {
                var fields = new List<(string, string, object)>();
                foreach (var kindPart in Object(Member(e, "fields", where), where).EnumerateObject())
                {
                    if (!Kinds.Contains(kindPart.Name)) throw new FormatException($"{where}: there is no kind '{kindPart.Name}'");
                    foreach (var field in Object(kindPart.Value, where).EnumerateObject())
                        fields.Add((kindPart.Name, field.Name, Value(kindPart.Name, field.Value, $"{where} {field.Name}")));
                }
                var refs = new List<(string, IReadOnlyList<FcsReference>)>();
                foreach (var list in Object(Member(e, "refs", where), where).EnumerateObject())
                {
                    var entries = new List<FcsReference>();
                    foreach (var x in ArrayOf(list.Value, $"{where} {list.Name}"))
                    {
                        if (x.ValueKind != JsonValueKind.Array || x.GetArrayLength() != 4 || x[0].ValueKind != JsonValueKind.String)
                            throw new FormatException($"{where}: an entry of {list.Name} must be [target, a, b, c]");
                        entries.Add(new FcsReference(x[0].GetString()!, Whole(x[1], where), Whole(x[2], where), Whole(x[3], where)));
                    }
                    refs.Add((list.Name, entries));
                }
                var typeCode = Member(e, "typeCode", where);
                return new Edit
                {
                    Op = EditOp.New, Sid = sid, TypeName = Text(e, "type", where), TypeCode = Whole(typeCode, where), Name = Text(e, "name", where),
                    Fields = fields, Refs = refs, Instances = ReadInstances(e, where),
                };
            }
            default:
                throw new FormatException($"{where}: there is no op '{op}'");
        }
    }

    static List<FcsInstance> ReadInstances(JsonElement edit, string where)
    {
        var instances = new List<FcsInstance>();
        if (!edit.TryGetProperty("instances", out var value)) return instances;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in ArrayOf(value, where))
        {
            var id = Text(node, "id", where);
            if (!ids.Add(id)) throw new FormatException($"{where}: duplicate instance {id}");
            var rotation = (Vector4)Value("v4", Member(node, "rotation", where), where);
            var instance = new FcsInstance
            {
                Id = id, Target = Text(node, "target", where),
                Position = (Vector3)Value("v3", Member(node, "position", where), where),
                Rotation = new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W),
            };
            foreach (var state in ArrayOf(Member(node, "states", where), where))
                instance.States.Add((string)Value("s", state, where));
            instances.Add(instance);
        }
        return instances;
    }

    static object Value(string kind, JsonElement v, string where) => kind switch
    {
        "b" when v.ValueKind is JsonValueKind.True or JsonValueKind.False => v.GetBoolean(),
        "i" => Whole(v, where),
        "f" => Single(v, where),
        "v3" when v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3 => new Vector3(Single(v[0], where), Single(v[1], where), Single(v[2], where)),
        "v4" when v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 4 =>
            new Vector4(Single(v[0], where), Single(v[1], where), Single(v[2], where), Single(v[3], where)),
        "s" or "fn" when v.ValueKind == JsonValueKind.String => v.GetString()!,
        _ => throw new FormatException($"{where}: {v.GetRawText()} isn't a value of kind {kind}"),
    };

    static float Single(JsonElement v, string where)
    {
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetSingle(out float f) || !float.IsFinite(f))
            throw new FormatException($"{where}: {v.GetRawText()} isn't a decimal the game can hold");
        return f;
    }

    static int Whole(JsonElement v, string where)
    {
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int i)) throw new FormatException($"{where}: {v.GetRawText()} isn't a whole number");
        return i;
    }

    static Triple Entry(JsonElement v, string where)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 3) throw new FormatException($"{where}: a list entry needs three whole numbers");
        return new Triple(Whole(v[0], where), Whole(v[1], where), Whole(v[2], where));
    }

    static JsonElement Object(JsonElement v, string where) =>
        v.ValueKind == JsonValueKind.Object ? v : throw new FormatException($"{where} must be an object");

    static JsonElement Member(JsonElement o, string key, string where) =>
        o.TryGetProperty(key, out var v) ? v : throw new FormatException($"{where} has no '{key}'");

    static string Text(JsonElement o, string key, string where)
    {
        var v = Member(o, key, where);
        if (v.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(v.GetString()) && key != "why")
            throw new FormatException($"{where}: '{key}' must be text");
        return v.GetString()!;
    }

    static JsonElement.ArrayEnumerator Array(JsonElement o, string key, string where) => ArrayOf(Member(o, key, where), $"{where} '{key}'");

    static JsonElement.ArrayEnumerator ArrayOf(JsonElement v, string where) =>
        v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : throw new FormatException($"{where} must be a list");

    /// <summary>A value as fixes.json writes it, for reports.</summary>
    public static string Show(object? v) => v switch
    {
        null => "not set",
        string s => JsonSerializer.Serialize(s),
        bool b => b ? "true" : "false",
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        Vector3 x => $"[{Show(x.X)}, {Show(x.Y)}, {Show(x.Z)}]",
        Vector4 x => $"[{Show(x.X)}, {Show(x.Y)}, {Show(x.Z)}, {Show(x.W)}]",
        IFormattable x => x.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };
}
