using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public class RicochetProjectileSettings : DefModExtension
    {
        public int maxBounces = 3;
        public int maxTargets = 2;
        public float maxDistance = 24f;
        public int contactLimit;
        public float spinRate = 72f;
        public bool stopOnShield;
    }

    public sealed class BoneGloveSettings : RicochetProjectileSettings
    {
        public int cooldownTicks = 90;
    }

    [StaticConstructorOnStartup]
    public sealed class Apparel_BoneGlove : Apparel
    {
        private static readonly ThingDef Shot = DefDatabase<ThingDef>.GetNamed("RC_BoneGloveProjectile");
        private static readonly AccessTools.FieldRef<Verb, int> ShotsLeft =
            AccessTools.FieldRefAccess<Verb, int>("burstShotsLeft");
        private int nextThrowTick;

        static Apparel_BoneGlove()
        {
            var harmony = new Harmony("cross.rimcalamity.boneglove");
            // The health notification follows a successful TryCastShot and includes custom weapon verbs.
            harmony.Patch(AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.Notify_UsedVerb)),
                postfix: new HarmonyMethod(typeof(Apparel_BoneGlove), nameof(AfterShot)));
            // A resolved melee swing reaches this point even if the defender dodges.
            harmony.Patch(AccessTools.Method(typeof(Pawn_DrawTracker), nameof(Pawn_DrawTracker.Notify_MeleeAttackOn)),
                postfix: new HarmonyMethod(typeof(Apparel_BoneGlove), nameof(AfterSwing)));
        }

        private static void AfterShot(Verb __0, LocalTargetInfo __1)
        {
            if (__0.IsMeleeAttack || !__0.verbProps.violent || __0.EquipmentSource?.def.IsWeapon != true ||
                ShotsLeft(__0) != __0.BurstShotCount) return;
            TryThrow(__0.CasterPawn, __1);
        }

        private static void AfterSwing(Pawn ___pawn, Thing __0) => TryThrow(___pawn, __0);

        private static void TryThrow(Pawn pawn, LocalTargetInfo target)
        {
            if (pawn?.apparel == null || !pawn.Spawned || pawn.Dead || pawn.Downed ||
                !target.IsValid || !target.Cell.InBounds(pawn.Map) || target.Cell == pawn.Position ||
                target.Pawn is Pawn other && !pawn.HostileTo(other)) return;

            foreach (Apparel apparel in pawn.apparel.WornApparel)
            {
                if (apparel is not Apparel_BoneGlove glove) continue;
                int now = Find.TickManager.TicksGame;
                if (now < glove.nextThrowTick) return;
                var bone = (BoneGloveProjectile)GenSpawn.Spawn(Shot, pawn.Position, pawn.Map);
                bone.Throw(pawn, target, glove);
                glove.nextThrowTick = now + Shot.GetModExtension<BoneGloveSettings>().cooldownTicks;
                return;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nextThrowTick, "boneGloveNextThrow");
        }
    }

    public sealed class BoneGloveProjectile : RicochetProjectile
    {
        protected override RicochetProjectileSettings Settings => def.GetModExtension<BoneGloveSettings>();

        internal void Throw(Pawn owner, LocalTargetInfo target, Apparel glove)
        {
            Launch(owner, owner.Position.ToVector3Shifted(), target, target,
                ProjectileHitFlags.None, true, glove);
        }
    }

    public class RicochetProjectile : AstralShieldBullet
    {
        private const float BoundaryEpsilon = .0002f;
        private Vector3 point, direction;
        private float traveled;
        private int bounces;
        internal bool stealthStrike;
        private List<int> hitIds = new();

        protected virtual RicochetProjectileSettings Settings => def.GetModExtension<RicochetProjectileSettings>();
        private int MaxBounces => Settings.maxBounces + (stealthStrike ? 3 : 0);
        private int MaxTargets => Settings.maxTargets + (stealthStrike ? 3 : 0);
        private int ContactLimit => Settings.contactLimit > 0 ? Settings.contactLimit + (stealthStrike ? 4 : 0) : 0;
        private float MaxDistance => Settings.maxDistance + (stealthStrike ? 10f : 0f);
        private int Contacts => bounces + hitIds.Count;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override Vector3 ExactPosition =>
            (ticksToImpact > 0 ? point : destination) + Vector3.up * def.Altitude;
        public override Quaternion ExactRotation => Quaternion.AngleAxis(
            Settings.spinRate == 0 ? direction.AngleFlat() : traveled * Settings.spinRate, Vector3.up);

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            point = origin;
            direction = (usedTarget.Cell.ToVector3Shifted() - point).Yto0().normalized;
            // The custom cell sweep handles actors, and the native flight segments still check interceptors.
            base.Launch(launcher, origin, usedTarget, intendedTarget,
                ProjectileHitFlags.None, preventFriendlyFire, equipment, targetCoverDef);
        }

        protected override void TickInterval(int delta)
        {
            if (launcher == null || launcher.Destroyed || direction.sqrMagnitude < .1f ||
                !FungalSpores.Open(Position, Map)) { Destroy(); return; }
            float remaining = Mathf.Min(def.projectile.SpeedTilesPerTick * delta, MaxDistance - traveled);
            if (remaining <= 0f) { Destroy(); return; }

            // Walk the actual crossed cell faces. A fast shot and a diagonal corner use the same collision tests.
            while (Spawned && remaining > 0f)
            {
                IntVec3 cell = Position;
                int sx = System.Math.Sign(direction.x), sz = System.Math.Sign(direction.z);
                float dx = DistanceToFace(point.x, cell.x, direction.x, sx);
                float dz = DistanceToFace(point.z, cell.z, direction.z, sz);
                float step = Mathf.Min(remaining, Mathf.Min(dx, dz));
                Vector3 next = point + direction * step;
                bool crossX = dx <= step + BoundaryEpsilon, crossZ = dz <= step + BoundaryEpsilon;
                bool reflectX = crossX && !FungalSpores.Open(new IntVec3(cell.x + sx, 0, cell.z), Map);
                bool reflectZ = crossZ && !FungalSpores.Open(new IntVec3(cell.x, 0, cell.z + sz), Map);
                if (crossX && crossZ && !reflectX && !reflectZ &&
                    !FungalSpores.Open(new IntVec3(cell.x + sx, 0, cell.z + sz), Map))
                    reflectX = reflectZ = true;

                if (crossX) next.x = cell.x + (sx > 0 ? 1 : 0) + (reflectX ? -sx : sx) * BoundaryEpsilon;
                if (crossZ) next.z = cell.z + (sz > 0 ? 1 : 0) + (reflectZ ? -sz : sz) * BoundaryEpsilon;
                // Native free-intercept sampling looks slightly past an endpoint on a diagonal.
                if (!FungalSpores.InsideMargin(next, Map)) { Destroy(); return; }
                destination = next;
                ticksToImpact = 1;
                base.TickInterval(1);
                if (!Spawned) return;
                point = next;
                traveled += step;
                remaining -= step;
                HitOccupants();
                if (!Spawned) return;
                if (reflectX || reflectZ)
                {
                    if (bounces >= MaxBounces ||
                        ContactLimit > 0 && Contacts >= ContactLimit - 1)
                    {
                        Destroy();
                        return;
                    }
                    ++bounces;
                    if (reflectX) direction.x = -direction.x;
                    if (reflectZ) direction.z = -direction.z;
                }
            }
            if (Spawned && traveled + BoundaryEpsilon >= MaxDistance) Destroy();
        }

        private static float DistanceToFace(float coordinate, int cell, float direction, int sign) =>
            sign == 0 ? float.PositiveInfinity : Mathf.Max(0f, (cell + (sign > 0 ? 1 : 0) - coordinate) / direction);

        // Each native segment ends at a cell face or tick boundary. Its interceptors have already run.
        protected override void ImpactSomething() { }

        private void HitOccupants()
        {
            List<Thing> things = Position.GetThingList(Map);
            for (int i = things.Count - 1; i >= 0; --i)
            {
                Pawn enemy = things[i] as Pawn;
                if (things[i] is DesertWormHitbox segment) enemy = segment.LiveOwner;
                if (!FungalSpores.ValidTarget(enemy, launcher, Map) || hitIds.Contains(enemy.thingIDNumber)) continue;
                hitIds.Add(enemy.thingIDNumber);
                var hit = new DamageInfo(def.projectile.damageDef, DamageAmount, ArmorPenetration,
                    direction.AngleFlat(), launcher, weapon: equipmentDef, intendedTarget: enemy);
                hit.SetWeaponQuality(equipmentQuality);
                bool shielded = Settings.stopOnShield && EvilBrainIchor.HasActiveShield(enemy);
                DamageWorker.DamageResult damage = enemy.TakeDamage(hit);
                if (stealthStrike && damage.totalDamageDealt > 0f && !enemy.Dead && !enemy.Destroyed)
                {
                    HediffDef slowDef = DefDatabase<HediffDef>.GetNamedSilentFail("RC_GelStealthSlow");
                    if (slowDef != null && enemy.health?.hediffSet != null)
                    {
                        Hediff slow = enemy.health.hediffSet.GetFirstHediffOfDef(slowDef) ?? enemy.health.AddHediff(slowDef);
                        var timer = slow?.TryGetComp<HediffComp_Disappears>();
                        if (timer != null) timer.ticksToDisappear = System.Math.Max(timer.ticksToDisappear, 180);
                    }
                }
                if (!Spawned) return;
                if (hitIds.Count >= MaxTargets ||
                    ContactLimit > 0 && Contacts >= ContactLimit ||
                    shielded && damage.totalDamageDealt <= 0f)
                {
                    Destroy();
                    return;
                }
                // Boss deaths can remove several things from this cell.
                i = things.Count;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            // These keys also load Bone Glove projectiles created before the shared trajectory.
            Scribe_Values.Look(ref point, "boneGlovePoint");
            Scribe_Values.Look(ref direction, "boneGloveDirection");
            Scribe_Values.Look(ref traveled, "boneGloveTraveled");
            Scribe_Values.Look(ref bounces, "boneGloveBounces");
            Scribe_Values.Look(ref stealthStrike, "ricochetStealthStrike");
            Scribe_Collections.Look(ref hitIds, "boneGloveHitIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIds ??= new List<int>();
        }
    }
}
