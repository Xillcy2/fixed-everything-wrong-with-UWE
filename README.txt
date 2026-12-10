fixed everything wrong with UWE 2.1.0
=====================================

Bug fixes for Universal Wasteland Expansion (UWE) v32, for MeitouClient.

Needs: the newest MeitouClient (built on 0.25.1-nightly.20261201) and Universal Wasteland Expansion. Its ordinary zone overlays can also load in original Kenshi.

What it does
- As the game loads its data, it fixes UWE's mistakes: shops and talk that never work, wrong prices and refunds, items and armour with
  missing or wrong values, squads and towns that break, raids that never come, and text with typos.
- It checks every fix first. A fix is made only where UWE's own value is still there. If another mod (or a translation, or a UWE update)
  already changed that value, the other change is kept and that fix is left out, so it never undoes another mod's work.
- Text fixes are checked line by line, so a translated line keeps its translation.
- Fixes only MeitouClient can make, such as giving UWE's Paracers, Swamp Turtles and Landbats attack classes of their own, so no other mod's
  moves reach them, and town guards no longer carry a knocked-out person out of a building you own (setting "Guards leave people in
  your buildings" under Esc > Settings > Mods, on by default).

Load order: anywhere below Universal Wasteland Expansion.

To see what it fixed in your game, open the dev console and type: uwefixes   (or "uwefixes all" for every fix it left out, and why).
The game's log (log.txt in Meitou's version folder) has the same list.

Saves: it replaces version 1.0 of this mod. Saves made with 1.0 keep working.

Credits: Universal Wasteland Expansion is TreadLightly77's. This mod only fixes it.

2.1.0 test build for Meitou 0.25.1-nightly.20261201.
Settings > Mods > Extra UWE roaming squads (%) defaults to 100%.
Lower it to reduce the new ordinary roaming squads UWE adds to town
roaming pools. Existing platoons stay in play. Town residents and
shops, raids, nests, and the base game's roaming entries are outside
this control. The percent scales eligible spawn allowances, not the
worldwide headcount. It stops adding eligible squads once they reach
the scaled share of the town’s roaming budget. A final whole squad
can cross that threshold.

2.1 candidate additions
- Seven Hive and two Bughouse placements have corrected transforms. The eight zone
  files apply to the original placement IDs. A town overhaul touching those
  placements can win or lose those edits according to your load order.
- Use uwefixes research <name> in Meitou's console to look up prerequisites.
- The Meitou data corrections and settings require Meitou 0.25.1 or later.
  Original Kenshi can load the zone files, but the other fixes require Meitou.

The 2.1 package reached 95 of 95 interiors in the original Meitou probe sample.
