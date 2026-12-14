using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class AccessorySlots
    {
        internal static int CapacityFor(Pawn pawn) => 4 + (CompUseEffect_DemonHeart.Used(pawn) ? 1 : 0);
        private static readonly ApparelLayerDef Layer = DefDatabase<ApparelLayerDef>.GetNamedSilentFail("RC_Accessory");

        static AccessorySlots()
        {
            if (Layer == null) return;

            var harmony = new Harmony("cross.rimcalamity.accessorySlots");
            var patchType = typeof(AccessorySlots);
            harmony.Patch(AccessTools.Method(typeof(ApparelUtility), nameof(ApparelUtility.CanWearTogether)),
                postfix: new HarmonyMethod(patchType, nameof(AllowDistinctAccessories)));
            harmony.Patch(AccessTools.Method(typeof(EquipmentUtility), nameof(EquipmentUtility.CanEquip),
                new[] { typeof(Thing), typeof(Pawn), typeof(string).MakeByRefType(), typeof(bool) }),
                postfix: new HarmonyMethod(patchType, nameof(CheckEquipOption)));
            harmony.Patch(AccessTools.Method(typeof(JobGiver_OptimizeApparel), "ApparelScoreGain"),
                prefix: new HarmonyMethod(patchType, nameof(CheckOptimizationCandidate)));
            harmony.Patch(AccessTools.Method(typeof(Apparel), nameof(Apparel.PawnCanWear)),
                postfix: new HarmonyMethod(patchType, nameof(CheckWearEligibility)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.CanWearWithoutDroppingAnything)),
                postfix: new HarmonyMethod(patchType, nameof(CheckWearWithoutDropping)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.Wear)),
                prefix: new HarmonyMethod(patchType, nameof(CheckWear)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(JobDriver_Wear), "MakeNewToils", Type.EmptyTypes),
                postfix: new HarmonyMethod(patchType, nameof(GuardWearJob)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(JobDriver_ForceTargetWear), "MakeNewToils", Type.EmptyTypes),
                postfix: new HarmonyMethod(patchType, nameof(GuardForceWearJob)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(JobDriver_UseOutfitStand), "DoTransfer", Type.EmptyTypes),
                prefix: new HarmonyMethod(patchType, nameof(LimitOutfitTransfer)));
        }

        private static bool UsesSlot(ThingDef def) =>
            def?.apparel?.layers is { Count: 1 } layers &&
            layers[0] == Layer && def.modContentPack == Layer.modContentPack;

        // 血肉墙徽章允许同种重复佩戴，其余配饰保持同种替换
        private static bool Replaces(ThingDef candidate, ThingDef worn) =>
            candidate == worn && candidate?.GetModExtension<WallEmblemSettings>() == null ||
            BasicAccessorySettings.Conflicts(candidate, worn);

        private static bool AtCapacity(Pawn_ApparelTracker tracker, ThingDef candidate)
        {
            if (tracker == null || !UsesSlot(candidate)) return false;

            int kept = 0;
            foreach (Apparel worn in tracker.WornApparel)
            {
                // Same-family upgrades replace their components through the normal
                // wear job, so a full set may still exchange an item in that family.
                if (UsesSlot(worn.def) && !Replaces(candidate, worn.def) && ++kept >= CapacityFor(tracker.pawn))
                    return true;
            }
            return false;
        }

        private static void AllowDistinctAccessories(ThingDef __0, ThingDef __1, ref bool __result)
        {
            if (UsesSlot(__0) && UsesSlot(__1)) __result = !Replaces(__0, __1);
        }

        private static void CheckEquipOption(Thing __0, Pawn __1, ref string __2, ref bool __result)
        {
            if (__result && AtCapacity(__1?.apparel, __0?.def))
            {
                __result = false;
                __2 = "RC_AccessorySlotsFull".Translate(CapacityFor(__1));
            }
        }

        private static bool CheckOptimizationCandidate(Pawn __0, Apparel __1, ref float __result)
        {
            if (!AtCapacity(__0?.apparel, __1?.def)) return true;
            __result = -1000f; // Same rejection score as the vanilla optimizer.
            return false;
        }

        private static void CheckWearEligibility(Apparel __instance, Pawn __0, ref bool __result)
        {
            if (__result && __instance.Wearer != __0 && AtCapacity(__0?.apparel, __instance.def))
                __result = false;
        }

        private static void CheckWearWithoutDropping(Pawn_ApparelTracker __instance, ThingDef __0, ref bool __result)
        {
            if (__result && AtCapacity(__instance, __0)) __result = false;
        }

        // Keep the item in its existing holder if a direct caller bypasses the job checks.
        private static bool CheckWear(Pawn_ApparelTracker __instance, Apparel __0) =>
            !AtCapacity(__instance, __0?.def);

        private static void GuardWearJob(JobDriver_Wear __instance)
        {
            if (UsesSlot(__instance.job.GetTarget(TargetIndex.A).Thing?.def))
                __instance.FailOn(() => AtCapacity(__instance.pawn?.apparel,
                    __instance.job.GetTarget(TargetIndex.A).Thing?.def));
        }

        private static void GuardForceWearJob(JobDriver_ForceTargetWear __instance)
        {
            if (UsesSlot(__instance.job.GetTarget(TargetIndex.B).Thing?.def))
                __instance.FailOn(() => AtCapacity((__instance.job.GetTarget(TargetIndex.A).Thing as Pawn)?.apparel,
                    __instance.job.GetTarget(TargetIndex.B).Thing?.def));
        }

        private static void LimitOutfitTransfer(JobDriver_UseOutfitStand __instance,
            HashSet<Apparel> ___standApparelToTransferToPawn, HashSet<Apparel> ___wornApparelToTransferToStand)
        {
            var incoming = ___standApparelToTransferToPawn;
            var outgoing = ___wornApparelToTransferToStand;
            if (!incoming.Any(item => UsesSlot(item.def))) return;

            var wearer = __instance.pawn;
            var remaining = wearer.apparel.WornApparel.Where(item => UsesSlot(item.def)).ToList();
            var accepted = new List<Apparel>();

            // The stand removes every planned item before Wear, so leave excess items out of the plan.
            foreach (Apparel candidate in incoming.Where(item => UsesSlot(item.def))
                .OrderBy(item => item.def.defName).ThenBy(item => item.thingIDNumber).ToArray())
            {
                // An outfit may contain a component and its upgrade together.
                // Select a deterministic compatible subset before anything leaves
                // the stand; otherwise native Wear would drop an earlier transfer.
                if (accepted.Any(item => Replaces(candidate.def, item.def)))
                {
                    incoming.Remove(candidate);
                    continue;
                }
                int replaced = remaining.Count(item => outgoing.Contains(item) && Replaces(candidate.def, item.def));
                if (remaining.Count + accepted.Count - replaced < CapacityFor(wearer))
                {
                    accepted.Add(candidate);
                    remaining.RemoveAll(item => outgoing.Contains(item) && Replaces(candidate.def, item.def));
                    continue;
                }
                incoming.Remove(candidate);
            }

            // Keep the old piece if the cancelled swap was the only reason for removing it.
            var body = wearer.RaceProps.body;
            outgoing.RemoveWhere(item => UsesSlot(item.def) &&
                incoming.All(candidate => ApparelUtility.CanWearTogether(candidate.def, item.def, body)));
        }
    }
}
