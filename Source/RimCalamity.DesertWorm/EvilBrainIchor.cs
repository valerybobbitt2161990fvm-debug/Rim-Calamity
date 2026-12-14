using System;
using System.Reflection;
using HarmonyLib;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    public static class EvilBrainIchor
    {
        public const int DurationTicks = 300;
        public const float Range = 36f;
        public const float ArmorMultiplier = .5f;
        [ThreadStatic] private static Projectile collisionContext;

        static EvilBrainIchor()
        {
            try
            {
                var h = new Harmony("cross.rimcalamity.brain.ichor");
                h.Patch(AccessTools.Method(typeof(StatWorker), "GetValue", new[] { typeof(StatRequest), typeof(bool) }),
                    postfix: new HarmonyMethod(typeof(EvilBrainIchor), nameof(ModifyArmor)));
                h.Patch(AccessTools.Method(typeof(StatWorker), "GetExplanationFinalizePart"),
                    postfix: new HarmonyMethod(typeof(EvilBrainIchor), nameof(ExplainArmor)));
                // Keep vanilla interception and other mods' projectile handling. Only
                // this slow, dodgeable shot bypasses vanilla's five-cell blind zone.
                // Patch the small helper first so JIT cannot inline its old body
                // when Harmony compiles the larger native collision methods.
                h.Patch(AccessTools.Method(typeof(VerbUtility), "InterceptChanceFactorFromDistance"),
                    prefix: new HarmonyMethod(typeof(EvilBrainIchor), nameof(IchorInterceptFactor)));
                foreach (string name in new[] { "CheckForFreeIntercept", "CheckForFreeInterceptBetween" })
                    h.Patch(AccessTools.Method(typeof(Projectile), name),
                        prefix: new HarmonyMethod(typeof(EvilBrainIchor), nameof(EnterCollision)),
                        finalizer: new HarmonyMethod(typeof(EvilBrainIchor), nameof(LeaveCollision)));
            }
            catch (Exception ex) { Log.ErrorOnce("[RimCalamity] Ichor hooks failed: " + ex, 540701); }
        }

        public static void Launch(Pawn shooter, Pawn target, bool applyIchor = true)
        {
            if (shooter == null || target == null || !shooter.Spawned || !target.Spawned ||
                shooter.Dead || target.Dead || shooter.Map != target.Map) return;
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("RC_BrainIchorBolt");
            if (def == null) return;
            Vector3 start = shooter.DrawPos.Yto0();
            Vector3 delta = target.DrawPos.Yto0() - start;
            if (delta.sqrMagnitude < .01f) return;
            var shot = (EvilBrainIchorBolt)ThingMaker.MakeThing(def);
            GenSpawn.Spawn(shot, start.ToIntVec3(), shooter.Map);
            shot.LaunchForward(shooter, start, delta.normalized, applyIchor);
        }

        private static bool AffectedArmor(StatRequest req, StatDef stat)
        {
            if (stat != StatDefOf.ArmorRating_Sharp && stat != StatDefOf.ArmorRating_Blunt && stat != StatDefOf.ArmorRating_Heat) return false;
            Pawn pawn = req.Thing as Pawn ?? (req.Thing as Apparel)?.Wearer;
            HediffDef ichor = DefDatabase<HediffDef>.GetNamedSilentFail("RC_BrainIchor");
            return ichor != null && pawn?.health?.hediffSet?.GetFirstHediffOfDef(ichor) != null;
        }

        // ArmorUtility reads apparel armor and then natural pawn armor separately.
        // Adjust those final ratings once; do not also add Hediff statFactors.
        // Native gear/stat reports read the same ratings, including worn apparel.
        private static void ModifyArmor(StatRequest __0, StatDef ___stat, ref float __result)
        { if (AffectedArmor(__0, ___stat)) __result *= ArmorMultiplier; }

        private static void ExplainArmor(StatRequest __0, StatDef ___stat, ref string __result)
        { if (AffectedArmor(__0, ___stat)) __result += "\n\n灵液：护甲 ×50%（剩余持续时间见健康栏）"; }

        private static void EnterCollision(Projectile __instance, out Projectile __state)
        { __state = collisionContext; collisionContext = __instance; }
        private static void LeaveCollision(Projectile __state) { collisionContext = __state; }
        private static bool IchorInterceptFactor(ref float __result)
        {
            if (!(collisionContext is EvilBrainIchorBolt)) return true;
            __result = 1f;
            return false;
        }

        internal static void Apply(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed || pawn.health == null) return;
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail("RC_BrainIchor");
            if (def == null) return;
            Hediff effect = pawn.health.hediffSet.GetFirstHediffOfDef(def);
            if (effect == null) effect = pawn.health.AddHediff(def);
            if (effect.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears timer)
                timer.ticksToDisappear = DurationTicks;
        }

        internal static bool HasActiveShield(Pawn pawn)
        {
            if (pawn?.apparel == null) return false;
            foreach (Apparel apparel in pawn.apparel.WornApparel)
                if (apparel.TryGetComp<CompShield>() is CompShield shield && shield.ShieldState == ShieldState.Active) return true;
            return false;
        }
    }

    public class EvilBrainIchorBolt : AstralShieldBullet
    {
        // 普通难度的灵液弹只有弹体伤害，不附带破甲灵液
        protected bool applyIchor = true;

        public override int UpdateRateTicks => 1;

        public void LaunchForward(Pawn shooter, Vector3 start, Vector3 direction, bool applyIchor = true)
        {
            this.applyIchor = applyIchor;
            // Ensure the scoped collision and armor hooks exist even for debug shots.
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(EvilBrainIchor).TypeHandle);
            direction = direction.Yto0().normalized;
            Vector3 end = start;
            for (float d = .25f; d <= EvilBrainIchor.Range; d += .25f)
            {
                Vector3 point = start + direction * d;
                if (!InsideMargin(point)) break;
                end = point;
            }
            if ((end - start).sqrMagnitude < .01f) { Destroy(); return; }
            // Both targets are cells: movement after firing cannot bend the shot
            // or force a hit on the original pawn at the end of the trajectory.
            var cell = new LocalTargetInfo(end.ToIntVec3());
            Launch(shooter, start, cell, cell, ProjectileHitFlags.All, true);
            origin = start.Yto0(); destination = end.Yto0();
            ticksToImpact = Mathf.CeilToInt(StartingTicksToImpact);
        }

        private bool InsideMargin(Vector3 p) => Map != null && p.x >= 1f && p.z >= 1f && p.x < Map.Size.x - 1f && p.z < Map.Size.z - 1f;

        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned && !Destroyed; i++)
            {
                int previous = ticksToImpact;
                Vector3 next;
                try { ticksToImpact--; next = ExactPosition; }
                finally { ticksToImpact = previous; }
                if (!InsideMargin(next)) { Destroy(); return; }
                base.TickInterval(1);
            }
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Pawn victim = hitThing as Pawn;
            // Native free-flight checks honor preventFriendlyFire; the final
            // cell fallback can still choose a pawn, so guard that route too.
            if (victim != null && (victim == launcher || launcher == null || !launcher.HostileTo(victim)))
            { Destroy(); return; }
            bool apply = applyIchor && !blockedByShield && victim != null && !victim.Dead && victim != launcher &&
                launcher != null && launcher.HostileTo(victim) && !EvilBrainIchor.HasActiveShield(victim);
            base.Impact(hitThing, blockedByShield);
            if (apply) EvilBrainIchor.Apply(victim);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref applyIchor, "rcIchorApplies", true);
        }
    }
}
