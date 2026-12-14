using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // All four weapons use ordinary ranged attacks. Effects are local, finite and saved.
    internal static class EventRewardCombat
    {
        internal static Pawn Flesh(Thing target) => SummonerWhipWorld.Identity(target) is Pawn p && !p.Dead && p.RaceProps.IsFlesh ? p : null;
        internal static void Radiation(Pawn victim, Thing source, ThingDef weapon)
        {
            if (victim == null || victim.GetStatValue(StatDefOf.ToxicResistance) >= 1f) return;
            Hediff_EventRewardAffliction.Apply(victim, source, weapon, "RC_ToxibowIrradiated", 480, .5f);
        }
    }

    // Bullet.Impact discards DamageResult, and its blockedByShield flag only describes
    // projectile interceptors. Retain the native hit/log/notification path here so the
    // new afflictions can require real damage after apparel shields and armor as well.
    public abstract class EventRewardOnHitBullet : AstralShieldBullet
    {
        protected float ApplyImpact(Thing hitThing, bool blockedByShield)
        {
            if (hitThing == null || blockedByShield) { base.Impact(null, blockedByShield); return 0f; }
            Map map = Map; IntVec3 cell = Position;
            GenClamor.DoClamor(this, 12f, ClamorDefOf.Impact);
            def.projectile.landedEffecter?.Spawn(cell, map).Cleanup();
            var log = new BattleLogEntry_RangedImpact(launcher, hitThing, intendedTarget.Thing, equipmentDef, def, targetCoverDef);
            Find.BattleLog.Add(log);
            var impact = new BulletImpactData { bullet = this, hitThing = hitThing, impactPosition = cell };
            hitThing.Notify_BulletImpactNearby(impact);
            for (int i = 0; i < 9; i++)
            {
                IntVec3 near = cell + GenRadial.RadialPattern[i];
                if (!near.InBounds(map)) continue;
                foreach (Thing thing in near.GetThingList(map).ToArray()) if (thing != hitThing) thing.Notify_BulletImpactNearby(impact);
            }
            var damage = new DamageInfo(DamageDef, DamageAmount, ArmorPenetration, ExactRotation.eulerAngles.y, launcher,
                weapon: equipmentDef, intendedTarget: intendedTarget.Thing, instigatorGuilty: launcher is not Pawn pawn || !pawn.Drafted);
            damage.SetWeaponQuality(equipmentQuality);
            var result = hitThing.TakeDamage(damage); result.AssociateWithLog(log);
            (hitThing as Pawn)?.stances?.stagger.Notify_BulletImpact(this);
            float dealt = result.totalDamageDealt;
            if (ExtraDamages != null && !hitThing.Destroyed)
                foreach (ExtraDamage extra in ExtraDamages)
                {
                    if (!Rand.Chance(extra.chance)) continue;
                    var additional = new DamageInfo(extra.def, extra.amount, extra.AdjustedArmorPenetration(), ExactRotation.eulerAngles.y, launcher,
                        weapon: equipmentDef, intendedTarget: intendedTarget.Thing);
                    var extraResult = hitThing.TakeDamage(additional); extraResult.AssociateWithLog(log); dealt += extraResult.totalDamageDealt;
                }
            Destroy(); return dealt;
        }
    }

    public sealed class ToxibowArrow : EventRewardOnHitBullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map; IntVec3 cell = Position; Thing who = launcher; ThingDef weapon = equipmentDef;
            Thing intended = intendedTarget.Thing;
            float directDamage = ApplyImpact(hitThing, blockedByShield);
            if (blockedByShield || map == null || !cell.InBounds(map)) return;
            if (directDamage > 0) EventRewardCombat.Radiation(EventRewardCombat.Flesh(hitThing), who, weapon);
            var seen = new HashSet<int>();
            // A tiny poison splash, not a structural explosion or a whole-map search.
            foreach (Thing target in GenRadial.RadialDistinctThingsAround(cell, map, 1.2f, true).ToArray())
            {
                if (target is not Pawn && target is not DesertWormHitbox) continue;
                if (!AbyssWeaponCombat.Target(target, who, map, intended) || !GenSight.LineOfSight(cell, target.Position, map, true)) continue;
                Thing identity = SummonerWhipWorld.Identity(target);
                if (identity == null || !seen.Add(identity.thingIDNumber)) continue;
                var damage = new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_BeaconRadiationDamage"), 6f, .08f, -1, who, weapon: weapon, intendedTarget: intended);
                damage.SetWeaponQuality(equipmentQuality);
                if (target.TakeDamage(damage).totalDamageDealt > 0)
                    EventRewardCombat.Radiation(EventRewardCombat.Flesh(target), who, weapon);
            }
            FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), map, .6f);
            FleckMaker.ThrowMicroSparks(cell.ToVector3Shifted(), map);
        }
    }

    public sealed class ParasiticLeechProjectile : EventRewardOnHitBullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Thing who = launcher; ThingDef weapon = equipmentDef;
            float dealt = ApplyImpact(hitThing, blockedByShield);
            if (!blockedByShield && dealt > 0) ParasiticLeechLatch.Attach(EventRewardCombat.Flesh(hitThing), who, weapon);
        }
    }

    // One entity per affected pawn, with at most three independently expiring leeches.
    // The entity is also the visible attached sprite; it is not an extra combat pawn.
    public sealed class ParasiticLeechLatch : Thing
    {
        public const int MapLimit = 64;
        private Pawn victim;
        private Thing source;
        private ThingDef weapon;
        private List<int> expiries = new();
        private int nextPulse;
        public Pawn Victim => victim;
        public int StackCount => expiries.Count;
        public int NextPulse => nextPulse;
        public int LatestExpiry => expiries.Count == 0 ? 0 : expiries.Max();
        public static ParasiticLeechLatch Attach(Pawn target, Thing owner, ThingDef equipment)
        {
            if (target?.Spawned != true || target.Dead || !target.RaceProps.IsFlesh || target.GetStatValue(StatDefOf.ToxicResistance) >= 1f) return null;
            ThingDef d = DefDatabase<ThingDef>.GetNamed("RC_ParasiticLeechLatch");
            var all = target.Map.listerThings.ThingsOfDef(d);
            ParasiticLeechLatch result = null;
            for (int i = 0; i < all.Count; i++)
                if (all[i] is ParasiticLeechLatch old && old.victim == target) { result = old; break; }
            int now = Find.TickManager.TicksGame;
            if (result == null)
            {
                if (all.Count >= MapLimit) all.OfType<ParasiticLeechLatch>().OrderBy(x => x.LatestExpiry).First().Destroy();
                result = (ParasiticLeechLatch)ThingMaker.MakeThing(d);
                result.victim = target; result.nextPulse = now + 60;
                GenSpawn.Spawn(result, target.Position, target.Map);
            }
            result.source = owner; result.weapon = equipment;
            result.expiries.RemoveAll(t => t < now);
            if (result.expiries.Count >= 3) result.expiries.RemoveAt(0);
            result.expiries.Add(now + 180);
            return result;
        }
        protected override void Tick()
        {
            int now = Find.TickManager.TicksGame;
            if (victim?.Spawned != true || victim.Dead || victim.Map != Map) { Destroy(); return; }
            if (Position != victim.Position) Position = victim.Position;
            if (now % 15 != 0) return;
            expiries.RemoveAll(t => t < now);
            if (expiries.Count == 0) { Destroy(); return; }
            if (now < nextPulse) return;
            nextPulse = now + 60;
            float amount = expiries.Count * (1f - Mathf.Clamp01(victim.GetStatValue(StatDefOf.ToxicResistance)));
            if (amount > 0) victim.TakeDamage(new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_BeaconRadiationDamage"), amount, 0, -1, source, weapon: weapon));
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (victim?.Spawned != true || Position.Fogged(Map)) return;
            for (int i = 0; i < expiries.Count; i++)
            {
                Vector3 at = victim.DrawPos + new Vector3((i - 1) * .18f, .035f, -.16f + i * .11f);
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.AngleAxis(35 + i * 75, Vector3.up), new Vector3(.16f, 1f, .40f)), Graphic.MatSingle, 0);
            }
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref victim, "rcLeechVictim"); Scribe_References.Look(ref source, "rcLeechSource");
            Scribe_Defs.Look(ref weapon, "rcLeechWeapon"); Scribe_Collections.Look(ref expiries, "rcLeechExpiries", LookMode.Value);
            Scribe_Values.Look(ref nextPulse, "rcLeechNextPulse");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) expiries ??= new();
        }
    }

    public sealed class Hediff_EventRewardAffliction : Hediff
    {
        private Thing source;
        private ThingDef weapon;
        private int expires, nextPulse;
        private float amount;
        public int Expires => expires;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame > expires;
        public static void Apply(Pawn target, Thing owner, ThingDef equipment, string name, int ticks, float damage)
        {
            if (target?.health == null || target.Dead || !target.RaceProps.IsFlesh) return;
            var d = DefDatabase<HediffDef>.GetNamed(name);
            var effect = target.health.hediffSet.GetFirstHediffOfDef(d) as Hediff_EventRewardAffliction;
            if (effect == null)
            {
                effect = (Hediff_EventRewardAffliction)HediffMaker.MakeHediff(d, target);
                effect.nextPulse = Find.TickManager.TicksGame + 60;
                target.health.AddHediff(effect);
            }
            effect.source = owner; effect.weapon = equipment; effect.amount = damage;
            effect.expires = Find.TickManager.TicksGame + ticks;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (pawn.Dead || now < nextPulse || now > expires) return;
            nextPulse = now + 60;
            bool radiation = def.defName == "RC_ToxibowIrradiated";
            float value = amount * (radiation ? 1f - Mathf.Clamp01(pawn.GetStatValue(StatDefOf.ToxicResistance)) : 1f);
            if (value <= 0) return;
            var damage = new DamageInfo(DefDatabase<DamageDef>.GetNamed(radiation ? "RC_BeaconRadiationDamage" : "RC_HarpoonBleedDamage"), value, 0, -1, source, weapon: weapon);
            damage.SetWeaponHediff(def); pawn.TakeDamage(damage);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "rcRewardSource"); Scribe_Defs.Look(ref weapon, "rcRewardWeapon");
            Scribe_Values.Look(ref expires, "rcRewardExpires"); Scribe_Values.Look(ref nextPulse, "rcRewardPulse"); Scribe_Values.Look(ref amount, "rcRewardAmount");
        }
    }

    public sealed class Verb_Harpoon : Verb_Shoot
    {
        protected override bool TryCastShot()
        {
            if (caster?.Spawned != true) return false;
            foreach (Thing t in caster.Map.listerThings.ThingsOfDef(verbProps.defaultProjectile))
                if (t is HarpoonProjectile p && p.Source == caster) return false;
            return base.TryCastShot();
        }
    }

    public sealed class HarpoonProjectile : AstralShieldBullet
    {
        private Vector3 point, nextPoint, heading;
        private bool initialized, advancing, returning;
        private int age;
        private float remaining;
        private List<int> hitIds = new();
        public Thing Source => launcher;
        public bool Returning => returning;
        public int HitCount => hitIds.Count;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override Vector3 ExactPosition => initialized ? (advancing && ticksToImpact == 1 ? nextPoint : point) + Vector3.up * def.Altitude : base.ExactPosition;
        public override Quaternion ExactRotation => Quaternion.LookRotation(heading.sqrMagnitude < .001f ? Vector3.forward : heading);
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, ProjectileHitFlags.None, true, equipment, targetCoverDef);
            point = this.origin.Yto0(); heading = (destination - point).Yto0().normalized;
            if (heading.sqrMagnitude < .001f) heading = Vector3.forward;
            remaining = 23f; initialized = true;
        }
        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++) Step();
        }
        private void Step()
        {
            if (!initialized || launcher?.Spawned != true || launcher.Map != Map || launcher is Pawn { Dead: true } || ++age > 240) { Destroy(); return; }
            if (launcher is Pawn user && user.equipment?.Primary?.def != equipmentDef) returning = true;
            if (returning)
            {
                Vector3 back = launcher.DrawPos.Yto0() - point;
                if (back.sqrMagnitude < .36f) { Destroy(); return; }
                heading = back.normalized;
                // Recovery does not damage or collide with walls, and cannot leave a stuck chain.
                point += heading * Mathf.Min(.65f, back.magnitude); Position = point.ToIntVec3(); return;
            }
            nextPoint = point + heading * .5f;
            IntVec3 nextCell = nextPoint.ToIntVec3();
            if (!AbyssWeaponCombat.Open(Map, nextCell)) { returning = true; return; }
            IntVec3 oldCell = point.ToIntVec3();
            if (nextCell.x != oldCell.x && nextCell.z != oldCell.z &&
                !AbyssWeaponCombat.Open(Map, new IntVec3(nextCell.x, 0, oldCell.z)) &&
                !AbyssWeaponCombat.Open(Map, new IntVec3(oldCell.x, 0, nextCell.z))) { returning = true; return; }
            ticksToImpact = 2; advancing = true;
            try { base.TickInterval(1); } finally { advancing = false; }
            if (!Spawned) return;
            Vector3 from = point; point = nextPoint;
            foreach (Thing target in GenRadial.RadialDistinctThingsAround(Position, Map, 1.1f, true).ToArray())
            {
                if (!AbyssWeaponCombat.Target(target, launcher, Map, intendedTarget.Thing) || !GenSight.LineOfSight(Position, target.Position, Map, true)) continue;
                Thing identity = SummonerWhipWorld.Identity(target);
                if (identity == null || hitIds.Contains(identity.thingIDNumber)) continue;
                Vector3 segment = point - from, offset = target.DrawPos.Yto0() - from;
                float fraction = Mathf.Clamp01(Vector3.Dot(offset, segment) / Mathf.Max(.0001f, segment.sqrMagnitude));
                if ((offset - segment * fraction).sqrMagnitude > .36f) continue;
                hitIds.Add(identity.thingIDNumber);
                var damage = new DamageInfo(DamageDef, DamageAmount, ArmorPenetration, heading.AngleFlat(), launcher, weapon: equipmentDef, intendedTarget: intendedTarget.Thing);
                damage.SetWeaponQuality(equipmentQuality); float dealt = target.TakeDamage(damage).totalDamageDealt;
                Pawn flesh = EventRewardCombat.Flesh(identity);
                if (flesh != null && dealt > 0) Hediff_EventRewardAffliction.Apply(flesh, launcher, equipmentDef, "RC_HarpoonBleeding", 480, .5f);
                if (hitIds.Count >= 3) { returning = true; break; }
            }
            remaining -= .5f;
            if (remaining <= 0) returning = true;
        }
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (blockedByShield) base.Impact(null, true);
            else if (hitThing is Building) returning = true;
        }
        protected override void ImpactSomething() { }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            if (launcher?.Spawned == true) GenDraw.DrawLineBetween(launcher.DrawPos, ExactPosition, SimpleColor.White);
            // Native steel-arrow silhouette faces north; chain returns to the actual wielder.
            Graphic.Draw(ExactPosition, Rot4.North, this, heading.AngleFlat());
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref point, "rcHarpoonPoint"); Scribe_Values.Look(ref heading, "rcHarpoonHeading");
            Scribe_Values.Look(ref initialized, "rcHarpoonInitialized"); Scribe_Values.Look(ref returning, "rcHarpoonReturning");
            Scribe_Values.Look(ref age, "rcHarpoonAge"); Scribe_Values.Look(ref remaining, "rcHarpoonRemaining");
            Scribe_Collections.Look(ref hitIds, "rcHarpoonHits", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIds ??= new();
        }
    }

    public sealed class Thing_SpikyBalls : ThingWithComps
    {
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
        {
            foreach (var option in base.GetFloatMenuOptions(selPawn)) yield return option;
            if (stackCount < 2 || selPawn?.equipment == null || !Spawned || selPawn.WorkTagIsDisabled(WorkTags.Violent) ||
                selPawn.WorkTagIsDisabled(WorkTags.Shooting) || !selPawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) yield break;
            if (!EquipmentUtility.CanEquip(this, selPawn, out var reason)) yield break;
            if (!selPawn.CanReserveAndReach(this, PathEndMode.Touch, Danger.Deadly) || this.IsBurning()) yield break;
            yield return new FloatMenuOption("RC_EquipSpikyBallStack".Translate(stackCount), () =>
                selPawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_EquipSpikyBallStack"), this), JobTag.Misc), MenuOptionPriority.High);
        }
    }
    public sealed class JobDriver_EquipSpikyBallStack : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A); this.FailOnBurningImmobile(TargetIndex.A);
            this.FailOn(() => pawn.WorkTagIsDisabled(WorkTags.Violent) || pawn.WorkTagIsDisabled(WorkTags.Shooting) ||
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation));
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.Do(() =>
            {
                if (job.targetA.Thing is not Thing_SpikyBalls balls || !balls.Spawned || !EquipmentUtility.CanEquip(balls, pawn, out _)) return;
                pawn.equipment.MakeRoomFor(balls);
                if (pawn.equipment.Primary != null) return;
                balls.DeSpawn(); pawn.equipment.AddEquipment(balls);
            });
        }
    }
    public sealed class Verb_SpikyBall : Verb_Shoot
    {
        protected override bool TryCastShot()
        {
            ThingWithComps equipped = EquipmentSource;
            if (caster?.Spawned != true || equipped == null || equipped.Destroyed || equipped.stackCount < 1 ||
                !currentTarget.IsValid || !currentTarget.Cell.InBounds(caster.Map) || !AbyssWeaponCombat.Open(caster.Map, currentTarget.Cell)) return false;
            // Reusable like a grenade launcher: throws never debit the equipped stack.
            return base.TryCastShot();
        }
    }
    public sealed class SpikyBallProjectile : AstralShieldBullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map; IntVec3 cell = Position; Thing who = launcher; ThingDef weapon = equipmentDef;
            base.Impact(null, blockedByShield);
            if (!blockedByShield && map != null && cell.InBounds(map) && AbyssWeaponCombat.Open(map, cell)) SpikyBallField.Place(map, cell, who, weapon);
        }
    }
    // A single global contact cooldown per pawn stops piles of balls becoming a stunlock blender.
    public sealed class SpikyBallContactCache : MapComponent
    {
        private Dictionary<int, int> nextHits = new();
        private int cleanAt;
        public SpikyBallContactCache(Map map) : base(map) { }
        public bool TryHit(int id, int now)
        {
            if (now >= cleanAt)
            {
                foreach (int key in nextHits.Where(x => x.Value <= now).Select(x => x.Key).ToArray()) nextHits.Remove(key);
                cleanAt = now + 120;
            }
            if (nextHits.TryGetValue(id, out int ready) && now < ready) return false;
            nextHits[id] = now + 45; return true;
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Collections.Look(ref nextHits, "rcSpikyContactCooldowns", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) nextHits ??= new();
        }
    }
    public sealed class SpikyBallField : Thing
    {
        public const int MapLimit = 64;
        private Thing source;
        private Faction sourceFaction;
        private ThingDef weapon;
        private int expires, hitsLeft = 7;
        public int Expires => expires;
        public int HitsLeft => hitsLeft;
        public static SpikyBallField Place(Map map, IntVec3 cell, Thing owner, ThingDef equipment)
        {
            if (map == null || !cell.InBounds(map) || !AbyssWeaponCombat.Open(map, cell)) return null;
            ThingDef d = DefDatabase<ThingDef>.GetNamed("RC_SpikyBallField");
            var all = map.listerThings.ThingsOfDef(d);
            foreach (Thing old in cell.GetThingList(map).Where(x => x.def == d).ToArray()) old.Destroy();
            if (all.Count >= MapLimit) all.OfType<SpikyBallField>().OrderBy(x => x.expires).First().Destroy();
            var field = (SpikyBallField)ThingMaker.MakeThing(d);
            field.source = owner; field.sourceFaction = owner?.Faction; field.weapon = equipment;
            field.expires = Find.TickManager.TicksGame + 4800;
            return (SpikyBallField)GenSpawn.Spawn(field, cell, map);
        }
        protected override void Tick()
        {
            int now = Find.TickManager.TicksGame;
            if (now >= expires || hitsLeft <= 0) { Destroy(); return; }
            if (!this.IsHashIntervalTick(15)) return;
            foreach (Thing target in Position.GetThingList(Map).ToArray())
            {
                if (target is not Pawn pawn || pawn.Dead || pawn.Downed || sourceFaction == null || !pawn.HostileTo(sourceFaction)) continue;
                if (!Map.GetComponent<SpikyBallContactCache>().TryHit(pawn.thingIDNumber, now)) continue;
                hitsLeft--;
                pawn.TakeDamage(new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_SpikyBallDamage"), 6f, .08f, -1, source, weapon: weapon));
                FleckMaker.ThrowMicroSparks(DrawPos, Map);
                if (hitsLeft <= 0) { Destroy(); return; }
            }
        }
        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var gizmo in base.GetGizmos()) yield return gizmo;
            if (sourceFaction == Faction.OfPlayer) yield return new Command_Action
            {
                defaultLabel = "RC_ClearSpikyBall".Translate(), defaultDesc = "RC_ClearSpikyBallDesc".Translate(),
                icon = def.uiIcon, action = () => Destroy()
            };
        }
        public override string GetInspectString() => "RC_SpikyBallRemaining".Translate(hitsLeft, Mathf.Max(0, (expires - Find.TickManager.TicksGame + 59) / 60));
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "rcSpikySource"); Scribe_References.Look(ref sourceFaction, "rcSpikyFaction");
            Scribe_Defs.Look(ref weapon, "rcSpikyWeapon"); Scribe_Values.Look(ref expires, "rcSpikyExpires"); Scribe_Values.Look(ref hitsLeft, "rcSpikyHitsLeft", 7);
        }
    }
}
