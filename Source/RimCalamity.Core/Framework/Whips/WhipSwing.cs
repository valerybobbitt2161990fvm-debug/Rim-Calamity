using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity.Framework.Whips
{
    public class WhipSwing : Thing
    {
        private const int Segments = WhipMotion.Segments;
        public Pawn Owner => owner;
        public int Age => age;
        protected virtual string SavePrefix => "rcWhip";
        protected virtual Thing Identity(Thing target) => target;
        protected virtual bool AdditionalTargetAllowed(Thing target) => true;
        protected virtual bool IsAttackableType(Thing target) => target is Pawn || target is Building;
        protected virtual void OnPrimaryHit(Thing target) { }
        protected virtual void OnHit(Thing target, float actualDamage) { }
        protected ThingDef WeaponDef => weapon;
        private int durationTicks;
        public int DurationTicks => durationTicks > 0 ? durationTicks : Settings.swingTicks;
        private Thing equipment;
        private Vector3 previousBody;
        private Vector3 lastImpact;
        private int impactAge = -1000;
        private bool releasePlayed, hitPlayed;
        private float lastTickRealtime;
        private readonly Vector3[] motionBefore = new Vector3[Segments + 1];
        private readonly Vector3[] drawn = new Vector3[Segments + 1];
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Pawn, WhipSwing> active = new();
        public static WhipSwing ActiveFor(Pawn pawn) => pawn != null && active.TryGetValue(pawn, out var swing) && swing.Spawned && !swing.Destroyed ? swing : null;
        private Pawn owner;
        private Thing primary;
        private ThingDef weapon;
        private Vector3 heading, lastRoot;
        private float reach, damage, penetration;
        private int age;
        private List<int> hitIds = new();
        private readonly Vector3[] current = new Vector3[Segments + 1];
        private readonly Vector3[] previous = new Vector3[Segments + 1];
        private readonly List<Thing> contacts = new();
        public WhipSettings Settings => weapon?.GetModExtension<WhipSettings>() ?? DefaultSettings;
        private static readonly WhipSettings DefaultSettings = new();

        public void Initialize(Pawn caster, Thing target, Thing equipment, Vector3 direction,
            float range, float amount, float armorPenetration)
        {
            owner = caster;
            primary = target;
            weapon = equipment?.def;
            this.equipment = equipment;
            heading = direction;
            reach = range;
            durationTicks = Mathf.Max(12, Mathf.RoundToInt(Settings.swingTicks / Verb_Whip.Factor(caster, Settings.speedFactorStat)));
            // Snapshot once per lash. Neither rope segments nor hit callbacks reapply it.
            float factor = Settings.damageFactorStat == null ? 1f : Mathf.Max(0f, caster.GetStatValue(Settings.damageFactorStat));
            damage = amount * factor;
            penetration = armorPenetration;
            lastRoot = owner.DrawPos.Yto0();
            previousBody = lastRoot;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (owner == null) return;
            var prior = ActiveFor(owner);
            if (prior != null && prior != this) prior.Destroy();
            active.Remove(owner);
            active.Add(owner, this);
            previousBody = owner.DrawPos.Yto0();
            equipment ??= owner.equipment?.Primary?.def == weapon ? owner.equipment.Primary : null;
        }
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            if (owner != null && active.TryGetValue(owner, out var swing) && swing == this) active.Remove(owner);
            base.DeSpawn(mode);
        }

        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        protected override void Tick()
        {
            if (owner == null || owner.Destroyed || !owner.Spawned || owner.Map != Map || owner.Dead || owner.Downed || owner.equipment?.Primary != equipment ||
                (owner.DrawPos.Yto0() - lastRoot).sqrMagnitude > 2.25f)
            { Destroy(); return; }
            lastTickRealtime=Time.realtimeSinceStartup;
            previousBody = lastRoot;
            lastRoot = owner.DrawPos.Yto0();
            Position = owner.Position;
            float phase = age / (float)Mathf.Max(1, DurationTicks - 1);
            if (!releasePlayed && phase >= Settings.windupEnd)
            {
                releasePlayed=true;
                Settings.releaseSound?.PlayOneShot(SoundInfo.InMap(owner));
                if (Settings.meleeBodyLunge && primary?.Spawned == true && primary.Map == Map)
                    owner.Drawer.Notify_MeleeAttackOn(primary);
            }
            lastRoot = owner.DrawPos.Yto0();
            Shape(current, age, lastRoot);
            Shape(previous, Mathf.Max(0, age - 1), previousBody);
            if (phase >= Settings.windupEnd && phase <= Settings.recoilStart)
            {
                // Fast snap: sample swept geometry, rather than skipping enemies between ticks.
                float maxMove=0f;
                for(int i=0;i<current.Length;i++) maxMove=Mathf.Max(maxMove,(current[i]-previous[i]).magnitude);
                int steps=Mathf.Clamp(Mathf.CeilToInt(maxMove/Mathf.Max(.08f,Settings.hitRadius*.7f)),1,12);
                for(int step=1;step<=steps;step++)
                {
                    float t=step/(float)steps;
                    Shape(current,Mathf.Max(0,age-1)+t,Vector3.Lerp(previousBody,lastRoot,t));
                    Strike();
                    System.Array.Copy(current,previous,current.Length);
                }
            }
            if (++age >= DurationTicks) Destroy();
        }

        public Vector3 Shape(Vector3[] points, float time, Vector3 body)
        {
            Vector3 hand = WhipMotion.Build(body, heading, reach, time / Mathf.Max(1f, DurationTicks-1f), Settings, points);
            bool blocked = false;
            for (int i=0;i<points.Length;i++)
            {
                var cell = points[i].ToIntVec3();
                if (blocked || !cell.InBounds(Map) || !cell.CanBeSeenOverFast(Map) || !GenSight.LineOfSight(owner.Position,cell,Map,true))
                { blocked=true; points[i] = i==0 ? hand : points[i-1]; }
            }
            return hand;
        }

        private bool CanStrike(Thing target)
        {
            if (target == null || !target.Spawned || target.Destroyed || target == owner || target.Map != Map ||
                target is Pawn { Dead: true } || !AdditionalTargetAllowed(target)) return false;
            Thing identity = Identity(target);
            if (identity == null || hitIds.Contains(identity.thingIDNumber)) return false;
            if (target != primary && !target.HostileTo(owner)) return false;
            return IsAttackableType(target);
        }

        private void Strike()
        {
            contacts.Clear();
            // Snapshot before resolving damage: a boss death can despawn its other segments.
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(owner.Position, reach + 1f, true))
            {
                if (!cell.InBounds(Map)) continue;
                foreach (Thing target in cell.GetThingList(Map))
                {
                    if (!CanStrike(target) || contacts.Contains(target) ||
                        !GenSight.LineOfSight(owner.Position, target.Position, Map, true)) continue;
                    Vector3 point = target.DrawPos.Yto0();
                    float radiusSquared = Settings.hitRadius * Settings.hitRadius;
                    for (int i = 1; i <= Segments; i++)
                    {
                        if (DistanceSquared(point, current[i - 1], current[i]) > radiusSquared &&
                            DistanceSquared(point, previous[i], current[i]) > radiusSquared) continue;
                        contacts.Add(target);
                        break;
                    }
                }
            }
            foreach (Thing target in contacts)
            {
                if (!CanStrike(target)) continue;
                hitIds.Add(Identity(target).thingIDNumber);
                bool isPrimary = Identity(target) == Identity(primary);
                float amount = damage * (isPrimary ? 1f : Settings.secondaryDamageFactor);
                lastImpact=target.DrawPos.Yto0();impactAge=age;
                if(!hitPlayed){Settings.hitSound?.PlayOneShot(SoundInfo.InMap(target));hitPlayed=true;}
                var result = target.TakeDamage(new DamageInfo(Settings.damageDef ?? DamageDefOf.Cut, amount, penetration, heading.AngleFlat(),
                    owner, weapon: weapon, intendedTarget: target));
                OnHit(target, result.totalDamageDealt);
                if (isPrimary && target.Spawned && !target.Destroyed)
                    OnPrimaryHit(primary?.Spawned == true ? primary : target);
            }
        }

        private static float DistanceSquared(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 delta = b - a;
            float t = delta.sqrMagnitude < .00001f ? 0f : Mathf.Clamp01(Vector3.Dot(point - a, delta) / delta.sqrMagnitude);
            return (point - a - delta * t).sqrMagnitude;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (owner == null || !owner.Spawned || owner.Map != Map || owner.Position.Fogged(Map)) return;
            float subTick=Find.TickManager.Paused || age==0 ? 0f : Mathf.Clamp01((Time.realtimeSinceStartup-lastTickRealtime)*60f*Find.TickManager.TickRateMultiplier);
            float drawTime=Mathf.Max(0,age-1)+subTick;
            Vector3 hand = Shape(drawn,drawTime,owner.DrawPos.Yto0());
            float phase=drawTime/Mathf.Max(1,DurationTicks-1);
            if(phase>=Settings.windupEnd && phase<=Settings.recoilStart)
            {
                Shape(motionBefore,Mathf.Max(0,drawTime-1f),owner.DrawPos.Yto0());
                WhipDrawing.DrawMotion(motionBefore,drawn,def.Altitude-.003f,Settings,1f);
            }
            WhipDrawing.Draw(drawn, hand, def.Altitude, Settings);
            if(age-1-impactAge>=0 && age-1-impactAge<Settings.impactFlashTicks)
                WhipDrawing.DrawImpact(lastImpact,def.Altitude+.01f,(age-1-impactAge)/(float)Settings.impactFlashTicks,Settings);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref releasePlayed,SavePrefix + "ReleasePlayed");
            Scribe_Values.Look(ref hitPlayed,SavePrefix + "HitPlayed");
            Scribe_References.Look(ref equipment, SavePrefix + "Equipment");
            Scribe_References.Look(ref owner, SavePrefix + "Owner");
            Scribe_References.Look(ref primary, SavePrefix + "Primary");
            Scribe_Defs.Look(ref weapon, SavePrefix + "Weapon");
            Scribe_Values.Look(ref heading, SavePrefix + "Heading");
            Scribe_Values.Look(ref lastRoot, SavePrefix + "Root");
            Scribe_Values.Look(ref reach, SavePrefix + "Reach");
            Scribe_Values.Look(ref damage, SavePrefix + "Damage");
            Scribe_Values.Look(ref penetration, SavePrefix + "Penetration");
            Scribe_Values.Look(ref age, SavePrefix + "Age");
            Scribe_Values.Look(ref durationTicks, SavePrefix + "DurationTicks");
            Scribe_Collections.Look(ref hitIds, SavePrefix + "HitIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                hitIds ??= new List<int>();
                // Old mid-swing saves must not replay anticipation/sounds or impact flashes.
                releasePlayed |= age/(float)Mathf.Max(1,DurationTicks-1) >= Settings.windupEnd;
                hitPlayed |= hitIds.Count>0;
            }
        }
    }

}

