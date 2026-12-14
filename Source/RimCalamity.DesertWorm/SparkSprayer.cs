using System;
using System.Collections.Generic;
using HarmonyLib;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    /// <summary>A normal ranged shot whose small burning core continues beyond flesh.</summary>
    public sealed class GelSpark : Projectile
    {
        public const float TravelRange = 18f;
        private Vector3 aimPoint;
        private bool aimResolved;
        private bool resolvingAim;
        private List<int> hitIds = new List<int>();
        private int visualTicks;

        public override int UpdateRateTicks => 1;
        public override bool AnimalsFleeImpact => true;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags,
            bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags,
                preventFriendlyFire, equipment, targetCoverDef);
            aimPoint = destination;
            Vector3 direction = (destination - this.origin).Yto0();
            if (direction.sqrMagnitude < 0.001f) direction = Vector3.forward;
            destination = this.origin.Yto0() + direction.normalized * TravelRange;
            ticksToImpact = Mathf.CeilToInt(StartingTicksToImpact);
            aimResolved = false;
            hitIds.Clear();
        }

        protected override void TickInterval(int delta)
        {
            // Preserve swept vanilla collision checks even if an external ticker batches ticks.
            for (int i = 0; i < delta && !Destroyed; i++)
            {
                // Same pre-movement sweep as Core's projectile adapters; consume the
                // spark before native collision/ignition if a hostile star-link blocks it.
                if (Spawned && !landed && RaceBossIntegration.HasShields?.Invoke(Map) == true)
                {
                    Vector3 from = ExactPosition, to;
                    int remaining = ticksToImpact;
                    try { ticksToImpact--; to = ExactPosition; }
                    finally { ticksToImpact = remaining; }
                    if (RaceBossIntegration.Intercept(this, from, to)) break;
                }
                base.TickInterval(1);
                if (!Spawned || Destroyed) break;

                if (!aimResolved && (ExactPosition - origin).Yto0().sqrMagnitude
                    >= (aimPoint - origin).Yto0().sqrMagnitude)
                    ResolveAimedHit();

                if (!Destroyed && ++visualTicks % 4 == 0 && Map.flecks != null)
                    FleckMaker.ThrowMicroSparks(ExactPosition, Map);
            }
        }

        private void ResolveAimedHit()
        {
            aimResolved = true;
            Vector3 end = destination;
            int remaining = ticksToImpact;
            // The original Verb_Shoot accuracy/cover decision must be evaluated at
            // its original aim point, not magically repeated at the far end of the ray.
            destination = aimPoint;
            ticksToImpact = 0;
            resolvingAim = true;
            try { base.ImpactSomething(); }
            finally
            {
                resolvingAim = false;
                destination = end;
                ticksToImpact = remaining;
            }
        }

        protected override void ImpactSomething()
        {
            // Accuracy scatter may place the native aim point beyond the weapon's
            // maximum reach. Never resolve that distant target from the 18-cell end.
            if (!aimResolved && (aimPoint - origin).Yto0().sqrMagnitude
                <= TravelRange * TravelRange) ResolveAimedHit();
            if (Destroyed) return;
            // No second remote hit on the original target after flying past it.
            usedTarget = new LocalTargetInfo(DestinationCell);
            base.ImpactSomething();
            if (!Destroyed) Destroy();
        }

        internal bool AlreadyHit(Thing target) => target != null && hitIds.Contains(target.thingIDNumber);

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (blockedByShield)
            {
                base.Impact(null, true);
                return;
            }
            // An empty original aiming cell does not terminate the longer ray.
            if (hitThing == null && resolvingAim) return;
            if (hitThing == null) { base.Impact(null, false); return; }
            if (AlreadyHit(hitThing)) return;
            Pawn pawn = hitThing as Pawn;
            if (pawn != null) hitIds.Add(pawn.thingIDNumber);
            Map map = Map;
            Vector3 point = ExactPosition;
            var log = new BattleLogEntry_RangedImpact(launcher, hitThing,
                intendedTarget.Thing, equipmentDef, def, targetCoverDef);
            Find.BattleLog.Add(log);
            var damage = new DamageInfo(DamageDef, DamageAmount, ArmorPenetration,
                ExactRotation.eulerAngles.y, launcher, weapon: equipmentDef,
                intendedTarget: intendedTarget.Thing);
            damage.SetWeaponQuality(equipmentQuality);
            DamageWorker.DamageResult result = hitThing.TakeDamage(damage);
            result.AssociateWithLog(log);

            // TakeDamage returns an empty result when the native shield absorbs it.
            // A fully stopped burn cannot ignite the victim or penetrate the shield.
            if (pawn == null || result.totalDamageDealt <= 0f)
            {
                base.Impact(hitThing, false);
                return;
            }
            GenClamor.DoClamor(this, 12f, ClamorDefOf.Impact);

            // Native injury/armor/logging above; native flammability, attachment,
            // existing-fire and job handling below. Immune creatures remain unlit.
            if (!pawn.Dead && pawn.Spawned && pawn.Map == map
                && pawn.GetStatValue(StatDefOf.Flammability) > 0f
                && pawn.CanEverAttachFire())
                pawn.TryAttachFire(0.25f, launcher);
            if (map?.flecks != null) FleckMaker.ThrowMicroSparks(point, map);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref aimPoint, "gelSparkAimPoint");
            Scribe_Values.Look(ref aimResolved, "gelSparkAimResolved");
            Scribe_Collections.Look(ref hitIds, "gelSparkHitIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIds ??= new List<int>();
        }
    }

    [StaticConstructorOnStartup]
    internal static class GelSparkCollision
    {
        static GelSparkCollision()
        {
            try
            {
                new Harmony("cross.rimcalamity.gelspark").Patch(
                    AccessTools.Method(typeof(Projectile), "CanHit"),
                    postfix: new HarmonyMethod(typeof(GelSparkCollision), nameof(SkipPreviousHit)));
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[RimCalamity] Gel spark collision hook failed: " + ex, 43050601);
            }
        }

        private static void SkipPreviousHit(Projectile __instance, Thing __0, ref bool __result)
        {
            if (__result && __instance is GelSpark spark && spark.AlreadyHit(__0)) __result = false;
        }
    }
}
