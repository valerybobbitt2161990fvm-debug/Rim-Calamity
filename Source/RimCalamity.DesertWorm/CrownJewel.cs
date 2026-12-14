using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class Apparel_CrownJewel : Apparel
    {
        public override void Notify_Equipped(Pawn pawn)
        {
            base.Notify_Equipped(pawn);
            CrownJewelRuntime.SynchronizeBlessing(pawn);
        }

        public override void Notify_Unequipped(Pawn pawn)
        {
            base.Notify_Unequipped(pawn);
            // Native ThingOwner has already removed this item and cleared its owner.
            CrownJewelRuntime.SynchronizeBlessing(pawn);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            Pawn wearer = Wearer;
            base.Destroy(mode);
            CrownJewelRuntime.SynchronizeBlessing(wearer);
        }
    }

    public sealed class Hediff_CrownBlessing : Hediff
    {
        // A stale status imported by an editor/save never grants benefits on its own.
        public override bool ShouldRemove => base.ShouldRemove || !CrownJewelRuntime.IsWornBy(pawn);
    }

    [StaticConstructorOnStartup]
    internal static class CrownJewelRuntime
    {
        private const float NaturalHealingFactor = 1.25f;
        private const float BleedingFactor = .75f;
        private const string BlessingDefName = "RC_CrownBlessing";

        static CrownJewelRuntime()
        {
            var harmony = new Harmony("cross.rimcalamity.crownJewel");
            harmony.Patch(AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.HealthTickInterval)),
                transpiler: new HarmonyMethod(typeof(CrownJewelRuntime), nameof(NaturalHealingOnly)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(HediffSet), nameof(HediffSet.BleedRateTotal)),
                postfix: new HarmonyMethod(typeof(CrownJewelRuntime), nameof(ReduceBleeding)));
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.ExposeData)),
                postfix: new HarmonyMethod(typeof(CrownJewelRuntime), nameof(PawnLoaded)));
        }

        private static void PawnLoaded(Pawn __instance)
        {
            // All trackers and their owner links exist by PostLoadInit. This also
            // migrates worn jewels in pre-blessing saves, including caravan pawns.
            if (Scribe.mode == LoadSaveMode.PostLoadInit) SynchronizeBlessing(__instance);
        }

        internal static void SynchronizeBlessing(Pawn pawn)
        {
            var health = pawn?.health;
            var hediffs = health?.hediffSet?.hediffs;
            if (hediffs == null) return;
            bool worn = IsWornBy(pawn);
            Hediff_CrownBlessing kept = null;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                Hediff hediff = hediffs[i];
                if (!(hediff is Hediff_CrownBlessing) && hediff.def?.defName != BlessingDefName) continue;
                if (worn && kept == null && hediff is Hediff_CrownBlessing valid && valid.Severity > 0f)
                    kept = valid;
                else health.RemoveHediff(hediff);
            }
            if (!worn || kept != null) return;
            HediffDef blessing = DefDatabase<HediffDef>.GetNamedSilentFail(BlessingDefName);
            if (blessing != null) health.AddHediff(blessing);
            else Log.ErrorOnce("[RimCalamity] Missing RC_CrownBlessing; Crown Jewel blessing cannot be added.", 39110802);
        }

        internal static bool IsWornBy(Pawn pawn)
        {
            var worn = pawn?.apparel?.WornApparel;
            if (worn == null) return false;
            for (int i = 0; i < worn.Count; i++)
                if (worn[i] is Apparel_CrownJewel jewel && !jewel.Destroyed && jewel.Wearer == pawn) return true;
            return false;
        }

        private static bool HasActiveBlessing(Pawn pawn)
        {
            if (!IsWornBy(pawn)) return false;
            var hediffs = pawn.health?.hediffSet?.hediffs;
            if (hediffs == null) return false;
            for (int i = 0; i < hediffs.Count; i++)
                if (hediffs[i] is Hediff_CrownBlessing blessing && blessing.Severity > 0f) return true;
            return false;
        }

        private static float WornHealingFactor(Pawn pawn)
        {
            float crown = HasActiveBlessing(pawn) ? NaturalHealingFactor : 1f;
            return EvilArmorEffects.HasCrimsonSet(pawn) ? crown * EvilArmorEffects.CrimsonNaturalHealingFactor : crown;
        }

        private static void ReduceBleeding(HediffSet __instance, ref float __result)
        {
            // Scale the result, never cachedBleedRate. Repeated reads cannot compound it,
            // and taking off the jewel needs no cache invalidation.
            if (__result > 0f && HasActiveBlessing(__instance.pawn)) __result *= BleedingFactor;
        }

        private static IEnumerable<CodeInstruction> NaturalHealingOnly(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            MethodInfo naturalCheck = AccessTools.Method(typeof(HediffSet), nameof(HediffSet.HasNaturallyHealingInjury));
            MethodInfo tendedCheck = AccessTools.Method(typeof(HediffSet), nameof(HediffSet.HasTendedAndHealingInjury));
            MethodInfo heal = AccessTools.Method(typeof(Hediff), nameof(Hediff.Heal));
            bool inNaturalBranch = false;
            int insertAt = -1, count = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].Calls(naturalCheck)) inNaturalBranch = true;
                if (codes[i].Calls(tendedCheck)) inNaturalBranch = false;
                if (inNaturalBranch && codes[i].Calls(heal)) { insertAt = i; count++; }
            }
            if (count != 1)
            {
                Log.ErrorOnce("[RimCalamity] Crown Jewel: expected exactly one native natural-healing call; found " +
                    count + ". Healing bonus was not installed; native healing remains unchanged.", 39110801);
                return codes;
            }

            // Native 1.7 uses InjuryHealingFactor for BOTH natural and tended healing.
            // Inject only in the branch bounded by these two native checks, leaving
            // tending, regeneration, beds, starvation and existing multipliers intact.
            var first = new CodeInstruction(OpCodes.Ldarg_0);
            first.MoveLabelsFrom(codes[insertAt]);
            codes.InsertRange(insertAt, new[]
            {
                first,
                new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(Pawn_HealthTracker), "pawn")),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CrownJewelRuntime), nameof(WornHealingFactor))),
                new CodeInstruction(OpCodes.Mul)
            });
            return codes;
        }
    }
}
