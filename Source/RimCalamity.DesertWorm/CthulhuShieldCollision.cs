using HarmonyLib;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    internal static class CthulhuShieldCollision
    {
        internal static bool OpenCell(Pawn pawn, IntVec3 cell)
        {
            Map map = pawn.Map;
            return cell.InBounds(map) && cell.Standable(map) && !cell.Fogged(map) &&
                !(cell.GetEdifice(map) is Building_Door door && !door.Open);
        }

        internal static bool OpenStep(Pawn pawn, Vector3 from, Vector3 to)
        {
            IntVec3 a = from.ToIntVec3(), b = to.ToIntVec3();
            if (!OpenCell(pawn, b)) return false;
            if (a.x != b.x && a.z != b.z &&
                (!OpenCell(pawn, new IntVec3(a.x, 0, b.z)) || !OpenCell(pawn, new IntVec3(b.x, 0, a.z)))) return false;
            return true;
        }

        internal static bool ValidTarget(Thing target, Pawn owner)
        {
            if (target == null || target == owner || !target.Spawned || target.Destroyed || target.Map != owner.Map ||
                !owner.HostileTo(target) || target is not IAttackTarget attack || attack.ThreatDisabled(owner)) return false;
            if (target is Pawn pawn && (pawn.Dead || pawn.Downed)) return false;
            if (target is DesertWorm worm && worm.Untargetable || target is DesertWormHitbox part && part.LiveOwner == null ||
                target is GiantClam clam && clam.Airborne || target is KingSlime slime && slime.Airborne ||
                RaceBossIntegration.IsAirborne?.Invoke(target) == true) return false;
            return true;
        }

        internal static Thing FirstHit(Pawn pawn, Vector3 from, Vector3 to, out float fraction)
        {
            Thing best = null;
            fraction = 1f;
            foreach (IAttackTarget candidate in pawn.Map.attackTargetsCache.GetPotentialTargetsFor(pawn))
            {
                Thing target = candidate.Thing;
                if (!ValidTarget(target, pawn)) continue;
                Vector3 center = target.DrawPos.Yto0();
                float radius = target is EyeOfCthulhu eye ? eye.CollisionRadius + .25f :
                    target is Pawn other ? Mathf.Clamp(Mathf.Sqrt(other.BodySize) * .45f, .3f, 2f) + .25f :
                    Mathf.Max(target.def.size.x, target.def.size.z) * .5f + .25f;
                if (!SweepEntry(from, to, center, radius, out float entry) || entry > fraction ||
                    !GenSight.LineOfSight(from.ToIntVec3(), target.Position, pawn.Map, true)) continue;
                fraction = entry;
                best = target;
            }
            return best;
        }

        // Earliest segment/circle contact, not nearest endpoint. Fast movement cannot skip a target.
        internal static bool SweepEntry(Vector3 from, Vector3 to, Vector3 center, float radius, out float fraction)
        {
            Vector3 offset = (from - center).Yto0(), delta = (to - from).Yto0();
            float c = offset.sqrMagnitude - radius * radius;
            fraction = 0f;
            if (c <= 0f) return true;
            float a = delta.sqrMagnitude;
            if (a < .0000001f) return false;
            float b = Vector3.Dot(offset, delta);
            float discriminant = b * b - a * c;
            if (discriminant < 0f) return false;
            fraction = (-b - Mathf.Sqrt(discriminant)) / a;
            return fraction >= 0f && fraction <= 1f;
        }
    }

    [StaticConstructorOnStartup]
    internal static class CthulhuShieldDrawing
    {
        static CthulhuShieldDrawing()
        {
            new Harmony("cross.rimcalamity.cthulhushield").Patch(
                AccessTools.PropertyGetter(typeof(Pawn_DrawTracker), nameof(Pawn_DrawTracker.DrawPos)),
                postfix: new HarmonyMethod(typeof(CthulhuShieldDrawing), nameof(SmoothDash)));
        }

        private static void SmoothDash(Pawn ___pawn, ref Vector3 __result)
        {
            if (___pawn?.jobs?.curDriver is not JobDriver_CthulhuShieldDash dash || !dash.Active) return;
            __result.x = dash.Ground.x;
            __result.z = dash.Ground.z;
        }
    }
}
