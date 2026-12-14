using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity.Framework.Equipment
{
    // Read-only health entry for sets that use EquipmentSetDef stat bonuses.
    public sealed class Hediff_EquipmentSetReadout : Hediff
    {
        public override bool ShouldRemove
        {
            get
            {
                EquipmentSetDef set = DefDatabase<EquipmentSetDef>.AllDefsListForReading
                    .FirstOrDefault(s => s.statusHediff == def);
                return base.ShouldRemove || set == null || !set.IsActive(pawn);
            }
        }
    }

    [StaticConstructorOnStartup]
    internal static class EquipmentSetReadoutSync
    {
        static EquipmentSetReadoutSync()
        {
            var harmony = new Harmony("cross.rimcalamity.equipmentSetReadout");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn_ApparelTracker), "Notify_ApparelChanged", System.Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(EquipmentSetReadoutSync), nameof(ApparelChanged)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData), System.Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(EquipmentSetReadoutSync), nameof(PawnLoaded)));
        }

        private static void ApparelChanged(Pawn ___pawn)
        {
            if (Scribe.mode == LoadSaveMode.Inactive) Synchronize(___pawn);
        }

        private static void PawnLoaded(Pawn __instance)
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit) Synchronize(__instance);
        }

        internal static void Synchronize(Pawn pawn)
        {
            var health = pawn?.health;
            if (health?.hediffSet?.hediffs == null || pawn.Dead || Current.Game == null) return;
            foreach (EquipmentSetDef set in DefDatabase<EquipmentSetDef>.AllDefsListForReading)
            {
                HediffDef status = set.statusHediff;
                if (status == null) continue;
                bool active = set.IsActive(pawn);
                bool kept = false;
                var hediffs = health.hediffSet.hediffs;
                for (int i = hediffs.Count - 1; i >= 0; i--)
                {
                    Hediff hediff = hediffs[i];
                    if (hediff.def != status) continue;
                    if (active && !kept && hediff is Hediff_EquipmentSetReadout && !hediff.ShouldRemove)
                        kept = true;
                    else
                        health.RemoveHediff(hediff);
                }
                if (active && !kept) health.AddHediff(status);
            }
        }
    }
}
