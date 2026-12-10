using Meitou.Modding;

namespace UweFixes;

/// <summary>The settings group on Esc > Settings > Mods. The player's value lives in meitou.user.json, so an update keeps it.</summary>
public sealed class UweFixesSettings
{
    [Setting("Guards leave people in your buildings",
        Hint = "Town guards don't carry a knocked-out person out of town while they lie in a building you own. Off: as in UWE.")]
    public bool GuardsLeavePlayerBuildings { get; set; } = true;
    
    [Setting("Extra UWE roaming squads (%)", Min = 0, Max = 100, Step = 5,
        Hint = "Scales new ordinary roaming squads added by UWE. Existing squads stay until they leave play.")]
    public int ExtraUweRoamingSquads { get; set; } = 100;
}
