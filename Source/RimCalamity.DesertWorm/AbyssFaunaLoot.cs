using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    public static class AbyssFaunaLoot
    {
        public readonly struct DeathSite
        {
            public readonly Map map;
            public readonly IntVec3 cell;
            public DeathSite(Map map, IntVec3 cell) { this.map = map; this.cell = cell; }
        }
        public static readonly Dictionary<string, (string item, float chance, int min, int max)[]> Drops = new()
        {
            ["RC_AbyssCuttlefish"] = new[] { ("RC_Blindfold", .01f, 1, 1), ("RC_InkBomb", .10f, 1, 1) },
            ["RC_AbyssLuminousCorvina"] = new[] { ("RC_Voidstone", 1f, 8, 15) },
            ["RC_AbyssLaserfish"] = new[] { ("RC_MysteriousCircuitry", .5f, 1, 2) },
            ["RC_AbyssViperfish"] = new[] { ("RC_DepthCrusher", .10f, 1, 1) },
            ["RC_AbyssToxicMinnow"] = new[] { ("RC_Bezoar", .01f, 1, 1) }
        };
        static AbyssFaunaLoot()
        {
            new Harmony("cross.rimcalamity.abyssFaunaLoot").Patch(AccessTools.Method(typeof(AbyssCreature), nameof(Pawn.Kill)),
                prefix: new HarmonyMethod(typeof(AbyssFaunaLoot), nameof(BeforeDeath)),
                postfix: new HarmonyMethod(typeof(AbyssFaunaLoot), nameof(AfterDeath)));
        }
        private static void BeforeDeath(AbyssCreature __instance, out DeathSite __state)
        {
            __state = !__instance.Dead && __instance.Spawned && AbyssUtility.AppliesTo(__instance.Map) &&
                AbyssUtility.LayerAt(__instance.Map, __instance.Position) == 2
                ? new DeathSite(__instance.Map, __instance.Position) : default;
        }
        private static void AfterDeath(AbyssCreature __instance, DeathSite __state)
        {
            // A second Kill call on the native corpse has no living/spawned
            // pre-state. Butchering is independent and cannot roll another drop.
            if (__state.map == null || !__instance.Dead || !Drops.TryGetValue(__instance.def.defName, out var table)) return;
            foreach (var entry in table)
                if (Rand.Chance(entry.chance)) Place(__state.map, __state.cell, entry.item, Rand.RangeInclusive(entry.min, entry.max));
        }
        private static void Place(Map map, IntVec3 cell, string name, int count)
        {
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(name));
            item.stackCount = count;
            item.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Outsider);
            if (GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near)) item.SetForbidden(false, false);
            else map.GetComponent<BossRewardQueue>().RestorePending(new PendingBossReward
                { defName = name, count = count, cell = cell, remaining = item, prepared = true });
        }
    }
}
