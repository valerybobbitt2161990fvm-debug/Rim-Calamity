using System;
using System.Collections.Generic;
using System.Linq;
using RimCalamity.Framework.Summoning;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CoastalSentrySettings : DefModExtension
    {
        public bool radiation;
        public float damage = 12f, armorPenetration = .05f, irradiationPerSecond = 1.5f;
        public int cooldownTicks = 75, irradiationTicks = 120;
        public ThingDef projectile;
    }

    public sealed class CoastalSentry : Sentry
    {
        private Thing target;
        private int nextSearch, lastAttack = -1000, commandVersion = -1;
        public CoastalSentrySettings Settings => def.GetModExtension<CoastalSentrySettings>();
        public Thing CombatTarget => target;
        public int LastAttack => lastAttack;
        protected override void TickSentry(SentryRecord record)
        {
            int now = Find.TickManager.TicksGame;
            int version = SummonerControl.CommandVersion(Owner);
            if (version != commandVersion) { commandVersion = version; target = null; nextSearch = now; }
            if (!SummonerControl.CanEngageSentry(Owner, target)) target = null;
            if (now >= nextSearch)
            {
                nextSearch = now + 15;
                target = SummonCombat.Pick(Owner, DrawPos, Definition.attackRange, target, sentry: true);
            }
            if (target == null || now < record.nextAttackTick ||
                (target.DrawPos - DrawPos).Yto0().sqrMagnitude > Definition.attackRange * Definition.attackRange ||
                !GenSight.LineOfSight(Position, target.Position, Map, true)) return;
            if (Settings.radiation) Pulse();
            else if (CoralShot.Fire(this, target) == null) return;
            lastAttack = now;
            record.nextAttackTick = now + Math.Max(1, Settings.cooldownTicks);
        }
        private void Pulse()
        {
            var seen = new HashSet<int>();
            foreach (Thing victim in GenRadial.RadialDistinctThingsAround(Position, Map, Definition.attackRange, true).ToArray())
            {
                Thing identity = SummonerWhipWorld.Identity(victim);
                if (identity == null || !SummonerControl.CanEngageSentry(Owner, victim) ||
                    !GenSight.LineOfSight(Position, victim.Position, Map, true) || !seen.Add(identity.thingIDNumber)) continue;
                float dealt = SummonCombat.Hit(Owner, this, WeaponDef, victim, DefDatabase<DamageDef>.GetNamed("RC_BeaconRadiationDamage"),
                    Settings.damage * SummonerUtility.DamageFactor(Owner), Settings.armorPenetration);
                if (dealt > 0 && identity is Pawn p && !p.Dead && p.RaceProps.IsFlesh)
                    Hediff_BeaconIrradiation.Apply(p, Owner, WeaponDef, Settings.irradiationTicks,
                        Settings.irradiationPerSecond * SummonerUtility.DamageFactor(Owner));
            }
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            int age = Find.TickManager.TicksGame - lastAttack;
            var size = def.graphicData.drawSize;
            Vector3 at = DrawPos;
            if (Settings.radiation) at.z += .10f + .045f * Mathf.Sin((Find.TickManager.TicksGame + thingIDNumber * 17) * .06f);
            float recoil = !Settings.radiation && age >= 0 && age < 12 ? 1f - age / 12f : 0f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.identity,
                new Vector3(size.x * (1f + .10f * recoil), 1f, size.y * (1f - .12f * recoil))), Graphic.MatSingle, 0);
            if (Settings.radiation && age >= 0 && age < 30)
            {
                float progress = age / 30f;
                float radius = Definition.attackRange * (.12f + .88f * progress);
                var props = CoastalSentryVisuals.PulseProperties;
                props.SetColor(ShaderPropertyIDs.Color, new Color(.70f, .81f, .25f, .58f * (1f - progress)));
                at = DrawPos; at.y = AltitudeLayer.MoteOverhead.AltitudeFor();
                Graphics.DrawMesh(CoastalSentryVisuals.Ring, Matrix4x4.TRS(at, Quaternion.identity, new Vector3(radius, 1, radius)),
                    CoastalSentryVisuals.PulseMaterial, 0, null, 0, props);
            }
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref target, "rcCoastalTarget");
            Scribe_Values.Look(ref nextSearch, "rcCoastalSearch"); Scribe_Values.Look(ref lastAttack, "rcCoastalAttack", -1000);
        }
    }

    [StaticConstructorOnStartup]
    internal static class CoastalSentryVisuals
    {
        internal static readonly Mesh Ring = MakeRing();
        internal static readonly Mesh Chunk = MakeChunk();
        internal static readonly Material PulseMaterial = SolidColorMaterials.SimpleSolidColorMaterial(Color.white);
        internal static readonly Material CoralMaterial = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.94f, .35f, .10f));
        internal static readonly MaterialPropertyBlock PulseProperties = new();
        private static Mesh MakeRing()
        {
            const int n = 48; var vertices = new Vector3[(n + 1) * 2]; var triangles = new int[n * 6];
            for (int i = 0; i <= n; i++)
            {
                float a = i * Mathf.PI * 2 / n; var v = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                vertices[i * 2] = v; vertices[i * 2 + 1] = v * .95f;
                if (i == n) continue;
                int k = i * 6, t = i * 2;
                triangles[k] = t; triangles[k + 1] = t + 1; triangles[k + 2] = t + 2;
                triangles[k + 3] = t + 2; triangles[k + 4] = t + 1; triangles[k + 5] = t + 3;
            }
            var mesh = new Mesh { name = "RC radiation pulse", vertices = vertices, triangles = triangles }; mesh.RecalculateBounds(); return mesh;
        }
        private static Mesh MakeChunk()
        {
            var mesh = new Mesh { name = "RC coral chunk", vertices = new[] { new Vector3(-.45f,0,-.23f),new Vector3(-.31f,0,.36f),new Vector3(.12f,0,.48f),new Vector3(.48f,0,.12f),new Vector3(.26f,0,-.40f) },
                triangles = new[] {0,1,2,0,2,3,0,3,4} }; mesh.RecalculateBounds(); return mesh;
        }
    }

    // Native flight/shield interception plus swept collision; fragments never split again.
    public sealed class CoralShot : AstralShieldBullet, ISummonedSource
    {
        private Pawn owner;
        private Thing target;
        private ThingDef weapon;
        private float damage, armorPenetration;
        private bool fragment;
        private int excludedIdentity = -1, age;
        private Vector3 beforeTick;
        public Pawn Owner => owner;
        public ThingDef WeaponDef => weapon;
        public Thing AuthorizedTarget => target;
        public bool IsFragment => fragment;
        public override int DamageAmount => Mathf.Max(0, Mathf.RoundToInt(damage * SummonerStatusUtility.WeaponDamageFactor(owner)));
        public override float ArmorPenetration => armorPenetration;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public static CoralShot Fire(CoastalSentry sentry, Thing victim)
        {
            if (sentry?.Spawned != true || !SummonerControl.CanEngageSentry(sentry.Owner, victim)) return null;
            Vector3 start = sentry.Position.ToVector3Shifted().Yto0();
            Vector3 delta = victim.DrawPos.Yto0() - start;
            Vector3 direction = Quaternion.AngleAxis(Rand.Range(-3f, 3f), Vector3.up) * delta.normalized;
            return LaunchShot(sentry.Map, sentry.Settings.projectile, sentry.Owner, sentry.WeaponDef, victim, start,
                direction, delta.magnitude + .35f, sentry.Settings.damage * SummonerUtility.DamageFactor(sentry.Owner),
                sentry.Settings.armorPenetration, false, -1);
        }
        private static CoralShot LaunchShot(Map map, ThingDef definition, Pawn owner, ThingDef weapon, Thing target,
            Vector3 start, Vector3 direction, float range, float damage, float penetration, bool fragment, int excluded)
        {
            var shot = (CoralShot)ThingMaker.MakeThing(definition);
            shot.owner = owner; shot.weapon = weapon; shot.target = target; shot.damage = damage;
            shot.armorPenetration = penetration; shot.fragment = fragment; shot.excludedIdentity = excluded;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            if (direction.x > .001f) range = Math.Min(range, (map.Size.x - .2f - start.x) / direction.x);
            if (direction.x < -.001f) range = Math.Min(range, (.2f - start.x) / direction.x);
            if (direction.z > .001f) range = Math.Min(range, (map.Size.z - .2f - start.z) / direction.z);
            if (direction.z < -.001f) range = Math.Min(range, (.2f - start.z) / direction.z);
            GenSpawn.Spawn(shot, start.ToIntVec3(), map);
            Vector3 end = start + direction * Math.Max(.05f, range);
            shot.Launch(owner, start, end.ToIntVec3(), target, ProjectileHitFlags.None, preventFriendlyFire: true);
            shot.origin = start; shot.destination = end; shot.beforeTick = start;
            shot.lifetime = shot.ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(shot.StartingTicksToImpact));
            return shot;
        }
        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++)
            {
                if (!SummonerUtility.CanCommand(owner) || owner.Map != Map || ++age > 300) { Destroy(); return; }
                beforeTick = ExactPosition.Yto0(); base.TickInterval(1);
                if (Spawned) Sweep(beforeTick, ExactPosition.Yto0());
            }
        }
        private void Sweep(Vector3 from, Vector3 to)
        {
            int samples = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / .16f));
            for (int i = 0; i <= samples && Spawned; i++)
            {
                Vector3 point = Vector3.Lerp(from, to, i / (float)samples); var cell = point.ToIntVec3();
                if (!cell.InBounds(Map)) { Destroy(); return; }
                Building wall = cell.GetEdifice(Map);
                if (wall != null && (wall is Building_Door door ? !door.Open : wall.def.Fillage == FillCategory.Full))
                { TryHit(wall, point); if (Spawned) Destroy(); return; }
                foreach (Thing victim in cell.GetThingList(Map).ToArray()) if (Spawned) TryHit(victim, point);
            }
        }
        private void TryHit(Thing victim, Vector3 point)
        {
            if (!SummonerControl.CanResolveShot(owner, victim, target)) return;
            Thing identity = SummonerWhipWorld.Identity(victim);
            if (identity == null || identity.thingIDNumber == excludedIdentity) return;
            SummonCombat.Hit(owner, this, weapon, victim, DamageDefOf.Stab, damage, armorPenetration);
            if (!fragment)
            {
                int count = Rand.RangeInclusive(2, 3);
                Vector3 forward = (destination - origin).Yto0().normalized;
                var fragmentDef = DefDatabase<ThingDef>.GetNamed("RC_CoralFragment");
                for (int i = 0; i < count; i++)
                {
                    float angle = Mathf.Lerp(-65f, 65f, (i + .5f) / count) + Rand.Range(-12f, 12f);
                    LaunchShot(Map, fragmentDef, owner, weapon, target, point, Quaternion.AngleAxis(angle, Vector3.up) * forward,
                        3.8f, damage * .5f, armorPenetration, true, identity.thingIDNumber);
                }
                FleckMaker.ThrowDustPuff(point, Map, .35f);
            }
            Destroy();
        }
        protected override void ImpactSomething()
        {
            if (Spawned) Sweep(beforeTick, ExactPosition.Yto0());
            if (!Destroyed) Destroy();
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            Vector3 at = ExactPosition;
            float progress = Mathf.Clamp01(age / Math.Max(1f, age + ticksToImpact));
            at.z += Mathf.Sin(progress * Mathf.PI) * (fragment ? .22f : .65f);
            float size = fragment ? .19f : .34f;
            Graphics.DrawMesh(CoastalSentryVisuals.Chunk, Matrix4x4.TRS(at, Quaternion.AngleAxis(age * 11, Vector3.up), new Vector3(size,1,size)), CoastalSentryVisuals.CoralMaterial, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner,"rcCoralOwner"); Scribe_References.Look(ref target,"rcCoralTarget");
            Scribe_Defs.Look(ref weapon,"rcCoralWeapon"); Scribe_Values.Look(ref damage,"rcCoralDamage");
            Scribe_Values.Look(ref armorPenetration,"rcCoralPenetration"); Scribe_Values.Look(ref fragment,"rcCoralFragment");
            Scribe_Values.Look(ref excludedIdentity,"rcCoralExcluded",-1); Scribe_Values.Look(ref age,"rcCoralAge");
        }
    }

    public sealed class Hediff_BeaconIrradiation : Hediff
    {
        private Pawn owner;
        private ThingDef weapon;
        private int expires, nextPulse;
        private float damage;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame > expires;
        public static void Apply(Pawn pawn, Pawn owner, ThingDef weapon, int duration, float damage)
        {
            if (pawn.GetStatValue(StatDefOf.ToxicResistance) >= 1f) return;
            var def = DefDatabase<HediffDef>.GetNamed("RC_BeaconIrradiation");
            var h = pawn.health.hediffSet.GetFirstHediffOfDef(def) as Hediff_BeaconIrradiation;
            if (h == null)
            {
                h = (Hediff_BeaconIrradiation)HediffMaker.MakeHediff(def, pawn);
                h.nextPulse = Find.TickManager.TicksGame + 60; pawn.health.AddHediff(h);
            }
            h.owner = owner; h.weapon = weapon; h.damage = damage; h.expires = Find.TickManager.TicksGame + duration;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta); int now = Find.TickManager.TicksGame;
            if (now < nextPulse || now > expires || pawn.Dead || !pawn.Spawned) return;
            nextPulse = now + 60;
            if (!SummonerUtility.CanCommand(owner) || owner.Map != pawn.Map ||
                !SummonerControl.CanResolveShot(owner, pawn, pawn)) return;
            float amount = damage * (1f - Mathf.Clamp01(pawn.GetStatValue(StatDefOf.ToxicResistance))) * SummonerStatusUtility.WeaponDamageFactor(owner);
            if (amount > 0) pawn.TakeDamage(new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_BeaconRadiationDamage"), amount, 0, -1, owner, weapon: weapon));
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner,"rcBeaconOwner"); Scribe_Defs.Look(ref weapon,"rcBeaconWeapon");
            Scribe_Values.Look(ref expires,"rcBeaconExpires"); Scribe_Values.Look(ref nextPulse,"rcBeaconPulse"); Scribe_Values.Look(ref damage,"rcBeaconDamage");
        }
    }
}
