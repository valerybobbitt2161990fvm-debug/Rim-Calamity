using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using RimCalamity.Framework.Summoning;

namespace RimCalamity
{
    public sealed class AbyssWeaponSettings : DefModExtension
    {
        public string damageClass;
    }

    public sealed class AbyssShotSettings : DefModExtension
    {
        public string kind, affliction;
        public int maxHits = 1, effectTicks = 120, durationTicks = 180;
        public string shatterProjectile;
        public int shatterCount = 8;
        public float healFraction;
        public float effectDamage = 1f, homingDegrees = 0f, range = 24f;
    }

    public sealed class Verb_AbyssFlail : Verb_Shoot
    {
        protected override bool TryCastShot()
        {
            if (caster?.Spawned != true) return false;
            foreach (Thing t in caster.Map.listerThings.ThingsOfDef(verbProps.defaultProjectile))
                if (t is AbyssWeaponProjectile p && p.Source == caster) return false;
            return base.TryCastShot();
        }
    }

    [StaticConstructorOnStartup]
    internal static class AbyssWeaponDamageClasses
    {
        static AbyssWeaponDamageClasses()
        {
            // The older equipment hook treats every non-melee verb as a gun.
            // Limit this exception to the newly classified abyss equipment.
            new Harmony("cross.rimcalamity.abyss.weaponclasses").Patch(
                AccessTools.Method(typeof(AerialiteArmorRuntime), "RangedDamage"),
                prefix: new HarmonyMethod(typeof(AbyssWeaponDamageClasses), nameof(AllowRangedSet)));
        }

        private static bool AllowRangedSet(DamageInfo __1)
        {
            string kind = __1.Weapon?.GetModExtension<AbyssWeaponSettings>()?.damageClass;
            return kind == null || kind == "Ranged";
        }

        private static readonly VerbProperties Melee = new VerbProperties { verbClass = typeof(Verb_MeleeAttackDamage) };
        private static readonly Tool MeleeTool = new Tool { power = 1f };
        internal static float Factor(Thing owner, ThingDef weapon)
        {
            if (weapon?.GetModExtension<AbyssWeaponSettings>()?.damageClass != "Melee" || owner is not Pawn pawn) return 1f;
            // This native call also passes through existing melee accessory/set hooks.
            return Mathf.Max(0f, Melee.GetDamageFactorFor(MeleeTool, pawn, null));
        }
    }

    internal static class AbyssWeaponCombat
    {
        internal static bool Target(Thing target, Thing owner, Map map, Thing explicitTarget = null)
        {
            if (owner == null || target == null || target == owner || !target.Spawned || target.Map != map ||
                target.Destroyed || target is ISummonedSource || target is Pawn { Dead: true } ||
                target is DesertWorm { Untargetable: true }) return false;
            if (target is not Pawn && target is not DesertWormHitbox && target is not Building { def.useHitPoints: true }) return false;
            Thing identity = SummonerWhipWorld.Identity(target);
            Thing intended = explicitTarget != null ? SummonerWhipWorld.Identity(explicitTarget) : null;
            return identity != null && (identity == intended || identity.HostileTo(owner));
        }

        internal static Thing Nearest(Map map, Vector3 point, Thing owner, float range, Thing explicitTarget = null)
        {
            if (map == null || !point.ToIntVec3().InBounds(map)) return null;
            Thing best = null; float distance = range * range;
            foreach (Thing candidate in GenRadial.RadialDistinctThingsAround(point.ToIntVec3(), map, range, true))
            {
                if (!Target(candidate, owner, map, explicitTarget) || !GenSight.LineOfSight(point.ToIntVec3(), candidate.Position, map, true)) continue;
                float d = (candidate.DrawPos - point).Yto0().sqrMagnitude;
                if (d <= distance) { distance = d; best = candidate; }
            }
            return best;
        }

