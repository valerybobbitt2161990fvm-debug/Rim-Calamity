using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Apparel_RocketBoots : Apparel_SkyMobility
    {
        protected override float Range => 6f;
        protected override bool LowFlight => true;
        protected override string CommandKey => "RC_RocketBootsFlight";
        protected override string FlyerDefName => "RC_FledglingFlyer";
    }

    public sealed class Hediff_AccessorySprint : Hediff_BasicAccessory
    {
        internal const int WarmupTicks = 120;
        private const int CheckInterval = 15;
        private int elapsed, movingTicks;

        internal override void Bind(Apparel apparel)
        {
            if (source != apparel)
            {
                elapsed = movingTicks = 0;
                Severity = .1f;
            }
            base.Bind(apparel);
        }

        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            elapsed += delta;
            if (elapsed < CheckInterval) return;
            int period = Mathf.Min(elapsed, CheckInterval);
            elapsed = 0;
            var path = pawn?.pather;
            bool walking = !ShouldRemove && pawn.Spawned && !pawn.Downed && !pawn.Suspended &&
                pawn.GetPosture() == PawnPosture.Standing && pawn.stances?.stunner?.Stunned != true &&
                path?.MovingNow == true && path.MovedRecently(CheckInterval) &&
                path.NextCellDoorToWaitForOrManuallyOpen() == null;
            movingTicks = walking ? Mathf.Min(WarmupTicks, movingTicks + period) : 0;
            float desired = movingTicks >= WarmupTicks ? 1f : .1f;
            // A stage change invalidates native stat caches. Ordinary checks never
            // dirty stats; only reaching sprint speed or stopping does so.
            if (Severity != desired) Severity = desired;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref elapsed, "accessorySprintElapsed");
            Scribe_Values.Look(ref movingTicks, "accessorySprintMovingTicks");
        }
    }
}
