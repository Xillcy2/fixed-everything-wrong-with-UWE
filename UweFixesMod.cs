using Meitou.Modding;
using Meitou.Simulation;
using UweFixes.Core;
using UweFixes.Game;

namespace UweFixes;

/// <summary>
/// "fixed everything wrong with UWE" 2.1.0. Its late data pass applies fixes.json (each fix only where UWE v32's values are still there), and the
/// console command <c>uwefixes</c> says what it applied and left out. Optional rules adjust guard behaviour and new roaming spawns.
/// </summary>
public sealed class UweFixesMod : IMod, IModDataPhase
{
    public const string FixesFile = "fixes.json";

    /// <summary>Nothing here: the fixes go in the late pass, so their checks see every other mod's data pass first.</summary>
    public void EditData(ModDataContext context)
    {
    }

    /// <summary>
    /// Reads fixes.json and queues the fixes. A missing or broken file throws, so Meitou applies none of them and leaves the mod out with the reason.
    /// </summary>
    public void EditLateData(ModDataContext context)
    {
        var file = FixFile.Parse(File.ReadAllText(Path.Combine(context.Folder, FixesFile)));
        var report = Applier.Apply(file, new ContextTarget(context), conflict: fix => TownCycleGuard.OverrideConflict(context.Data, fix));
        ResearchLookup.Data = context.Data;
        Report.Last = report;
        foreach (var line in report.Lines()) context.Log(line);
    }

    public void Initialize(ModContext context)
    {
        context.AddConsoleCommand("uwefixes", "uwefixes [all | research <name>]", "What \"fixed everything wrong with UWE\" applied and left out", Answer);

        var settings = new UweFixesSettings();
        var group = context.AddSettings(settings);
        GuardRule.Wanted = settings.GuardsLeavePlayerBuildings;
        Volatile.Write(ref RoamingPopulationPatch.Percent, settings.ExtraUweRoamingSquads);
        group.Changed += _ =>
        {
            GuardRule.Wanted = settings.GuardsLeavePlayerBuildings;
            Volatile.Write(ref RoamingPopulationPatch.Percent, settings.ExtraUweRoamingSquads);
        };
        try
        {
            RoamingPopulationPatch.Install(context.Harmony, context.Folder);
            context.Log($"extra UWE roaming squads: {settings.ExtraUweRoamingSquads}%");
        }
        catch (Exception e)
        {
            context.Log($"extra UWE roaming squads unavailable: {e.GetBaseException().Message}");
        }

        try { TownCycleGuard.Install(context.Harmony); }
        catch (Exception e) { context.Log($"town cycle guard unavailable: {e.GetBaseException().Message}"); }

        // people-25 in code. A member this game lacks leaves this part off with the reason; the data fixes stay on.
        // Everything that touches the game's internals is inside the try: a throw out of Initialize would refuse the whole mod.
        string guards;
        try
        {
            if (GuardsLeavePlayerBuildings.Missing() is { } missing) guards = $"off (not in this game: {missing})";
            else
            {
                context.Harmony.Patch(GuardsLeavePlayerBuildings.Target()!, GuardsLeavePlayerBuildings.PrefixMethod, GuardsLeavePlayerBuildings.PostfixMethod);
                context.AddSystem("uwe-fixes.guards", _ => new GuardRuleInputs(), SystemAnchor.End);
                guards = settings.GuardsLeavePlayerBuildings ? "on" : "off in the settings";
            }
        }
        catch (Exception e)
        {
            guards = $"off (patch refused: {e.GetBaseException().Message})";
        }

        context.Log($"ready {Version}: {Report.Last?.Summary ?? NoPass}; {GuardsLeavePlayerBuildings.Part}: {guards}");
    }

    internal const string Version = "2.1.0";
    internal const string NoPass = "no data pass ran in this session (a tool that doesn't read the game data, or the mod was left out), so no fix is applied";

    internal static string Answer(ConsoleCommandContext c) => Answer(c.Arguments);

    internal static string Answer(IReadOnlyList<string> arguments)
    {
        if (arguments.Count > 0 && arguments[0].Equals("research", StringComparison.OrdinalIgnoreCase))
            return ResearchLookup.Answer(string.Join(" ", arguments.Skip(1)).Trim());
        if (Report.Last is not { } report) return NoPass;
        bool all = arguments.Count > 0 && string.Equals(arguments[0], "all", StringComparison.OrdinalIgnoreCase);
        return string.Join("\n", report.Lines(all ? int.MaxValue : 20));
    }
}
