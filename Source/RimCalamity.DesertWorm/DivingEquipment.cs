using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class DivingProperties : DefModExtension
    {
        public float oxygenUseFactor = 1f;
        public float underwaterMoveFactor = 1f;
        public float lightRadius;
        public bool oceanCrest;
        public bool depthsCharm;
    }

    public sealed class Apparel_DivingLight : Apparel_GiantPearl
    {
        internal override float WornLightRadius => def.GetModExtension<DivingProperties>()?.lightRadius ?? 3f;
        internal override ColorInt WornLightColor => new ColorInt(210, 165, 225, 0);
        internal override bool IgnoresDarknessPenalty => false;
        internal override IntVec3 WornLightPosition(Pawn wearer, Map map) =>
            OxygenUtility.IsUnderwater(wearer) ? wearer.Position : IntVec3.Invalid;
    }

    [StaticConstructorOnStartup]
    internal static class DivingEquipmentStats
    {
        static DivingEquipmentStats()
        {
            new Harmony("cross.rimcalamity.diving.stats").Patch(
                AccessTools.DeclaredMethod(typeof(StatWorker), "FinalizeValue",
                    new[] { typeof(StatRequest), typeof(float).MakeByRefType(), typeof(bool) }),
                postfix: new HarmonyMethod(typeof(DivingEquipmentStats), nameof(Apply)));
        }

        private static void Apply(StatDef ___stat, StatRequest __0, ref float __1, bool __2)
        {
            if (!__2 || (___stat != StatDefOf.MoveSpeed && ___stat != StatDefOf.MiningSpeed) ||
                __0.Thing is not Pawn pawn || pawn.apparel == null || !OxygenUtility.IsUnderwater(pawn)) return;
            float movement = 1f;
            bool crest = false;
            foreach (Apparel item in pawn.apparel.WornApparel)
            {
                if (item.Destroyed || item.Wearer != pawn) continue;
                DivingProperties props = item.def.GetModExtension<DivingProperties>();
                if (props == null) continue;
                movement = Mathf.Max(movement, props.underwaterMoveFactor);
                crest |= props.oceanCrest;
            }
            if (___stat == StatDefOf.MoveSpeed) __1 *= movement;
            else if (crest) __1 *= 1.15f;
        }
    }
}
