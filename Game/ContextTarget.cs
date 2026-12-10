using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Modding;
using UweFixes.Core;

namespace UweFixes.Game;

/// <summary>The data pass's context as the applier's target: reads the merged data, queues through the context.</summary>
sealed class ContextTarget(ModDataContext context) : IDataTarget
{
    public GameRecord? Find(string stringId) => context.Data.Find(stringId);
    public FcsRecord Edit(string stringId) => context.Edit(stringId);
    public FcsRecord Add(string stringId, FcsRecordType type, string name) => context.Add(stringId, type, name);
}
