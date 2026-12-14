using Verse;

namespace RimCalamity
{
    public sealed class KingSlimeRewards : LegacyBossRewardStacks
    {
        public KingSlimeRewards(Map map) : base(map, "kingSlimePendingRewards", "kingSlimeRewardCells",
            "kingSlimeRewardedPawnIds", "RC_Reward_KingSlime") { }

        internal void QueueVictory(int pawnId, IntVec3 cell)
            => BossRewardTableDefOf.RC_Reward_KingSlime.TryAward(map, pawnId, cell, placeImmediately: true);
    }
}
