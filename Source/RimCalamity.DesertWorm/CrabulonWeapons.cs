using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class FungicideShot : AstralShieldBullet
    {
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            FungalProjectileDrawing.Draw(ExactPosition, (destination - origin).Yto0().normalized,
                Graphic.MatSingle, .72f, .36f, 1.08f, 0f);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Thing owner = launcher;
            ThingDef weapon = equipmentDef;
            QualityCategory quality = equipmentQuality;
            Vector3 burst = ExactPosition.Yto0();
            Vector3 direction = (destination - origin).Yto0().normalized;
            bool embedded = !FungalSpores.Open(burst.ToIntVec3(), map);
            if (embedded)
            {
                // If the bullet is embedded in a wall, emit on the side it struck.
                for (int step = 1; step <= 6; step++)
                {
                    Vector3 candidate = burst - direction * (step * .3f);
                    if (!FungalSpores.Open(candidate.ToIntVec3(), map)) continue;
                    burst = candidate;
                    break;
                }
                if (!FungalSpores.Open(burst.ToIntVec3(), map) && FungalSpores.Open(Position, map))
                    burst = Position.ToVector3Shifted().Yto0();
            }
            if (embedded || (hitThing is Building && hitThing.def.Fillage == FillCategory.Full))
            {
                direction = -direction;
                // A shot stopping just before the wall still disperses back toward open ground.
                Vector3 clear = burst + direction * .30f;
                if (FungalSpores.Open(clear.ToIntVec3(), map)) burst = clear;
            }
            base.Impact(hitThing, blockedByShield);
            if (!blockedByShield) FungalSpores.Release(map, burst, owner, weapon, quality, 5.5f, 3, direction);
        }
    }

    internal static class FungalSpores
    {
        private static readonly float[] ScatterAngles = { 0f, 40f, -40f, 80f, -80f, 120f, -120f, 180f };

        internal static bool Open(IntVec3 cell, Map map) =>
            map != null && cell.InBounds(map) && cell.CanBeSeenOverFast(map);

        internal static bool ValidTarget(Pawn target, Thing owner, Map map) =>
            AmidiasPrismProjectile.ValidTarget(target, owner, map);

        internal static bool InsideMargin(Vector3 point, Map map) => map != null &&
            point.x >= .35f && point.z >= .35f && point.x < map.Size.x - .35f && point.z < map.Size.z - .35f;

        internal static int Release(Map map, Vector3 point, Thing owner, ThingDef weapon,
            QualityCategory quality, float range, int count, Vector3? scatterHeading = null)
        {
            IntVec3 cell = point.ToIntVec3();
            if (owner == null || owner.Destroyed || !Open(cell, map)) return 0;
            bool scatter = scatterHeading.HasValue;
            if (scatter && !InsideMargin(point, map)) point = cell.ToVector3Shifted().Yto0();
            if (Find.CurrentMap == map && !cell.Fogged(map))
                FleckMaker.ThrowDustPuffThick(point, map, scatter ? 1.05f : .65f,
                    scatter ? new Color(.30f, .92f, 1f, .92f) : new Color(.48f, .95f, .67f, .85f));

            var targeted = new List<Pawn>(count);
            ThingDef projectile = DefDatabase<ThingDef>.GetNamed("RC_CrabulonHomingSpore");
            for (int shot = 0; shot < count; shot++)
            {
                Pawn nearest = null;
                float bestDistance = range * range;
                foreach (Pawn target in map.mapPawns.AllPawnsSpawned)
                {
                    float distance = (target.Position.ToVector3Shifted() - point).Yto0().sqrMagnitude;
                    if (distance > bestDistance || targeted.Contains(target) || !ValidTarget(target, owner, map) ||
                        !GenSight.LineOfSight(cell, target.Position, map, true)) continue;
                    nearest = target;
                    bestDistance = distance;
                }
                if (nearest == null && !scatter) break;
                var spore = (CrabulonHomingSpore)GenSpawn.Spawn(projectile, cell, map);
                Vector3? fanEnd = scatter
                    ? ScatterEnd(map, point, scatterHeading.Value, shot, nearest != null)
                    : null;
                spore.LaunchSpore(owner, nearest, weapon, quality, point, shot, fanEnd);
                if (nearest != null) targeted.Add(nearest);
            }
            return targeted.Count;
        }

        private static Vector3 ScatterEnd(Map map, Vector3 point, Vector3 heading, int slot, bool willHome)
        {
            if (heading.sqrMagnitude < .001f) heading = Vector3.forward;
            heading = Quaternion.AngleAxis((slot - 1) * 62f, Vector3.up) * heading;
            float distance = willHome ? 1.25f : 3.1f + (slot == 1 ? .45f : 0f);
            IntVec3 originCell = point.ToIntVec3();
            Vector3 best = point;
            float bestLength = 0f;
            foreach (float angle in ScatterAngles)
            {
                Vector3 ray = Quaternion.AngleAxis(angle, Vector3.up) * heading;
                for (float length = .24f; length <= distance; length += .24f)
                {
                    Vector3 candidate = point + ray * length;
                    IntVec3 cell = candidate.ToIntVec3();
                    if (!InsideMargin(candidate, map) || !Open(cell, map) ||
                        !GenSight.LineOfSight(originCell, cell, map, true)) break;
                    if (length <= bestLength) continue;
                    bestLength = length;
                    best = candidate;
                }
                if (bestLength >= distance * .73f) break;
            }
            return best;
        }
    }

    public sealed class CrabulonHomingSpore : AstralShieldBullet
    {
        private Pawn target;
        private Vector3 segmentStart, segmentVelocity, launchPoint;
        private int segmentTicks, age, variation;
        private bool fungicideBurst, scatterPhase;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal void LaunchSpore(Thing owner, Pawn victim, ThingDef weapon, QualityCategory quality,
            Vector3 point, int index, Vector3? fanEnd)
        {
            target = victim;
            launchPoint = point.Yto0();
            variation = index;
            fungicideBurst = scatterPhase = fanEnd.HasValue;
            LocalTargetInfo aim = scatterPhase ? new LocalTargetInfo(fanEnd.Value.ToIntVec3()) : new LocalTargetInfo(victim);
            Launch(owner, launchPoint, aim, aim, scatterPhase ? ProjectileHitFlags.NonTargetWorld :
                ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld, preventFriendlyFire: true);
            equipmentDef = weapon;
            equipmentQuality = quality;
            if (scatterPhase)
                AimSegment(launchPoint, fanEnd.Value, .145f, target == null ? 13 : 8);
            else
                AimFrom(launchPoint);
        }

        private void AimFrom(Vector3 point)
        {
            AimSegment(point, target.Position.ToVector3Shifted(), .27f + variation * .025f);
            usedTarget = intendedTarget = target;
        }

        private void AimSegment(Vector3 point, Vector3 end, float speed, int minimumTicks = 1)
        {
            segmentStart = point.Yto0();
            destination = end.Yto0();
            Vector3 delta = (destination - segmentStart).Yto0();
            segmentTicks = Mathf.Max(minimumTicks, Mathf.CeilToInt(delta.magnitude / speed));
            ticksToImpact = segmentTicks;
            segmentVelocity = delta / segmentTicks;
        }

        public override Vector3 ExactPosition => segmentTicks <= 0 ? base.ExactPosition :
            segmentStart + segmentVelocity * Mathf.Clamp(segmentTicks - ticksToImpact, 0, segmentTicks) +
            Vector3.up * def.Altitude;

        public override Quaternion ExactRotation => segmentVelocity.sqrMagnitude < .00001f ?
            base.ExactRotation : Quaternion.LookRotation(segmentVelocity);

        protected override void TickInterval(int delta)
        {
            Vector3 from = ExactPosition;
            if (age >= 50 || (!scatterPhase && !CanHome(from)))
            {
                Destroy();
                return;
            }
            if (!scatterPhase) AimFrom(from);
            Vector3 next = from + segmentVelocity * Mathf.Min(delta, ticksToImpact);
            // Native interception may sample slightly beyond its endpoint.
            if (!FungalSpores.InsideMargin(from, Map) || !FungalSpores.InsideMargin(next, Map))
            {
                Destroy();
                return;
            }
            age += delta;
            base.TickInterval(delta);
        }

        private bool CanHome(Vector3 from) => FungalSpores.ValidTarget(target, launcher, Map) &&
            (target.Position.ToVector3Shifted() - launchPoint).Yto0().sqrMagnitude <= 64f &&
            (!fungicideBurst || (FungalSpores.Open(from.ToIntVec3(), Map) &&
                GenSight.LineOfSight(from.ToIntVec3(), target.Position, Map, true)));

        protected override void ImpactSomething()
        {
            if (!scatterPhase) { base.ImpactSomething(); return; }
            Vector3 from = ExactPosition;
            if (!CanHome(from)) { base.Impact(null); return; }
            scatterPhase = false;
            HitFlags = ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld;
            AimFrom(from);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (scatterPhase || (hitThing is Pawn pawn && !FungalSpores.ValidTarget(pawn, launcher, Map)))
                hitThing = null;
            base.Impact(hitThing, blockedByShield);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!fungicideBurst) { base.DrawAt(drawLoc, flip); return; }
            Vector3 point = ExactPosition;
            Vector3 direction = segmentVelocity.normalized;
            if (scatterPhase && segmentVelocity.sqrMagnitude < .0016f)
            {
                // Inside a very tight pocket, keep the burst legible without moving its hitbox.
                direction = Quaternion.AngleAxis(variation * 120f, Vector3.up) * Vector3.forward;
                float progress = 1f - ticksToImpact / (float)segmentTicks;
                point += direction * (.24f * Mathf.Sin(Mathf.PI * progress));
            }
            FungalProjectileDrawing.Draw(point, direction, Graphic.MatSingle,
                .53f, .27f, .72f, age * 14f + variation * 100f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "fungalTarget");
            Scribe_Values.Look(ref segmentStart, "fungalSegmentStart");
            Scribe_Values.Look(ref segmentVelocity, "fungalSegmentVelocity");
            Scribe_Values.Look(ref segmentTicks, "fungalSegmentTicks");
            Scribe_Values.Look(ref launchPoint, "fungalLaunchPoint");
            Scribe_Values.Look(ref age, "fungalAge");
            Scribe_Values.Look(ref variation, "fungalVariation");
            Scribe_Values.Look(ref fungicideBurst, "fungicideBurst");
            Scribe_Values.Look(ref scatterPhase, "fungicideScatterPhase");
        }
    }

    internal static class FungalProjectileDrawing
    {
        private static readonly Material Halo = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.08f, .72f, 1f, .38f));
        private static readonly Material Cyan = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.22f, .92f, 1f, .96f));
        private static readonly Material Core = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.74f, .99f, 1f));

        internal static void Draw(Vector3 point, Vector3 direction, Material cap, float size, float radius,
            float tailLength, float angle)
        {
            // The cap and cyan motes are drawn explicitly instead of using the stock shot streak.
            point.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            if (direction.sqrMagnitude > .001f)
            {
                SlimeDrawing.DrawStrip(point - direction * tailLength, point, radius * .8f, Halo);
                SlimeDrawing.DrawStrip(point - direction * (tailLength * .64f), point, radius * .26f, Cyan);
            }
            SlimeDrawing.DrawDisc(point, radius, Halo);
            point.y += .012f;
            SlimeDrawing.DrawDisc(point, radius * .67f, Cyan);
            point.y += .012f;
            SlimeDrawing.Draw(point, cap, size, size, angle);
            point.y += .012f;
            SlimeDrawing.DrawDisc(point, radius * .26f, Core);
        }
    }

    public sealed class InfestedClawFlight : AstralShieldBullet
    {
        private const float Range = 20f;
        private const float HitRadius = .65f;
        private Vector3 point, nextPoint, turnPoint, outboundEnd;
        private int age, legAge, legDuration, spores;
        private bool initialized, returning, advancing, obstructed;
        internal bool stealthStrike;
        private List<int> passHits = new List<int>();
        private readonly List<Pawn> contacts = new List<Pawn>();
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags,
            bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            // Keep the native Verb_Shoot accuracy decision, then sweep pawns along the curved throw.
            base.Launch(launcher, origin, usedTarget, intendedTarget, ProjectileHitFlags.NonTargetWorld,
                preventFriendlyFire: true, equipment, targetCoverDef);
            point = this.origin.Yto0();
            Vector3 aim = (destination - point).Yto0();
            if (aim.sqrMagnitude < .04f && launcher is Pawn pawn) aim = pawn.Rotation.FacingCell.ToVector3();
            outboundEnd = point + aim.normalized * Mathf.Clamp(aim.magnitude, .7f, Range);
            legDuration = Mathf.Max(6, Mathf.CeilToInt((outboundEnd - point).magnitude / .36f));
            initialized = true;
        }

        public override Vector3 ExactPosition => !initialized ? base.ExactPosition :
            (advancing && ticksToImpact == 1 ? nextPoint : point) + Vector3.up * def.Altitude;

        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned && !Destroyed; i++) Step();
        }

        private void Step()
        {
            if (!initialized || launcher is not { Spawned: true, Destroyed: false } || launcher.Map != Map ||
                launcher is Pawn { Dead: true } || ++age >= 145)
            {
                Destroy();
                return;
            }

            Vector3 start = returning ? turnPoint : origin.Yto0();
            Vector3 goal = returning ? launcher.DrawPos.Yto0() : outboundEnd;
            float progress = Mathf.Clamp01(++legAge / (float)legDuration);
            Vector3 next = ArcPoint(start, goal, progress);
            if (returning) next = Vector3.MoveTowards(point, next, .48f);
            Vector3 previous = point;
            if (!AdvanceAlongArc(next))
            {
                if (!Spawned || Destroyed) return;
                if (returning) Destroy();
                else BeginReturn();
                return;
            }

            HitAlong(previous, point);
            if (!Spawned || Destroyed) return;
            if (stealthStrike)
            {
                // 潜伏打击（原灾 Wiki）：沿飞行路径持续释放密集追踪孢子
                if (age % 8 == 0 && spores < 14)
                    spores += FungalSpores.Release(Map, point, launcher, equipmentDef, equipmentQuality, 7f, 2);
            }
            else if (age % 15 == 0 && spores < 4)
            {
                spores += FungalSpores.Release(Map, point, launcher, equipmentDef, equipmentQuality, 4.5f, 1);
            }
            if (!returning && progress >= 1f) BeginReturn();
            else if (returning && progress >= .85f && (point - goal).sqrMagnitude <= .28f) Destroy();
        }

        private static Vector3 ArcPoint(Vector3 start, Vector3 goal, float t)
        {
            Vector3 delta = goal - start;
            Vector3 side = new Vector3(delta.z, 0f, -delta.x).normalized;
            float curve = Mathf.Min(3.4f, delta.magnitude * .27f);
            return Vector3.Lerp(start, goal, t) + side * (Mathf.Sin(Mathf.PI * t) * curve);
        }

        private bool AdvanceAlongArc(Vector3 next)
        {
            IntVec3 cell = next.ToIntVec3();
            if (!FungalSpores.InsideMargin(next, Map) || !FungalSpores.Open(cell, Map) ||
                !GenSight.LineOfSight(point.ToIntVec3(), cell, Map, true)) return false;
            // Let the native flight tick sweep shields without resolving a fake endpoint every tick.
            nextPoint = next;
            ticksToImpact = 2;
            advancing = true;
            obstructed = false;
            try { base.TickInterval(1); }
            finally { advancing = false; }
            if (!Spawned || Destroyed || obstructed) return false;
            point = nextPoint;
            return true;
        }

        private void BeginReturn()
        {
            returning = true;
            turnPoint = point;
            legAge = 0;
            legDuration = Mathf.Max(8, Mathf.CeilToInt((launcher.DrawPos.Yto0() - point).magnitude / .39f));
            passHits.Clear();
        }

        private void HitAlong(Vector3 from, Vector3 to)
        {
            Vector3 direction = to - from;
            float lengthSquared = direction.sqrMagnitude;
            if (lengthSquared < .00001f) return;
            IntVec3 fromCell = from.ToIntVec3();
            foreach (Pawn target in Map.mapPawns.AllPawnsSpawned)
            {
                if (target.Position.DistanceToSquared(fromCell) > 4 ||
                    passHits.Contains(target.thingIDNumber) || !FungalSpores.ValidTarget(target, launcher, Map)) continue;
                Vector3 relative = target.DrawPos.Yto0() - from;
                float fraction = Mathf.Clamp01(Vector3.Dot(relative, direction) / lengthSquared);
                if ((relative - direction * fraction).sqrMagnitude <= HitRadius * HitRadius &&
                    GenSight.LineOfSight(fromCell, target.Position, Map, true))
                    contacts.Add(target);
            }
            foreach (Pawn target in contacts)
            {
                if (!Spawned || Destroyed || !FungalSpores.ValidTarget(target, launcher, Map)) continue;
                passHits.Add(target.thingIDNumber);
                var log = new BattleLogEntry_RangedImpact(launcher, target, intendedTarget.Thing, equipmentDef, def, targetCoverDef);
                Find.BattleLog.Add(log);
                var damage = new DamageInfo(DamageDef, DamageAmount, ArmorPenetration, direction.AngleFlat(), launcher,
                    weapon: equipmentDef, intendedTarget: intendedTarget.Thing);
                damage.SetWeaponQuality(equipmentQuality);
                target.TakeDamage(damage).AssociateWithLog(log);
            }
            contacts.Clear();
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (blockedByShield) { base.Impact(null, true); return; }
            if (hitThing?.def.Fillage == FillCategory.Full) obstructed = true;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 center = ExactPosition;
            center.z += .18f;
            SlimeDrawing.Draw(center, Graphic.MatSingle, 1.35f, 1.35f, age * 29 % 360);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref point, "clawPoint");
            Scribe_Values.Look(ref turnPoint, "clawTurnPoint");
            Scribe_Values.Look(ref outboundEnd, "clawOutboundEnd");
            Scribe_Values.Look(ref age, "clawAge");
            Scribe_Values.Look(ref legAge, "clawLegAge");
            Scribe_Values.Look(ref legDuration, "clawLegDuration");
            Scribe_Values.Look(ref spores, "clawSpores");
            Scribe_Values.Look(ref initialized, "clawInitialized");
            Scribe_Values.Look(ref returning, "clawReturning");
            Scribe_Values.Look(ref stealthStrike, "clawStealthStrike");
            Scribe_Collections.Look(ref passHits, "clawPassHits", LookMode.Value);
            passHits ??= new List<int>();
        }
    }
}
