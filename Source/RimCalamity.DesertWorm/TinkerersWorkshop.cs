using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    public static class TinkerersWorkshopRules
    {
        public static readonly HashSet<string> Recipes = new()
        {
            "Make_RC_JellyChargedBattery", "Make_RC_SpiritGlyph",
            "RC_MakeDivingHelmet", "RC_MakeFlipper", "RC_MakeJellyfishNecklace",
            "RC_MakeDivingGear", "RC_MakeJellyfishDivingGear"
        };
        static TinkerersWorkshopRules()
        {
            var harmony = new Harmony("cross.rimcalamity.tinkerers.workshop");
            harmony.Patch(AccessTools.Method(typeof(Bill_Production), nameof(Bill_Production.ShouldDoNow)),
                postfix: new HarmonyMethod(typeof(TinkerersWorkshopRules), nameof(AllowBill)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Bill), nameof(Bill.CanFinishNow)),
                postfix: new HarmonyMethod(typeof(TinkerersWorkshopRules), nameof(AllowBill)));
            harmony.Patch(AccessTools.Method(typeof(JobDriver_DoBill), "MakeNewToils"),
                postfix: new HarmonyMethod(typeof(TinkerersWorkshopRules), nameof(CheckJob)));
        }
        public static bool WrongBench(Bill bill) => bill?.recipe != null && Recipes.Contains(bill.recipe.defName) &&
            bill.billStack?.billGiver is Thing table && table.def.defName != "RC_TinkerersWorkshop";
        private static void AllowBill(Bill __instance, ref bool __result)
        { if (__result && WrongBench(__instance)) __result = false; }
        private static void CheckJob(JobDriver_DoBill __instance) =>
            __instance.FailOn(() => WrongBench(__instance.job?.bill));
    }

    // Keep old production plans and unfinished items, but stop obsolete benches
    // from running them after the recipes have moved. Runs once per map load.
    public sealed class TinkerersBillMigration : MapComponent
    {
        private bool pending;
        public TinkerersBillMigration(Map map) : base(map) { }
        public override void FinalizeInit() { pending = true; }
        public override void MapComponentTick()
        {
            if (!pending) return;
            pending = false;
            int count = 0;
            foreach (Thing thing in map.listerThings.AllThings)
                if (thing is Building_WorkTable table)
                    foreach (Bill bill in table.BillStack.Bills)
                        if (TinkerersWorkshopRules.WrongBench(bill) && !bill.suspended)
                        { bill.suspended = true; count++; }
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (pawn.CurJob?.def == JobDefOf.DoBill && TinkerersWorkshopRules.WrongBench(pawn.CurJob.bill))
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            if (count > 0)
                Messages.Message("RC_TinkererBillsMoved".Translate(count), MessageTypeDefOf.NeutralEvent, false);
        }
    }
}
