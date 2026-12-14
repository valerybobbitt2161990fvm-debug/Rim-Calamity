using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class Hediff_EvilArmorSet : Hediff
    {
        // These are readouts, not sources of stat changes. Old saves or editor-created
        // copies cannot keep a stale marker active without the corresponding gear.
        public override bool ShouldRemove => base.ShouldRemove || !EvilArmorStatuses.IsWorn(pawn, def);
    }

    [StaticConstructorOnStartup]
    internal static class EvilArmorStatuses
    {
        internal const string CrimsonStatusName = "RC_CrimsonArmorSet";
        internal const string ShadowStatusName = "RC_ShadowArmorSet";

        static EvilArmorStatuses()
        {
            var harmony = new Harmony("cross.rimcalamity.evilArmorStatuses");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn_ApparelTracker), "Notify_ApparelChanged", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(EvilArmorStatuses), nameof(ApparelChanged)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData), Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(EvilArmorStatuses), nameof(PawnLoaded)));
        }

        private static void ApparelChanged(Pawn ___pawn)
        {
            if (Scribe.mode == LoadSaveMode.Inactive) Synchronize(___pawn);
        }

        private static void PawnLoaded(Pawn __instance)
        {
            // Add the readout to pawns whose full set predates this release as well.
            if (Scribe.mode == LoadSaveMode.PostLoadInit) Synchronize(__instance);
        }

        internal static bool IsWorn(Pawn pawn, HediffDef def) => def?.defName switch
        {
            CrimsonStatusName => EvilArmorEffects.HasCrimsonSet(pawn),
            ShadowStatusName => EvilArmorEffects.HasShadowSet(pawn),
            _ => false
        };

        internal static void Synchronize(Pawn pawn)
        {
            var health = pawn?.health;
            if (health?.hediffSet?.hediffs == null || pawn.Dead || Current.Game == null || Find.TickManager == null) return;
            bool crimson = EvilArmorEffects.HasCrimsonSet(pawn);
            bool shadow = EvilArmorEffects.HasShadowSet(pawn);
            bool keepCrimson = false, keepShadow = false;
            var hediffs = health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                Hediff hediff = hediffs[i];
                string name = hediff.def?.defName;
                bool isCrimson = name == CrimsonStatusName;
                if (!isCrimson && name != ShadowStatusName) continue;
                ref bool keep = ref (isCrimson ? ref keepCrimson : ref keepShadow);
                if ((isCrimson ? crimson : shadow) && !keep && hediff is Hediff_EvilArmorSet && !hediff.ShouldRemove)
                    keep = true;
                else
                    health.RemoveHediff(hediff);
            }
            if (crimson && !keepCrimson) Add(health, CrimsonStatusName);
            if (shadow && !keepShadow) Add(health, ShadowStatusName);
        }

        private static void Add(Pawn_HealthTracker health, string name)
        {
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(name);
            if (def != null) health.AddHediff(def);
        }
    }
}
