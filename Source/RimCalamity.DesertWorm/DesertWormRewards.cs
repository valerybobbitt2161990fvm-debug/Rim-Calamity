using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed partial class DesertWorm
    {
        private void DropDefeatRewards(Map map, IntVec3 cell)
        {
            bool awarded = false;
            BossRewardQueue.RunWithDifficulty(EncounterDifficulty,
                () => awarded = BossRewardTableDefOf.RC_Reward_DesertScourge.TryAward(map, thingIDNumber, cell, placeImmediately: true));
            if (!awarded) return;
            SummonerLootProgress.NotifyDesertScourgeDefeated();
            Find.LetterStack.ReceiveLetter("RC_DesertWorm_Defeated".Translate(),
                "RC_DesertWorm_DefeatedText".Translate(), LetterDefOf.PositiveEvent, new TargetInfo(cell, map));
        }
    }

    public sealed class DesertWormRewards : LegacyBossRewardStacks
    {
        public DesertWormRewards(Map map) : base(map, "desertWormPendingRewards", "desertWormRewardCells") { }
    }
}
