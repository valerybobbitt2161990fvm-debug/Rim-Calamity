using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class SegmentedBossMelee
    {
        [ThreadStatic] private static int meleeMenuDepth;

        static SegmentedBossMelee()
        {
            var harmony = new Harmony("cross.rimcalamity.segmentedboss.melee");
            harmony.Patch(AccessTools.Method(typeof(FloatMenuOptionProvider_DraftedAttack), "CanTarget"),
                postfix: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(AllowDraftedBodyTarget)));
            harmony.Patch(AccessTools.Method(typeof(GenUI), nameof(GenUI.ThingsUnderMouse)),
                postfix: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(PickMeleeBody)));
            harmony.Patch(AccessTools.Method(typeof(FloatMenuUtility), nameof(FloatMenuUtility.GetMeleeAttackAction)),
                prefix: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(BeginMeleeMenu)),
                finalizer: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(EndMeleeMenu)));
            harmony.Patch(AccessTools.Method(typeof(ReachabilityImmediate), nameof(ReachabilityImmediate.CanReachImmediate),
                new[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(Map), typeof(PathEndMode), typeof(Pawn) }),
                postfix: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(ReachMeleeBody)));
            harmony.Patch(AccessTools.Method(typeof(ReachabilityUtility), nameof(ReachabilityUtility.CanReach),
                new[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(Danger), typeof(bool), typeof(bool), typeof(TraverseMode) }),
                postfix: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(ReachExposedBody)));
            harmony.Patch(AccessTools.Method(typeof(Toils_Combat), nameof(Toils_Combat.FollowAndMeleeAttack),
                new[] { typeof(TargetIndex), typeof(TargetIndex), typeof(Action) }),
                postfix: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(FollowExposedBody)));
            harmony.Patch(AccessTools.Method(typeof(Verb), nameof(Verb.TryFindShootLineFromTo)),
                postfix: new HarmonyMethod(typeof(SegmentedBossMelee), nameof(HitMeleeBody)));
        }

        internal static bool IsBody(Thing thing) => thing is DesertWormHitbox or EaterOfWorldsPart or PerforatorWormPart;

        internal static bool ActiveBody(Thing thing) => thing is { Spawned: true } && thing switch
        {
            DesertWormHitbox segment => segment.LiveOwner is { CurrentBossHealth: > 0f },
            EaterOfWorldsPart segment => !segment.Dead && segment.CurrentBossHealth > 0f,
            PerforatorWormPart segment => !segment.Dead && segment.CurrentBossHealth > 0f,
            _ => false
        };

        private static float BodyRadius(Thing thing) => thing switch
        {
            DesertWormHitbox => thing.def.size.x * .5f,
            EaterOfWorldsPart => 1.48f,
            PerforatorWormPart => 1.02f,
            _ => 0f
        };

        private static void AllowDraftedBodyTarget(Thing __0, ref bool __result)
        {
            if (IsBody(__0)) __result = ActiveBody(__0) && __0.HostileTo(Faction.OfPlayer);
        }

        private static void PickMeleeBody(Vector3 __0, TargetingParameters __2, ITargetingSource __3, List<Thing> __result)
        {
            if (Find.CurrentMap is not Map map || __result == null ||
                (__3 is not Verb { IsMeleeAttack: true } && (__3 != null ||
                    Find.Selector?.SelectedObjectsListForReading.Exists(selected => selected is Pawn { Drafted: true }) != true))) return;

            IntVec3 clicked = __0.ToIntVec3();
            if (!clicked.InBounds(map) || clicked.Fogged(map)) return;
            Thing closest = null;
            float nearestDistance = float.MaxValue;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(clicked, 2.25f, true))
            {
                if (!cell.InBounds(map)) continue;
                foreach (Thing thing in cell.GetThingList(map))
                {
                    if (!ActiveBody(thing) || thing.Position.Fogged(map) || !thing.HostileTo(Faction.OfPlayer)) continue;
                    float distance = (thing.DrawPos - __0).Yto0().sqrMagnitude;
                    float radius = BodyRadius(thing);
                    if (distance >= nearestDistance || distance > radius * radius ||
                        (__2 != null && !__2.CanTarget(new TargetInfo(thing), __3))) continue;
                    nearestDistance = distance;
                    closest = thing;
                }
            }
            if (closest != null && !__result.Contains(closest)) __result.Add(closest);
        }

        private static void ReachMeleeBody(IntVec3 __0, LocalTargetInfo __1, Map __2, PathEndMode __3, Pawn __4,
            ref bool __result)
        {
            if (__result || __3 != PathEndMode.Touch || __4?.CurJob is not Job job ||
                job.def != JobDefOf.AttackMelee || job.targetA.Thing != __1.Thing) return;
            __result = TryTouchBody(__0, __1.Thing, __2, __4, out _);
        }

        private static void ReachExposedBody(Pawn __0, LocalTargetInfo __1, PathEndMode __2, Danger __3, bool __4,
            bool __5, TraverseMode __6, ref bool __result)
        {
            Thing target = __1.Thing;
            if (__result || __2 != PathEndMode.Touch || !NeedsExposedApproach(__0, target)) return;
            Job job = __0.CurJob;
            if (meleeMenuDepth == 0 && (job?.def != JobDefOf.AttackMelee || job.targetA.Thing != target)) return;
            __result = FindApproach(__0, target, __3, __4, __5, __6).IsValid;
        }

        private static void BeginMeleeMenu(LocalTargetInfo __1, out bool __state)
        {
            __state = IsBody(__1.Thing);
            if (__state) meleeMenuDepth++;
        }

        private static void EndMeleeMenu(bool __state)
        {
            if (__state) meleeMenuDepth--;
        }

        private static bool NeedsExposedApproach(Pawn pawn, Thing target) => pawn is { Spawned: true } &&
            ActiveBody(target) && pawn.Map == target.Map && !target.Position.Standable(target.Map);

        private static IntVec3 FindApproach(Pawn pawn, Thing target, Danger danger, bool bashDoors, bool bashFences,
            TraverseMode mode)
        {
            Map map = pawn.Map;
            IntVec3 best = IntVec3.Invalid;
            int nearest = int.MaxValue;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(target.Position, 3.1f, true))
            {
                if (!cell.InBounds(map) || !cell.Standable(map)) continue;
                int distance = pawn.Position.DistanceToSquared(cell);
                if (distance >= nearest || !TryTouchBody(cell, target, map, pawn, out _) ||
                    !pawn.CanReach(cell, PathEndMode.OnCell, danger, bashDoors, bashFences, mode)) continue;
                best = cell;
                nearest = distance;
            }
            return best;
        }

        private static void FollowExposedBody(TargetIndex __0, TargetIndex __1, Action __2, Toil __result)
        {
            Action<int> original = __result.tickIntervalAction;
            __result.tickIntervalAction = delta =>
            {
                Pawn pawn = __result.actor;
                Job job = pawn?.CurJob;
                Thing target = job?.GetTarget(__0).Thing;
                if (job?.def != JobDefOf.AttackMelee || (__1 != TargetIndex.None && job.GetTarget(__1).IsValid) ||
                    !NeedsExposedApproach(pawn, target) || target is Pawn targetPawn &&
                    (InvisibilityUtility.IsPsychologicallyInvisible(targetPawn) || targetPawn.Downed && !job.killIncappedTarget))
                {
                    original(delta);
                    return;
                }

                // Keep the selected segment as target A. Route only the walking
                // destination around solid terrain to a reachable edge of its body.
                if (TryTouchBody(pawn.Position, target, pawn.Map, pawn, out _))
                {
                    if (pawn.pather.Moving) pawn.pather.StopDead();
                    __2();
                    return;
                }
                if (pawn.pather.Moving && TryTouchBody(pawn.pather.Destination.Cell, target, pawn.Map, pawn, out _)) return;
                if (!pawn.IsHashIntervalTick(10, delta)) return;
                IntVec3 approach = FindApproach(pawn, target, Danger.Deadly, job.canBashDoors, job.canBashFences,
                    TraverseMode.ByPawn);
                if (approach.IsValid) pawn.pather.StartPath(approach, PathEndMode.OnCell);
                else if (pawn.pather.Moving) pawn.pather.StopDead();
            };
        }

        private static void HitMeleeBody(Verb __instance, IntVec3 __0, LocalTargetInfo __1, ref ShootLine __2,
            ref bool __result)
        {
            if (__result || !__instance.IsMeleeAttack ||
                !TryTouchBody(__0, __1.Thing, __instance.Caster?.Map, __instance.CasterPawn, out IntVec3 contact)) return;
            __2 = new ShootLine(__0, contact);
            __result = true;
        }

        private static bool TryTouchBody(IntVec3 attacker, Thing target, Map map, Pawn pawn, out IntVec3 contact)
        {
            contact = IntVec3.Invalid;
            if (map == null || !ActiveBody(target) || target.Map != map || !attacker.InBounds(map)) return false;

            Vector3 center = target.DrawPos.Yto0();
            float radius = BodyRadius(target);
            float distanceLimit = radius + 1.8f;
            if ((attacker.ToVector3Shifted().Yto0() - center).sqrMagnitude > distanceLimit * distanceLimit) return false;

            foreach (IntVec3 cell in GenRadial.RadialCellsAround(target.Position, 2.25f, true))
            {
                if (!cell.InBounds(map) || !cell.CanBeSeenOverFast(map) || cell.Fogged(map) ||
                    (cell.ToVector3Shifted().Yto0() - center).sqrMagnitude > radius * radius ||
                    !GenSight.LineOfSight(attacker, cell, map, true) ||
                    !ReachabilityImmediate.CanReachImmediate(attacker, CellRect.SingleCell(cell), map, PathEndMode.Touch, pawn)) continue;
                contact = cell;
                return true;
            }
            return false;
        }
    }
}
