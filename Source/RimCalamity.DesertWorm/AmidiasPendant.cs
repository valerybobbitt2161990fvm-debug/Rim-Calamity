using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Apparel_AmidiasPendant : Apparel
    {
        internal const int VolleyCooldown = 360;
        internal const float AttackRange = 22f;
        private int nextVolleyTick;
        private bool enabled = true;

        protected override void Tick()
        {
            base.Tick();
            Pawn pawn = Wearer;
            if (!enabled || pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed ||
                pawn.WorkTagIsDisabled(WorkTags.Violent)) return;
            int now = Find.TickManager.TicksGame;
            if (nextVolleyTick == 0) nextVolleyTick = now + 60;
            if (now < nextVolleyTick || !pawn.IsHashIntervalTick(30)) return;
            // Wearing the pendant is not an instruction to attack peaceful wildlife.
            bool fighting = pawn.Drafted || pawn.CurJob?.def == JobDefOf.AttackMelee ||
                pawn.CurJob?.def == JobDefOf.AttackStatic || pawn.mindState?.enemyTarget != null;
            if (!fighting) return;
            Pawn target = FindTarget(pawn);
            if (target == null) return;
            ThingDef projectileDef = DefDatabase<ThingDef>.GetNamed("RC_AmidiasPrism");
            for (int i = 0; i < 3; i++)
            {
                var projectile = (AmidiasPrismProjectile)ThingMaker.MakeThing(projectileDef);
                GenSpawn.Spawn(projectile, pawn.Position, pawn.Map);
                projectile.LaunchPrism(pawn, target, this, i);
            }
            nextVolleyTick = now + VolleyCooldown;
        }

        internal static Pawn FindTarget(Pawn owner)
        {
            Pawn best = null;
            float bestDistance = AttackRange * AttackRange;
            foreach (Pawn pawn in owner.Map.mapPawns.AllPawnsSpawned)
            {
                if (!AmidiasPrismProjectile.ValidTarget(pawn, owner, owner.Map)) continue;
                float distance = (pawn.Position - owner.Position).LengthHorizontalSquared;
                if (distance > bestDistance || !GenSight.LineOfSight(owner.Position, pawn.Position, owner.Map)) continue;
                best = pawn;
                bestDistance = distance;
            }
            return best;
        }

        public override IEnumerable<Gizmo> GetWornGizmos()
        {
            foreach (Gizmo gizmo in base.GetWornGizmos()) yield return gizmo;
            if (Wearer?.Faction != Faction.OfPlayer) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "垂饰棱晶",
                defaultDesc = "征召或战斗时，每 6 秒向 22 格内可见的敌人发射 3 枚追踪棱晶，每枚造成 8 点锐器伤害，命中后降低移动速度 20%，持续 3 秒，可关闭自动攻击",
                icon = def.uiIcon,
                isActive = () => enabled,
                toggleAction = () => enabled = !enabled
            };
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nextVolleyTick, "amidiasNextVolleyTick");
            Scribe_Values.Look(ref enabled, "amidiasEnabled", true);
        }
    }

    // Retain native projectile interception, armor, damage and combat logging.
    // The visual descent is separate from ground-space collision, just as for a native arc.
    public sealed class AmidiasPrismProjectile : AstralShieldBullet
    {
        private Pawn homingTarget;
        private Vector3 segmentStart;
        private Vector3 flightDirection;
        private int segmentTicks;
        private int age;
        private int prismIndex;
        private bool initialized;
        private Vector3 launchPoint;
        internal const int MaximumFlightTicks = 150;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal static bool ValidTarget(Pawn pawn, Thing owner, Map map) =>
            pawn != null && owner != null && pawn != owner && pawn.Spawned && pawn.Map == map &&
            !pawn.Dead && !pawn.Downed && owner.HostileTo(pawn) &&
            !(pawn is DesertWorm worm && worm.Untargetable) &&
            !(pawn is GiantClam clam && clam.Airborne) &&
            !(pawn is KingSlime slime && slime.Airborne) &&
            !(RaceBossIntegration.IsAirborne?.Invoke(pawn) == true);

        internal void LaunchPrism(Pawn owner, Pawn target, Apparel pendant, int index)
        {
            homingTarget = target;
            prismIndex = index;
            launchPoint = owner.Position.ToVector3Shifted();
            Launch(owner, launchPoint, target, target,
                ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld, true, pendant);
            initialized = true;
            segmentStart = launchPoint;
            AimFrom(segmentStart);
        }

        private void AimFrom(Vector3 from)
        {
            segmentStart = from.Yto0();
            // Native interception measures distance from origin. Keep the original
            // muzzle position so homing does not repeatedly reset its near-launch exemption.
            destination = homingTarget.Position.ToVector3Shifted();
            Vector3 delta = (destination - segmentStart).Yto0();
            // Slightly different speeds keep three simultaneously launched shards legible.
            segmentTicks = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / (.34f + prismIndex * .025f)));
            ticksToImpact = segmentTicks;
            flightDirection = delta / segmentTicks;
            usedTarget = intendedTarget = homingTarget;
        }

        public override Vector3 ExactPosition => !initialized ? base.ExactPosition :
            segmentStart + flightDirection * Mathf.Clamp(segmentTicks - ticksToImpact, 0, segmentTicks) + Vector3.up * def.Altitude;

        public override Quaternion ExactRotation => !initialized || flightDirection.sqrMagnitude < .00001f ?
            base.ExactRotation : Quaternion.LookRotation(flightDirection);

        protected override void TickInterval(int delta)
        {
            if (!initialized) { base.TickInterval(delta); return; }
            if (!ValidTarget(homingTarget, launcher, Map) || age >= MaximumFlightTicks ||
                (homingTarget.Position.ToVector3Shifted() - launchPoint).sqrMagnitude > 32f * 32f)
            { Destroy(); return; }
            Vector3 from = ExactPosition;
            AimFrom(from);
            Vector3 next = segmentStart + flightDirection * Mathf.Min(delta, segmentTicks);
            // Native free-intercept sampling can overshoot its endpoint by 0.2 cells.
            if (!InsideMargin(from, Map) || !InsideMargin(next, Map)) { Destroy(); return; }
            age += delta;
            base.TickInterval(delta);
        }

        private static bool InsideMargin(Vector3 point, Map map) => map != null &&
            point.x >= .4f && point.z >= .4f && point.x <= map.Size.x - .4f && point.z <= map.Size.z - .4f;

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 point = ExactPosition;
            float remaining = ticksToImpact / (float)Mathf.Max(1, age + ticksToImpact);
            point.z += (3.8f + prismIndex * .55f) * remaining * remaining;
            point.x += (prismIndex - 1) * .65f * remaining;
            Vector3 visualDirection = flightDirection;
            visualDirection.z -= .12f * remaining;
            Quaternion rotation = visualDirection.sqrMagnitude < .00001f ? ExactRotation : Quaternion.LookRotation(visualDirection);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, rotation, new Vector3(.85f, 1, .85f)), Graphic.MatSingle, 0);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Pawn pawn = hitThing as Pawn;
            // Shield-blocked and neutral impacts must never apply the auxiliary debuff.
            bool slow = !blockedByShield && ValidTarget(pawn, launcher, Map) && !HasActiveShield(pawn);
            base.Impact(hitThing, blockedByShield);
            if (!slow || pawn.Dead || pawn.Destroyed || pawn.health == null) return;
            HediffDef slowDef = DefDatabase<HediffDef>.GetNamed("RC_PrismSlow");
            Hediff existing = pawn.health.hediffSet.GetFirstHediffOfDef(slowDef);
            if (existing == null) pawn.health.AddHediff(slowDef);
            else if (existing.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears duration)
                duration.ticksToDisappear = 180;
        }

        private static bool HasActiveShield(Pawn pawn)
        {
            if (pawn?.apparel == null) return false;
            foreach (Apparel apparel in pawn.apparel.WornApparel)
                if (apparel.TryGetComp<CompShield>() is CompShield shield && shield.ShieldState == ShieldState.Active)
                    return true;
            return false;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref homingTarget, "amidiasHomingTarget");
            Scribe_Values.Look(ref segmentStart, "amidiasSegmentStart");
            Scribe_Values.Look(ref flightDirection, "amidiasFlightDirection");
            Scribe_Values.Look(ref segmentTicks, "amidiasSegmentTicks");
            Scribe_Values.Look(ref age, "amidiasAge");
            Scribe_Values.Look(ref prismIndex, "amidiasIndex");
            Scribe_Values.Look(ref initialized, "amidiasInitialized");
            Scribe_Values.Look(ref launchPoint, "amidiasLaunchPoint");
        }
    }
}
