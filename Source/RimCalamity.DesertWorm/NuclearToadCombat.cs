using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimCalamity.Framework.Summoning;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Both variants retain native projectile/shield flight. Only summoned shots use the summoner damage pipeline.
    public sealed class NuclearToadGlob : AstralShieldBullet, ISummonedSource
    {
        private Pawn owner;
        private Faction sourceFaction;
        private Thing retaliationTarget;
        private Thing authorizedTarget;
        private ThingDef weapon;
        private bool summoned;
        private float damage;
        private int age;
        private Vector3 beforeTick;
        public Pawn Owner => owner;
        public ThingDef WeaponDef => weapon;
        public bool FromSentry => summoned;
        public Thing AuthorizedTarget => authorizedTarget;
        // Native interceptors read this property when spending shield hit points.
        public override int DamageAmount => Mathf.Max(0, Mathf.RoundToInt(damage *
            (summoned ? SummonerStatusUtility.WeaponDamageFactor(owner) : 1f)));
        public override float ArmorPenetration => .03f;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        internal bool ThreatensShieldFaction(Faction faction) => !summoned && faction != null &&
            retaliationTarget?.Spawned == true && retaliationTarget.Map == Map &&
            retaliationTarget.Faction == faction;

        public static void Burst(Thing source, Pawn owner, ThingDef weapon, Thing target, bool summoned)
        {
            if (source?.Spawned != true || summoned && !SummonerControl.CanEngageSentry(owner, target)) return;
            var definition = DefDatabase<ThingDef>.GetNamed(summoned ? "RC_NuclearToadSentryGlob" : "RC_NuclearToadWildGlob");
            int count = summoned ? 9 : 7;
            Vector3 start = source.Position.ToVector3Shifted().Yto0();
            Vector3 aim = target?.Spawned == true ? (target.DrawPos.Yto0() - start).normalized : Vector3.forward;
            float phase = summoned ? Mathf.Atan2(aim.x, aim.z) : Rand.Range(0f, 2f * Mathf.PI);
            for (int i = 0; i < count; i++)
            {
                float angle = phase + i * 2f * Mathf.PI / count;
                Vector3 direction = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
                // A radial burst with a slight target bias, never nine homing shots aimed at one pawn.
                if (summoned) direction = (direction + aim * .22f).normalized;
                float range = (summoned ? 7.5f : 6f) * Rand.Range(.78f, 1f);
                if (direction.x > .001f) range = Math.Min(range, (source.Map.Size.x - .2f - start.x) / direction.x);
                if (direction.x < -.001f) range = Math.Min(range, (.2f - start.x) / direction.x);
                if (direction.z > .001f) range = Math.Min(range, (source.Map.Size.z - .2f - start.z) / direction.z);
                if (direction.z < -.001f) range = Math.Min(range, (.2f - start.z) / direction.z);
                if (range < .1f) continue;
                Vector3 end = start + direction * range;
                var shot = (NuclearToadGlob)ThingMaker.MakeThing(definition);
                shot.owner = summoned ? owner : source as Pawn;
                shot.sourceFaction = summoned ? owner?.Faction : source.Faction;
                shot.retaliationTarget = summoned ? null : target;
                shot.authorizedTarget = summoned ? target : null;
                shot.weapon = weapon; shot.summoned = summoned;
                shot.damage = definition.projectile.GetDamageAmount(1f, null) * (summoned ? SummonerUtility.DamageFactor(owner) : 1f);
                GenSpawn.Spawn(shot, source.Position, source.Map);
                shot.Launch(summoned ? owner : source, start, end.ToIntVec3(), target,
                    ProjectileHitFlags.None, preventFriendlyFire: true, equipment: null);
                shot.origin = start; shot.destination = end;
                shot.lifetime = shot.ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(shot.StartingTicksToImpact));
                shot.beforeTick = start;
            }
            FleckMaker.ThrowDustPuff(source.DrawPos, source.Map, .45f);
        }
        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++)
            {
                if (++age > 180 || summoned && (!SummonerUtility.CanCommand(owner) || owner.Map != Map)) { Destroy(); return; }
                beforeTick = ExactPosition.Yto0();
                // AstralShieldBullet gets the first opportunity to intercept this segment.
                base.TickInterval(1);
                if (Spawned) Sweep(beforeTick, ExactPosition.Yto0());
            }
        }
        private void Sweep(Vector3 from, Vector3 to)
        {
            int samples = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / .18f));
            for (int i = 0; i <= samples && Spawned; i++)
            {
                IntVec3 cell = Vector3.Lerp(from, to, i / (float)samples).ToIntVec3();
                if (!cell.InBounds(Map)) { Destroy(); return; }
                Thing wall = cell.GetEdifice(Map);
                if (wall != null && (wall is Building_Door door ? !door.Open : wall.def.Fillage == FillCategory.Full))
                {
                    TryHit(wall);
                    if (Spawned) Destroy();
                    return;
                }
                foreach (Thing victim in cell.GetThingList(Map).ToArray())
                    if (Spawned) TryHit(victim);
            }
        }
        private void TryHit(Thing victim)
        {
            if (victim == null || !victim.Spawned || victim.Map != Map || victim == owner) return;
            bool valid = summoned ? SummonerControl.CanResolveShot(owner, victim, authorizedTarget) :
                victim == retaliationTarget && (victim is Pawn or Building) &&
                (victim is not Pawn pawn || !pawn.Dead);
            if (!valid) return;
            float dealt = summoned
                ? SummonCombat.Hit(owner, this, weapon, victim, DamageDefOf.Burn, damage, .03f)
                : victim.TakeDamage(new DamageInfo(DamageDefOf.Burn, damage, .03f, -1, owner, weapon: weapon)).totalDamageDealt;
            if (dealt > 0 && SummonerWhipWorld.Identity(victim) is Pawn p && !p.Dead && p.RaceProps.IsFlesh)
                Hediff_NuclearToadIrradiation.Apply(p, owner, weapon, summoned);
            Destroy();
        }
        protected override void ImpactSomething()
        {
            // Native impact otherwise destroys a no-hit-flags projectile before the final swept segment.
            if (Spawned) Sweep(beforeTick, ExactPosition.Yto0());
            if (!Destroyed) Destroy();
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            float progress = Mathf.Clamp01(1f - ticksToImpact / Math.Max(1f, StartingTicksToImpact));
            Vector3 at = ExactPosition;
            at.z += 4f * progress * (1f - progress) * .55f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.AngleAxis(age * 11f, Vector3.up),
                new Vector3(.24f, 1, .24f)), Graphic.MatSingle, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcToadGlobOwner");
            Scribe_References.Look(ref sourceFaction, "rcToadGlobFaction");
            // Missing on old hostile bubbles: with no explicit attacker they cannot hurt anyone.
            Scribe_References.Look(ref retaliationTarget, "rcToadGlobRetaliationTarget");
            Scribe_References.Look(ref authorizedTarget, "rcToadGlobAuthorizedTarget");
            Scribe_Defs.Look(ref weapon, "rcToadGlobWeapon");
            Scribe_Values.Look(ref summoned, "rcToadGlobSummoned");
            Scribe_Values.Look(ref damage, "rcToadGlobDamage");
            Scribe_Values.Look(ref age, "rcToadGlobAge");
            Scribe_Values.Look(ref beforeTick, "rcToadGlobBeforeTick");
        }
    }
    [StaticConstructorOnStartup]
    internal static class NuclearToadShieldCompatibility
    {
        static NuclearToadShieldCompatibility() => new Harmony("cross.rimcalamity.nucleartoad.neutralshield").Patch(
            AccessTools.Method(typeof(CompProjectileInterceptor), nameof(CompProjectileInterceptor.CheckIntercept)),
            transpiler: new HarmonyMethod(typeof(NuclearToadShieldCompatibility), nameof(RetaliationHostility)));

        // A neutral toad is already dead when its bubbles reach a shield. Native
        // interceptors otherwise reject its factionless launcher as non-hostile.
        // Broaden only these two eligibility checks; native shield geometry, charge,
        // effects and hit-point accounting still perform the actual interception.
        private static IEnumerable<CodeInstruction> RetaliationHostility(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo thingCheck = AccessTools.Method(typeof(GenHostility), nameof(GenHostility.HostileTo), new[] { typeof(Thing), typeof(Faction) });
            MethodInfo factionCheck = AccessTools.Method(typeof(FactionUtility), nameof(FactionUtility.HostileTo), new[] { typeof(Faction), typeof(Faction) });
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                MethodInfo replacement = instruction.Calls(thingCheck)
                    ? AccessTools.Method(typeof(NuclearToadShieldCompatibility), nameof(ThingThreat))
                    : instruction.Calls(factionCheck)
                        ? AccessTools.Method(typeof(NuclearToadShieldCompatibility), nameof(FactionThreat)) : null;
                if (replacement != null)
                {
                    var projectileArgument = new CodeInstruction(OpCodes.Ldarg_1);
                    projectileArgument.labels.AddRange(instruction.labels);
                    projectileArgument.blocks.AddRange(instruction.blocks);
                    instruction.labels.Clear(); instruction.blocks.Clear();
                    yield return projectileArgument;
                    instruction.opcode = OpCodes.Call; instruction.operand = replacement;
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced != 2) throw new InvalidOperationException("Nuclear toad shield compatibility expected two native hostility checks; found " + replaced);
        }
        private static bool ThingThreat(Thing launcher, Faction faction, Projectile projectile) =>
            launcher.HostileTo(faction) || projectile is NuclearToadGlob toad && toad.ThreatensShieldFaction(faction);
        private static bool FactionThreat(Faction launcher, Faction faction, Projectile projectile) =>
            launcher.HostileTo(faction) || projectile is NuclearToadGlob toad && toad.ThreatensShieldFaction(faction);
    }
    public sealed class Hediff_NuclearToadIrradiation : Hediff
    {
        private Pawn owner;
        private ThingDef weapon;
        private bool summoned;
        private int expires, nextPulse;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame > expires;
        public static void Apply(Pawn victim, Pawn owner, ThingDef weapon, bool summoned)
        {
            if (victim.GetStatValue(StatDefOf.ToxicResistance) >= 1f) return;
            var definition = DefDatabase<HediffDef>.GetNamed("RC_NuclearToadIrradiation");
            var h = victim.health.hediffSet.GetFirstHediffOfDef(definition) as Hediff_NuclearToadIrradiation;
            if (h == null)
            {
                h = (Hediff_NuclearToadIrradiation)HediffMaker.MakeHediff(definition, victim);
                h.nextPulse = Find.TickManager.TicksGame + 60;
                victim.health.AddHediff(h);
            }
            h.owner = owner; h.weapon = weapon; h.summoned = summoned;
            h.expires = Find.TickManager.TicksGame + 720;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextPulse || now > expires || pawn.Dead || !pawn.Spawned) return;
            nextPulse = now + 60;
            if (summoned && !SummonerUtility.CanCommand(owner)) return;
            float resistance = Mathf.Clamp01(pawn.GetStatValue(StatDefOf.ToxicResistance));
            float amount = .75f * (1f - resistance) * (summoned ? SummonerStatusUtility.WeaponDamageFactor(owner) : 1f);
            if (amount > 0) pawn.TakeDamage(new DamageInfo(DamageDefOf.Rotting, amount, 0, -1, owner, weapon: weapon));
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcToadIrradiationOwner");
            Scribe_Defs.Look(ref weapon, "rcToadIrradiationWeapon");
            Scribe_Values.Look(ref summoned, "rcToadIrradiationSummoned");
            Scribe_Values.Look(ref expires, "rcToadIrradiationExpires");
            Scribe_Values.Look(ref nextPulse, "rcToadIrradiationPulse");
        }
    }
}
