using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using RimCalamity.Framework.Whips;

namespace RimCalamity
{
    public class SummonerWhipSettings : WhipSettings
    {
        public float poisonChance;
        public int poisonDurationTicks = 180;
        public float poisonDamagePerSecond = 1f;
        public bool meteorMark, explosiveMark;
        public int markDurationTicks = 300;
        public float meteorDamageFactor = 1.33f;
        public float meteorRadius = 1.8f;
        public int meteorDelayTicks = 30;
        public float tagDamage;
    }

    // The owner is part of every mark's identity. Different colonists never consume
    // one another's tags, and a consumed meteor tag is removed before spawning it.
    public sealed class SummonerWhipMark : IExposable
    {
        public Pawn owner;
        public Thing target;
        public ThingDef weapon;
        public int expires;
        public bool meteor;
        public void ExposeData()
        {
            Scribe_References.Look(ref owner, "owner"); Scribe_References.Look(ref target, "target");
            Scribe_Defs.Look(ref weapon, "weapon"); Scribe_Values.Look(ref expires, "expires");
            Scribe_Values.Look(ref meteor, "meteor");
        }
    }

    public sealed class SummonerWhipWorld : GameComponent
    {
        private List<SummonerWhipMark> marks = new();
        public SummonerWhipWorld(Game game) { }
        public static SummonerWhipWorld Instance => Current.Game?.GetComponent<SummonerWhipWorld>();
        public static Thing Identity(Thing target) => target is DesertWormHitbox part ? part.LiveOwner : target;
        private static bool Valid(SummonerWhipMark m) => m.owner?.Spawned == true && !m.owner.Dead &&
            m.target?.Spawned == true && !m.target.Destroyed && m.target.Map == m.owner.Map &&
            m.target is not Pawn { Dead: true } && Find.TickManager.TicksGame < m.expires;
        public void Mark(Pawn owner, Thing target, ThingDef weapon, bool meteor)
        {
            target = Identity(target);
            var settings = weapon?.GetModExtension<SummonerWhipSettings>();
            if (settings == null || owner?.Spawned != true || target?.Spawned != true || target.Map != owner.Map) return;
            marks.RemoveAll(m => m.owner == owner && m.target == target);
            marks.Add(new SummonerWhipMark { owner = owner, target = target, weapon = weapon,
                meteor = meteor, expires = Find.TickManager.TicksGame + settings.markDurationTicks });
        }
        public float TagDamage(Pawn owner, Thing target)
        {
            target = Identity(target);
            var m = marks.FirstOrDefault(m => m.owner == owner && m.target == target && Valid(m));
            return m?.weapon?.GetModExtension<SummonerWhipSettings>()?.tagDamage ?? 0f;
        }
        public bool TriggerMeteor(Pawn owner, Thing target, float baseDamage, float actualDamage, Map hitMap = null, IntVec3? hitCell = null)
        {
            if (!(actualDamage > 0) || !SummonerUtility.CanCommand(owner)) return false;
            target = Identity(target);
            var mark = marks.FirstOrDefault(m => m.owner == owner && m.target == target && m.meteor &&
                Find.TickManager.TicksGame < m.expires);
            Map impactMap = hitMap ?? target?.Map;
            IntVec3 impactCell = hitCell ?? target?.Position ?? IntVec3.Invalid;
            if (mark == null || target == null || impactMap != owner.Map || !impactCell.InBounds(impactMap)) return false;
            // The flat tag remains for the rest of its duration. Only the meteor is consumed.
            mark.meteor = false;
            var settings = mark.weapon.GetModExtension<SummonerWhipSettings>();
            if (settings.explosiveMark)
            {
                var hit = new HashSet<int>();
                foreach (Thing victim in GenRadial.RadialDistinctThingsAround(impactCell, impactMap, settings.meteorRadius, true).ToArray())
                {
                    Thing identity = Identity(victim);
                    if (!SummonerControl.CanResolveShot(owner, victim, target) || identity == null || !hit.Add(identity.thingIDNumber) ||
                        !GenSight.LineOfSight(impactCell, victim.Position, impactMap, true)) continue;
                    victim.TakeDamage(new DamageInfo(DamageDefOf.Burn,
                        baseDamage * settings.meteorDamageFactor * SummonerStatusUtility.WeaponDamageFactor(owner),
                        .12f, -1f, owner, weapon: mark.weapon));
                }
                FleckMaker.ThrowMicroSparks(impactCell.ToVector3Shifted(), impactMap);
                FleckMaker.ThrowDustPuff(impactCell.ToVector3Shifted(), impactMap, 1.2f);
                return true;
            }
            var meteor = (SummonerMeteor)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_StarcrashMeteor"));
            meteor.Initialize(owner, mark.weapon, impactCell, baseDamage * settings.meteorDamageFactor,
                settings.meteorRadius, settings.meteorDelayTicks, target);
            GenSpawn.Spawn(meteor, impactCell, impactMap);
            return true;
        }
        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % 120 == 0) marks.RemoveAll(m => !Valid(m));
        }
        public override void ExposeData()
        {
            Scribe_Collections.Look(ref marks, "rcSummonerWhipMarks", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) marks ??= new();
        }
    }

    public class SummonerWhipSwing : WhipSwing
    {
        private bool firstEffectiveHit;
        protected override Thing Identity(Thing target) => SummonerWhipWorld.Identity(target);
        protected override bool AdditionalTargetAllowed(Thing target) => Identity(target) is not DesertWorm { Untargetable: true };
        protected override bool IsAttackableType(Thing target) => base.IsAttackableType(target) || target is DesertWormHitbox;
        protected override void OnPrimaryHit(Thing target) => SummonerUtility.SetPriorityTarget(Owner, target);
        protected override void OnHit(Thing target, float actualDamage)
        {
            if (!(actualDamage > 0) || Settings is not SummonerWhipSettings s) return;
            Thing identity = Identity(target);
            if (s.poisonChance > 0 && identity is Pawn pawn && !pawn.Dead && pawn.RaceProps.IsFlesh && Rand.Chance(s.poisonChance))
                Hediff_SnapthornPoison.Apply(pawn, Owner, WeaponDef, s);
            if (s.tagDamage > 0 || s.explosiveMark || s.meteorMark && !firstEffectiveHit)
                SummonerWhipWorld.Instance?.Mark(Owner, identity, WeaponDef, s.explosiveMark || s.meteorMark && !firstEffectiveHit);
            firstEffectiveHit = true;
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref firstEffectiveHit, "rcWhipFirstEffectiveHit");
        }
    }

    public sealed class Hediff_SnapthornPoison : Hediff
    {
        private Pawn source;
        private ThingDef weapon;
        private int expires, nextPulse;
        private float damage;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame > expires;
        public static void Apply(Pawn target, Pawn owner, ThingDef weapon, SummonerWhipSettings settings)
        {
            var def = DefDatabase<HediffDef>.GetNamed("RC_SnapthornPoison");
            var poison = target.health.hediffSet.GetFirstHediffOfDef(def) as Hediff_SnapthornPoison;
            if (poison == null)
            {
                poison = (Hediff_SnapthornPoison)HediffMaker.MakeHediff(def, target);
                poison.nextPulse = Find.TickManager.TicksGame + 60;
                target.health.AddHediff(poison);
            }
            poison.source = owner; poison.weapon = weapon;
            poison.expires = Find.TickManager.TicksGame + settings.poisonDurationTicks;
            poison.damage = settings.poisonDamagePerSecond;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextPulse || now > expires || pawn.Dead || !pawn.Spawned) return;
            nextPulse = now + 60;
            pawn.TakeDamage(new DamageInfo(DamageDefOf.Rotting, damage, 0f, -1f, source, weapon: weapon));
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "rcPoisonSourcePawn"); Scribe_Defs.Look(ref weapon, "rcPoisonWeaponDef");
            Scribe_Values.Look(ref expires, "rcPoisonExpires"); Scribe_Values.Look(ref nextPulse, "rcPoisonNextPulse");
            Scribe_Values.Look(ref damage, "rcPoisonDamage");
        }
    }

    [StaticConstructorOnStartup]
    public sealed class SummonerMeteor : Thing
    {
        private static readonly Material Rim = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.16f,.10f,.08f));
        private static readonly Material Rock = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.73f,.30f,.12f));
        private static readonly Material Core = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.70f,.20f));
        private Pawn owner;
        private ThingDef weapon;
        private IntVec3 impact;
        private int age, duration;
        private float damage, radius;
        private Thing authorizedTarget;
        public void Initialize(Pawn caster, ThingDef source, IntVec3 target, float amount, float area, int ticks, Thing authorized = null)
        { owner = caster; weapon = source; impact = target; damage = amount; radius = area; duration = Math.Max(1, ticks); authorizedTarget = authorized; }
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        protected override void Tick()
        {
            if (++age < duration) return;
            if (owner?.Spawned == true && !owner.Dead && owner.Map == Map)
            {
                var hit = new HashSet<int>();
                var targets = GenRadial.RadialDistinctThingsAround(impact, Map, radius, true).ToArray();
                foreach (Thing target in targets)
                {
                    Thing identity = SummonerWhipWorld.Identity(target);
                    if (!SummonerControl.CanResolveShot(owner, target, authorizedTarget) || identity == null || !hit.Add(identity.thingIDNumber) ||
                        !GenSight.LineOfSight(impact, target.Position, Map, true)) continue;
                    target.TakeDamage(new DamageInfo(DamageDefOf.Blunt, damage * SummonerStatusUtility.WeaponDamageFactor(owner), .08f, -1f, owner, weapon: weapon));
                }
                FleckMaker.ThrowDustPuff(impact.ToVector3Shifted(), Map, 1f);
            }
            Destroy();
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            float t = Mathf.Clamp01(age / (float)Math.Max(1, duration));
            GenDraw.DrawRadiusRing(impact, radius, new Color(1f, .5f, .12f));
            Vector3 pos = impact.ToVector3Shifted() + Vector3.forward * (3f * (1f - t));
            pos.y = def.Altitude;
            EyeDrawing.Disc(pos,.30f,.36f,Rim);
            EyeDrawing.Disc(pos+Vector3.up*.002f,.24f,.29f,Rock);
            EyeDrawing.Disc(pos+new Vector3(.07f,.004f,-.06f),.08f,.18f,Core);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner, "owner"); Scribe_Defs.Look(ref weapon, "weapon");
            Scribe_Values.Look(ref impact, "impact"); Scribe_Values.Look(ref age, "age");
            Scribe_Values.Look(ref duration, "duration"); Scribe_Values.Look(ref damage, "damage"); Scribe_Values.Look(ref radius, "radius");
            Scribe_References.Look(ref authorizedTarget, "authorizedTarget");
        }
    }
}
