using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using RimCalamity.Framework.Summoning;

namespace RimCalamity
{
    public sealed class SummonShotSettings : DefModExtension
    {
        public string effect;
        public float damage = 8f, armorPenetration = .08f, range = 16f;
        public int maxHits = 1, debuffTicks = 240;
        public float damagePerSecond = 1f, homingDegreesPerTick;
        public float width = .12f, length = .26f;
    }
    public static class SummonCombat
    {
        public static bool IsSentrySource(Thing source) => source is Sentry || source is CoralShot ||
            source is SummonProjectile { FromSentry: true } || source is NuclearToadGlob { FromSentry: true };
        public static bool CanHit(Pawn owner, Thing source, Thing target) => source switch
        {
            CoralShot coral => SummonerControl.CanResolveShot(owner, target, coral.AuthorizedTarget),
            SummonProjectile shot => SummonerControl.CanResolveShot(owner, target, shot.AuthorizedTarget),
            NuclearToadGlob { FromSentry: true } glob => SummonerControl.CanResolveShot(owner, target, glob.AuthorizedTarget),
            Sentry => SummonerControl.CanEngageSentry(owner, target),
            _ => SummonerControl.CanEngage(owner, target)
        };
        public static float ContactHit(Pawn owner, Thing source, ThingDef weapon, Thing target,
            DamageDef damageDef, float baseDamage, float armorPenetration, SummonShotSettings effect = null)
        {
            if (source is not ISummonedSource summoned || summoned.Owner != owner || source.Map != owner?.Map) return 0f;
            // Contact summons deliberately apply damage without a native melee Verb.
            // Verb_MeleeAttack.TryCastShot applies StaggerFor(95) after damage; calling
            // TakeDamage directly neither adds that slow nor clears an existing one.
            // Do not reset a victim's stagger: it may belong to a colonist or another mod.
            return Hit(owner, source, weapon, target, damageDef, baseDamage, armorPenetration, effect);
        }
        public static float Hit(Pawn owner, Thing source, ThingDef weapon, Thing target,
            DamageDef damageDef, float baseDamage, float armorPenetration, SummonShotSettings effect = null)
        {
            if (!CanHit(owner, source, target)) return 0f;
            Map map = target.Map; IntVec3 cell = target.Position;
            float amount = (baseDamage + (SummonerWhipWorld.Instance?.TagDamage(owner, target) ?? 0f)) * SummonerStatusUtility.WeaponDamageFactor(owner);
            float dealt = SummonerAccessoryUtility.DealDamage(target,
                new DamageInfo(damageDef ?? DamageDefOf.Blunt, amount, armorPenetration, -1f, owner, weapon: weapon));
            if (dealt <= 0) return dealt;
            SummonerAccessoryUtility.NotifyMinionHit(owner, target, source, weapon, dealt);
            SummonerWhipWorld.Instance?.TriggerMeteor(owner, target, baseDamage, dealt, map, cell);
            if (effect != null && SummonerWhipWorld.Identity(target) is Pawn p && !p.Dead && p.RaceProps.IsFlesh && !string.IsNullOrEmpty(effect.effect))
                Hediff_SummonAffliction.Apply(p, owner, weapon, effect.effect, effect.debuffTicks, effect.damagePerSecond);
            return dealt;
        }
        public static Thing Pick(Pawn owner, Vector3 origin, float range, Thing current = null, bool sentry = false)
        {
            if (!SummonerUtility.CanCommand(owner) || !sentry && SummonerControl.GetMode(owner) == SummonControlMode.Passive) return null;
            bool Valid(Thing t) => (sentry ? SummonerControl.CanEngageSentry(owner, t) : SummonerUtility.ValidEnemy(owner, t)) &&
                (t.DrawPos - origin).Yto0().sqrMagnitude <= range * range &&
                GenSight.LineOfSight(origin.ToIntVec3(), t.Position, owner.Map, true);
            Thing ordered = SummonerControl.OrderedTarget(owner, sentry);
            if (Valid(ordered)) return ordered;
            var bond = SummonerUtility.World?.BondFor(owner);
            if (bond != null && Find.TickManager.TicksGame < bond.priorityUntil && Valid(bond.priorityTarget)) return bond.priorityTarget;
            if (Valid(current)) return current;
            Thing nearest = null; float best = float.MaxValue;
            foreach (Thing candidate in GenRadial.RadialDistinctThingsAround(origin.ToIntVec3(), owner.Map, range, true))
            {
                if (!(sentry ? SummonerControl.CanAutoTargetSentry(owner, candidate) : SummonerControl.CanAutoTarget(owner, candidate)) || !Valid(candidate)) continue;
                float distance = (candidate.DrawPos - origin).Yto0().sqrMagnitude;
                if (distance < best) { nearest = candidate; best = distance; }
            }
            return nearest;
        }
        public static void Face(Thing actor, Vector3 point)
        {
            Vector3 d = (point - actor.Position.ToVector3Shifted()).Yto0();
            if (d.sqrMagnitude > .01f) actor.Rotation = Math.Abs(d.x) > Math.Abs(d.z) ?
                (d.x > 0 ? Rot4.East : Rot4.West) : (d.z > 0 ? Rot4.North : Rot4.South);
        }
    }

