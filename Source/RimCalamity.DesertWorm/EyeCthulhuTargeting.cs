using System;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class EyeCthulhuTargeting
    {
        static EyeCthulhuTargeting()
        {
            try
            {
                var harmony = new Harmony("cross.rimcalamity.eyeofcthulhu");
                harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.ThreatDisabled)),
                    postfix: new HarmonyMethod(typeof(EyeCthulhuTargeting), nameof(ActiveTarget)));
                harmony.Patch(AccessTools.Method(typeof(GenHostility), nameof(GenHostility.IsPotentialThreat)),
                    prefix: new HarmonyMethod(typeof(EyeCthulhuTargeting), nameof(EncounterActive)));
            }
            catch (Exception error)
            { Log.ErrorOnce("[RimCalamity] Eye target hooks could not be installed: " + error, 44071001); }
        }

        // Hovering, warning, transformation and charging are all hittable. No despawn,
        // hidden threat or vanilla-target exclusion is used for this encounter.
        private static void ActiveTarget(Pawn __instance, ref bool __result)
        {
            if (__instance is EyeBossPawn eye && eye.Spawned && !eye.Dead && eye.CurrentBossHealth > 0) __result = false;
        }

        private static bool EncounterActive(IAttackTarget __0, ref bool __result)
        {
            if (__0?.Thing is not EyeBossPawn eye || !eye.Spawned || eye.Dead || eye.CurrentBossHealth <= 0) return true;
            __result = true;
            return false;
        }
    }
}
