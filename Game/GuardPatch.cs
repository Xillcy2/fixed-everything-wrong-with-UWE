using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Kidnap;
using Meitou.Simulation.Population;

namespace UweFixes.Game;

/// <summary>
/// people-25: town guards (goal 273, "pick up intruders") carry knocked-out people out of town even when they lie inside a building the player's
/// faction owns. This leaves such bodies for the guard's search, which then takes the next nearest one. Design and evidence:
/// uwe-fixes/meitou-version/T26-spike.md (Meitou 0.25.0).
/// </summary>
/// <remarks>
/// How: the search (<c>TownDutySystem.Intruder</c>, internal, run in the serial town-duty look) already skips every body in its private
/// <c>_reserved</c> set. The prefix adds the bodies lying in player-owned buildings to that set and the postfix takes exactly those out again,
/// so Meitou's own code does the rest and runs unchanged when no such body exists. <c>_reserved</c> is only filled and cleared by the
/// once-per-tick body count (the prefix runs it first through <c>EnsureCounted</c>, so the original's own call does nothing) and otherwise only
/// read; neither set is in the state hash. Private fields are reached by Harmony injection (<c>____downed</c>, <c>____reserved</c>), so a renamed
/// member fails when the patch is applied, which leaves this part off with a log line: the data fixes stay on.
/// </remarks>
internal static class GuardsLeavePlayerBuildings
{
    internal const string Part = "guards leave people in your buildings (people-25)";
    static Action<TownDutySystem, World>? s_ensureCounted;

    internal static MethodBase? Target() =>
        AccessTools.Method(typeof(TownDutySystem), "Intruder", [typeof(World), typeof(int), typeof(CharacterCold), typeof(CampaignTown)]);

    /// <summary>The first member this game lacks, or null when all are there (then the census delegate is made).</summary>
    internal static string? Missing()
    {
        if (Target() is null) return "TownDutySystem.Intruder(World, int, CharacterCold, CampaignTown)";
        var ensure = AccessTools.Method(typeof(TownDutySystem), "EnsureCounted", [typeof(World)]);
        if (ensure is null || ensure.IsStatic || ensure.ReturnType != typeof(void)) return "TownDutySystem.EnsureCounted(World), an instance method returning nothing";
        if (AccessTools.Field(typeof(TownDutySystem), "_downed")?.FieldType != typeof(List<int>)) return "TownDutySystem._downed (List<int>)";
        if (AccessTools.Field(typeof(TownDutySystem), "_reserved")?.FieldType != typeof(HashSet<CharacterId>))
            return "TownDutySystem._reserved (HashSet<CharacterId>)";
        s_ensureCounted ??= AccessTools.MethodDelegate<Action<TownDutySystem, World>>(ensure);
        return null;
    }

    internal static HarmonyMethod PrefixMethod => new(typeof(GuardsLeavePlayerBuildings), nameof(Prefix));
    internal static HarmonyMethod PostfixMethod => new(typeof(GuardsLeavePlayerBuildings), nameof(Postfix));

    static void Prefix(TownDutySystem __instance, World world, CharacterCold cold, CampaignTown town, List<int> ____downed,
        HashSet<CharacterId> ____reserved, out List<CharacterId>? __state)
    {
        __state = null;
        int player = world.Player.Faction;
        if (!GuardRule.Applies(cold, town, player)) return;

        s_ensureCounted!(__instance, world);
        var table = world.Characters;
        foreach (int v in ____downed)
        {
            if (!GuardRule.InPlayerBuilding(world, v, player)) continue;
            var id = table.IdOf(v);
            if (____reserved.Add(id)) (__state ??= []).Add(id);
        }
    }

    static void Postfix(HashSet<CharacterId> ____reserved, List<CharacterId>? __state)
    {
        if (__state is null) return;
        for (int i = __state.Count - 1; i >= 0; i--) ____reserved.Remove(__state[i]);
    }
}

/// <summary>When the guard rule applies, and the ownership test (all public members; the same pair Meitou's own production code uses).</summary>
internal static class GuardRule
{
    /// <summary>The setting, set on the window thread.</summary>
    internal static volatile bool Wanted = true;

    /// <summary>The setting as of this tick: copied in a serial step (<see cref="GuardRuleInputs"/>), read only by the serial search.</summary>
    internal static bool On = true;

    /// <summary>Not the player's own guards (they keep clearing their own buildings), and only in placed towns (raiders holding a player outpost
    /// behave as before).</summary>
    internal static bool Applies(CharacterCold guard, CampaignTown town, int player) =>
        On && player >= 0 && !guard.IsPlayer && guard.Faction != player && town.Site >= 0;

    /// <summary>Does the body in <paramref name="slot"/> lie inside a building the player's faction owns: a bought town building (its property
    /// or its doors), or one the player built (a doorless one by its build site's owner).</summary>
    internal static bool InPlayerBuilding(World world, int slot, int player)
    {
        if (world.Sight.BuildingOf(slot) is not { } key) return false;
        int owner = world.Fixtures.OwnerOf(key);
        if (owner < 0 && world.Buildings.Find(key) is { } site) owner = site.Owner;
        return owner == player;
    }
}

/// <summary>Copies the setting into the simulation each tick, in a serial step.</summary>
internal sealed class GuardRuleInputs : ITickSystem
{
    public void Inputs(World world, IReadOnlyList<SimCommand> commands) => GuardRule.On = GuardRule.Wanted;
}
