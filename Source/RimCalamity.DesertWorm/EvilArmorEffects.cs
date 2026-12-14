using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class EvilArmorEffects
    {
        private const int CrimsonMask = 0b000111;
        private const int ShadowMask = 0b111000;
        internal const float CrimsonNaturalHealingFactor = 1.5f;
        private const float CrimsonDamagePerPiece = 0.03f;
        private const float ShadowMoveOffset = 3f;
        private const float ShadowMoveFactor = 1.5f;
        private const float ShadowMeleeDodgeOffset = 0.15f;

        static EvilArmorEffects()
        {
            var harmony = new Harmony("cross.rimcalamity.evilArmorEffects");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(StatWorker), "FinalizeValue",
                    new[] { typeof(StatRequest), typeof(float).MakeByRefType(), typeof(bool) }),
                postfix: new HarmonyMethod(typeof(EvilArmorEffects), nameof(FinalizeShadowStats)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.TakeDamage),
                    new[] { typeof(DamageInfo) }),
                prefix: new HarmonyMethod(typeof(EvilArmorEffects), nameof(ScaleCrimsonAttack)));
        }

        internal static bool HasCrimsonSet(Pawn pawn) => (WornMask(pawn) & CrimsonMask) == CrimsonMask;
        internal static bool HasShadowSet(Pawn pawn) => (WornMask(pawn) & ShadowMask) == ShadowMask;

        private static int WornMask(Pawn pawn)
        {
            var worn = pawn?.apparel?.WornApparel;
            if (worn == null) return 0;
            int mask = 0;
            for (int i = 0; i < worn.Count; i++)
            {
                Apparel apparel = worn[i];
                if (apparel.Destroyed || apparel.Wearer != pawn) continue;
                mask |= apparel.def.defName switch
                {
                    "RC_CrimsonHelmet" => 0b000001,
                    "RC_CrimsonScalemail" => 0b000010,
                    "RC_CrimsonGreaves" => 0b000100,
                    "RC_ShadowHelmet" => 0b001000,
                    "RC_ShadowScalemail" => 0b010000,
                    "RC_ShadowGreaves" => 0b100000,
                    _ => 0
                };
            }
            return mask;
        }

        private static void FinalizeShadowStats(StatDef ___stat, StatRequest __0, ref float __1, bool __2)
        {
            if (!__2 || !__0.HasThing || (___stat != StatDefOf.MoveSpeed && ___stat != StatDefOf.MeleeDodgeChance) ||
                __0.Thing is not Pawn pawn || !HasShadowSet(pawn)) return;
            __1 = ___stat == StatDefOf.MoveSpeed
                ? (__1 + ShadowMoveOffset) * ShadowMoveFactor
                : Mathf.Clamp01(__1 + ShadowMeleeDodgeOffset);
        }

        private static void ScaleCrimsonAttack(Thing __instance, ref DamageInfo __0)
        {
            // Segment hits are forwarded to the actual worm; process only the final recipient.
            if (__instance is DesertWormHitbox || __0.Instigator is not Pawn attacker ||
                __0.Category != DamageInfo.SourceCategory.ThingOrUnknown || !(__0.Amount > 0f) ||
                __0.Def?.harmsHealth != true) return;
            // Vanilla ranged attacks use the weapon def; CE bullets can report the projectile def.
            ThingDef weapon = __0.Weapon;
            if (weapon != attacker.def && weapon?.IsWeapon != true && weapon?.projectile == null && __0.Tool == null &&
                __0.WeaponBodyPartGroup == null && __0.WeaponLinkedHediff == null) return;
            int parts = WornMask(attacker) & CrimsonMask;
            if (parts == 0) return;
            int count = (parts & 1) + ((parts >> 1) & 1) + ((parts >> 2) & 1);
            __0.SetAmount(__0.Amount * (1f + CrimsonDamagePerPiece * count));
        }
    }
}
