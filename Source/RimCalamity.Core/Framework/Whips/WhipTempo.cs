using HarmonyLib;
using Verse;
namespace RimCalamity.Framework.Whips
{
    [StaticConstructorOnStartup]
    public static class WhipTempo
    {
        static WhipTempo() => new Harmony("cross.rimcalamity.whipTempo").Patch(
            AccessTools.Method(typeof(VerbProperties), nameof(VerbProperties.AdjustedCooldown), new[] { typeof(Verb), typeof(Pawn) }),
            postfix: new HarmonyMethod(typeof(WhipTempo), nameof(Adjust)));
        static void Adjust(Verb __0, ref float __result)
        { if (__0 is Verb_Whip whip) __result /= whip.SpeedFactor; }
    }
}
