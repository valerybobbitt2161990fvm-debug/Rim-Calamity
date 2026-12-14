using System;
using HarmonyLib;
using RimCalamity;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class GiantClamTargeting
    {
        static GiantClamTargeting()
        {
            try
            {
                var harmony = new Harmony("cross.rimcalamity.giantclam");
                harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.ThreatDisabled)),
                    postfix: new HarmonyMethod(typeof(GiantClamTargeting), nameof(AirborneTarget)));
                harmony.Patch(AccessTools.Method(typeof(GenHostility), nameof(GenHostility.IsPotentialThreat)),
                    prefix: new HarmonyMethod(typeof(GiantClamTargeting), nameof(EncounterStillActive)));
                harmony.Patch(AccessTools.Method(typeof(Projectile), "CanHit"),
                    postfix: new HarmonyMethod(typeof(GiantClamTargeting), nameof(ProjectileTarget)));
                foreach (var method in typeof(Verb).GetMethods())
                    if (method.Name == nameof(Verb.CanHitTarget) || method.Name == nameof(Verb.TryStartCastOn))
                        harmony.Patch(method, prefix: new HarmonyMethod(typeof(GiantClamTargeting), nameof(VerbTarget)));
            }
            catch (Exception error)
            {
                Log.ErrorOnce("[RimCalamity] Giant clam target hooks could not be installed: " + error, 31521044);
            }
        }

        private static void AirborneTarget(Pawn __instance, ref bool __result)
        {
            if (__instance is ClamPawn clam && clam.Airborne) __result = true;
        }

        private static bool EncounterStillActive(IAttackTarget __0, ref bool __result)
        {
            if (__0?.Thing is not ClamPawn clam || !clam.Spawned || clam.Dead || !clam.IsAngry) return true;
            __result = true;
            return false;
        }

        private static void ProjectileTarget(Thing __0, ref bool __result)
        {
            if (__0 is ClamPawn clam && clam.Airborne) __result = false;
        }

        private static bool VerbTarget(LocalTargetInfo __0, ref bool __result)
        {
            if (__0.Thing is not ClamPawn clam || !clam.Airborne) return true;
            __result = false;
            return false;
        }

    }
}
