using System.Collections.Generic;
using UnityEngine;
using Verse;
using Verse.AI;
using RimWorld;

namespace RimCalamity
{
    // A normal job, keeping the wearer spawned on a walkable ground cell throughout.
    public sealed class JobDriver_CthulhuShieldDash : JobDriver
    {
        private bool initialized, finished, rebounding;
        private Vector3 ground, direction;
        private float remaining;
        private int elapsed;
        internal Apparel_CthulhuShield Shield => job?.GetTarget(TargetIndex.B).Thing as Apparel_CthulhuShield;
        internal bool Active => initialized && !finished && pawn?.Spawned == true && Shield?.Wearer == pawn;
        internal Vector3 Ground => ground;
        internal Vector3 Facing => direction;
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override IEnumerable<Toil> MakeNewToils()
        {
            collideWithPawns = false;
            var move = new Toil { defaultCompleteMode = ToilCompleteMode.Never, socialMode = RandomSocialMode.Off };
            move.initAction = Begin;
            move.tickIntervalAction = delta =>
            {
                for (int i = 0; i < delta && !finished; ++i) Step();
            };
            move.AddFinishAction(() =>
            {
                finished = true;
                if (pawn?.Spawned == true) pawn.Notify_Teleported(false, true);
            });
            yield return move;
        }

        private void Begin()
        {
            if (initialized) return; // Loaded in-flight jobs retain their phase and consumed cooldown.
            var shield = Shield;
            if (shield == null || !shield.CanUse(pawn, true) || !shield.ValidDestination(pawn, job.targetA.Cell))
            { Finish(JobCondition.Incompletable); return; }
            pawn.pather?.StopDead();
            ground = pawn.Position.ToVector3Shifted().Yto0();
            Vector3 delta = (job.targetA.Cell.ToVector3Shifted() - ground).Yto0();
            remaining = Mathf.Min(Apparel_CthulhuShield.DashRange, delta.magnitude);
            direction = delta.normalized;
            initialized = true;
            shield.CommitCooldown();
        }

        private void Step()
        {
            if (!initialized || !pawn.Spawned || pawn.Dead || pawn.Downed || pawn.stances?.stunner?.Stunned == true ||
                Shield?.Wearer != pawn || Shield.Destroyed || (pawn.Position.ToVector3Shifted().Yto0() - ground).sqrMagnitude > 2f)
            { Finish(JobCondition.Incompletable); return; }
            pawn.pather?.StopDead();
            // ~0.3 s for a full six-cell rush, then a short, separately animated recoil.
            float step = Mathf.Min(remaining, rebounding ? .16f : .34f);
            Vector3 travel = rebounding ? -direction : direction;
            int samples = Mathf.Max(1, Mathf.CeilToInt(step / .08f));
            float slice = step / samples;
            for (int i = 0; i < samples; i++)
            {
                Vector3 next = ground + travel * slice;
                if (!rebounding)
                {
                    Thing hit = CthulhuShieldCollision.FirstHit(pawn, ground, next, out float fraction);
                    if (hit != null)
                    {
                        Vector3 impact = Vector3.Lerp(ground, next, fraction);
                        if (CthulhuShieldCollision.OpenStep(pawn, ground, impact)) MoveTo(impact);
                        // Set recoil before damage: the hit may kill, transform or remove its recipient.
                        rebounding = true;
                        remaining = Apparel_CthulhuShield.ReboundDistance;
                        FleckMaker.ThrowMicroSparks(ground, pawn.Map);
                        hit.TakeDamage(new DamageInfo(DamageDefOf.Blunt, Apparel_CthulhuShield.ImpactDamage, 0f,
                            direction.AngleFlat(), pawn, weapon: Shield.def));
                        return;
                    }
                }
                if (!CthulhuShieldCollision.OpenStep(pawn, ground, next))
                { Finish(JobCondition.Succeeded); return; }
                MoveTo(next);
                remaining -= slice;
            }
            elapsed++;
            if (elapsed % 3 == 0) FleckMaker.ThrowDustPuff(ground, pawn.Map, .35f);
            if (remaining < .001f) Finish(JobCondition.Succeeded);
        }

        private void MoveTo(Vector3 point)
        {
            ground = point.Yto0();
            IntVec3 cell = ground.ToIntVec3();
            if (pawn.Position != cell) { pawn.Position = cell; pawn.Notify_Teleported(false, true); }
            pawn.Rotation = Rot4.FromAngleFlat(direction.AngleFlat());
        }

        private void Finish(JobCondition condition)
        {
            if (finished) return;
            finished = true;
            EndJobWith(condition);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref initialized, "shieldDashInitialized");
            Scribe_Values.Look(ref finished, "shieldDashFinished");
            Scribe_Values.Look(ref rebounding, "shieldDashRebounding");
            Scribe_Values.Look(ref ground, "shieldDashGround");
            Scribe_Values.Look(ref direction, "shieldDashDirection");
            Scribe_Values.Look(ref remaining, "shieldDashRemaining");
            Scribe_Values.Look(ref elapsed, "shieldDashElapsed");
        }
    }
}
