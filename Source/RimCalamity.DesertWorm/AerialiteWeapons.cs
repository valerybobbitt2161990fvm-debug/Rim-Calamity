using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_AerialiteWindCharge : CompProperties
    {
        public CompProperties_AerialiteWindCharge() => compClass = typeof(CompAerialiteWindCharge);
    }

    public sealed class CompAerialiteWindCharge : ThingComp
    {
        private int nextChargeTick;
        internal bool Consume()
        {
            int now = Find.TickManager.TicksGame;
            if (now < nextChargeTick) return false;
            nextChargeTick = now + 600;
            return true;
        }
        public override string CompInspectStringExtra() => Find.TickManager.TicksGame >= nextChargeTick
            ? "RC_WindChargeReady".Translate().ToString()
            : "RC_WindChargeRemaining".Translate(Mathf.CeilToInt((nextChargeTick - Find.TickManager.TicksGame) / 60f)).ToString();
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref nextChargeTick, "aerialiteWindReadyTick");
        }
    }

    internal static class AerialiteShots
    {
        internal static Pawn Nearest(Map map, Vector3 point, Thing owner, float range)
        {
            if (map == null || owner == null) return null;
            Pawn best = null;
            float bestDistance = range * range;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (!FungalSpores.ValidTarget(pawn, owner, map)) continue;
                float distance = (pawn.DrawPos - point).Yto0().sqrMagnitude;
                if (distance > bestDistance || !GenSight.LineOfSight(point.ToIntVec3(), pawn.Position, map, true)) continue;
                bestDistance = distance;
                best = pawn;
            }
            return best;
        }

        internal static Vector3 ClearEndpoint(Map map, Vector3 start, Vector3 direction, float distance)
        {
            Vector3 result = start;
            for (float length = .15f; length <= distance; length += .15f)
            {
                Vector3 point = start + direction * length;
                if (!FungalSpores.InsideMargin(point, map) || !FungalSpores.Open(point.ToIntVec3(), map) ||
                    !GenSight.LineOfSight(start.ToIntVec3(), point.ToIntVec3(), map, true)) break;
                result = point;
            }
            return result;
        }

        internal static AerialiteSecondary Launch(string defName, Map map, Vector3 start, Vector3 direction,
            Thing owner, ThingDef weapon, QualityCategory quality, Pawn target, float distance,
            bool seeking = false, float damageScale = 1f)
        {
            if (!FungalSpores.InsideMargin(start, map) || !FungalSpores.Open(start.ToIntVec3(), map)) return null;
            if (direction.sqrMagnitude < .001f) direction = Vector3.forward;
            Vector3 end = ClearEndpoint(map, start, direction.normalized, distance);
            if ((end - start).sqrMagnitude < .01f && !seeking) return null;
            var shot = (AerialiteSecondary)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed(defName), start.ToIntVec3(), map);
            shot.Initialize(owner, weapon, quality, start, end, target, seeking, damageScale);
            return shot;
        }

        internal static void ReleaseWind(Map map, Vector3 start, Vector3 heading, Thing owner,
            ThingDef weapon, QualityCategory quality, int count)
        {
            if (!FungalSpores.InsideMargin(start, map) || !FungalSpores.Open(start.ToIntVec3(), map)) return;
            if (heading.sqrMagnitude < .001f) heading = Vector3.forward;
            ThingDef wind = DefDatabase<ThingDef>.GetNamed(AerialiteSecondary.WindDefName);
            for (int i = 0; i < count; i++)
            {
                Vector3 direction = Quaternion.AngleAxis((i - (count - 1) * .5f) * 68f, Vector3.up) * heading;
                Vector3 point = ClearEndpoint(map, start, direction, count > 1 ? 1.1f : .5f);
                var disc = (AerialiteSecondary)GenSpawn.Spawn(wind, point.ToIntVec3(), map);
                disc.Initialize(owner, weapon, quality, point, point, null, false, 1f);
            }
        }

        internal static Vector3 ImpactPoint(Map map, Vector3 point, Vector3 heading)
        {
            // Burst from the near face of a wall rather than from inside/behind the wall.
            for (int i = 0; i <= 10; i++)
            {
                Vector3 candidate = point - heading * (i * .2f);
                if (FungalSpores.InsideMargin(candidate, map) && FungalSpores.Open(candidate.ToIntVec3(), map)) return candidate;
            }
            return point;
        }
    }

    public abstract class AerialiteThrownShot : AstralShieldBullet
    {
        protected int flightAge, initialTicks;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        protected Vector3 Heading => (destination - origin).Yto0().normalized;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, true, equipment, targetCoverDef);
            initialTicks = ticksToImpact;
        }

        protected override void TickInterval(int delta)
        {
            flightAge += delta;
            // Let native shield/cover interception happen before emitting secondary projectiles.
            base.TickInterval(delta);
            if (Spawned) InFlight();
        }

        protected virtual void InFlight() { }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            float progress = Mathf.Clamp01(flightAge / (float)Mathf.Max(1, initialTicks));
            Vector3 point = ExactPosition + Vector3.forward * (.45f * Mathf.Sin(progress * Mathf.PI));
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point,
                ExactRotation * Quaternion.Euler(0f, -90f, 0f),
                new Vector3(def.graphicData.drawSize.x, 1f, def.graphicData.drawSize.y)), Graphic.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref flightAge, "aerialiteFlightAge");
            Scribe_Values.Look(ref initialTicks, "aerialiteInitialTicks");
        }
    }

    public sealed class FeatherKnifeProjectile : AerialiteThrownShot
    {
        private int feathers;
        protected override void InFlight()
        {
            if (feathers >= 2 || flightAge < (feathers + 1) * 15) return;
            EmitFeather(Map, ExactPosition.Yto0(), Heading, launcher, equipmentDef, equipmentQuality, 1f, feathers);
            feathers++;
        }

        private static void EmitFeather(Map map, Vector3 point, Vector3 heading, Thing owner,
            ThingDef weapon, QualityCategory quality, float scale, int index)
        {
            Pawn victim = AerialiteShots.Nearest(map, point, owner, 7f);
            if (victim == null) return;
            Vector3 side = Quaternion.AngleAxis(index % 2 == 0 ? 75f : -75f, Vector3.up) * heading;
            AerialiteShots.Launch("RC_AerialiteExplosiveFeather", map, point, side, owner, weapon, quality,
                victim, .95f, true, scale);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 point = AerialiteShots.ImpactPoint(map, ExactPosition.Yto0(), Heading);
            Vector3 heading = Heading;
            bool hitEnemy = hitThing is Pawn pawn && FungalSpores.ValidTarget(pawn, launcher, map);
            base.Impact(hitThing, blockedByShield);
            if (hitEnemy && !blockedByShield)
                EmitFeather(map, point, heading, launcher, equipmentDef, equipmentQuality, 1.5f, feathers);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref feathers, "aerialiteReleasedFeathers");
        }
    }

    public sealed class TurbulanceProjectile : AerialiteThrownShot
    {
        private bool charged;
        internal bool stealthStrike;
        private int trails;
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, true, equipment, targetCoverDef);
            if (RogueStealthHooks.IsPendingStealthCast(launcher, equipment?.def))
            {
                stealthStrike = true;
                charged = true;
            }
            else
            {
                charged = (equipment as ThingWithComps)?.GetComp<CompAerialiteWindCharge>()?.Consume() == true;
            }
        }

        protected override void InFlight()
        {
            if (stealthStrike)
            {
                // 潜伏打击（原灾 Wiki）：沿整条飞行路径持续释放追踪风盘
                if (trails < 6 && flightAge >= (trails + 1) * 6)
                {
                    AerialiteShots.ReleaseWind(Map, ExactPosition.Yto0(), -Heading, launcher, equipmentDef, equipmentQuality, 1);
                    trails++;
                }
                return;
            }
            if (!charged || trails >= 2 || flightAge < (trails + 1) * 12) return;
            AerialiteShots.ReleaseWind(Map, ExactPosition.Yto0(), -Heading, launcher, equipmentDef, equipmentQuality, 1);
            trails++;
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 heading = Heading;
            Vector3 point = AerialiteShots.ImpactPoint(map, ExactPosition.Yto0(), heading);
            if (hitThing is Building building && building.def.Fillage == FillCategory.Full) heading = -heading;
            base.Impact(hitThing, blockedByShield);
            if (!blockedByShield)
                AerialiteShots.ReleaseWind(map, point, heading, launcher, equipmentDef, equipmentQuality, stealthStrike ? 5 : 3);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref charged, "aerialiteChargedThrow");
            Scribe_Values.Look(ref stealthStrike, "aerialiteStealthStrike");
            Scribe_Values.Look(ref trails, "aerialiteWindTrails");
        }
    }

    public sealed class GaleforceArrow : AstralShieldBullet
    {
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, true, equipment, targetCoverDef);
            // Use the shot's actual accuracy/cover-adjusted heading, not a fresh guaranteed target hit.
            Vector3 direction = (destination - this.origin).Yto0();
            float distance = Mathf.Clamp(direction.magnitude + 1f, 2f, 29f);
            for (int side = -1; side <= 1; side += 2)
                AerialiteShots.Launch("RC_GaleforceFeather", Map, this.origin.Yto0(),
                    Quaternion.AngleAxis(side * 7f, Vector3.up) * direction.normalized,
                    launcher, equipmentDef, equipmentQuality, null, distance);
        }
    }

    // Finite native projectiles, with a short scatter or hover before homing when applicable.
    // AstralShieldBullet keeps vanilla interception and this mod's constellation shield in the path.
    public sealed class AerialiteSecondary : AstralShieldBullet
    {
        internal const string WindDefName = "RC_AerialiteWindSlash";
        private const int WindHoverTicks = 18;
        private const int WindSearchUntil = 72;
        private const int WindSearchInterval = 6;
        private const float WindSearchRange = 6f;
        private Pawn target;
        private Vector3 start, velocity, birth;
        private int segmentTicks, age;
        private bool seeking, scattering, windWaiting;
        private float damageScale = 1f;
        private bool Wind => def.defName == WindDefName;
        private bool Explosive => def.defName == "RC_AerialiteExplosiveFeather";
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal void Initialize(Thing owner, ThingDef weapon, QualityCategory quality, Vector3 point,
            Vector3 endpoint, Pawn victim, bool homes, float scale)
        {
            target = victim;
            seeking = scattering = homes;
            windWaiting = Wind;
            damageScale = scale;
            birth = point.Yto0();
            var aim = new LocalTargetInfo(endpoint.ToIntVec3());
            Launch(owner, birth, aim, aim, homes ? ProjectileHitFlags.NonTargetWorld :
                ProjectileHitFlags.NonTargetPawns | ProjectileHitFlags.NonTargetWorld, true);
            equipmentDef = weapon;
            equipmentQuality = quality;
            Aim(birth, endpoint, homes ? .16f : .55f, homes ? 7 : 1);
        }

        private void Aim(Vector3 point, Vector3 end, float speed, int minimum = 1)
        {
            start = point.Yto0();
            destination = end.Yto0();
            Vector3 delta = destination - start;
            segmentTicks = ticksToImpact = Mathf.Max(minimum, Mathf.CeilToInt(delta.magnitude / speed));
            velocity = delta / segmentTicks;
        }

        public override Vector3 ExactPosition => segmentTicks == 0 ? base.ExactPosition :
            start + velocity * Mathf.Clamp(segmentTicks - ticksToImpact, 0, segmentTicks) + Vector3.up * def.Altitude;
        public override Quaternion ExactRotation
        {
            get
            {
                if (velocity.sqrMagnitude >= .0001f) return Quaternion.LookRotation(velocity);
                return Wind ? Quaternion.identity : base.ExactRotation;
            }
        }

        private bool CanHome(Vector3 point) => FungalSpores.ValidTarget(target, launcher, Map) &&
            (target.DrawPos - birth).Yto0().sqrMagnitude <= 81f && FungalSpores.Open(point.ToIntVec3(), Map) &&
            GenSight.LineOfSight(point.ToIntVec3(), target.Position, Map, true);

        private Pawn RandomWindTarget(Vector3 point)
        {
            Map map = Map;
            IntVec3 cell = point.ToIntVec3();
            Pawn selected = null;
            int eligible = 0;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (!FungalSpores.ValidTarget(pawn, launcher, map) ||
                    (pawn.DrawPos - point).Yto0().sqrMagnitude > WindSearchRange * WindSearchRange ||
                    !GenSight.LineOfSight(cell, pawn.Position, map, true)) continue;
                // Sample uniformly without sorting targets or allocating a list each search.
                if (Rand.Range(0, ++eligible) == 0) selected = pawn;
            }
            return selected;
        }

        protected override void TickInterval(int delta)
        {
            Vector3 point = ExactPosition.Yto0();
            age += delta;
            if (age > (Wind ? WindSearchUntil + 90 : 90) || !FungalSpores.InsideMargin(point, Map))
            { Destroy(); return; }
            if (windWaiting)
            {
                if (age > WindSearchUntil || !FungalSpores.Open(point.ToIntVec3(), Map)) { Destroy(); return; }
                if (age < WindHoverTicks || (age - WindHoverTicks) % WindSearchInterval != 0) return;
                target = RandomWindTarget(point);
                if (target == null) return;

                windWaiting = false;
                seeking = true;
                HitFlags = ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld;
            }
            if (seeking && !scattering)
            {
                if (!CanHome(point)) { Destroy(); return; }
                usedTarget = intendedTarget = target;
                Aim(point, target.DrawPos, Wind ? .36f : .31f);
            }
            Vector3 next = point + velocity * Mathf.Min(delta, ticksToImpact);
            if (!FungalSpores.InsideMargin(next, Map)) { Destroy(); return; }
            base.TickInterval(delta);
        }

        protected override void ImpactSomething()
        {
            if (!scattering) { base.ImpactSomething(); return; }
            Vector3 point = ExactPosition.Yto0();
            if (!CanHome(point)) { base.Impact(null); return; }
            scattering = false;
            usedTarget = intendedTarget = target;
            HitFlags = ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld;
            Aim(point, target.DrawPos, Wind ? .36f : .31f);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 point = ExactPosition.Yto0();
            if (blockedByShield || scattering) { base.Impact(null, blockedByShield); return; }
            if (Explosive)
            {
                // There is no contact damage plus explosion double hit. Only this capped, LOS-filtered burst.
                if (FungalSpores.Open(point.ToIntVec3(), map))
                {
                    if (Find.CurrentMap == map && !point.ToIntVec3().Fogged(map))
                        FleckMaker.ThrowDustPuffThick(point, map, .85f, new Color(.57f, .92f, 1f, .85f));
                    var victims = new List<Pawn>();
                    if (hitThing is Pawn direct && FungalSpores.ValidTarget(direct, launcher, map)) victims.Add(direct);
                    foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    {
                        if (victims.Count >= 3) break;
                        if (victims.Contains(pawn) || !FungalSpores.ValidTarget(pawn, launcher, map) ||
                            (pawn.DrawPos - point).Yto0().sqrMagnitude > .95f * .95f ||
                            !GenSight.LineOfSight(point.ToIntVec3(), pawn.Position, map, true)) continue;
                        victims.Add(pawn);
                    }
                    foreach (Pawn pawn in victims) Hit(pawn, false);
                }
                base.Impact(null);
                return;
            }
            if (Wind)
            {
                if (hitThing is Pawn pawn && FungalSpores.ValidTarget(pawn, launcher, map)) Hit(pawn, true);
                base.Impact(null);
                return;
            }
            // Bow scatter feathers use native damage, but cannot harm a non-hostile pawn.
            if (hitThing is Pawn neutral && !FungalSpores.ValidTarget(neutral, launcher, map)) hitThing = null;
            base.Impact(hitThing, blockedByShield);
        }

        private void Hit(Pawn pawn, bool chill)
        {
            var damage = new DamageInfo(def.projectile.damageDef, DamageAmount * damageScale, ArmorPenetration,
                ExactRotation.eulerAngles.y, launcher, weapon: equipmentDef, intendedTarget: pawn);
            damage.SetWeaponQuality(equipmentQuality);
            var log = new BattleLogEntry_RangedImpact(launcher, pawn, pawn, equipmentDef, def, targetCoverDef);
            Find.BattleLog.Add(log);
            var result = pawn.TakeDamage(damage);
            result.AssociateWithLog(log);
            if (!chill || result.totalDamageDealt <= 0f || pawn.Dead || pawn.Destroyed) return;
            HediffDef debuff = DefDatabase<HediffDef>.GetNamed("RC_AerialiteWindChilled");
            Hediff existing = pawn.health.hediffSet.GetFirstHediffOfDef(debuff);
            if (existing == null) pawn.health.AddHediff(debuff);
            else if (existing.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears timer) timer.ticksToDisappear = 120;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Wind) { base.DrawAt(drawLoc, flip); return; }
            Quaternion spin = Quaternion.AngleAxis((age + thingIDNumber % 15) * 24f, Vector3.up);
            Vector2 size = def.graphicData.drawSize;
            // Spin the circular art inside the fixed elliptical projection.
            Matrix4x4 projected = Matrix4x4.TRS(ExactPosition, ExactRotation, new Vector3(size.x, 1f, size.y));
            Graphics.DrawMesh(MeshPool.plane10, projected * Matrix4x4.Rotate(spin), Graphic.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "aerialiteTarget");
            Scribe_Values.Look(ref start, "aerialiteSegmentStart");
            Scribe_Values.Look(ref velocity, "aerialiteVelocity");
            Scribe_Values.Look(ref birth, "aerialiteBirth");
            Scribe_Values.Look(ref segmentTicks, "aerialiteSegmentTicks");
            Scribe_Values.Look(ref age, "aerialiteAge");
            Scribe_Values.Look(ref seeking, "aerialiteSeeking");
            Scribe_Values.Look(ref scattering, "aerialiteScattering");
            Scribe_Values.Look(ref windWaiting, "aerialiteWindWaiting");
            Scribe_Values.Look(ref damageScale, "aerialiteDamageScale", 1f);
        }
    }
}
