using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class OldOnesArmyProgress : GameComponent
    {
        private bool unlocked, tierOneCleared, starterRewardClaimed, firstVictoryRewardClaimed;
        private bool migrationChecked;
        private int nextEncounterId = 1;
        public OldOnesArmyProgress(Game game) { }
        public static OldOnesArmyProgress Current => Verse.Current.Game?.GetComponent<OldOnesArmyProgress>();
        public bool Unlocked { get { DiscoverLegacyVictory(); return unlocked; } }
        public bool TierOneCleared => tierOneCleared;
        public bool StarterRewardClaimed => starterRewardClaimed;
        public bool FirstVictoryRewardClaimed => firstVictoryRewardClaimed;
        public int AllocateEncounterId() => nextEncounterId++;
        public void NotifyBossVictory(string table)
        {
            if (table != "RC_Reward_EaterOfWorlds" && table != "RC_Reward_BrainOfCthulhu") return;
            bool first = !unlocked; unlocked = true;
            if (first) Messages.Message("旧日军团已解锁：可建造埃特尼亚水晶座", MessageTypeDefOf.PositiveEvent, false);
        }
        private void DiscoverLegacyVictory()
        {
            if (unlocked || Verse.Current.Game == null) return;
            if (DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_EaterOfWorlds")?.IsFinished == true ||
                DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_BrainOfCthulhu")?.IsFinished == true)
            { unlocked = true; return; }
            if (migrationChecked) return;
            migrationChecked = true;
            foreach (Map map in Find.Maps)
            {
                BossRewardQueue rewards = map.GetComponent<BossRewardQueue>();
                if (rewards?.HasSettledTable("RC_Reward_EaterOfWorlds") == true || rewards?.HasSettledTable("RC_Reward_BrainOfCthulhu") == true)
                { unlocked = true; return; }
            }
        }
        public void NotifyTierOneVictory() { unlocked = true; tierOneCleared = true; }
        public bool TryClaimStarterRewards(Map map, IntVec3 cell)
        {
            if (!Unlocked || starterRewardClaimed || map == null || !cell.InBounds(map)) return false;
            starterRewardClaimed = true;
            map.GetComponent<BossRewardQueue>().QueueItem("RC_DefenderMedal", 10, cell, true);
            return true;
        }
        public bool TryClaimFirstVictoryRewards(Map map, IntVec3 cell, ThingDef accessory)
        {
            if (!tierOneCleared || firstVictoryRewardClaimed || map == null || !cell.InBounds(map) ||
                accessory == null || accessory.defName != "RC_ApprenticeScarf" && accessory.defName != "RC_SquireShield") return false;
            if (DefDatabase<ThingDef>.GetNamedSilentFail("RC_WarTable") == null) return false;
            firstVictoryRewardClaimed = true;
            BossRewardQueue queue = map.GetComponent<BossRewardQueue>();
            queue.QueueItem("RC_WarTable", 1, cell, true);
            queue.QueueItem(accessory.defName, 1, cell, true);
            return true;
        }
        public override void GameComponentTick() { if (!migrationChecked) DiscoverLegacyVictory(); }
        public override void ExposeData()
        {
            Scribe_Values.Look(ref unlocked, "rcOoaUnlocked");
            Scribe_Values.Look(ref tierOneCleared, "rcOoaTierOneCleared");
            Scribe_Values.Look(ref starterRewardClaimed, "rcOoaStarterRewardClaimed");
            Scribe_Values.Look(ref firstVictoryRewardClaimed, "rcOoaFirstVictoryRewardClaimed");
            Scribe_Values.Look(ref nextEncounterId, "rcOoaNextEncounterId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) nextEncounterId = Math.Max(1, nextEncounterId);
        }
    }

    [StaticConstructorOnStartup]
    internal static class OldOnesArmyVictoryHook
    {
        static OldOnesArmyVictoryHook() => new Harmony("cross.rimcalamity.oldonesarmy.progression").Patch(
            AccessTools.Method(typeof(BossRewardQueue), "TryAward"),
            postfix: new HarmonyMethod(typeof(OldOnesArmyVictoryHook), nameof(Awarded)));
        private static void Awarded(BossRewardTableDef __0, bool __result)
        { if (__result) OldOnesArmyProgress.Current?.NotifyBossVictory(__0.defName); }
    }

    public sealed class PlaceWorker_EterniaCrystalGate : PlaceWorker
    {
        public override bool IsBuildDesignatorVisible(BuildableDef def) =>
            DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_BrainOfCthulhu")?.IsFinished == true ||
            DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_EaterOfWorlds")?.IsFinished == true;
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null) =>
            OldOnesArmyProgress.Current?.Unlocked == true ? AcceptanceReport.WasAccepted :
                "需要先击败世界吞噬者或克苏鲁之脑中的任意一个，解锁埃特尼亚水晶";
    }
    public sealed class PlaceWorker_SlimeKingGate : PlaceWorker
    {
        private static bool GateOpen => PrehardEventWorld.Current?.KingSlimeUnlocked == true;
        public override bool IsBuildDesignatorVisible(BuildableDef def) => GateOpen;
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null) =>
            GateOpen ? AcceptanceReport.WasAccepted : "需要先击败史莱姆王";
    }
    public sealed class PlaceWorker_EyeOfCthulhuGate : PlaceWorker
    {
        private static bool GateOpen => PrehardEventWorld.Current?.EyeUnlocked == true;
        public override bool IsBuildDesignatorVisible(BuildableDef def) => GateOpen;
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null) =>
            GateOpen ? AcceptanceReport.WasAccepted : "需要先击败克苏鲁之眼";
    }
    public sealed class RecipeWorker_SlimeKingGate : RecipeWorker
    {
        public override bool AvailableOnNow(Thing thing, BodyPartRecord part = null) => PrehardEventWorld.Current?.KingSlimeUnlocked == true;
        public override AcceptanceReport AvailableReport(Thing thing, BodyPartRecord part = null) =>
            AvailableOnNow(thing, part) ? AcceptanceReport.WasAccepted : "需要先击败史莱姆王";
    }
    public sealed class RecipeWorker_EterniaCrystalGate : RecipeWorker
    {
        public override bool AvailableOnNow(Thing thing, BodyPartRecord part = null) => OldOnesArmyProgress.Current?.Unlocked == true;
        public override AcceptanceReport AvailableReport(Thing thing, BodyPartRecord part = null) =>
            AvailableOnNow(thing, part) ? AcceptanceReport.WasAccepted : "需要先击败世界吞噬者或克苏鲁之脑";
    }
}
