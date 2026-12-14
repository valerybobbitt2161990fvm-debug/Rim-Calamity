using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class EyeOfCthulhu
    {
        public const int BloodVolleyCount = 3;
        public const float BloodSpreadDegrees = 18f;
        public const int BloodWindupTicks = 36;
        public const float BloodRange = 38f;
        public const int BloodCooldownMin = 240;
        public const int BloodCooldownMax = 360;
        private int nextBloodVolley = -1;
        private Vector3 bloodAim;
        // The left-facing phase-two artwork opens above its midline (about pixel 130,205 at 512px).
        private Vector3 BloodMuzzle => flightPosition + bloodAim * 1.35f +
            Vector3.Cross(Vector3.up, bloodAim) * .55f +
            new Vector3(0, 0, .35f + Mathf.Sin((Now + thingIDNumber) * .04f) * .10f);

        private int BloodShotCount => EncounterDifficulty switch
        {
            RCBossDifficulty.Revengeance => 1,
            RCBossDifficulty.Death => BloodVolleyCount,
            _ => 0
        };

        private bool TryBeginBloodVolley()
        {
            // Complete the current dash sequence before changing attack patterns.
            if (BloodShotCount <= 0 || !phaseTwo || Now < nextBloodVolley || chargesRemaining > 0 ||
                (action == EyeAction.Recover && Now < nextAction) ||
                (action != EyeAction.Hover && action != EyeAction.Recover)) return false;
            Pawn victim = ChooseColonist(previousTargetId);
            if (!ValidTarget(victim)) { nextBloodVolley = Now + 45; return false; }
            Vector3 delta = Flat(victim.DrawPos) - flightPosition;
            if (delta.sqrMagnitude > BloodRange * BloodRange ||
                !GenSight.LineOfSight(Position, victim.Position, Map, true))
            { nextBloodVolley = Now + 45; return false; }
            bloodAim = delta.sqrMagnitude > .01f ? delta.normalized : heading;
            heading = bloodAim;
            target = victim;
            previousTargetId = victim.thingIDNumber;
            action = EyeAction.BloodWindup;
            actionStarted = Now;
            jobs?.StopAll();
            return true;
        }

        private void TickBloodWindup()
        {
            // Fixed aim: moving aside during the mouth flash actually avoids the shot.
            heading = bloodAim;
            if (Now - actionStarted < BloodWindupTicks) return;
            FireBloodVolley();
            nextBloodVolley = Now + Rand.RangeInclusive(BloodCooldownMin, BloodCooldownMax);
            FinishRound(60);
        }

        private void FireBloodVolley()
        {
            ThingDef boltDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_EyeBloodBolt");
            if (boltDef == null) return;
            // Mouth offset is shared with the visible windup flash below.
            Vector3 muzzle = BloodMuzzle;
            if (!FlightRouteClear(flightPosition, muzzle, Map, .1f)) muzzle = flightPosition;
            int count = BloodShotCount;
            if (count <= 0) return;
            float half = (count - 1) * .5f;
            for (int shot = 0; shot < count; shot++)
            {
                Vector3 direction = Quaternion.AngleAxis((shot - half) * BloodSpreadDegrees, Vector3.up) * bloodAim;
                var bolt = (EyeBloodBolt)ThingMaker.MakeThing(boltDef);
                GenSpawn.Spawn(bolt, muzzle.ToIntVec3(), Map);
                bolt.LaunchForward(this, muzzle, direction);
            }
        }
    }

    // Native Bullet handles collision, armor, shields and saving flight progress.
    // The subclass only fixes the shot vector and protects the native edge sweep.
    [StaticConstructorOnStartup]
    public sealed class EyeBloodBolt : AstralShieldBullet
    {
        static EyeBloodBolt()
        {
            try
            {
                var harmony = new Harmony("cross.rimcalamity.eyeblood.collision");
                var patch = new HarmonyMethod(typeof(EyeBloodBolt), nameof(UseBloodDistanceFactor));
                harmony.Patch(AccessTools.Method(typeof(Projectile), "CheckForFreeIntercept"), transpiler: patch);
                harmony.Patch(AccessTools.Method(typeof(Projectile), "CheckForFreeInterceptBetween"), transpiler: patch);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[RimCalamity] Eye blood collision hook failed: " + ex, 47050701);
            }
        }

        // Vanilla stray-shot checks ignore every obstacle within five cells of
        // the muzzle. This fixed-direction boss volley must remain dodgeable by
        // position at close range too. Preserve native object, shield and hit
        // checks, changing only that distance multiplier for this projectile.
        private static float BloodDistanceFactor(Vector3 origin, IntVec3 cell, Projectile projectile)
            => projectile is EyeBloodBolt ? 1f : VerbUtility.InterceptChanceFactorFromDistance(origin, cell);

        private static IEnumerable<CodeInstruction> UseBloodDistanceFactor(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo native = AccessTools.Method(typeof(VerbUtility), "InterceptChanceFactorFromDistance");
            MethodInfo replacement = AccessTools.Method(typeof(EyeBloodBolt), nameof(BloodDistanceFactor));
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(native))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Call, replacement);
                }
                else yield return instruction;
            }
        }

        public override int UpdateRateTicks => 1;

        public void LaunchForward(EyeOfCthulhu owner, Vector3 start, Vector3 direction)
        {
            direction = direction.Yto0().normalized;
            Vector3 end = start;
            for (float distance = .25f; distance <= EyeOfCthulhu.BloodRange; distance += .25f)
            {
                Vector3 probe = start + direction * distance;
                if (!InsideMargin(probe)) break;
                end = probe;
            }
            if ((end - start).sqrMagnitude < .01f) { Destroy(DestroyMode.Vanish); return; }
            var cellTarget = new LocalTargetInfo(end.ToIntVec3());
            Launch(owner, start, cellTarget, cellTarget, ProjectileHitFlags.All, true);
            // Avoid the native random cell offset changing this three-way fan.
            origin = start.Yto0();
            destination = end.Yto0();
            ticksToImpact = Mathf.CeilToInt(StartingTicksToImpact);
        }

        private bool InsideMargin(Vector3 point) => Map != null &&
            point.x >= 1f && point.z >= 1f && point.x < Map.Size.x - 1f && point.z < Map.Size.z - 1f;

        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned && !Destroyed; i++)
            {
                if (Launcher is EyeOfCthulhu owner &&
                    (owner.Dead || owner.Destroyed || !owner.Spawned || owner.Map != Map))
                { Destroy(DestroyMode.Vanish); return; }
                int remaining = ticksToImpact;
                Vector3 next;
                try { ticksToImpact--; next = ExactPosition; }
                finally { ticksToImpact = remaining; }
                if (!InsideMargin(next)) { Destroy(DestroyMode.Vanish); return; }
                base.TickInterval(1);
            }
        }
    }
}
