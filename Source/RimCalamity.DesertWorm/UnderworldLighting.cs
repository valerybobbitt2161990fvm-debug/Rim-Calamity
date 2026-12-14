using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // The cavern is lit by lava even away from individual ruins. Keep this scoped
    // to the Underworld so ordinary underground maps retain their own darkness.
    [StaticConstructorOnStartup]
    internal static class UnderworldLighting
    {
        internal const float LavaAmbientGlow = 0.88f;

        static UnderworldLighting()
        {
            var harmony = new Harmony("cross.rimcalamity.underworld.lighting");
            harmony.Patch(
                AccessTools.Method(typeof(SkyManager), "CurrentSkyTarget"),
                prefix: new HarmonyMethod(typeof(UnderworldLighting), nameof(LavaSky)));
            harmony.Patch(AccessTools.Method(typeof(GlowGrid), nameof(GlowGrid.GroundGlowAt)),
                postfix: new HarmonyMethod(typeof(UnderworldLighting), nameof(LavaGroundGlow)));
        }

        private static bool LavaSky(Map ___map, ref SkyTarget __result)
        {
            if (___map?.Parent is not UnderworldSite) return true;
            __result = new SkyTarget(LavaAmbientGlow, new SkyColorSet(
                new Color(0.98f, 0.91f, 0.86f, 1f),
                new Color(0.86f, 0.76f, 0.70f, 1f),
                new Color(0.99f, 0.93f, 0.87f, 1f), 1f), 1f, 0f);
            return false;
        }

        private static void LavaGroundGlow(Map ___map, bool ignoreSky, ref float __result)
        {
            if (!ignoreSky && ___map?.Parent is UnderworldSite && __result < LavaAmbientGlow)
                __result = LavaAmbientGlow;
        }
    }
}
