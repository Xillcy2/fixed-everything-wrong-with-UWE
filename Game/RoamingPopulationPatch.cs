using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace UweFixes.Game;

internal static class RoamingPopulationPatch
{
    private static Dictionary<string, Dictionary<string, int[]>> s_additions = new();
    internal static int Percent = 100;

    internal static void Install(Harmony harmony, string folder)
    {
        s_additions = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int[]>>>(
            File.ReadAllText(Path.Combine(folder, "roaming-additions.json")))
            ?? throw new InvalidDataException("Missing UWE roaming population records.");
        var target = AccessTools.Method(typeof(PopulationSystem), "PoolWeights",
            [typeof(World), typeof(TownSite), typeof(float).MakeByRefType()]);
        if (target?.ReturnType != typeof(List<(RecordLink, float)>))
            throw new MissingMethodException(nameof(PopulationSystem), "PoolWeights");
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(RoamingPopulationPatch), nameof(AdjustWeights)));
    }

    private static void AdjustWeights(World world, TownSite site, ref float total,
        List<(RecordLink Entry, float Weight)> __result, PopulationData ____data, PopulationSettings ____settings)
    {
        int percent = Volatile.Read(ref Percent);
        if (percent == 100 || site.Town.Type == TownType.Nest ||
            !s_additions.TryGetValue((site.Replacement ?? site.Record).Id, out var eligible)) return;

        int faction = ____data.SiteFactions[site.Index];
        if (faction < 0) return;
        int townBudget = (int)MathF.Floor(____settings.RoamingShare * ____data.Factions[faction].RoamingPopulation *
            ____settings.PopulationMultiplier);
        long extraBudget = (long)townBudget * percent / 100;
        long existingHeads = 0;
        foreach (var platoon in world.Platoons.All)
        {
            if (platoon.Origin != site.Index || platoon.Pinned || platoon.Campaign is not null || platoon.Dead) continue;
            if (eligible.ContainsKey(platoon.TemplateId)) existingHeads += platoon.Size;
        }

        ReduceWeights(site.Record.Id, eligible, percent, existingHeads >= extraBudget, ref total, __result);
    }

    internal static void ReduceWeights(string town, Dictionary<string, int[]> eligible, int percent, bool budgetFull,
        ref float total, List<(RecordLink Entry, float Weight)> weights)
    {
        if (percent == 100) return;

        total = 0;
        for (int index = weights.Count - 1; index >= 0; index--)
        {
            var (entry, weight) = weights[index];
            if (eligible.TryGetValue(entry.Id, out var original) && original.Length == 3 &&
                original[0] == entry.V0 && original[1] == entry.V1 && original[2] == entry.V2)
            {
                // Meitou has already subtracted the existing squads from its weight.
                int cap = budgetFull ? 0 : ScaledCap(entry.V0, percent, town, entry.Id);
                weight -= entry.V0 - cap;
                if (weight <= 0)
                {
                    weights.RemoveAt(index);
                    continue;
                }
                weights[index] = (entry, weight);
            }
        }

        foreach (var (_, weight) in weights) total += weight;
    }

    internal static int ScaledCap(int cap, int percent, string town, string template)
    {
        // Stable rounding lets one-squad entries thin out across towns without
        // changing the decision on each roll or reload.
        uint hash = 2166136261;
        foreach (char c in town) hash = unchecked((hash ^ c) * 16777619);
        hash = unchecked(hash * 16777619);
        foreach (char c in template) hash = unchecked((hash ^ c) * 16777619);
        long scaled = (long)cap * Math.Clamp(percent, 0, 100);
        return (int)(scaled / 100 + (hash % 100 < scaled % 100 ? 1 : 0));
    }
}
