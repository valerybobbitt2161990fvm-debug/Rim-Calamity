using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class BloodyWormTooth
    {
        private const float MeleeDamageMultiplier = 1.10f;
        private static readonly ThingDef Tooth = DefDatabase<ThingDef>.GetNamedSilentFail("RC_BloodyWormTooth");

        static BloodyWormTooth()
        {
            if (Tooth == null) return;

            try
            {
                // Thrown skills also read MeleeDamageFactor.
                // Apply this accessory at the melee verb instead of changing that shared stat.
                var target = AccessTools.DeclaredMethod(typeof(VerbProperties), nameof(VerbProperties.GetDamageFactorFor),
                    new[] { typeof(Tool), typeof(Pawn), typeof(HediffComp_VerbGiver) });
                if (target == null) throw new MissingMethodException("VerbProperties.GetDamageFactorFor");
                new Harmony("cross.rimcalamity.bloodyWormTooth").Patch(target,
                    postfix: new HarmonyMethod(typeof(BloodyWormTooth), nameof(BoostMeleeDamage)));
            }
            catch (Exception error)
            {
                Log.ErrorOnce("[Rim Calamity] Bloody Worm Tooth could not boost melee damage: " +
                    error.GetBaseException().Message, 47163019);
            }
        }

        private static void BoostMeleeDamage(VerbProperties __instance, Pawn __1, ref float __result)
        {
            if (!__instance.IsMeleeAttack || __1?.apparel == null) return;
            foreach (Apparel item in __1.apparel.WornApparel)
            {
                if (item.def != Tooth || item.Destroyed) continue;
                __result *= MeleeDamageMultiplier;
                return;
            }
        }
    }
}
