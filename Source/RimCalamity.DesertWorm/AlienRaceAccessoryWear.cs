using HarmonyLib;
using Verse;

namespace RimCalamity
{
    // Races that lock apparel to their own list reject RC accessories before the
    // normal wear checks. Those accessories have no race-specific graphic, so
    // allow the layer wherever such a lock is the only reason they fail.
    [StaticConstructorOnStartup]
    internal static class AlienRaceAccessoryWear
    {
        static AlienRaceAccessoryWear()
        {
            var canWear = AccessTools.Method("AlienRace.RaceRestrictionSettings:CanWear");
            if (canWear == null) return;
            new Harmony("cross.rimcalamity.alienrace.accessories").Patch(
                canWear, postfix: new HarmonyMethod(typeof(AlienRaceAccessoryWear), nameof(AllowAccessoryLayer)));
        }

        private static void AllowAccessoryLayer(ThingDef apparel, ref bool __result)
        {
            if (__result || apparel?.apparel?.layers == null) return;
            for (int i = 0; i < apparel.apparel.layers.Count; i++)
            {
                if (apparel.apparel.layers[i]?.defName == "RC_Accessory")
                {
                    __result = true;
                    return;
                }
            }
        }
    }
}
