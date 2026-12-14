using Verse;

namespace RimCalamity
{
    public sealed class EyeCthulhuRewards : LegacyBossRewardStacks
    {
        public EyeCthulhuRewards(Map map) : base(map, "eyePendingRewards", "eyeRewardCells",
            "eyeRewardedPawnIds", "RC_Reward_EyeOfCthulhu") { }

        internal void QueueVictory(int pawnId, IntVec3 cell)
            => BossRewardTableDefOf.RC_Reward_EyeOfCthulhu.TryAward(map, pawnId, cell, placeImmediately: true);
    }
}