    // Native projectile flight and shield interception; the swept hit pass supplies
    // friend filtering, penetration and per-boss identity deduplication.
    [StaticConstructorOnStartup]
    public sealed class SummonProjectile : AstralShieldBullet, ISummonedSource
    {
        private Pawn owner;
        private Thing source;
        private Thing target;
        private ThingDef weapon;
        private float damage;
        private bool fromSentry;
        public bool FromSentry => fromSentry || source is Sentry;
        public Thing AuthorizedTarget => target;
        private List<int> hitIds = new();
        private int age;
        private SummonShotSettings Props => def.GetModExtension<SummonShotSettings>();
        public Pawn Owner => owner;
        public ThingDef WeaponDef => weapon;
        public int HitCount => hitIds.Count;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public static SummonProjectile Fire(Thing caster, Pawn owner, ThingDef weapon, ThingDef projectile, Thing target)
        {
            if (caster?.Spawned != true || owner?.Spawned != true || target?.Spawned != true || caster.Map != owner.Map ||
                !SummonCombat.CanHit(owner, caster, target)) return null;
            var shot = (SummonProjectile)ThingMaker.MakeThing(projectile);
            shot.owner = owner; shot.source = caster; shot.weapon = weapon; shot.target = target; shot.fromSentry = caster is Sentry;
            shot.damage = shot.Props.damage * SummonerUtility.DamageFactor(owner);
            GenSpawn.Spawn(shot, caster.Position, caster.Map);
            Vector3 start = caster.Position.ToVector3Shifted().Yto0();
            Vector3 direction = (target.DrawPos.Yto0() - start).normalized;
            shot.StartSegment(start, direction, shot.Props.range, true);
            return shot;
        }
        private void StartSegment(Vector3 start, Vector3 direction, float range, bool launch)
        {
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            if (direction.x > .001f) range = Math.Min(range, (Map.Size.x - .2f - start.x) / direction.x);
            if (direction.x < -.001f) range = Math.Min(range, (.2f - start.x) / direction.x);
            if (direction.z > .001f) range = Math.Min(range, (Map.Size.z - .2f - start.z) / direction.z);
            if (direction.z < -.001f) range = Math.Min(range, (.2f - start.z) / direction.z);
            Vector3 end = start + direction * Math.Max(.1f, range);
            if (launch) Launch(owner, start, end.ToIntVec3(), target, ProjectileHitFlags.None, preventFriendlyFire: true, equipment: null);
            origin = start; destination = end;
            lifetime = ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(StartingTicksToImpact));
        }
        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++)
            {
                if (!SummonerUtility.CanCommand(owner) || owner.Map != Map || ++age > 360) { Destroy(); return; }
                Vector3 before = ExactPosition.Yto0();
                if (Props.homingDegreesPerTick > 0 && age % 4 == 0 && SummonCombat.CanHit(owner, this, target))
                {
                    Vector3 direction = (destination - origin).Yto0().normalized;
                    Vector3 desired = (target.DrawPos - before).Yto0().normalized;
                    direction = Vector3.RotateTowards(direction, desired, Props.homingDegreesPerTick * Mathf.Deg2Rad * 4f, 0f);
                    StartSegment(before, direction, Math.Max(.1f, Vector3.Distance(before, destination.Yto0())), false);
                }
                base.TickInterval(1);
                if (!Spawned) return;
                Vector3 after = ExactPosition.Yto0();
                int samples = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(before, after) / .18f));
                for (int j = 0; j <= samples && Spawned; j++)
                {
                    var cell = Vector3.Lerp(before, after, j / (float)samples).ToIntVec3();
                    if (!cell.InBounds(Map)) { Destroy(); return; }
                    var edifice = cell.GetEdifice(Map);
                    if (edifice != null && (edifice is Building_Door door ? !door.Open : edifice.def.Fillage == FillCategory.Full))
                    {
                        TryHit(edifice);
                        if (Spawned) Destroy();
                        return;
                    }
                    foreach (Thing victim in cell.GetThingList(Map).ToArray())
                        if (Spawned) TryHit(victim);
                }
            }
        }
        private void TryHit(Thing victim)
        {
            if (!SummonCombat.CanHit(owner, this, victim)) return;
            Thing identity = SummonerWhipWorld.Identity(victim);
            if (identity == null || hitIds.Contains(identity.thingIDNumber)) return;
            hitIds.Add(identity.thingIDNumber);
            SummonCombat.Hit(owner, this, weapon, victim, def.projectile.damageDef, damage, Props.armorPenetration, Props);
            if (hitIds.Count >= Math.Max(1, Props.maxHits)) Destroy();
        }
        protected override void ImpactSomething() { if (!Destroyed) Destroy(); }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            Vector3 at = ExactPosition;
            Vector3 d = (destination - origin).Yto0().normalized;
            float angle = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            var material = Graphic.MatSingle;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.AngleAxis(angle, Vector3.up),
                new Vector3(Props.width, 1f, Props.length)), material, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcShotOwner"); Scribe_References.Look(ref source, "rcShotSource");
            Scribe_References.Look(ref target, "rcShotTarget"); Scribe_Defs.Look(ref weapon, "rcShotWeapon");
            Scribe_Values.Look(ref damage, "rcShotDamage"); Scribe_Values.Look(ref age, "rcShotAge");
            Scribe_Values.Look(ref fromSentry, "rcShotFromSentry");
            Scribe_Collections.Look(ref hitIds, "rcShotHitIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIds ??= new();
        }
    }
    public sealed class Hediff_SummonAffliction : Hediff
    {
        private Pawn owner;
        private ThingDef weapon;
        private int expires, nextPulse;
        private float damage;
        public int Expires => expires;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame > expires;
        public static void Apply(Pawn pawn, Pawn owner, ThingDef weapon, string name, int ticks, float damage)
        {
            var d = DefDatabase<HediffDef>.GetNamed(name);
            var h = pawn.health.hediffSet.GetFirstHediffOfDef(d) as Hediff_SummonAffliction;
            if (h == null)
            {
                h = (Hediff_SummonAffliction)HediffMaker.MakeHediff(d, pawn);
                h.nextPulse = Find.TickManager.TicksGame + 60;
                pawn.health.AddHediff(h);
            }
            h.owner = owner; h.weapon = weapon; h.expires = Find.TickManager.TicksGame + ticks; h.damage = damage;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextPulse || now > expires || pawn.Dead || !pawn.Spawned) return;
            nextPulse = now + 60;
            pawn.TakeDamage(new DamageInfo(def.defName == "RC_ImpBurn" ? DamageDefOf.Burn : DamageDefOf.Rotting,
                damage * SummonerStatusUtility.WeaponDamageFactor(owner), 0f, -1f, owner, weapon: weapon));
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner, "rcAfflictionOwner"); Scribe_Defs.Look(ref weapon, "rcAfflictionWeapon");
            Scribe_Values.Look(ref expires, "rcAfflictionExpires"); Scribe_Values.Look(ref nextPulse, "rcAfflictionPulse");
            Scribe_Values.Look(ref damage, "rcAfflictionDamage");
        }
    }
}
