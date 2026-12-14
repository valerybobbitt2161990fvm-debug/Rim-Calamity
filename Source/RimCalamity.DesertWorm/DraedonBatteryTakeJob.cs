using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class JobDriver_TakeDraedonPowerCells : JobDriver
    {
        private const int WithdrawalTicks = 60;

        private Building Factory => job.targetA.Thing as Building;

        public override bool TryMakePreToilReservations(bool errorOnFailed) =>
            CanWithdraw() && pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOnBurningImmobile(TargetIndex.A);
            this.FailOn(() => !CanWithdraw());

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.WaitWith(TargetIndex.A, WithdrawalTicks, useProgressBar: true,
                face: TargetIndex.A, pathEndMode: PathEndMode.Touch);
            yield return Toils_General.Do(CompleteWithdrawal);
        }

        private bool CanWithdraw() =>
            pawn.Faction == Faction.OfPlayer &&
            Factory is { Spawned: true } factory &&
            factory.Map == pawn.Map && factory.Faction == Faction.OfPlayer &&
            !factory.IsForbidden(pawn) &&
            factory.TryGetComp<CompDraedonBatteryFactory>() is { StoredCells: > 0 };

        private void CompleteWithdrawal()
        {
            if (!CanWithdraw() ||
                !pawn.CanReachImmediate(job.targetA, PathEndMode.Touch) ||
                !Factory.TryGetComp<CompDraedonBatteryFactory>().TryWithdraw(pawn))
                EndJobWith(JobCondition.Incompletable);
        }
    }
}
