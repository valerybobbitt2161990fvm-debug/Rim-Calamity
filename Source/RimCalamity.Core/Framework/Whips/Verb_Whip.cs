using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity.Framework.Whips
{
    public class Verb_Whip : Verb_Shoot
    {
        public static float Factor(Pawn pawn, RimWorld.StatDef stat) => pawn == null || stat == null ? 1f : Mathf.Clamp(pawn.GetStatValue(stat), .25f, 3f);
        public float SpeedFactor => Factor(CasterPawn, EquipmentSource?.def.GetModExtension<WhipSettings>()?.speedFactorStat);
        public override float EffectiveRange => base.EffectiveRange * Factor(CasterPawn, EquipmentSource?.def.GetModExtension<WhipSettings>()?.rangeFactorStat);
        public override float WarmupTime => base.WarmupTime / SpeedFactor;
        protected override bool TryCastShot()
        {
            Pawn owner = CasterPawn;
            if (owner == null || !owner.Spawned || owner.Dead || owner.Downed || !currentTarget.IsValid) return false;
            if (currentTarget.HasThing && currentTarget.Thing.Map != owner.Map) return false;
            Vector3 aim = (currentTarget.HasThing ? currentTarget.Thing.DrawPos : currentTarget.Cell.ToVector3Shifted());
            Vector3 direction = (aim - owner.DrawPos).Yto0();
            if (direction.sqrMagnitude < .01f || !GenSight.LineOfSight(owner.Position, currentTarget.Cell, owner.Map, true)) return false;
            var settings = EquipmentSource?.def.GetModExtension<WhipSettings>();
            if (settings?.swingDef == null || WhipSwing.ActiveFor(owner) != null) return false;
            var swing = (WhipSwing)ThingMaker.MakeThing(settings.swingDef);
            var projectile = verbProps.defaultProjectile.projectile;
            swing.Initialize(owner, currentTarget.Thing, EquipmentSource, direction.normalized,
                EffectiveRange, projectile.GetDamageAmount(EquipmentSource), projectile.GetArmorPenetration(EquipmentSource));
            GenSpawn.Spawn(swing, owner.Position, owner.Map);
            return true;
        }
    }

}
