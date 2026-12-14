using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_EvilSwordShot : CompProperties_AbilityEffect
    {
        public ThingDef projectile;
        public bool allowGround;

        public CompProperties_EvilSwordShot() => compClass = typeof(CompAbilityEffect_EvilSwordShot);
    }

    public sealed class CompAbilityEffect_EvilSwordShot : CompAbilityEffect
    {
        private CompProperties_EvilSwordShot Config => (CompProperties_EvilSwordShot)props;

        public override bool Valid(LocalTargetInfo target, bool throwMessages = false)
        {
            Pawn caster = parent.pawn;
            Map map = caster?.Map;
            IntVec3 cell = target.Cell;
            if (map == null || !cell.InBounds(map) || cell.Fogged(map) || cell == caster.Position ||
                !cell.CanBeSeenOverFast(map) ||
                (cell - caster.Position).LengthHorizontalSquared > parent.verb.verbProps.range * parent.verb.verbProps.range ||
                !GenSight.LineOfSight(caster.Position, cell, map, true)) return false;

            return target.Thing is Pawn victim ? HostilePawn(victim, caster, map) : Config.allowGround && !target.HasThing;
        }

        public override void Apply(LocalTargetInfo target, LocalTargetInfo dest)
        {
            Pawn caster = parent.pawn;
            ThingWithComps weapon = caster?.equipment?.Primary;
            if (weapon?.GetComp<CompEquippableAbility>()?.AbilityForReading != parent || !Valid(target)) return;

            base.Apply(target, dest);
            var shot = (Projectile)GenSpawn.Spawn(Config.projectile, caster.Position, caster.Map);
            var flags = ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld;
            if (Config.allowGround) flags |= ProjectileHitFlags.NonTargetPawns;
            shot.Launch(caster, caster.Position.ToVector3Shifted(), target, target, flags, preventFriendlyFire: true, equipment: weapon);
        }

        public override void DrawEffectPreview(LocalTargetInfo target)
        {
            if (Config.allowGround && Valid(target)) GenDraw.DrawRadiusRing(target.Cell, VeinBursterBloodBall.BurstRadius);
        }

        internal static bool HostilePawn(Pawn target, Thing caster, Map map) => target != null && target.Spawned &&
            target.Map == map && !target.Dead && caster != null && target.HostileTo(caster);
    }

    public sealed class PerfectDarkOrb : AstralShieldBullet
    {
        private const int FlightLimit = 60;
        private const float LeashSquared = 100f;
        private Vector3 segmentStart, segmentVelocity;
        private int segmentTicks, age;

        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        public override Vector3 ExactPosition => segmentTicks <= 0 ? base.ExactPosition :
            segmentStart + segmentVelocity * Mathf.Clamp(segmentTicks - ticksToImpact, 0, segmentTicks) + Vector3.up * def.Altitude;

        public override Quaternion ExactRotation => segmentVelocity.sqrMagnitude < .00001f ?
            base.ExactRotation : Quaternion.LookRotation(segmentVelocity);

        protected override void TickInterval(int delta)
        {
            Vector3 from = ExactPosition.Yto0();
            Map map = Map;
            Pawn victim = intendedTarget.Thing as Pawn;
            if (age >= FlightLimit || !CompAbilityEffect_EvilSwordShot.HostilePawn(victim, launcher, map) ||
                (victim.Position.ToVector3Shifted() - origin).Yto0().sqrMagnitude > LeashSquared ||
                !FungalSpores.InsideMargin(from, map) ||
                !GenSight.LineOfSight(from.ToIntVec3(), victim.Position, map, true))
            {
                Impact(null);
                return;
            }

            // Rebase only the live flight segment. The original launch point remains the tracking leash.
            segmentStart = from;
            destination = victim.Position.ToVector3Shifted().Yto0();
            Vector3 movement = destination - from;
            segmentTicks = ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(movement.magnitude * 60f / def.projectile.speed));
            segmentVelocity = movement / segmentTicks;
            age += delta;
            base.TickInterval(delta);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Pawn victim = hitThing as Pawn;
            bool inflict = !blockedByShield && CompAbilityEffect_EvilSwordShot.HostilePawn(victim, launcher, Map) &&
                !EvilBrainIchor.HasActiveShield(victim);
            base.Impact(hitThing, blockedByShield);
            if (inflict) EvilWeaponStatus.ApplyBrainRot(victim, launcher, equipmentDef);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref segmentStart, "darkOrbSegmentStart");
            Scribe_Values.Look(ref segmentVelocity, "darkOrbSegmentVelocity");
            Scribe_Values.Look(ref segmentTicks, "darkOrbSegmentTicks");
            Scribe_Values.Look(ref age, "darkOrbAge");
        }
    }

    public sealed class VeinBursterBloodBall : AstralShieldBullet
    {
        internal const float BurstRadius = 1.5f;
        private const int GroundFuse = 24;
        private static readonly Color BurstColor = new(.78f, .035f, .14f, .9f);
        private int fuseTicks;

        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        protected override void TickInterval(int delta)
        {
            if (!landed) { base.TickInterval(delta); return; }
            fuseTicks -= delta;
            if (fuseTicks > 0) return;
            Burst(Position);
            base.Impact(null);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (blockedByShield) { base.Impact(null, true); return; }
            if (hitThing == null)
            {
                landed = true;
                ticksToImpact = 0;
                fuseTicks = GroundFuse;
                return;
            }

            Burst(FindBurstCell(hitThing));
            base.Impact(null);
        }

        private IntVec3 FindBurstCell(Thing hitThing)
        {
            Vector3 point = hitThing.Position.ToVector3Shifted();
            Vector3 backward = (origin - destination).Yto0().normalized;
            for (int step = 0; step <= 6; step++)
            {
                IntVec3 cell = (point + backward * (step * .25f)).ToIntVec3();
                if (FungalSpores.Open(cell, Map)) return cell;
            }
            return IntVec3.Invalid;
        }

        private void Burst(IntVec3 center)
        {
            Map map = Map;
            if (!FungalSpores.Open(center, map)) return;
            if (Find.CurrentMap == map && !center.Fogged(map))
            {
                Vector3 point = center.ToVector3Shifted();
                FleckMaker.ThrowDustPuffThick(point, map, 1.4f, BurstColor);
                for (int i = 0; i < 6; i++)
                {
                    Vector3 offset = Quaternion.AngleAxis(i * 60f, Vector3.up) * Vector3.forward * .72f;
                    if ((point + offset).InBounds(map)) FleckMaker.ThrowDustPuffThick(point + offset, map, .65f, BurstColor);
                }
            }

            var victims = new List<Pawn>();
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, BurstRadius, true))
            {
                if (!FungalSpores.Open(cell, map) || !GenSight.LineOfSight(center, cell, map, true)) continue;
                foreach (Thing thing in cell.GetThingList(map))
                    if (thing is Pawn pawn && CompAbilityEffect_EvilSwordShot.HostilePawn(pawn, launcher, map)) victims.Add(pawn);
            }
            foreach (Pawn victim in victims)
            {
                if (!CompAbilityEffect_EvilSwordShot.HostilePawn(victim, launcher, map)) continue;
                var damage = new DamageInfo(def.projectile.damageDef, DamageAmount, ArmorPenetration,
                    instigator: launcher, weapon: equipmentDef, intendedTarget: intendedTarget.Thing);
                damage.SetWeaponQuality(equipmentQuality);
                if (victim.TakeDamage(damage).totalDamageDealt > 0f)
                    EvilWeaponStatus.ApplyBurningBlood(victim, launcher, equipmentDef);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref fuseTicks, "bloodBallFuseTicks");
        }
    }
}
