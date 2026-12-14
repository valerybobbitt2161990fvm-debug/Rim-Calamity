using RimWorld;
using Verse;

namespace RimCalamity
{
    // World-wide milestone, independent of disposable expedition maps.
    public sealed class SunkenSeaFaunaProgress : GameComponent
    {
        public const float PolypLauncherDropChance = .25f;
        private bool giantClamDefeated;
        private bool seaKingIntroduced; // Retained only to round-trip older saves.
        private int giantClamVictories;
        public bool GiantClamDefeated => giantClamDefeated;
        public int GiantClamVictories => giantClamVictories;
        public SunkenSeaFaunaProgress(Game game) { }

        // Earlier callers reported victories without a pawn ID; keep that entry point for other mods.
        public static void NotifyGiantClamDefeated(Map map, IntVec3 cell)
        {
            if (map == null) return;
            int victories = Current.Game.GetComponent<SunkenSeaFaunaProgress>().GiantClamVictories;
            NotifyGiantClamDefeated(map, cell, -1 - victories);
        }

        public static void NotifyGiantClamDefeated(Map map, IntVec3 cell, int encounterId)
        {
            if (map == null || !BossRewardTableDefOf.RC_Reward_GiantClam.TryAward(map, encounterId, cell, placeImmediately: true)) return;
            // The shared reward ledger rejects a repeated encounter before this optional roll.
            if (Rand.Chance(PolypLauncherDropChance))
                map.GetComponent<BossRewardQueue>().QueueItem("RC_PolypLauncher", 1, cell, placeImmediately: true);
            var progress = Current.Game.GetComponent<SunkenSeaFaunaProgress>();
            bool first = !progress.giantClamDefeated;
            progress.giantClamDefeated = true;
            progress.giantClamVictories++;
            Find.LetterStack.ReceiveLetter("巨像蛤已被击败",
                first ? "巨像蛤的外壳终于安静下来，沉沦之海恢复了平静" :
                    "这片沉沦之海中的巨像蛤已被击败",
                LetterDefOf.PositiveEvent, new TargetInfo(cell, map));
        }

        public static void NotifyNaturalClamDefeated(Map map, IntVec3 cell)
        {
            if (map != null)
                map.GetComponent<BossRewardQueue>().QueueItem("RC_SeaStoneBlocks", Rand.RangeInclusive(8, 12), cell, placeImmediately: true);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref giantClamDefeated, "rimCalamityGiantClamDefeated");
            Scribe_Values.Look(ref giantClamVictories, "rimCalamityGiantClamVictories");
            Scribe_Values.Look(ref seaKingIntroduced, "rimCalamitySeaKingIntroduced");
        }
    }

    public sealed class SunkenSeaFaunaRewards : LegacyBossRewardStacks
    {
        public SunkenSeaFaunaRewards(Map map) : base(map, "seaFaunaPendingRewards", "seaFaunaRewardCells") { }
    }
}
