using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Unlike GiveHediff, drinking another bottle refreshes one bounded timer instead
    // of merging severity or extending a duration indefinitely. Native disappears
    // comps serialize the remaining duration and remove the buff normally on expiry.
    public sealed class IngestionOutcomeDoer_PurePotion : IngestionOutcomeDoer
    {
        public HediffDef hediffDef;
        public const int DurationTicks = 30000;

        protected override void DoIngestionOutcomeSpecial(Pawn pawn, Thing ingested, int ingestedCount)
        {
            if (pawn?.health?.hediffSet == null || pawn.Dead || hediffDef == null) return;
            Hediff kept = null;
            var hediffs = pawn.health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                if (hediffs[i].def != hediffDef) continue;
                if (kept == null) kept = hediffs[i];
                else pawn.health.RemoveHediff(hediffs[i]);
            }
            if (kept == null)
            {
                kept = HediffMaker.MakeHediff(hediffDef, pawn);
                pawn.health.AddHediff(kept);
            }
            kept.Severity = 1f;
            HediffComp_Disappears expires = kept.TryGetComp<HediffComp_Disappears>();
            if (expires != null) expires.SetDuration(DurationTicks);
            else Log.ErrorOnce("[RimCalamity] Pure potion buff is missing its duration: " + hediffDef.defName, 39120511);
        }
    }

    [StaticConstructorOnStartup]
    internal static class BloodPotions
    {
        private static readonly HediffDef Gills = DefDatabase<HediffDef>.GetNamed("RC_GillsPotionBuff");
        private static readonly HediffDef Sulphurskin = DefDatabase<HediffDef>.GetNamed("RC_SulphurskinPotionBuff");
        private static readonly HediffDef NightOwl = DefDatabase<HediffDef>.GetNamed("RC_NightOwlPotionBuff");
        private static readonly AccessTools.StructFieldRef<ShotReport, float> DarknessOffset =
            AccessTools.StructFieldRefAccess<ShotReport, float>("offsetFromDarkness");

        static BloodPotions()
        {
            var harmony = new Harmony("cross.rimcalamity.purePotions");
            harmony.Patch(AccessTools.Method(typeof(OxygenUtility), nameof(OxygenUtility.ConsumeFactor)),
                postfix: new HarmonyMethod(typeof(BloodPotions), nameof(ReduceOxygenUse)));
            harmony.Patch(AccessTools.Method(typeof(StatPart_Glow), "FactorFromGlow"),
                postfix: new HarmonyMethod(typeof(BloodPotions), nameof(RemoveDarkWorkPenalty)));
            harmony.Patch(AccessTools.Method(typeof(ShotReport), nameof(ShotReport.HitReportFor)),
                postfix: new HarmonyMethod(typeof(BloodPotions), nameof(RemoveDarkTargetPenalty)));
        }

        private static bool HasBuff(Pawn pawn, HediffDef def)
        {
            if (def == null || pawn == null || pawn.Dead) return false;
            Hediff buff = pawn.health?.hediffSet?.GetFirstHediffOfDef(def);
            return buff != null && buff.Severity > 0f;
        }

        internal static float SulphurFactor(Pawn pawn) => HasBuff(pawn, Sulphurskin) ? .5f : 1f;

        private static void ReduceOxygenUse(Pawn pawn, ref float __result)
        {
            // This same existing method drives oxygen drain, estimates and return
            // routing. Multiplication retains layer depth and equipment costs.
            if (__result > 0f && HasBuff(pawn, Gills)) __result *= .5f;
        }

        private static void RemoveDarkWorkPenalty(StatPart_Glow __instance, Thing t, ref float __result)
        {
            // Only the affected pawn's negative glow factor changes. No light is
            // emitted and Abyss/Anomaly darkness, allies and buildings are unchanged.
            if (__instance.parentStat != StatDefOf.MoveSpeed && __instance.parentStat != StatDefOf.WorkSpeedGlobal) return;
            if (__result < 1f && t is Pawn pawn && HasBuff(pawn, NightOwl)) __result = 1f;
        }

        private static void RemoveDarkTargetPenalty(Thing caster, LocalTargetInfo target, ref ShotReport __result)
        {
            if (!(caster is Pawn pawn) || !target.HasThing || !HasBuff(pawn, NightOwl)) return;
            ref float offset = ref DarknessOffset(ref __result);
            if (offset >= 0f) return;
            Thing targetThing = target.Thing;
            // Preserve positive darkness bonuses and ideological lit-target penalties.
            if (targetThing.Spawned && (DarknessCombatUtility.IsOutdoorsAndDark(targetThing)
                || DarknessCombatUtility.IsIndoorsAndDark(targetThing))) offset = 0f;
        }
    }
}
