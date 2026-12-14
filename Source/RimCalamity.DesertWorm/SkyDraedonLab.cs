using System;
using RimWorld;
using Verse;

namespace RimCalamity
{
    internal static class SkyDraedonLab
    {
        private const int HalfWidth = 11;
        private const int CoreHalfWidth = 4;
        private const int CoreHalfDepth = 6;
        private const int WingHalfDepth = 4;

        internal static CellRect Footprint(IntVec3 feature) =>
            new(feature.x - HalfWidth, feature.z - CoreHalfDepth, HalfWidth * 2 + 1, CoreHalfDepth * 2 + 1);

        internal static void Generate(Map map, IntVec3 feature)
        {
            TerrainDef metalFloor = DefDatabase<TerrainDef>.GetNamed("RC_LabFloor");
            TerrainDef serviceFloor = DefDatabase<TerrainDef>.GetNamed("RC_LabServiceFloor");
            TerrainDef hazardFloor = DefDatabase<TerrainDef>.GetNamed("RC_LabHazardFloor");
            TerrainDef cinderFloor = DefDatabase<TerrainDef>.GetNamed("RC_DraedonCinderFloor");
            ThingDef wall = DefDatabase<ThingDef>.GetNamed("RC_LabWall");
            ThingDef door = DefDatabase<ThingDef>.GetNamed("RC_LabDoor");
            ThingDef warning = DefDatabase<ThingDef>.GetNamed("RC_LabWarning");
            CellRect footprint = Footprint(feature);

            foreach (IntVec3 cell in footprint)
            {
                int x = cell.x - feature.x;
                int z = cell.z - feature.z;
                if (!InsideShell(x, z)) continue;

                bool wallCell = IsWall(x, z);
                bool warningCell = Math.Abs(x) <= 1 && z == -5;
                TerrainDef floor = metalFloor;
                if (warningCell)
                    floor = hazardFloor;
                else if (Math.Abs(x) < CoreHalfWidth && z >= 0 && z < CoreHalfDepth)
                    floor = cinderFloor;
                else if (wallCell || IsWall(x - 1, z) || IsWall(x + 1, z) || IsWall(x, z - 1) || IsWall(x, z + 1))
                    floor = serviceFloor;
                map.terrainGrid.SetTerrain(cell, floor);

                if (IsDoor(x, z))
                    Spawn(map, door, cell, x == 0 ? Rot4.North : Rot4.East);
                else if (wallCell)
                    Spawn(map, wall, cell, Rot4.North);
                else if (warningCell)
                    Spawn(map, warning, cell, Rot4.North);
            }

            // Two wall stubs break up the view from the airlock and leave the center aisle clear.
            Place("RC_DraedonCinderCore", 0, 2);
            Place("RC_DraedonSkyTurret", -2, 4, Rot4.South, faction: Faction.OfAncientsHostile);
            Place("RC_DraedonSkyTurret", 2, 4, Rot4.South, faction: Faction.OfAncientsHostile);
            Place("RC_LabLight", -3, -4);
            Place("RC_LabLight", 3, -4);

            // The west wing keeps the survey record and measured samples.
            Place("RC_DraedonMonitor", -9, 2);
            Place("RC_DraedonSkyArchive", -7, 2, cacheKind: "skyArchive");
            Place("RC_DraedonHologram", -6, 1);
            Place("RC_DraedonSampleCabinet", -10, 0);
            Place("RC_LabLight", -10, -3);
            Place("RC_LabVent", -9, 3);

            // The east wing contained the live samples and test equipment.
            Place("RC_DraedonCharger", 6, 3);
            Place("RC_DraedonSkyGrowCabinet", 9, 3);
            Place("RC_DraedonPowerCellFactory", 8, 1);
            Place("RC_DraedonSkySupplies", 10, -2, cacheKind: "skySupplies");
            Place("RC_LabLight", 10, -3);
            Place("RC_LabPipe", 10, 0, Rot4.North);

            foreach (IntVec3 cell in footprint)
            {
                if (InsideShell(cell.x - feature.x, cell.z - feature.z))
                    map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
            }

            void Place(string name, int x, int z, Rot4? rotation = null, string cacheKind = null, Faction faction = null)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(name);
                IntVec3 cell = feature + new IntVec3(x, 0, z);
                Spawn(map, def, cell, rotation ?? Rot4.North, cacheKind, faction);
            }
        }

        private static bool InsideShell(int x, int z)
        {
            int depth = Math.Abs(x) <= CoreHalfWidth ? CoreHalfDepth : WingHalfDepth;
            return Math.Abs(x) <= HalfWidth && Math.Abs(z) <= depth;
        }

        private static bool IsDoor(int x, int z) =>
            (x == 0 && z == -CoreHalfDepth) || (Math.Abs(x) == CoreHalfWidth && z == -2);

        private static bool IsWall(int x, int z)
        {
            if (!InsideShell(x, z) || IsDoor(x, z)) return false;
            int depth = Math.Abs(x) <= CoreHalfWidth ? CoreHalfDepth : WingHalfDepth;
            return Math.Abs(x) == CoreHalfWidth || Math.Abs(x) == HalfWidth || Math.Abs(z) == depth ||
                   (Math.Abs(x) == 2 && z == -3);
        }

        private static void Spawn(Map map, ThingDef def, IntVec3 cell, Rot4 rotation,
            string cacheKind = null, Faction faction = null)
        {
            Thing thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? ThingDefOf.Steel : null);
            if (cacheKind != null && thing is SunkenSeaLabCache cache)
                cache.InitializeContents(cacheKind);
            if (faction != null)
                thing.SetFaction(faction);
            GenSpawn.Spawn(thing, cell, map, rotation);
        }
    }
}
