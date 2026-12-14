using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class HiveMindConcealment
    {
        private static readonly Action<Building_TurretGun> ResetCurrentTarget =
            AccessTools.MethodDelegate<Action<Building_TurretGun>>(
                AccessTools.Method(typeof(Building_TurretGun), "ResetCurrentTarget"));

        private static readonly Action<Building_TurretGun> ResetForcedTarget =
            AccessTools.MethodDelegate<Action<Building_TurretGun>>(
                AccessTools.Method(typeof(Building_TurretGun), "ResetForcedTarget"));

        static HiveMindConcealment()
        {
            var harmony = new Harmony("cross.rimcalamity.hivemind.concealment");
            void Prefix(MethodBase target, string patch) =>
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(HiveMindConcealment), patch));
            void Postfix(MethodBase target, string patch) =>
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(HiveMindConcealment), patch));

            Postfix(AccessTools.Method(typeof(AttackTargetsCache), nameof(AttackTargetsCache.GetPotentialTargetsFor)),
                nameof(FilterAutomaticTargets));
            Prefix(AccessTools.Method(typeof(AttackTargetFinder), "FindBestReachableMeleeTarget"), nameof(FilterMeleeSearch));
            Prefix(AccessTools.Method(typeof(FloatMenuOptionProvider_DraftedAttack), "CanTarget"), nameof(AllowThingTarget));
            Prefix(AccessTools.Method(typeof(TargetingParameters), nameof(TargetingParameters.CanTarget)), nameof(AllowManualTarget));
            Prefix(AccessTools.Method(typeof(Pawn_MeleeVerbs), nameof(Pawn_MeleeVerbs.TryMeleeAttack)), nameof(AllowThingTarget));
            Prefix(AccessTools.Method(typeof(Verb), nameof(Verb.CanHitTarget)), nameof(AllowVerbTarget));
            Prefix(AccessTools.Method(typeof(Verb), nameof(Verb.CanHitTargetFrom)), nameof(AllowVerbTargetFrom));
            Prefix(AccessTools.Method(typeof(Verb), nameof(Verb.TryStartCastOn), new[]
            {
                typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(bool), typeof(bool), typeof(bool), typeof(bool)
            }), nameof(AllowVerbTarget));
            Prefix(AccessTools.Method(typeof(Verb), "TryCastNextBurstShot"), nameof(AllowBurstShot));
            Postfix(AccessTools.Method(typeof(Projectile), "CanHit"), nameof(AllowProjectileHit));
            Prefix(AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage)), nameof(AllowDamage));
        }

        private static bool Hidden(Thing target) => target is HiveMind { PhaseOneHidden: true };

        private static void FilterAutomaticTargets(ref List<IAttackTarget> __result)
        {
            if (__result == null || !__result.Exists(target => Hidden(target?.Thing))) return;
            // The native result is a shared buffer. Leave its threat registry intact.
            var visible = new List<IAttackTarget>(__result.Count);
            foreach (IAttackTarget target in __result)
                if (!Hidden(target?.Thing)) visible.Add(target);
            __result = visible;
        }

        private static void FilterMeleeSearch(ref Predicate<IAttackTarget> __0)
        {
            Predicate<IAttackTarget> original = __0;
            __0 = target => !Hidden(target?.Thing) && (original == null || original(target));
        }

        private static bool AllowThingTarget(Thing __0, ref bool __result)
        {
            if (!Hidden(__0)) return true;
            __result = false;
            return false;
        }

        private static bool AllowManualTarget(TargetInfo __0, ref bool __result) => AllowThingTarget(__0.Thing, ref __result);
        private static bool AllowVerbTarget(LocalTargetInfo __0, ref bool __result) => AllowThingTarget(__0.Thing, ref __result);
        private static bool AllowVerbTargetFrom(LocalTargetInfo __1, ref bool __result) => AllowThingTarget(__1.Thing, ref __result);

        private static bool AllowBurstShot(Verb __instance)
        {
            if (!Hidden(__instance.CurrentTarget.Thing)) return true;
            __instance.Reset();
            return false;
        }

        private static void AllowProjectileHit(Thing __0, ref bool __result)
        {
            if (Hidden(__0)) __result = false;
        }

        private static bool AllowDamage(Thing __instance, ref DamageWorker.DamageResult __result)
        {
            if (!Hidden(__instance)) return true;
            __result = new DamageWorker.DamageResult();
            return false;
        }

        internal static void ReleaseAims(HiveMind boss)
        {
            if (boss.Map is not Map map) return;
            Find.Selector.Deselect(boss);
            // Ending a job can replace it immediately. Recheck after resetting verbs.
            foreach (Pawn pawn in new List<Pawn>(map.mapPawns.AllPawnsSpawned))
            {
                if (pawn == boss) continue;
                if (pawn.mindState?.enemyTarget == boss) pawn.mindState.enemyTarget = null;
                if (pawn.stances?.curStance is Stance_Busy busy && busy.focusTarg.Thing == boss &&
                    busy.verb?.verbProps?.violent == true)
                {
                    busy.verb.Reset();
                    pawn.stances.CancelBusyStanceHard();
                }
                if (pawn.equipment != null)
                    foreach (Verb verb in pawn.equipment.AllEquipmentVerbs)
                        if (verb.CurrentTarget.Thing == boss && verb.verbProps?.violent == true) verb.Reset();

                Job job = pawn.CurJob;
                if (job?.targetA.Thing != boss) continue;
                Verb jobVerb = job.verbToUse;
                if (job.def != JobDefOf.AttackStatic && job.def != JobDefOf.AttackMelee &&
                    jobVerb?.verbProps?.violent != true) continue;
                if (jobVerb?.CurrentTarget.Thing == boss) jobVerb.Reset();
                if (pawn.CurJob == job) pawn.jobs.EndCurrentJob(JobCondition.Incompletable);
            }

            foreach (Thing building in map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial))
            {
                if (building is not Building_TurretGun turret) continue;
                if (turret.AttackVerb is Verb verb && verb.CurrentTarget.Thing == boss) verb.Reset();
                if (turret.CurrentTarget.Thing == boss) ResetCurrentTarget(turret);
                if (turret.ForcedTarget.Thing == boss) ResetForcedTarget(turret);
            }
        }
    }
}
