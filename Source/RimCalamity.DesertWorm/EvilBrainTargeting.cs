using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // Illusions remain real, spawned threats. Only automatic combat selection is
    // filtered; ThreatDisabled/IsPotentialThreat and the right-click hit test stay native.
    [StaticConstructorOnStartup]
    public static class EvilBrainTargeting
    {
        private static readonly Action<Building_TurretGun> ResetTurretTarget =
            AccessTools.MethodDelegate<Action<Building_TurretGun>>(
                AccessTools.Method(typeof(Building_TurretGun), "ResetCurrentTarget"));

        static EvilBrainTargeting()
        {
            var h = new Harmony("cross.rimcalamity.brain.manualtargeting");
            h.Patch(AccessTools.Method(typeof(AttackTargetsCache), "GetPotentialTargetsFor"),
                postfix: new HarmonyMethod(typeof(EvilBrainTargeting), nameof(FilterAutomaticTargets)));
            h.Patch(AccessTools.Method(typeof(Pawn_MeleeVerbs), "TryMeleeAttack"),
                prefix: new HarmonyMethod(typeof(EvilBrainTargeting), nameof(AllowMelee)));
            h.Patch(AccessTools.Method(typeof(Verb), "TryStartCastOn", new[] {
                typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(bool), typeof(bool), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(EvilBrainTargeting), nameof(AllowCast)));
            h.Patch(AccessTools.Method(typeof(Verb), "TryCastNextBurstShot"),
                prefix: new HarmonyMethod(typeof(EvilBrainTargeting), nameof(AllowBurstShot)));
            h.Patch(AccessTools.Method(typeof(JobDriver), "DriverTick"),
                prefix: new HarmonyMethod(typeof(EvilBrainTargeting), nameof(PauseHiddenManualOrder)));
            h.Patch(AccessTools.Method(typeof(JobDriver), "DriverTickInterval"),
                prefix: new HarmonyMethod(typeof(EvilBrainTargeting), nameof(PauseHiddenManualOrder)));
            h.Patch(AccessTools.Method(typeof(Building_TurretGun), "TryStartShootSomething"),
                prefix: new HarmonyMethod(typeof(EvilBrainTargeting), nameof(PauseHiddenTurretOrder)));
        }

        public static bool RequiresManualTarget(Thing target) =>
            target is BrainOfCthulhu brain && brain.SecondPhase || target is EvilBrainDecoy;

        private static bool Revealed(Thing target) => target switch
        {
            BrainOfCthulhu brain => brain.IsRevealed,
            EvilBrainDecoy decoy => decoy.IsRevealed,
            _ => true
        };

        private static bool HasManualOrder(Thing attacker, Thing target)
        {
            if (attacker is Building_Turret turret) return turret.ForcedTarget.Thing == target;
            if (attacker is not Pawn pawn) return false;
            Job job = pawn.CurJob;
            // Native drafted right-click actions call TryTakeOrderedJob, which marks
            // playerForced. Drafted/fire-at-will alone is deliberately insufficient.
            return job != null && job.playerForced && job.targetA.Thing == target &&
                (job.def == JobDefOf.AttackStatic || job.def == JobDefOf.AttackMelee || job.verbToUse != null);
        }

        private static bool CanAttack(Thing attacker, Thing target) =>
            !RequiresManualTarget(target) || Revealed(target) && HasManualOrder(attacker, target);

        private static void FilterAutomaticTargets(ref List<IAttackTarget> __result)
        {
            if (__result == null || !__result.Exists(t => RequiresManualTarget(t?.Thing))) return;
            // The native list is a shared scratch buffer; never remove the pawn from
            // allTargets/hostility caches, which are also used by encounter detection.
            var filtered = new List<IAttackTarget>(__result.Count);
            foreach (IAttackTarget target in __result)
                if (!RequiresManualTarget(target?.Thing)) filtered.Add(target);
            __result = filtered;
        }

        private static bool AllowMelee(Pawn ___pawn, Thing __0, ref bool __result)
        {
            if (CanAttack(___pawn, __0)) return true;
            __result = false;
            return false;
        }

        private static bool AllowCast(Verb __instance, LocalTargetInfo __0, ref bool __result)
        {
            if (CanAttack(__instance.Caster, __0.Thing)) return true;
            __result = false;
            return false;
        }

        private static bool AllowBurstShot(Verb __instance)
        {
            if (CanAttack(__instance.Caster, __instance.CurrentTarget.Thing)) return true;
            __instance.Reset(); // Stops an already-started burst at concealment, not just warmup.
            return false;
        }

        private static bool PauseHiddenManualOrder(JobDriver __instance)
        {
            Pawn pawn = __instance.pawn;
            Thing target = pawn?.CurJob?.targetA.Thing;
            if (!RequiresManualTarget(target) || Revealed(target) || !HasManualOrder(pawn, target)) return true;
            // Keep the existing job/target while the illusion is hidden. In particular,
            // AttackStatic must not fail its native out-of-range checks after teleport.
            // Both native driver tick paths resume unchanged when the target reappears.
            if (pawn.pather?.Moving == true) pawn.pather.StopDead();
            StopAim(pawn, target);
            return false;
        }

        private static bool PauseHiddenTurretOrder(Building_TurretGun __instance)
        {
            Thing target = __instance.ForcedTarget.Thing;
            if (!RequiresManualTarget(target) || Revealed(target)) return true;
            __instance.AttackVerb?.Reset();
            ResetTurretTarget(__instance); // Does not clear ForcedTarget.
            return false;
        }

        public static void OnSecondPhase(BrainOfCthulhu brain) => RefreshTargets(brain);
        public static void OnConceal(BrainOfCthulhu brain) => RefreshTargets(brain);

        private static bool BelongsTo(Thing target, BrainOfCthulhu brain) =>
            target == brain || target is EvilBrainDecoy decoy && decoy.Owner == brain;

        private static void StopAim(Pawn pawn, Thing target)
        {
            if (pawn.stances?.curStance is Stance_Warmup warmup && warmup.focusTarg.Thing == target)
            {
                warmup.verb?.Reset();
                pawn.stances.CancelBusyStanceSoft();
            }
            if (pawn.CurJob?.verbToUse is Verb jobVerb && jobVerb.CurrentTarget.Thing == target) jobVerb.Reset();
            if (pawn.equipment != null)
                foreach (Verb verb in pawn.equipment.AllEquipmentVerbs)
                    if (verb.CurrentTarget.Thing == target) verb.Reset();
        }

        private static void RefreshTargets(BrainOfCthulhu brain)
        {
            Map map = brain?.Map;
            if (map == null) return;
            // Copy: ending an automatic attack can synchronously replace its job.
            foreach (Pawn pawn in new List<Pawn>(map.mapPawns.AllPawnsSpawned))
            {
                if (BelongsTo(pawn.mindState?.enemyTarget, brain)) pawn.mindState.enemyTarget = null;
                Job job = pawn.CurJob;
                Thing jobTarget = job?.targetA.Thing;
                bool relatedJob = BelongsTo(jobTarget, brain);
                bool manual = relatedJob && HasManualOrder(pawn, jobTarget);
                if (pawn.stances?.curStance is Stance_Warmup warmup && BelongsTo(warmup.focusTarg.Thing, brain))
                    if (!Revealed(warmup.focusTarg.Thing) || !HasManualOrder(pawn, warmup.focusTarg.Thing))
                        StopAim(pawn, warmup.focusTarg.Thing);
                if (pawn.equipment != null)
                    foreach (Verb verb in pawn.equipment.AllEquipmentVerbs)
                        if (BelongsTo(verb.CurrentTarget.Thing, brain) && !CanAttack(pawn, verb.CurrentTarget.Thing)) verb.Reset();
                if (!relatedJob) continue;
                if (manual)
                {
                    if (!Revealed(jobTarget))
                    {
                        StopAim(pawn, jobTarget);
                        if (pawn.pather?.Moving == true) pawn.pather.StopDead();
                    }
                }
                else if (job.def == JobDefOf.AttackStatic || job.def == JobDefOf.AttackMelee || job.verbToUse != null)
                {
                    StopAim(pawn, jobTarget);
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                }
            }
            foreach (Thing thing in map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial))
            {
                if (thing is not Building_TurretGun turret) continue;
                Thing target = turret.CurrentTarget.Thing;
                if (!BelongsTo(target, brain) || CanAttack(turret, target)) continue;
                turret.AttackVerb?.Reset();
                ResetTurretTarget(turret);
            }
        }
    }
}
