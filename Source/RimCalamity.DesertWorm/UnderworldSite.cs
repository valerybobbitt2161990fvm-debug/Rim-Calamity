using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    // The Underworld is a single persistent destination shared by all colony passages.
    public sealed class UnderworldSite : Site
    {
        public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject)
        {
            alsoRemoveWorldObject = false;
            return false;
        }
    }

    [StaticConstructorOnStartup]
    internal static class UnderworldMapSettings
    {
        private static readonly ConditionalWeakTable<Map, SurfaceTile> LocalTiles = new();

        static UnderworldMapSettings()
        {
            var harmony = new Harmony("cross.rimcalamity.underworld");
            harmony.Patch(AccessTools.Method(typeof(MapGenerator), nameof(MapGenerator.GenerateMap)),
                prefix: new HarmonyMethod(typeof(UnderworldMapSettings), nameof(SetSize)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Map), nameof(Map.TileInfo)),
                postfix: new HarmonyMethod(typeof(UnderworldMapSettings), nameof(LocalTile)));
        }

        private static void SetSize(ref IntVec3 __0, MapParent __1)
        {
            if (__1 is UnderworldSite)
                __0 = new IntVec3(UnderworldLayoutPlan.Width, 1, UnderworldLayoutPlan.Height);
        }

        private static void LocalTile(Map __instance, ref Tile __result)
        {
            if (__instance.Parent is UnderworldSite)
                __result = LocalTiles.GetValue(__instance, map => new SurfaceTile(map.Tile)
                {
                    PrimaryBiome = DefDatabase<BiomeDef>.GetNamed("RC_UnderworldBiome"),
                    hilliness = Hilliness.Flat,
                    elevation = 0f,
                    temperature = 30f,
                    rainfall = 0f
                });
        }
    }

    public sealed class UnderworldAtmosphere : CustomMapComponent
    {
        public UnderworldAtmosphere(Map map) : base(map) { }
        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (map.Parent is not UnderworldSite) return;
            map.info.disableSunShadows = true;
            map.skyManager.ForceSetCurSkyGlow(UnderworldLighting.LavaAmbientGlow);
            map.weatherManager.TransitionTo(DefDatabase<WeatherDef>.GetNamed("Underground"));
        }
    }

    internal static class UnderworldDiscovery
    {
        // Called synchronously before queuing map generation, so two passages reuse
        // the same Site; each queued operation then rechecks site.Map before generating.
        internal static UnderworldSite FindOrCreate()
        {
            foreach (Site candidate in Find.WorldObjects.Sites)
                if (candidate is UnderworldSite existing && !existing.Destroyed) return existing;

            foreach (Map map in Find.Maps)
            {
                if (!map.IsPlayerHome || !map.Tile.Valid) continue;
                if (!TileFinder.TryFindNewSiteTile(out PlanetTile tile, map.Tile, 2, 8)
                    && !TileFinder.TryFindNewSiteTile(out tile, map.Tile, 1, 24)) continue;
                var site = (UnderworldSite)SiteMaker.MakeSite(
                    DefDatabase<SitePartDef>.GetNamed("RC_UnderworldSitePart"), tile, null, false, 0f,
                    DefDatabase<WorldObjectDef>.GetNamed("RC_UnderworldSite"));
                Find.WorldObjects.Add(site);
                return site;
            }
            return null;
        }

        [DebugAction("Rim Calamity", "Underworld: open landmark", actionType = DebugActionType.Action,
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void OpenLandmark()
        {
            UnderworldSite site = FindOrCreate();
            if (site == null)
            {
                Messages.Message("RC_UnderworldNoSite".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            LongEventHandler.QueueLongEvent(() =>
            {
                try
                {
                    Map destination = site.Map ?? GetOrGenerateMapUtility.GetOrGenerateMap(site.Tile,
                        new IntVec3(UnderworldLayoutPlan.Width, 1, UnderworldLayoutPlan.Height), site.def, null, false);
                    if (destination?.Parent == site)
                        LongEventHandler.ExecuteWhenFinished(() => CameraJumper.TryJump(
                            new IntVec3(destination.Size.x / 2, 0, UnderworldLayoutPlan.EntryZ), destination));
                }
                catch (Exception exception)
                {
                    Log.Warning("[Rim Calamity] Could not generate the Underworld preview: " + exception);
                }
            }, "GeneratingMap", true, null);
        }
    }
}

