using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class Hediff_StatigelArmorSet : Hediff
    {
        public override bool ShouldRemove => base.ShouldRemove || StatigelArmor.StatusFor(pawn) != def.defName;
    }

    [StaticConstructorOnStartup]
    internal static class StatigelArmor
    {
        static StatigelArmor()
        {
            var harmony = new Harmony("cross.rimcalamity.statigelArmor");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn_ApparelTracker), "Notify_ApparelChanged", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(StatigelArmor), nameof(ApparelChanged)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData), Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(StatigelArmor), nameof(PawnLoaded)));
        }

        internal static string StatusFor(Pawn pawn)
        {
            if (pawn?.apparel == null) return null;
            bool chest = false, legs = false, melee = false, ranged = false, rogue = false;
            foreach (Apparel item in pawn.apparel.WornApparel)
            {
                if (item.Destroyed || item.Wearer != pawn) continue;
                switch (item.def.defName)
                {
                    case "RC_StatigelBreastplate": chest = true; break;
                    case "RC_StatigelGreaves": legs = true; break;
                    case "RC_StatigelMeleeHelm": melee = true; break;
                    case "RC_StatigelRangedHelm": ranged = true; break;
                    case "RC_StatigelHeadgear": rogue = true; break;
                }
            }
            int helms = (melee ? 1 : 0) + (ranged ? 1 : 0) + (rogue ? 1 : 0);
            if (!chest || !legs || helms != 1) return null;
            return melee ? "RC_StatigelMeleeSet" : ranged ? "RC_StatigelRangedSet" : "RC_StatigelRogueSet";
        }

        private static void ApparelChanged(Pawn ___pawn)
        {
            if (Scribe.mode == LoadSaveMode.Inactive) Synchronize(___pawn);
        }

        private static void PawnLoaded(Pawn __instance)
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit) Synchronize(__instance);
        }

        private static void Synchronize(Pawn pawn)
        {
            var health = pawn?.health;
            if (health?.hediffSet?.hediffs == null || pawn.Dead || Current.Game == null) return;
            string desired = StatusFor(pawn);
            var hediffs = health.hediffSet.hediffs;
            bool kept = false;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                if (hediffs[i] is not Hediff_StatigelArmorSet status) continue;
                if (!kept && status.def.defName == desired && !status.ShouldRemove) kept = true;
                else health.RemoveHediff(status);
            }
            if (!kept && desired != null) health.AddHediff(DefDatabase<HediffDef>.GetNamed(desired));
        }
    }
}
