using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Gameplay;
using UweFixes.Core;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace UweFixes.Game;

internal static class TownCycleGuard
{
    [ThreadStatic] private static bool s_lookingAhead;
    private static MethodInfo? s_choose;
    private static MethodInfo? s_replace;
    private static readonly HashSet<string> AffectedVersions = new(StringComparer.Ordinal)
    {
        "43-UC Warring Factions.mod", "15-UC Warring Factions.mod",
        "26-UC Warring Factions.mod", "159-UC Warring Factions.mod",
        "1532930-__world reactions NE.mod", "1533595-__world reactions Slavers.mod",
        "48-UC Warring Factions.mod", "46-UC Warring Factions.mod",
        "352-UC Warring Factions.mod", "1533601-__world reactions Slavers.mod",
        "2759392-Hiver Expansion.mod", "2759391-Hiver Expansion.mod",
        "5009620-Universal Wasteland Expansion.mod", "5009623-Universal Wasteland Expansion.mod",
        "5031382-Universal Wasteland Expansion.mod", "5054731-Universal Wasteland Expansion.mod",
        "5031519-Universal Wasteland Expansion.mod", "1533604-__world reactions Slavers.mod",
        "1532943-__world reactions NE.mod", "1532944-__world reactions NE.mod",
        "54-UC Warring Factions.mod"
    };

    internal static string? OverrideConflict(GameDatabase data, Fix fix)
    {
        if (fix.Id is not ("politics-04" or "politics-06" or "politics-09")) return null;
        foreach (var sid in fix.Edits.SelectMany(edit => new[] { edit.Sid, edit.Target })
                     .Where(sid => !string.IsNullOrEmpty(sid)).Distinct(StringComparer.Ordinal))
        {
            if (data.Find(sid) is not { } record) continue;
            var modifier = data.ModsOf(record).FirstOrDefault(name => name != "Universal Wasteland Expansion");
            if (modifier is not null)
                return $"{record.Name} has an override from {modifier}; keep its town transition rules.";
        }
        return null;
    }

    internal static void Install(Harmony harmony)
    {
        var owner = typeof(PopulationSystem).Assembly.GetType("Meitou.Simulation.Population.TownOverrides");
        s_choose = owner is null ? null : AccessTools.Method(owner, "Choose", [typeof(TownSite), typeof(IWorldStates)]);
        s_replace = AccessTools.Method(typeof(TownSite), "Replace", [typeof(TownData)]);
        if (s_choose?.ReturnType != typeof(TownData) || s_replace?.ReturnType != typeof(void))
            throw new MissingMethodException("Meitou's town override selector or town replacement method changed.");
        harmony.Patch(s_choose, postfix: new HarmonyMethod(typeof(TownCycleGuard), nameof(AvoidCycle)));
    }

    private static void AvoidCycle(object __instance, TownSite site, IWorldStates states, ref TownData? __result)
    {
        if (s_lookingAhead || __result is not { } next || site.Replacement is not { } current ||
            (!AffectedVersions.Contains(current.Id) && !AffectedVersions.Contains(next.Id))) return;

        // A detached site keeps its real base town, owner rules and position.
        // The engine evaluates each candidate against the unchanged world state.
        var probe = new TownSite(site.Index, site.Record, site.Position, site.Zone);
        try
        {
            s_lookingAhead = true;
            if (ReturnsTo(current, next, version =>
            {
                s_replace!.Invoke(probe, [version]);
                return s_choose!.Invoke(__instance, [probe, states]) as TownData;
            }))
                __result = null;
        }
        finally
        {
            s_lookingAhead = false;
        }
    }

    internal static bool ReturnsTo(TownData current, TownData next, Func<TownData, TownData?> choose)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (TownData? step = next; step is not null && seen.Add(step.Id); step = choose(step))
            if (step.Id == current.Id) return true;
        return false;
    }
}
