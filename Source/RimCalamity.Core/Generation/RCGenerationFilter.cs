using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Keeps Rim Calamity weapons out of random generation while leaving crafting and player trading intact
    [StaticConstructorOnStartup]
    public static class RCGenerationFilter
    {
        private const string PackageId = "cross.RimCalamity";

        static RCGenerationFilter()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (!IsRCWeapon(def)) continue;
                def.generateAllowChance = 0f;
                def.generateCommonality = 0f;
                def.relicChance = 0f;
                def.weaponTags?.Clear();
                def.thingSetMakerTags?.Clear();
            }

            var harmony = new Harmony("cross.rimcalamity.generationfilter");
            Patch(harmony, typeof(ThingSetMakerUtility), nameof(ThingSetMakerUtility.CanGenerate),
                new[] { typeof(ThingDef) }, nameof(FilterCanGenerate));
            Patch(harmony, typeof(ThingSetMakerUtility), nameof(ThingSetMakerUtility.GetAllowedThingDefs),
                new[] { typeof(ThingSetMakerParams) }, nameof(FilterAllowed));
            Patch(harmony, typeof(ThingSetMaker_TraderStock), "Generate",
                new[] { typeof(ThingSetMakerParams), typeof(List<Thing>) }, nameof(FilterTraderStock));

            ThingSetMakerUtility.allGeneratableItems?.RemoveAll(IsRCWeapon);
            PawnWeaponGenerator.Reset();
        }

        private static void Patch(Harmony harmony, Type type, string name, Type[] args, string postfix)
        {
            MethodInfo target = AccessTools.Method(type, name, args);
            if (target != null) harmony.Patch(target, postfix: new HarmonyMethod(typeof(RCGenerationFilter), postfix));
        }

        private static void FilterCanGenerate(ThingDef __0, ref bool __result)
        {
            if (__result && IsRCWeapon(__0)) __result = false;
        }

        private static void FilterAllowed(ref IEnumerable<ThingDef> __result)
        {
            if (__result != null) __result = __result.Where(def => !IsRCWeapon(def));
        }

        private static void FilterTraderStock(List<Thing> __1)
        {
            __1?.RemoveAll(IsRCWeaponThing);
        }

        private static bool IsRCWeaponThing(Thing thing)
        {
            if (thing == null) return false;
            if (thing is MinifiedThing minified && minified.InnerThing != null) return IsRCWeapon(minified.InnerThing.def);
            return IsRCWeapon(thing.def);
        }

        private static bool IsRCWeapon(ThingDef def)
        {
            if (def == null || def.equipmentType != EquipmentType.Primary) return false;
            ModContentPack pack = def.modContentPack;
            return pack != null && string.Equals(pack.PackageId, PackageId, StringComparison.OrdinalIgnoreCase);
        }
    }
}
