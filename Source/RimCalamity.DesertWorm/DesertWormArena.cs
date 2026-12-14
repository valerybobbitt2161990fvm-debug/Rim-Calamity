using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class DesertWormSite : Site
    {
        // Only the developer command opens a fresh map without an arriving caravan.
        internal bool previewingEmptyMap;

        public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject)
        {
            if (previewingEmptyMap)
            {
                if (Prefs.DevMode && Find.CurrentMap == Map && WorldRendererUtility.DrawingMap &&
                    !Map.mapPawns.AnyPawnBlockingMapRemoval)
                {
                    alsoRemoveWorldObject = false;
                    return false;
                }
                previewingEmptyMap = false;
            }
            return base.ShouldRemoveMapNow(out alsoRemoveWorldObject);
        }
    }

    [StaticConstructorOnStartup]
    public static class DesertWormClimate
    {
        private static readonly ConditionalWeakTable<Map, SurfaceTile> LocalTiles = new();

        static DesertWormClimate()
        {
            var harmony = new Harmony("cross.rimcalamity.desertworm");
            harmony.Patch(AccessTools.PropertyGetter(typeof(Map), nameof(Map.TileInfo)),
                postfix: new HarmonyMethod(typeof(DesertWormClimate), nameof(LocalTile)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(MapTemperature), nameof(MapTemperature.OutdoorTemp)),
                postfix: new HarmonyMethod(typeof(DesertWormClimate), nameof(LocalTemperature)));
        }

        private static void LocalTile(Map __instance, ref Tile __result)
        {
            if (__instance.Parent is DesertWormSite)
                __result = LocalTiles.GetValue(__instance, CreateLocalTile);
        }

        private static SurfaceTile CreateLocalTile(Map map)
        {
            return new SurfaceTile(map.Tile)
            {
                PrimaryBiome = DefDatabase<BiomeDef>.GetNamed("Desert"),
                hilliness = Hilliness.Flat,
                elevation = 200f,
                temperature = 32f,
                rainfall = 80f
            };
        }

        private static void LocalTemperature(Map ___map, ref float __result)
        {
            if (___map.Parent is DesertWormSite)
                __result = 32f;
        }
    }

    public sealed class GenStep_DesertWormArena : GenStep
    {
        public override int SeedPart => 20261104;

        public override void Generate(Map map, GenStepParams parms)
        {
            if (map.Parent is not DesertWormSite)
                return;

            TerrainDef sand = DefDatabase<TerrainDef>.GetNamed("Sand");
            TerrainDef gravel = DefDatabase<TerrainDef>.GetNamed("Gravel");
            TerrainDef sandstone = DefDatabase<TerrainDef>.GetNamed("Sandstone_Rough");
            // A fixed layout makes the fight the same regardless of the world tile's biome.
            foreach (Thing thing in new List<Thing>(map.listerThings.AllThings))
            {
                if (thing is not Pawn && !thing.Destroyed)
                    thing.Destroy(DestroyMode.Vanish);
            }

            foreach (IntVec3 cell in map.AllCells)
            {
                if (cell.Roofed(map))
                    map.roofGrid.SetRoof(cell, null);
                float rock = Mathf.PerlinNoise(cell.x * 0.053f + 11f, cell.z * 0.053f + 27f);
                map.terrainGrid.SetTerrain(cell, rock > 0.73f ? sandstone : rock > 0.65f ? gravel : sand);
            }

            MapGenerator.PlayerStartSpot = new IntVec3(map.Center.x, 0, 8);
            map.fogGrid.ClearAllFog();
            map.weatherManager.TransitionTo(WeatherDefOf.Clear);
        }
    }

    internal static class DesertWormSites
    {
        internal static DesertWormSite GetOrCreate(Map origin, out bool created)
        {
            created = false;
            foreach (Site site in Find.WorldObjects.Sites)
                if (site is DesertWormSite existing && !existing.Destroyed)
                    return existing;

            if (!TileFinder.TryFindNewSiteTile(out PlanetTile tile, origin.Tile, 1, 5))
                return null;

            SitePartDef part = DefDatabase<SitePartDef>.GetNamed("HORG_DesertWormSitePart");
            WorldObjectDef def = DefDatabase<WorldObjectDef>.GetNamed("HORG_DesertWormSite");
            var arena = (DesertWormSite)SiteMaker.MakeSite(part, tile, null, false, 0f, def);
            Find.WorldObjects.Add(arena);
            created = true;
            return arena;
        }

        internal static void NotifyLocated(DesertWormSite arena)
        {
            if (arena == null)
            {
                Messages.Message("RC_DesertWorm_NoTile".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            Find.LetterStack.ReceiveLetter("RC_DesertWorm_SiteFound".Translate(),
                "RC_DesertWorm_SiteFoundText".Translate(), LetterDefOf.NeutralEvent, arena);
        }
    }

    public static class DesertWormDebug
    {
        [DebugAction("Rim Calamity", "Desert Worm: locate test arena",
            actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void LocateArena() => OpenArena(false);

        [DebugAction("Rim Calamity", "Desert Worm: open test arena",
            actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void PreviewArena() => OpenArena(true);

        private static void OpenArena(bool preview)
        {
            Map origin = Find.CurrentMap;
            DesertWormSite arena = DesertWormSites.GetOrCreate(origin, out _);
            if (!preview || arena == null)
            {
                DesertWormSites.NotifyLocated(arena);
                return;
            }

            DesertWormSite destination = arena;
            LongEventHandler.QueueLongEvent(() =>
            {
                bool newPreview = !destination.HasMap;
                Map map = destination.HasMap ? destination.Map : GetOrGenerateMapUtility.GetOrGenerateMap(
                    destination.Tile, destination.PreferredMapSize, destination.def, destination.ExtraGenStepDefs, false);
                if (map != null && map.Parent == destination)
                    LongEventHandler.ExecuteWhenFinished(() =>
                    {
                        CameraJumper.TryJump(map.Center, map);
                        if (newPreview) destination.previewingEmptyMap = true;
                    });
            }, "GeneratingMap", true, null);
        }
    }
}