        internal static bool Open(Map map, IntVec3 cell)
        {
            if (map == null || !cell.InBounds(map)) return false;
            Building wall = cell.GetEdifice(map);
            return wall == null || (wall is Building_Door door ? door.Open : wall.def.Fillage != FillCategory.Full);
        }

        internal static AbyssWeaponProjectile Launch(string name, Map map, Vector3 start, Vector3 direction,
            Thing source, ThingDef weapon, QualityCategory quality, Thing target, float range, float scale = 1f)
        {
            if (source?.Spawned != true || source.Map != map || !Open(map, start.ToIntVec3())) return null;
            if (direction.sqrMagnitude < .001f) direction = Vector3.forward;
            Vector3 end = start + direction.normalized * range;
            end.x = Mathf.Clamp(end.x, .3f, map.Size.x - .3f);
            end.z = Mathf.Clamp(end.z, .3f, map.Size.z - .3f);
            var shot = (AbyssWeaponProjectile)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(name));
            GenSpawn.Spawn(shot, start.ToIntVec3(), map);
            shot.Launch(source, start, end.ToIntVec3(), target != null ? new LocalTargetInfo(target) : new LocalTargetInfo(end.ToIntVec3()),
                ProjectileHitFlags.None, true);
            shot.SetSource(weapon, quality, target, scale);
            return shot;
        }
    }

    // One finite projectile per attack element. Native projectile ticks still handle
    // skipshields, interceptors and astral shields before the bounded contact sweep.
    [StaticConstructorOnStartup]
    public sealed class AbyssWeaponProjectile : AstralShieldBullet
    {
        private Vector3 point, nextPoint, direction, launchPoint, outwardEnd;
        private Thing target, blockingThing;
        private int age, travelledTicks, bounceCount;
        private bool initialized, advancing, obstructed, returning, released;
        internal bool stealthStrike;
        private static Material ringMaterial;
        private float distanceLeft, damageScale = 1f;
        private List<int> hitIds = new List<int>();
        private AbyssShotSettings Config => def.GetModExtension<AbyssShotSettings>();
        public string Kind => Config.kind;
        public Thing Source => launcher;
        public int HitCount => hitIds.Count;
        public bool Returning => returning;
        public int BounceCount => bounceCount;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        private float StepSpeed => def.projectile.speed / 60f;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            // Preserve the native Verb_Shoot's accuracy-adjusted destination.
            base.Launch(launcher, origin, usedTarget, intendedTarget, ProjectileHitFlags.None, true, equipment, targetCoverDef);
            point = launchPoint = this.origin.Yto0();
            Vector3 delta = (destination - point).Yto0();
            direction = delta.sqrMagnitude > .001f ? delta.normalized : Vector3.forward;
            distanceLeft = Kind == "Fugu" ? Mathf.Clamp(delta.magnitude, 1f, Config.range) : Config.range;
            outwardEnd = point + direction * distanceLeft;
            target = intendedTarget.Thing;
            damageScale = AbyssWeaponDamageClasses.Factor(launcher, equipmentDef);
            initialized = true;
            if (Kind == "Water")
                Release("RC_ArcherfishRing", direction, target, 8f);
            else if (Kind == "Bubble")
            {
                Release("RC_BlackAnurianPlankton", Quaternion.AngleAxis(-28f, Vector3.up) * direction, target, 22f);
                Release("RC_BlackAnurianPlankton", Quaternion.AngleAxis(28f, Vector3.up) * direction, target, 22f);
            }
        }

        internal void SetSource(ThingDef weapon, QualityCategory quality, Thing victim, float scale)
        {
            equipmentDef = weapon; equipmentQuality = quality; target = victim;
            damageScale = scale; // Secondary damage receives its parent's melee multiplier once.
        }

        public override Vector3 ExactPosition => !initialized ? base.ExactPosition :
            (advancing && ticksToImpact == 1 ? nextPoint : point) + Vector3.up * def.Altitude;
        public override Quaternion ExactRotation => direction.sqrMagnitude > .001f ? Quaternion.LookRotation(direction) : Quaternion.identity;

        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; ++i) Step();
        }

        private void Step()
        {
            if (!initialized || launcher?.Spawned != true || launcher.Map != Map || launcher.Destroyed || launcher is Pawn { Dead: true } ||
                ++age > Config.durationTicks) { Destroy(); return; }
            if (Kind == "Fugu" && launcher is Pawn user && user.equipment?.Primary?.def != equipmentDef)
            { Destroy(); return; }

            if (Config.homingDegrees > 0 && age % 6 == 0)
            {
                if (!AbyssWeaponCombat.Target(target, launcher, Map, intendedTarget.Thing) ||
                    !GenSight.LineOfSight(Position, target.Position, Map, true))
                    target = AbyssWeaponCombat.Nearest(Map, point, launcher, 7f, intendedTarget.Thing);
                if (target != null && GenSight.LineOfSight(Position, target.Position, Map, true))
                    direction = Vector3.RotateTowards(direction, (target.DrawPos.Yto0() - point).normalized,
                        Config.homingDegrees * 6f * Mathf.Deg2Rad, 0).normalized;
            }

            if (returning)
            {
                Vector3 toOwner = launcher.DrawPos.Yto0() - point;
                if (toOwner.sqrMagnitude < .35f) { Destroy(); return; }
                direction = toOwner.normalized;
            }
            float step = StepSpeed * (returning ? 1.3f : 1f);
            Vector3 next = point + direction * step;
            if (Kind == "Bubble")
            {
                // A gentle lateral arc is a top-down counterpart to the original rising bubble.
                Vector3 side = new Vector3(direction.z, 0, -direction.x);
                next += side * (Mathf.Cos(age * .07f) * .025f);
            }
            Vector3 previous = point;
            if (!Advance(next))
            {
                if (!Spawned) return;
                HitBlockingBuilding();
                if (returning) { Destroy(); return; }
                if (Kind == "Fugu") BeginReturn();
                else if (Kind == "Crusher") Bounce(previous, next, true);
                else if (Kind == "Barrel")
                {
                    if (stealthStrike && bounceCount < 2) BounceBarrel(previous, next);
                    else BurstBarrel();
                }
                else Destroy();
                return;
            }
            Sweep(previous, point);
            if (!Spawned) return;
            // 狮子鱼潜伏打击（原灾 Wiki）：飞行途中持续释放追踪毒刺
            if (Kind == "Lionfish" && stealthStrike && age % 6 == 0 && age <= 30)
            {
                Thing spikeTarget = AbyssWeaponCombat.Nearest(Map, point, launcher, 10f, intendedTarget.Thing);
                Vector3 spikeDir = spikeTarget != null ? (spikeTarget.DrawPos.Yto0() - point).normalized : direction;
                Release("RC_FuguSpike", spikeDir, spikeTarget, 13f);
            }
            travelledTicks++;
            distanceLeft -= step;
            if (distanceLeft <= 0 && !returning)
            {
                if (Kind == "Fugu") BeginReturn();
                else if (Kind == "Crusher") Shatter();
                else if (Kind == "Barrel") BurstBarrel();
                else Destroy();
            }
        }

        private bool Advance(Vector3 next)
        {
            blockingThing = null;
            int steps = Mathf.Max(1, Mathf.CeilToInt((next - point).magnitude / .12f));
            Vector3 clear = point;
            IntVec3 previous = point.ToIntVec3();
            for (int i = 1; i <= steps; i++)
            {
                Vector3 sample = Vector3.Lerp(point, next, i / (float)steps);
                IntVec3 cell = sample.ToIntVec3();
                bool corner = cell.x != previous.x && cell.z != previous.z &&
                    !AbyssWeaponCombat.Open(Map, new IntVec3(cell.x, 0, previous.z)) &&
                    !AbyssWeaponCombat.Open(Map, new IntVec3(previous.x, 0, cell.z));
                if (!AbyssWeaponCombat.Open(Map, cell) || corner)
                { blockingThing = cell.InBounds(Map) ? cell.GetEdifice(Map) : null; break; }
                clear = sample; previous = cell;
            }
            nextPoint = clear;
            if ((nextPoint - point).sqrMagnitude < .000001f) return false;
            ticksToImpact = 2; advancing = true; obstructed = false;
            try { base.TickInterval(1); }
            finally { advancing = false; }
            if (!Spawned || obstructed) return false;
            point = nextPoint;
            return true;
        }

        private void HitBlockingBuilding()
        {
            if (returning || !AbyssWeaponCombat.Target(blockingThing, launcher, Map, intendedTarget.Thing) ||
                hitIds.Contains(blockingThing.thingIDNumber)) return;
            hitIds.Add(blockingThing.thingIDNumber);
            var damage = new DamageInfo(DamageDef, DamageAmount * damageScale, ArmorPenetration,
                direction.AngleFlat(), launcher, weapon: equipmentDef, intendedTarget: intendedTarget.Thing);
            damage.SetWeaponQuality(equipmentQuality);
            blockingThing.TakeDamage(damage);
        }

        private void Sweep(Vector3 from, Vector3 to)
        {
            int samples = Math.Max(1, Mathf.CeilToInt((to - from).magnitude / .18f));
            for (int i = 0; i <= samples && Spawned; i++)
            {
                IntVec3 cell = Vector3.Lerp(from, to, i / (float)samples).ToIntVec3();
                foreach (Thing victim in GenRadial.RadialDistinctThingsAround(cell, Map, Kind == "Ring" ? 1.5f : 1f, true).ToArray())
                {
                    if (!AbyssWeaponCombat.Target(victim, launcher, Map, intendedTarget.Thing) ||
                        !GenSight.LineOfSight(cell, victim.Position, Map, true)) continue;
                    Vector3 segment = to - from, relative = victim.DrawPos.Yto0() - from;
                    float t = segment.sqrMagnitude < .00001f ? 0 : Mathf.Clamp01(Vector3.Dot(relative, segment) / segment.sqrMagnitude);
                    float radius = Kind == "Ring" ? .95f : Kind == "Fugu" ? .65f : .52f;
                    if ((relative - segment * t).sqrMagnitude > radius * radius) continue;
                    Thing identity = SummonerWhipWorld.Identity(victim);
                    if (identity == null || hitIds.Contains(identity.thingIDNumber)) continue;
                    hitIds.Add(identity.thingIDNumber);
                    Hit(victim, identity);
                    if (!Spawned || returning) return;
                }
            }
        }

        private void Hit(Thing victim, Thing identity)
        {
            if (returning) return;
            var damage = new DamageInfo(DamageDef, DamageAmount * damageScale, ArmorPenetration,
                direction.AngleFlat(), launcher, weapon: equipmentDef, intendedTarget: intendedTarget.Thing);
            damage.SetWeaponQuality(equipmentQuality);
            float dealt = victim.TakeDamage(damage).totalDamageDealt;
            if (dealt > 0 && Config.healFraction > 0 && launcher is Pawn healer && identity is Pawn && identity.HostileTo(launcher))
                WallLootEquipment.Heal(healer, Math.Min(1f, dealt * Config.healFraction));
            if (dealt > 0 && identity is Pawn pawn && !pawn.Dead)
            {
                if (!string.IsNullOrEmpty(Config.affliction))
                    if (Config.affliction == "RC_WallHellfire")
                        Hediff_WallWound.Apply(pawn, launcher as Pawn, equipmentDef, Config.affliction, Config.effectTicks, Config.effectDamage);
                    else Hediff_AbyssWeaponAffliction.Apply(pawn, launcher, equipmentDef, Config.affliction, Config.effectTicks, Config.effectDamage);
                if (Kind == "Lionfish")
                {
                    AbyssLionfishLatch.Attach(pawn, launcher, equipmentDef, equipmentQuality);
                    if (stealthStrike) AbyssLionfishLatch.Attach(pawn, launcher, equipmentDef, equipmentQuality);
                }
            }
            if (Kind == "Fugu") BeginReturn();
            else if (Kind == "Crusher") Bounce(point, point + direction * StepSpeed, false);
            else if (hitIds.Count >= Math.Max(1, Config.maxHits)) Destroy();
        }

        // 爆破桶潜伏打击（原灾 Wiki）：撞墙反弹两次并在每次反弹喷出火焰破片，第三次撞击或射程尽头再全量爆散
        private void BounceBarrel(Vector3 from, Vector3 next)
        {
            bounceCount++;
            IntVec3 xStep = new Vector3(next.x, 0, from.z).ToIntVec3();
            IntVec3 zStep = new Vector3(from.x, 0, next.z).ToIntVec3();
            bool blockedX = !AbyssWeaponCombat.Open(Map, xStep), blockedZ = !AbyssWeaponCombat.Open(Map, zStep);
            if (blockedX || !blockedZ) direction.x = -direction.x;
            if (blockedZ) direction.z = -direction.z;
            distanceLeft = Mathf.Max(distanceLeft, 7f);
            if (!string.IsNullOrEmpty(Config.shatterProjectile))
            {
                for (int i = 0; i < 6; i++)
                    Release(Config.shatterProjectile, Quaternion.AngleAxis(i * 60f, Vector3.up) * direction, null, 5.5f);
                FleckMaker.ThrowMicroSparks(point, Map);
            }
        }

        private void BurstBarrel()
        {
            if (!released && !string.IsNullOrEmpty(Config.shatterProjectile))
            {
                released = true;
                int count = stealthStrike ? 12 : Math.Min(12, Config.shatterCount);
                for (int i = 0; i < count; i++)
                    Release(Config.shatterProjectile, Quaternion.AngleAxis(i * 360f / Math.Max(1, count), Vector3.up) * direction, null, stealthStrike ? 7.5f : 6f);
                FleckMaker.ThrowMicroSparks(point, Map);
            }
            Destroy();
        }

        private void BeginReturn()
        {
            if (returning) return;
            returning = true;
            if (released) return;
            released = true;
            for (int i = 0; i < 6; ++i)
            {
                Vector3 aim = Quaternion.AngleAxis(i * 60f, Vector3.up) * direction;
                Release("RC_FuguSpike", aim, AbyssWeaponCombat.Nearest(Map, point, launcher, 7f, intendedTarget.Thing), 13f);
            }
        }

        private void Bounce(Vector3 from, Vector3 next, bool wall)
        {
            if (bounceCount >= 3) { Shatter(); return; }
            bounceCount++;
            damageScale *= .8f;
            if (wall)
            {
                IntVec3 xStep = new Vector3(next.x, 0, from.z).ToIntVec3();
                IntVec3 zStep = new Vector3(from.x, 0, next.z).ToIntVec3();
                bool blockedX = !AbyssWeaponCombat.Open(Map, xStep), blockedZ = !AbyssWeaponCombat.Open(Map, zStep);
                if (blockedX || !blockedZ) direction.x = -direction.x;
                if (blockedZ) direction.z = -direction.z;
                Release("RC_DepthCrusherWater", direction,
                    AbyssWeaponCombat.Nearest(Map, point, launcher, 8f, intendedTarget.Thing), 15f);
            }
            else direction = Quaternion.AngleAxis(bounceCount % 2 == 0 ? -62f : 62f, Vector3.up) * -direction;
            distanceLeft = Mathf.Min(10f, Mathf.Max(5f, distanceLeft));
        }

        private void Shatter()
        {
            for (int i = -1; i <= 1; ++i)
                Release("RC_DepthCrusherWater", Quaternion.AngleAxis(i * 65f, Vector3.up) * direction,
                    AbyssWeaponCombat.Nearest(Map, point, launcher, 8f, intendedTarget.Thing), 15f);
            FleckMaker.ThrowDustPuff(ExactPosition, Map, .45f);
            Destroy();
        }

        private void Release(string name, Vector3 heading, Thing victim, float range)
            => AbyssWeaponCombat.Launch(name, Map, point, heading, launcher, equipmentDef, equipmentQuality, victim, range, damageScale);

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (blockedByShield) { base.Impact(null, true); return; }
            obstructed = hitThing is Building;
        }
        protected override void ImpactSomething() { }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            Vector3 at = ExactPosition;
            // The painted fish, water jet and spine face east in their source images.
            float angle = (Kind == "Crusher" || Kind == "Barrel") ? age * 18f : direction.AngleFlat() - 90f;
            if (Kind == "Fugu" && launcher?.Spawned == true)
                GenDraw.DrawLineBetween(launcher.DrawPos, at, SimpleColor.White);
            Vector2 size = def.graphicData.drawSize;
            if (Kind == "Ring")
            {
                ringMaterial ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.46f, .76f, .8f, .82f));
                float radius = .56f + Mathf.Sin(age * .2f) * .06f;
                Vector3 previous = at + new Vector3(radius, 0, 0);
                for (int i = 1; i <= 12; ++i)
                {
                    float phase = i * Mathf.PI / 6f;
                    Vector3 end = at + new Vector3(Mathf.Cos(phase) * radius, 0, Mathf.Sin(phase) * radius);
                    SlimeDrawing.DrawStrip(previous, end, .045f, ringMaterial);
                    previous = end;
                }
                return;
            }
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.AngleAxis(angle, Vector3.up),
                new Vector3(size.x, 1, size.y)), Graphic.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref point, "abyssWeaponPoint"); Scribe_Values.Look(ref direction, "abyssWeaponDirection");
            Scribe_Values.Look(ref launchPoint, "abyssWeaponStart"); Scribe_Values.Look(ref outwardEnd, "abyssWeaponEnd");
            Scribe_References.Look(ref target, "abyssWeaponTarget"); Scribe_Values.Look(ref initialized, "abyssWeaponInitialized");
            Scribe_Values.Look(ref age, "abyssWeaponAge"); Scribe_Values.Look(ref travelledTicks, "abyssWeaponTravelledTicks");
            Scribe_Values.Look(ref bounceCount, "abyssWeaponBounces"); Scribe_Values.Look(ref returning, "abyssWeaponReturning");
            Scribe_Values.Look(ref released, "abyssWeaponReleased"); Scribe_Values.Look(ref distanceLeft, "abyssWeaponRangeLeft");
            Scribe_Values.Look(ref stealthStrike, "abyssWeaponStealthStrike");
            Scribe_Values.Look(ref damageScale, "abyssWeaponDamageScale", 1f);
            Scribe_Collections.Look(ref hitIds, "abyssWeaponHitIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIds ??= new List<int>();
        }
    }

    // One refreshable status per type; no new stack or injury is created until a pulse.
    public sealed class Hediff_AbyssWeaponAffliction : Hediff
    {
        private Thing source;
        private ThingDef weapon;
        private int expires, nextPulse;
        private float damage;
        public int Expires => expires;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame > expires;
        internal static void Apply(Pawn victim, Thing owner, ThingDef equipment, string name, int ticks, float amount)
        {
            if (victim?.health == null || victim.Dead || !victim.RaceProps.IsFlesh) return;
            var d = DefDatabase<HediffDef>.GetNamed(name);
            var h = victim.health.hediffSet.GetFirstHediffOfDef(d) as Hediff_AbyssWeaponAffliction;
            if (h == null)
            {
                h = (Hediff_AbyssWeaponAffliction)HediffMaker.MakeHediff(d, victim);
                h.nextPulse = Find.TickManager.TicksGame + 60;
                victim.health.AddHediff(h);
            }
            h.source = owner; h.weapon = equipment; h.damage = amount;
            h.expires = Find.TickManager.TicksGame + ticks;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (pawn.Dead || now < nextPulse || now > expires) return;
            nextPulse = now + 60;
            DamageDef type = DefDatabase<DamageDef>.GetNamed(def.defName == "RC_AbyssWeaponRiptide" ? "RC_AbyssPressureDamage" : "RC_AbyssVenomDamage");
            var pulse = new DamageInfo(type, damage, 0, -1, source, weapon: weapon);
            pulse.SetWeaponHediff(def);
            pawn.TakeDamage(pulse);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "abyssAfflictionSource"); Scribe_Defs.Look(ref weapon, "abyssAfflictionWeapon");
            Scribe_Values.Look(ref expires, "abyssAfflictionExpires"); Scribe_Values.Look(ref nextPulse, "abyssAfflictionNextPulse");
            Scribe_Values.Look(ref damage, "abyssAfflictionDamage");
        }
    }

    public sealed class AbyssLionfishLatch : Thing
    {
        private Pawn victim;
        private Thing source;
        private ThingDef weapon;
        private int expires, nextBite, visualIndex;
        public Pawn Victim => victim;
        internal static void Attach(Pawn target, Thing owner, ThingDef equipment, QualityCategory quality)
        {
            if (target?.Spawned != true || target.Dead) return;
            ThingDef d = DefDatabase<ThingDef>.GetNamed("RC_LionfishLatch");
            var existing = target.Map.listerThings.ThingsOfDef(d).OfType<AbyssLionfishLatch>()
                .Where(x => x.victim == target).OrderBy(x => x.expires).ToList();
            while (existing.Count >= 3) { existing[0].Destroy(); existing.RemoveAt(0); }
            var latch = (AbyssLionfishLatch)ThingMaker.MakeThing(d);
            latch.victim = target; latch.source = owner; latch.weapon = equipment;
            latch.expires = Find.TickManager.TicksGame + 240; latch.nextBite = Find.TickManager.TicksGame + 60;
            latch.visualIndex = existing.Count;
            GenSpawn.Spawn(latch, target.Position, target.Map);
        }
        protected override void Tick()
        {
            int now = Find.TickManager.TicksGame;
            if (victim?.Spawned != true || victim.Map != Map || victim.Dead || now > expires)
            {
                if (Spawned && !Position.Fogged(Map)) FleckMaker.ThrowDustPuff(DrawPos, Map, .3f);
                Destroy(); return;
            }
            if (Position != victim.Position) Position = victim.Position;
            if (now < nextBite) return;
            nextBite = now + 60;
            var pulse = new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_AbyssVenomDamage"), 1.5f, 0, -1, source, weapon: weapon);
            pulse.SetWeaponHediff(DefDatabase<HediffDef>.GetNamed("RC_AbyssWeaponVenom"));
            victim.TakeDamage(pulse);
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (victim?.Spawned != true || Position.Fogged(Map)) return;
            Vector3 at = victim.DrawPos + new Vector3((visualIndex - 1) * .19f, .02f, -.12f + visualIndex * .09f);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.AngleAxis(visualIndex * 65f, Vector3.up),
                new Vector3(.46f, 1f, .46f)), Graphic.MatSingle, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref victim, "abyssLionfishVictim"); Scribe_References.Look(ref source, "abyssLionfishSource");
            Scribe_Defs.Look(ref weapon, "abyssLionfishWeapon"); Scribe_Values.Look(ref expires, "abyssLionfishExpires");
            Scribe_Values.Look(ref nextBite, "abyssLionfishNextBite"); Scribe_Values.Look(ref visualIndex, "abyssLionfishVisualIndex");
        }
    }
}
