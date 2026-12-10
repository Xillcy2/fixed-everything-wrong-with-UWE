using Meitou.Data;
using Meitou.Data.Fcs;

namespace UweFixes.Game;

internal static class ResearchLookup
{
    internal static GameDatabase? Data { get; set; }

    internal static string Answer(string query)
    {
        if (query.Length == 0) return "Use uwefixes research <research name>.";
        if (Data is not { } data) return "The merged research data is unavailable.";
        var matches = data.Records.Values.Where(r => r.Type == FcsRecordType.Research &&
                r.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.StringId, StringComparer.Ordinal)
            .Take(11).ToArray();
        if (matches.Length == 0) return $"No research name contains '{query}'.";

        var lines = new List<string>();
        foreach (var root in matches.Take(10))
            Walk(data, root, 0, lines, new HashSet<string>(StringComparer.Ordinal));
        if (matches.Length > 10) lines.Add("More results exist. Use a more specific name.");
        return string.Join("\n", lines);
    }

    private static void Walk(GameDatabase data, GameRecord step, int depth, List<string> lines, HashSet<string> shown)
    {
        string prefix = new(' ', 2 * depth);
        if (!shown.Add(step.StringId))
        {
            lines.Add($"{prefix}{step.Name} (listed above)");
            return;
        }

        lines.Add(prefix + step.Name);
        foreach (var requirement in step.GetReferences("requirements"))
            if (data.Find(requirement.TargetStringId) is { Type: FcsRecordType.Research } parent)
                Walk(data, parent, depth + 1, lines, shown);
    }
}
