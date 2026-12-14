using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Pre-update saves may still contain an arrow fired by the old bow.
    public sealed class HiveBeeArrow : AstralShieldBullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Vector3 heading = (destination - origin).Yto0().normalized;
            Map map = Map;
            if (!blockedByShield && map != null && launcher is { Spawned: true } && heading.sqrMagnitude > .01f)
            {
                Vector3 point = AerialiteShots.ImpactPoint(map, ExactPosition.Yto0(), heading);
                ThingDef beeDef = DefDatabase<ThingDef>.GetNamed("RC_WeaponBee");
                if (FungalSpores.InsideMargin(point, map) && FungalSpores.Open(point.ToIntVec3(), map))
                {
                    for (int i = -1; i <= 1; i++)
                    {
                        Vector3 fan = Quaternion.AngleAxis(i * 65f, Vector3.up) * heading;
                        Vector3 end = AerialiteShots.ClearEndpoint(map, point, fan, 2.8f);
                        var bee = (WeaponBeeProjectile)GenSpawn.Spawn(beeDef, point.ToIntVec3(), map);
                        bee.LaunchFromArrow(launcher, point, end, equipmentDef, equipmentQuality);
                    }
                }
            }
            base.Impact(hitThing, blockedByShield);
        }
    }

    public sealed class BowBeeProjectile : WeaponBeeProjectile
    {
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            Vector3 shot = (destination - origin).Yto0();
            if (shot.sqrMagnitude < .01f) return;

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 offset = Quaternion.AngleAxis(side * 11f, Vector3.up) * shot;
                IntVec3 end = (origin + offset).ToIntVec3().ClampInsideMap(Map);
                if (end == Position) continue;
                var bee = (BowBeeProjectile)GenSpawn.Spawn(def, Position, Map);
                bee.LaunchSideBee(launcher, origin, end, equipment, targetCoverDef);
            }
        }

        private void LaunchSideBee(Thing owner, Vector3 origin, IntVec3 destination, Thing equipment, ThingDef targetCoverDef)
        {
            base.Launch(owner, origin, destination, destination, ProjectileHitFlags.NonTargetWorld,
                preventFriendlyFire: true, equipment, targetCoverDef);
        }
    }

    public class WeaponBeeProjectile : AstralShieldBullet
    {
        private const int SeekDelay = 9;
        private const int Lifetime = 110;
        private const float SeekRange = 7f;
        private Pawn target;
        private Vector3 segmentStart, segmentVelocity;
        private int segmentTicks, age;

        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal void LaunchFromArrow(Thing owner, Vector3 point, Vector3 end, ThingDef weapon, QualityCategory quality)
        {
            var aim = new LocalTargetInfo(end.ToIntVec3());
            Launch(owner, point, aim, aim, ProjectileHitFlags.NonTargetWorld, preventFriendlyFire: true);
            equipmentDef = weapon;
            equipmentQuality = quality;
            SetSegment(point, end, .24f, SeekDelay + 1);
        }

        public override Vector3 ExactPosition => segmentTicks == 0 ? base.ExactPosition :
            segmentStart + segmentVelocity * Mathf.Clamp(segmentTicks - ticksToImpact, 0, segmentTicks) +
            Vector3.up * def.Altitude;

        public override Quaternion ExactRotation => segmentVelocity.sqrMagnitude > .0001f
            ? Quaternion.LookRotation(segmentVelocity)
            : base.ExactRotation;

        protected override void TickInterval(int delta)
        {
            age += delta;
            Vector3 point = ExactPosition.Yto0();
            if (age > Lifetime || !FungalSpores.InsideMargin(point, Map))
            {
                Destroy();
                return;
            }
            if (age >= SeekDelay)
            {
                if (!CanSeek(target, point) && (age - SeekDelay) % 6 == 0)
                    target = AerialiteShots.Nearest(Map, point, launcher, SeekRange);

                if (CanSeek(target, point))
                {
                    HitFlags = ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld;
                    usedTarget = intendedTarget = target;
                    SetSegment(point, target.DrawPos, .36f, 1);
                }
            }
            base.TickInterval(delta);
        }

        private bool CanSeek(Pawn pawn, Vector3 point) => FungalSpores.ValidTarget(pawn, launcher, Map) &&
            (pawn.DrawPos - point).Yto0().sqrMagnitude <= SeekRange * SeekRange &&
            GenSight.LineOfSight(point.ToIntVec3(), pawn.Position, Map, true);

        private void SetSegment(Vector3 start, Vector3 end, float speed, int minimumTicks)
        {
            segmentStart = start.Yto0();
            destination = end.Yto0();
            Vector3 delta = destination - segmentStart;
            segmentTicks = ticksToImpact = Mathf.Max(minimumTicks, Mathf.CeilToInt(delta.magnitude / speed));
            segmentVelocity = delta / segmentTicks;
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (hitThing is Pawn pawn && !FungalSpores.ValidTarget(pawn, launcher, Map)) hitThing = null;
            base.Impact(hitThing, blockedByShield);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "weaponBeeTarget");
            Scribe_Values.Look(ref age, "weaponBeeAge");
            Scribe_Values.Look(ref segmentStart, "weaponBeeSegmentStart");
            Scribe_Values.Look(ref segmentVelocity, "weaponBeeSegmentVelocity");
            Scribe_Values.Look(ref segmentTicks, "weaponBeeSegmentTicks");
        }
    }
}
