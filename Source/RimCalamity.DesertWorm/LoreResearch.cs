using System.Collections.Generic;
using HarmonyLib;
using RimCalamity;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class LoreResearchExtension : DefModExtension { }

    // OR-gated research prerequisite (unlocks when ANY listed lore research is finished).
    public sealed class AnyResearchPrerequisite : DefModExtension
    {
        public List<string> anyOfResearch;
    }

    // Read-only progression nodes: normal research benches must not bypass the lore item.
    [StaticConstructorOnStartup]
    public static class LoreResearchGate
    {
        private static Dictionary<string, List<Def>> extraUnlockedByResearch;

        static LoreResearchGate()
        {
            var harmony = new Harmony("cross.rimcalamity.loreresearch");
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(ResearchProjectDef), nameof(ResearchProjectDef.CanStartNow)),
                postfix: new HarmonyMethod(typeof(LoreResearchGate), nameof(CanStart)));
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(RecipeDef), nameof(RecipeDef.AvailableNow)),
                postfix: new HarmonyMethod(typeof(LoreResearchGate), nameof(RecipeAvailable)));
            harmony.Patch(
                AccessTools.Method(typeof(RecipeWorker), nameof(RecipeWorker.AvailableOnNow)),
                postfix: new HarmonyMethod(typeof(LoreResearchGate), nameof(WorkerAvailable)));
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(ResearchProjectDef), nameof(ResearchProjectDef.UnlockedDefs)),
                postfix: new HarmonyMethod(typeof(LoreResearchGate), nameof(AppendAnyResearchUnlocks)));
        }

        private static AnyResearchPrerequisite GateFor(RecipeDef recipe)
        {
            var direct = recipe?.GetModExtension<AnyResearchPrerequisite>();
            if (direct != null) return direct;
            return recipe?.products is { Count: 1 } products
                ? products[0].thingDef?.GetModExtension<AnyResearchPrerequisite>()
                : null;
        }

        public static bool IsRecipeUnlocked(RecipeDef recipe)
        {
            AnyResearchPrerequisite gate = GateFor(recipe);
            if (gate?.anyOfResearch == null || gate.anyOfResearch.Count == 0) return true;
            for (int i = 0; i < gate.anyOfResearch.Count; i++)
            {
                string defName = gate.anyOfResearch[i];
                if (!defName.NullOrEmpty() &&
                    DefDatabase<ResearchProjectDef>.GetNamedSilentFail(defName)?.IsFinished == true)
                    return true;
            }
            return false;
        }

        private static Dictionary<string, List<Def>> GetExtraUnlockedMap()
        {
            if (extraUnlockedByResearch != null) return extraUnlockedByResearch;
            var map = new Dictionary<string, List<Def>>();
            void Register(Def def, AnyResearchPrerequisite ext)
            {
                if (ext?.anyOfResearch == null) return;
                for (int i = 0; i < ext.anyOfResearch.Count; i++)
                {
                    string key = ext.anyOfResearch[i];
                    if (key.NullOrEmpty()) continue;
                    if (!map.TryGetValue(key, out List<Def> list))
                        map[key] = list = new List<Def>();
                    if (!list.Contains(def)) list.Add(def);
                }
            }
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
                Register(def, def.GetModExtension<AnyResearchPrerequisite>());
            foreach (RecipeDef def in DefDatabase<RecipeDef>.AllDefsListForReading)
                Register(def, def.GetModExtension<AnyResearchPrerequisite>());
            extraUnlockedByResearch = map;
            return map;
        }

        private static void CanStart(ResearchProjectDef __instance, ref bool __result)
        {
            if (__instance.GetModExtension<LoreResearchExtension>() != null) __result = false;
        }

        private static void RecipeAvailable(RecipeDef __instance, ref bool __result)
        {
            if (__result && !IsRecipeUnlocked(__instance)) __result = false;
        }

        private static void WorkerAvailable(RecipeWorker __instance, ref bool __result)
        {
            if (__result && !IsRecipeUnlocked(__instance.recipe)) __result = false;
        }

        private static void AppendAnyResearchUnlocks(ResearchProjectDef __instance, List<Def> __result)
        {
            if (__instance == null || __result == null) return;
            if (!GetExtraUnlockedMap().TryGetValue(__instance.defName, out List<Def> extras)) return;
            for (int i = 0; i < extras.Count; i++)
                if (!__result.Contains(extras[i])) __result.Add(extras[i]);
        }
    }

    public sealed class CompProperties_ResearchTale : CompProperties_ReadableTale
    {
        public ResearchProjectDef research;
        public CompProperties_ResearchTale() { compClass = typeof(CompResearchTale); }
    }

    public sealed class CompResearchTale : ThingComp_ReadableTale
    {
        public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn selPawn)
        {
            foreach (FloatMenuOption option in base.CompFloatMenuOptions(selPawn))
            {
                var original = option.action;
                if (original != null)
                    option.action = delegate
                    {
                        original();
                        ResearchProjectDef research = ((CompProperties_ResearchTale)props).research;
                        if (selPawn?.Faction != Faction.OfPlayer || research == null || research.IsFinished) return;
                        Find.ResearchManager.FinishProject(research, doCompletionDialog: false);
                        if (research.IsFinished)
                            Find.LetterStack.ReceiveLetter("RC_LoreResearchLetterTitle".Translate(research.LabelCap),
                                "RC_LoreResearchUnlocked".Translate(research.LabelCap), LetterDefOf.PositiveEvent, parent);
                    };
                yield return option;
            }
        }
    }
}
