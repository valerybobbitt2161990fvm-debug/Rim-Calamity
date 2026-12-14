using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class PanicNecklaceRuntime
    {
        static PanicNecklaceRuntime()
        {
            new Harmony("cross.rimcalamity.panicNecklace").Patch(
                AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.PostApplyDamage),
                    new[] { typeof(DamageInfo), typeof(float) }),
                postfix: new HarmonyMethod(typeof(PanicNecklaceRuntime), nameof(ApplyHaste)));
        }

        private static void ApplyHaste(Pawn __instance, float __1)
        {
            if (__1 <= 0f || __instance.Dead || __instance.apparel == null) return;
            foreach (Apparel item in __instance.apparel.WornApparel)
            {
                if (item.Destroyed || item.Wearer != __instance || (item.def.defName != "RC_PanicNecklace" &&
                    item.def.GetModExtension<BasicAccessorySettings>()?.panic != true)) continue;
                HediffDef effect = DefDatabase<HediffDef>.GetNamed("RC_PanicNecklaceHaste");
                Hediff haste = __instance.health.hediffSet.GetFirstHediffOfDef(effect);
                if (haste == null)
                {
                    haste = HediffMaker.MakeHediff(effect, __instance);
                    __instance.health.AddHediff(haste);
                }
                if (haste.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears duration)
                    duration.ticksToDisappear = duration.Props.disappearsAfterTicks.RandomInRange;
                break;
            }
        }
    }
}
