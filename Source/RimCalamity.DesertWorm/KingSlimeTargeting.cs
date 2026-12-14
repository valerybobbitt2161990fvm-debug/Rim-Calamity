using System;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class KingSlimeTargeting
    {
        static KingSlimeTargeting()
        {
            try
            {
                var harmony = new Harmony("cross.rimcalamity.kingslime");
                harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.ThreatDisabled)),
                    postfix: new HarmonyMethod(typeof(KingSlimeTargeting), nameof(AirborneTarget)));
                harmony.Patch(AccessTools.Method(typeof(GenHostility), nameof(GenHostility.IsPotentialThreat)),
                    prefix: new HarmonyMethod(typeof(KingSlimeTargeting), nameof(EncounterStillActive)));
                harmony.Patch(AccessTools.Method(typeof(Projectile), "CanHit"),
                    postfix: new HarmonyMethod(typeof(KingSlimeTargeting), nameof(ProjectileTarget)));
                foreach (var method in typeof(Verb).GetMethods())
                    if (method.Name == nameof(Verb.CanHitTarget) || method.Name == nameof(Verb.TryStartCastOn))
                        harmony.Patch(method, prefix: new HarmonyMethod(typeof(KingSlimeTargeting), nameof(VerbTarget)));
            }
            catch (Exception error)
            { Log.ErrorOnce("[RimCalamity] King slime target hooks could not be installed: " + error, 36710102); }
        }

        private static void AirborneTarget(Pawn __instance, ref bool __result)
        {
            if (__instance is KingSlime king && king.Airborne) __result = true;
        }

        private static bool EncounterStillActive(IAttackTarget __0, ref bool __result)
        {
            if (__0?.Thing is not KingSlime king || !king.Spawned || king.Dead) return true;
            __result = true;
            return false;
        }

        private static void ProjectileTarget(Thing __0, ref bool __result)
        {
            if (__0 is KingSlime king && king.Airborne) __result = false;
        }

        private static bool VerbTarget(LocalTargetInfo __0, ref bool __result)
        {
            if (__0.Thing is not KingSlime king || !king.Airborne) return true;
            __result = false;
            return false;
        }
    }
}
