using HarmonyLib;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    public sealed class DungeonSite : Site
    {
        public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject)
        {
            alsoRemoveWorldObject = false;
            return false;
        }
    }

    // Some arrival actions pass the colony's map size. The same generator
    // serves the pylon and caravans and requires a fixed-size plan.
    [StaticConstructorOnStartup]
    internal static class DungeonMapSize
    {
        static DungeonMapSize()
        {
            new Harmony("cross.rimcalamity.dungeonsize").Patch(
                AccessTools.Method(typeof(MapGenerator), nameof(MapGenerator.GenerateMap)),
                prefix: new HarmonyMethod(typeof(DungeonMapSize), nameof(SetSize)));
        }

        private static void SetSize(ref IntVec3 __0, MapParent __1)
        {
            if (__1 is DungeonSite)
                __0 = new IntVec3(DungeonLayoutPlan.Size, 1, DungeonLayoutPlan.Size);
        }
    }

    public sealed class DungeonDiscovery : GameComponent
    {
        private bool pylonUnlockNotified;
        private bool legacyAutoDiscovery;

        public DungeonDiscovery(Game game) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref pylonUnlockNotified, "rcDungeonPylonUnlockNotified");
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                Scribe_Values.Look(ref legacyAutoDiscovery, "rcDungeonLocated");
                pylonUnlockNotified |= legacyAutoDiscovery;
            }
        }

        public override void LoadedGame()
        {
            if (!legacyAutoDiscovery) return;
            legacyAutoDiscovery = false;
            var objects = Find.WorldObjects;
            for (int i = objects.Sites.Count - 1; i >= 0; i--)
            {
                if (objects.Sites[i] is not DungeonSite site || site.HasMap ||
                    site.questTags is { Count: > 0 } || site.rewards is { Count: > 0 } ||
                    ThingOwnerUtility.GetAllThingsRecursively(site).Count > 0) continue;

                // The old landmark was a valid destination even before anyone entered.
                if (objects.Caravans.Exists(c => c.Tile == site.Tile ||
                    (c.pather.Moving && c.pather.Destination == site.Tile)) ||
                    objects.TravellingTransporters.Exists(t => t.destinationTile == site.Tile)) continue;
                site.Destroy();
            }
        }

        internal static DungeonSite FindOrCreate()
        {
            foreach (Site site in Find.WorldObjects.Sites)
                if (site is DungeonSite existing) return existing;

            if (Find.World.GetComponent<WorldComponent_SulphurousSea>().TryFindDungeonTile(out PlanetTile coastalTile))
                return CreateAt(coastalTile);

            foreach (Map map in Find.Maps)
            {
                if (!map.IsPlayerHome || !map.Tile.Valid) continue;
                if (!TileFinder.TryFindNewSiteTile(out PlanetTile tile, map.Tile, 2, 8)
                    && !TileFinder.TryFindNewSiteTile(out tile, map.Tile, 1, 24)) continue;

                return CreateAt(tile);
            }
            return null;
        }

        private static DungeonSite CreateAt(PlanetTile tile)
        {
            var site = (DungeonSite)SiteMaker.MakeSite(DefDatabase<SitePartDef>.GetNamed("RC_DungeonSitePart"), tile,
                null, false, 0f, DefDatabase<WorldObjectDef>.GetNamed("RC_DungeonSite"));
            Find.WorldObjects.Add(site);
            return site;
        }

        [DebugAction("Rim Calamity", "Dungeon: open landmark", actionType = DebugActionType.Action,
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void OpenLandmark()
        {
            DungeonSite site = FindOrCreate();
            if (site == null)
            {
                Messages.Message("RC_DungeonNoSite".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            LongEventHandler.QueueLongEvent(() =>
            {
                Map map = site.Map ?? GetOrGenerateMapUtility.GetOrGenerateMap(site.Tile, site.PreferredMapSize,
                    site.def, null, false);
                if (map?.Parent == site)
                    LongEventHandler.ExecuteWhenFinished(() => CameraJumper.TryJump(new IntVec3(map.Center.x, 0, 18), map));
            }, "GeneratingMap", true, null);
        }
    }
}
