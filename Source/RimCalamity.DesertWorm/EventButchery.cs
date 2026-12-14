using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Origin is stored on the pawn, so it survives death, hauling, event cleanup and saves.
    // No map component, corpse registry or recurring scan is needed.
    [StaticConstructorOnStartup]
    public static class EventButchery
    {
        private static readonly HediffDef Origin = DefDatabase<HediffDef>.GetNamed("RC_BloodMoonOrigin");
        private static readonly ThingDef BloodOrb = DefDatabase<ThingDef>.GetNamed("RC_BloodOrb");

        static EventButchery()
        {
            new Harmony("cross.rimcalamity.eventbutchery").Patch(
                AccessTools.Method(typeof(Corpse), nameof(Corpse.ButcherProducts)),
                prefix: new HarmonyMethod(typeof(EventButchery), nameof(BeforeButcher)));
        }

        public static void MarkBloodMoonShambler(Pawn pawn)
        {
            if (pawn.health.hediffSet.GetFirstHediffOfDef(Origin) == null)
                pawn.health.AddHediff(Origin);
        }

        public static bool IsBloodMoonShambler(Pawn pawn) => pawn != null &&
            (pawn.health.hediffSet.GetFirstHediffOfDef(Origin) != null ||
             // Legacy event shamblers have no marker. This faction generates no other native mutants.
             (pawn.IsShambler && pawn.Faction?.def.defName == "RC_EventInvaders"));

        public static bool CanExtract(Corpse corpse)
        {
            if (corpse?.InnerPawn == null || corpse.GetRotStage() == RotStage.Dessicated) return false;
            string name = corpse.InnerPawn.def.defName;
            return name == "RC_Drippler" || name == "RC_ZombieMerman" ||
                   name == "RC_WanderingEyeFish" || IsBloodMoonShambler(corpse.InnerPawn);
        }

        private static bool BeforeButcher(Corpse __instance, Pawn butcher, float efficiency, ref IEnumerable<Thing> __result)
        {
            if (!IsBloodMoonShambler(__instance.InnerPawn)) return true;
            // Bypass human meat and human-butchering history only for event-origin shamblers.
            // Other races use their ordinary XML butcherProducts and native meat yield.
            __result = ShamblerProducts(__instance, butcher, efficiency);
            return false;
        }

        private static IEnumerable<Thing> ShamblerProducts(Corpse corpse, Pawn butcher, float efficiency)
        {
            if (corpse.GetRotStage() == RotStage.Dessicated) yield break;
            int count = GenMath.RoundRandom(2f * efficiency);
            count = GenMath.RoundRandom(count * Find.Storyteller.difficulty.butcherYieldFactor);
            if (count > 0)
            {
                Thing orb = ThingMaker.MakeThing(BloodOrb);
                orb.stackCount = count;
                yield return orb;
            }
            if (butcher?.Spawned == true && corpse.InnerPawn.RaceProps.BloodDef != null)
                FilthMaker.TryMakeFilth(butcher.Position, butcher.Map, corpse.InnerPawn.RaceProps.BloodDef);
        }
    }

    // A mandatory disallowed filter: ordinary corpses never become bill ingredients.
    // Runtime checks are necessary because native humans and shamblers share Corpse_Human.
    public sealed class SpecialThingFilterWorker_NotBloodMoonCorpse : SpecialThingFilterWorker
    {
        public override bool Matches(Thing thing) => !EventButchery.CanExtract(thing as Corpse);
        public override bool CanEverMatch(ThingDef def) => def.IsCorpse;
    }
}
