using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class JobDriver_InstallDraedonDecryptionComputer : JobDriver
    {
        private const int InstallationTicks = 600;

        private Building_DraedonCodebreaker Station => job.targetB.Thing as Building_DraedonCodebreaker;
        private ThingDef RequiredUpgrade => job.def == DraedonDecryptionDefOf.RC_InstallDraedonDecryptionComputer
            ? DraedonDecryptionDefOf.RC_DraedonDecryptionComputer : job.targetA.Thing?.def;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing component = job.targetA.Thing;
            return CanInstallAtStation() && job.count == 1 &&
                   component?.def == RequiredUpgrade &&
                   component.Spawned && component.Map == pawn.Map && !component.IsForbidden(pawn) &&
                   pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed) &&
                   pawn.Reserve(job.targetA, job, stackCount: 1, errorOnFailed: errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            this.FailOnDespawnedNullOrForbidden(TargetIndex.B);
            this.FailOnBurningImmobile(TargetIndex.B);
            this.FailOn(() => !CanInstallAtStation());

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch)
                .FailOnDespawnedNullOrForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A, failIfStackCountLessThanJobCount: true);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.InteractionCell);
            yield return Toils_General.WaitWith(TargetIndex.B, InstallationTicks, useProgressBar: true,
                    face: TargetIndex.B, pathEndMode: PathEndMode.InteractionCell)
                .FailOn(() => !HasCarriedUpgrade());
            yield return Toils_General.Do(CompleteInstallation);
        }

        private bool CanInstallAtStation()
        {
            ThingDef upgrade = RequiredUpgrade;
            return upgrade != null && pawn.Faction == Faction.OfPlayer &&
                   Station is { Spawned: true } station && station.NextUpgrade == upgrade &&
                   station.Map == pawn.Map && station.Faction == Faction.OfPlayer &&
                   !station.IsForbidden(pawn);
        }

        private bool HasCarriedUpgrade()
        {
            Thing component = pawn.carryTracker.CarriedThing;
            return component != null && component == job.targetA.Thing &&
                   component.def == RequiredUpgrade;
        }

        private void CompleteInstallation()
        {
            if (!CanInstallAtStation() || !HasCarriedUpgrade() || pawn.Position != Station.InteractionCell ||
                !Station.InstallUpgrade(pawn.carryTracker.CarriedThing))
                EndJobWith(JobCondition.Incompletable);
        }
    }
}
