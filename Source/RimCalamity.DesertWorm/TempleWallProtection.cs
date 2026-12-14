using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Match the definition instead of replacing Building: walls already serialized in
    // older temple maps receive the same seal without changing their saved class.
    [StaticConstructorOnStartup]
    internal static class TempleWallProtection
    {
        private const string WallDefName = "RC_TempleWall";

        static TempleWallProtection()
        {
            var harmony = new Harmony("cross.rimcalamity.templewalls");
            harmony.Patch(AccessTools.Method(typeof(Building), nameof(Building.PreApplyDamage)),
                prefix: new HarmonyMethod(typeof(TempleWallProtection), nameof(BlockDamage)));
            harmony.Patch(AccessTools.Method(typeof(Building), nameof(Building.DeconstructibleBy)),
                postfix: new HarmonyMethod(typeof(TempleWallProtection), nameof(CheckDeconstruction)));
            harmony.Patch(AccessTools.Method(typeof(JobDriver_Deconstruct), "FinishedRemoving"),
                prefix: new HarmonyMethod(typeof(TempleWallProtection), nameof(CheckDeconstructionCompletion)));
            harmony.Patch(AccessTools.Method(typeof(ThingWithComps), nameof(ThingWithComps.GetInspectString)),
                postfix: new HarmonyMethod(typeof(TempleWallProtection), nameof(ShowSeal)));
        }

        private static bool Sealed(Thing thing) =>
            thing?.def?.defName == WallDefName && !JungleProgression.GolemDefeated;

        private static bool BlockDamage(Building __instance, ref bool absorbed)
        {
            if (!Sealed(__instance)) return true;
            absorbed = true;
            return false;
        }

        private static void CheckDeconstruction(Building __instance, ref AcceptanceReport __result)
        {
            // Vanilla's designator, work giver, and the running deconstruction job's
            // FailOn all consult this method. This also rejects old designations.
            if (Sealed(__instance)) __result = "RC_TempleWall_Sealed".Translate().ToString();
        }

        private static bool CheckDeconstructionCompletion(JobDriver_Deconstruct __instance)
        {
            // Cover a job that reaches its finishing action through another caller.
            // Do not intercept Destroy: map removal and generation replacement must work.
            return !Sealed(__instance.job.targetA.Thing);
        }

        private static void ShowSeal(ThingWithComps __instance, ref string __result)
        {
            if (!Sealed(__instance)) return;
            string seal = "RC_TempleWall_Sealed".Translate();
            __result = string.IsNullOrEmpty(__result) ? seal : __result.TrimEnd() + "\n" + seal;
        }
    }
}
