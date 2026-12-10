using Meitou.Data;
using Meitou.Data.Fcs;
using UweFixes.Core;

namespace UweFixesCheck;

/// <summary>
/// A loaded database as the applier's target, queueing exactly as ModDataContext.Edit and Add do (Meitou 0.25.0 ModDataContext.cs), then merging
/// the queue with GameDatabase.Change as ModHost.TryApplyChanges does, after the null checks of ModDataChanges.Problem.
/// </summary>
sealed class DatabaseTarget(GameDatabase db) : IDataTarget
{
    public const string ModFile = "fixed everything wrong with UWE.mod";
    readonly List<FcsRecord> _changes = [];
    public int Count => _changes.Count;

    public GameRecord? Find(string stringId) => db.Find(stringId);

    public FcsRecord Edit(string stringId)
    {
        var record = db.Find(stringId) ?? throw new ArgumentException($"no record {stringId} is loaded", nameof(stringId));
        return Queue(new FcsRecord { StringId = stringId, RecordType = record.Type, Name = record.Name, Flags = 1 });
    }

    public FcsRecord Add(string stringId, FcsRecordType type, string name)
    {
        if (db.Find(stringId) is not null) throw new ArgumentException($"record {stringId} is loaded already", nameof(stringId));
        return Queue(new FcsRecord { StringId = stringId, RecordType = type, Name = name });
    }

    FcsRecord Queue(FcsRecord r) { _changes.Add(r); return r; }

    public void Merge()
    {
        foreach (var r in _changes)
        {
            if (string.IsNullOrEmpty(r.StringId) || r.Name is null || r.Strings.Any(v => v.Value is null) || r.Filenames.Any(v => v.Value is null)
                || r.References.Any(l => l.Value is null || l.Value.Any(x => string.IsNullOrEmpty(x.TargetStringId))))
                throw new InvalidOperationException($"Meitou would refuse change {r.StringId}");
        }
        foreach (var r in _changes) db.Change(r, ModFile);
    }
}
