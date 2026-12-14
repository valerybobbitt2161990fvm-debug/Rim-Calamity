using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CrimsonRodShot : AstralShieldBullet
    {
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Graphic.Draw(ExactPosition + Vector3.forward * CrimsonRodCloud.VisualHeight, Rot4.North, this);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (!blockedByShield && launcher is { Destroyed: false } && Map is Map map)
            {
                IntVec3 cell = ImpactCell(hitThing, map);
                if (cell.IsValid)
                    CrimsonRodCloud.Place(map, cell, launcher, intendedTarget.Pawn, equipmentDef,
                        DamageAmount, ArmorPenetration);
            }

            // The arriving cloud deals its damage through rain, without a direct hit or explosion.
            Destroy();
        }

        private IntVec3 ImpactCell(Thing hitThing, Map map)
        {
            Vector3 point = hitThing is Building && hitThing.def.Fillage == FillCategory.Full
                ? hitThing.Position.ToVector3Shifted() : ExactPosition;
            Vector3 backwards = (origin - destination).Yto0().normalized;
            for (int step = 0; step <= 8; step++)
            {
                IntVec3 cell = (point + backwards * (step * .25f)).ToIntVec3();
                if (CrimsonRodCloud.Open(cell, map)) return cell;
            }
            return IntVec3.Invalid;
        }
    }

    public sealed class CrimsonRodCloud : Thing
    {
        internal const float VisualHeight = 1.25f;
        private const float RainRadius = 1.45f;
        private const int Lifetime = 12 * 60;
        private const int RainInterval = 45;
        private const int FirstRainDelay = 30;
        private static readonly Color RainColor = new(.86f, .13f, .24f, .88f);

        private Thing owner;
        private Pawn aimTarget;
        private ThingDef weapon;
        private int damage;
        private float armorPenetration;
        private int spawnedAt;
        private int nextRainAt;

        internal static bool Open(IntVec3 cell, Map map) =>
            cell.InBounds(map) && cell.CanBeSeenOverFast(map);

        internal static void Place(Map map, IntVec3 cell, Thing owner, Pawn aimTarget, ThingDef weapon,
            int damage, float armorPenetration)
        {
            var cloudDef = DefDatabase<ThingDef>.GetNamed("RC_CrimsonRodCloud");
            var cloud = (CrimsonRodCloud)ThingMaker.MakeThing(cloudDef);
            cloud.owner = owner;
            cloud.aimTarget = aimTarget;
            cloud.weapon = weapon;
            cloud.damage = damage;
            cloud.armorPenetration = armorPenetration;
            cloud.spawnedAt = Find.TickManager.TicksGame;
            cloud.nextRainAt = cloud.spawnedAt + FirstRainDelay;
            GenSpawn.Spawn(cloud, cell, map);
        }

        protected override void Tick()
        {
            int now = Find.TickManager.TicksGame;
            if (owner == null || owner.Destroyed || owner is Pawn { Dead: true } ||
                now - spawnedAt >= Lifetime || !Open(Position, Map))
            {
                Destroy();
                return;
            }

            if (now < nextRainAt) return;
            nextRainAt = now + RainInterval;
            DamageUnderCloud();
        }

        private void DamageUnderCloud()
        {
            Map map = Map;
            Pawn nearest = null;
            Pawn second = null;
            int nearestDistance = int.MaxValue;
            int secondDistance = int.MaxValue;

            foreach (Thing thing in GenRadial.RadialDistinctThingsAround(Position, map, RainRadius, useCenter: true))
            {
                if (thing is not Pawn target || !CanRainOn(target, map) ||
                    !GenSight.LineOfSight(Position, target.Position, map, skipFirstCell: true)) continue;

                int distance = (target.Position - Position).LengthHorizontalSquared;
                if (distance < nearestDistance)
                {
                    second = nearest;
                    secondDistance = nearestDistance;
                    nearest = target;
                    nearestDistance = distance;
                }
                else if (distance < secondDistance)
                {
                    second = target;
                    secondDistance = distance;
                }
            }

            Hit(nearest);
            Hit(second);
        }

        private bool CanRainOn(Pawn target, Map map) =>
            target == aimTarget
                ? target != owner && target.Spawned && target.Map == map && !target.Dead
                : AmidiasPrismProjectile.ValidTarget(target, owner, map);

        private void Hit(Pawn target)
        {
            if (target == null || !target.Spawned || target.Dead) return;
            target.TakeDamage(new DamageInfo(DamageDefOf.Cut, damage, armorPenetration, -1f, owner, weapon: weapon));
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            int age = Find.TickManager.TicksGame - spawnedAt;
            float bob = .065f * Mathf.Sin(age * .09f);
            Graphic.Draw(drawLoc + Vector3.forward * (VisualHeight + bob), Rot4.North, this);

            Material material = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, RainColor);
            for (int i = 0; i < 7; i++)
            {
                int interval = 18 + i % 5;
                int phase = age + i * 11;
                float descent = phase % interval / (float)interval;
                float x = (Mathf.Repeat((i + 1) * .618034f + phase / interval * .381966f, 1f) - .5f) * 1.46f;
                Vector3 point = drawLoc + new Vector3(x, -.005f, (VisualHeight + bob) * (1f - descent) - .18f);
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, Quaternion.identity,
                    new Vector3(.046f, 1f, .18f + .12f * descent)), material, 0);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "owner");
            Scribe_References.Look(ref aimTarget, "aimTarget");
            Scribe_Defs.Look(ref weapon, "weapon");
            Scribe_Values.Look(ref damage, "damage");
            Scribe_Values.Look(ref armorPenetration, "armorPenetration");
            Scribe_Values.Look(ref spawnedAt, "spawnedAt");
            Scribe_Values.Look(ref nextRainAt, "nextRainAt");
        }
    }
}
