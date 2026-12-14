using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_GiantBeeHive : GenStep
    {
        internal const string MapDefName = "RC_LivingBeeHiveMap";
        private const string ExitDefName = "RC_LivingBeeHiveExit";
        private const string NestDefName = "RC_QueenBeeNest";

        public override int SeedPart => 146418567;

        public override void Generate(Map map, GenStepParams parms)
        {
            var layout = new GiantBeeHiveLayout(map.Size.x, map.Size.z, Rand.Int);
            TerrainDef rootFloor = DefDatabase<TerrainDef>.GetNamed("RC_HiveRootFloor");
            TerrainDef waxFloor = DefDatabase<TerrainDef>.GetNamed("RC_HiveWaxFloor");
            TerrainDef honey = DefDatabase<TerrainDef>.GetNamed("RC_HiveHoney");
            ThingDef rock = DefDatabase<ThingDef>.GetNamed("Sandstone");
            ThingDef wax = DefDatabase<ThingDef>.GetNamed("RC_HiveWaxWall");

            foreach (IntVec3 cell in map.AllCells)
            {
                GiantBeeHiveLayout.Tile type = layout.Cells[cell.x, cell.z];
                TerrainDef floor = type switch
                {
                    GiantBeeHiveLayout.Tile.Honey => honey,
                    GiantBeeHiveLayout.Tile.WaxFloor or GiantBeeHiveLayout.Tile.WaxWall => waxFloor,
                    _ => rootFloor,
                };
                map.terrainGrid.SetTerrain(cell, floor);
                if (type == GiantBeeHiveLayout.Tile.Rock)
                    GenSpawn.Spawn(rock, cell, map);
                else if (type == GiantBeeHiveLayout.Tile.WaxWall)
                    GenSpawn.Spawn(wax, cell, map);
            }

            var entry = new IntVec3(layout.EntryX, 0, layout.EntryZ);
            MapGenerator.PlayerStartSpot = entry;
            Thing exit = GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed(ExitDefName), entry, map);
            exit.SetFaction(Faction.OfPlayer);

            var nest = new IntVec3(layout.NestX, 0, layout.NestZ);
            GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed(NestDefName), nest, map, Rot4.North);
            GiantBeeHiveTreasure.PlaceDuringGeneration(map, layout);
        }

        public override void PostMapInitialized(Map map, GenStepParams parms) => map.fogGrid.ClearAllFog();
    }

    [StaticConstructorOnStartup]
    internal static class GiantBeeHiveLighting
    {
        internal const float AmbientGlow = 0.78f;

        static GiantBeeHiveLighting()
        {
            var harmony = new Harmony("cross.rimcalamity.giantBeeHive.environment");
            harmony.Patch(AccessTools.Method(typeof(SkyManager), "CurrentSkyTarget"),
                prefix: new HarmonyMethod(typeof(GiantBeeHiveLighting), nameof(HiveSky)));
            harmony.Patch(AccessTools.Method(typeof(GlowGrid), nameof(GlowGrid.GroundGlowAt)),
                postfix: new HarmonyMethod(typeof(GiantBeeHiveLighting), nameof(HiveGroundGlow)));
            harmony.Patch(AccessTools.Method(typeof(FogGrid), nameof(FogGrid.Refog)),
                prefix: new HarmonyMethod(typeof(GiantBeeHiveLighting), nameof(PreventRefog)));
        }

        private static float GlowFor(Map map) => map?.Parent?.MapGeneratorDef?.defName switch
        {
            GenStep_GiantBeeHive.MapDefName => AmbientGlow,
            GenStep_JungleUnderground.MapDefName => 0.66f,
            _ => 0f
        };

        private static bool HiveSky(Map ___map, ref SkyTarget __result)
        {
            float glow = GlowFor(___map);
            if (glow <= 0f) return true;
            Color tint = glow == AmbientGlow ? new Color(1f, 0.91f, 0.75f) : new Color(0.95f, 1f, 0.90f);
            __result = new SkyTarget(glow, new SkyColorSet(tint, Color.white, tint, 1f), 1f, 0f);
            return false;
        }

        private static void HiveGroundGlow(Map ___map, bool ignoreSky, ref float __result)
        {
            if (ignoreSky || __result >= AmbientGlow) return;
            float glow = GlowFor(___map);
            if (glow > 0f && __result < glow) __result = glow;
        }

        private static bool PreventRefog(Map ___map) => GlowFor(___map) <= 0f;
    }
}
