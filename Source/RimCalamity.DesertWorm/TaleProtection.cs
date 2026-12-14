using HarmonyLib;
using Verse;

namespace RimCalamity
{
    public sealed class TaleProtectionExtension : DefModExtension { }

    [StaticConstructorOnStartup]
    internal static class TaleProtection
    {
        static TaleProtection()
        {
            new Harmony("cross.rimcalamity.taleProtection").Patch(
                AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage)),
                prefix: new HarmonyMethod(typeof(TaleProtection), nameof(BeforeDamage)));
        }

        private static bool BeforeDamage(Thing __instance, ref DamageWorker.DamageResult __result)
        {
            if (__instance.def.GetModExtension<TaleProtectionExtension>() == null) return true;
            __result = new DamageWorker.DamageResult();
            return false;
        }
    }
}
