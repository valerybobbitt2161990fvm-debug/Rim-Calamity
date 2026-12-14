using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    internal enum SkyIslandKind
    {
        House,
        Lake,
        DraedonLab
    }

    public sealed class SkyIslandLayoutState : CustomMapComponent
    {
        internal const string CloudFloorDefName = "RC_SkyIslandCloudFloor";
        private bool hasLake;
        private bool hasDraedonLab;
        private bool cloudSurfaceApplied;
        private bool skywareChestApplied;
        private bool legacyVegetationRemoved;
        public bool HasLake => hasLake;
        internal SkyIslandKind Kind => hasDraedonLab ? SkyIslandKind.DraedonLab :
            hasLake ? SkyIslandKind.Lake : SkyIslandKind.House;

        public SkyIslandLayoutState(Map map) : base(map) { }
        internal void SetLayout(SkyIslandKind kind)
        {
            hasLake = kind == SkyIslandKind.Lake;
            hasDraedonLab = kind == SkyIslandKind.DraedonLab;
            cloudSurfaceApplied = true;
            legacyVegetationRemoved = true;
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (!skywareChestApplied)
            {
                if (Kind == SkyIslandKind.House) SkywareChest.AddToLegacyHouse(map);
                skywareChestApplied = true;
            }
            if (!legacyVegetationRemoved)
            {
                RemoveLegacyVegetation();
                legacyVegetationRemoved = true;
            }
            if (cloudSurfaceApplied) return;

            TerrainDef cloudFloor = DefDatabase<TerrainDef>.GetNamed(CloudFloorDefName);
            TerrainDef gravel = DefDatabase<TerrainDef>.GetNamed("Gravel");
            TerrainGrid terrain = map.terrainGrid;
            using (map.pathing.DisableIncrementalScope())
            {
                foreach (IntVec3 cell in map.AllCells)
                {
                    TerrainDef under = terrain.UnderTerrainAt(cell);
                    if (under == TerrainDefOf.Soil || under == gravel)
                        terrain.SetUnderTerrain(cell, cloudFloor);
                    else if (under == null)
                    {
                        TerrainDef surface = terrain.TopTerrainAt(cell);
                        if (surface == TerrainDefOf.Soil || surface == gravel)
                            terrain.SetTerrain(cell, cloudFloor);
                    }
                }
            }
            cloudSurfaceApplied = true;
        }

        private void RemoveLegacyVegetation()
        {
            foreach (IntVec3 cell in map.AllCells)
            {
                Plant plant = cell.GetPlant(map);
                if (plant == null || plant.sown ||
                    plant.def.defName is not ("Plant_Grass" or "Plant_Bush" or "Plant_Dandelion")) continue;

                // Vanilla oak was replaced by grass at generation because it is not Standable.
                // Limiting cleanup to the actual ground cover also preserves replanted trees.
                if (cell.GetZone(map) is Zone_Growing ||
                    cell.GetEdifice(map)?.def.building?.SupportsPlants == true) continue;

                plant.Destroy();
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref hasLake, "skyIslandHasLake");
            Scribe_Values.Look(ref hasDraedonLab, "skyIslandHasDraedonLab");
            Scribe_Values.Look(ref cloudSurfaceApplied, "skyIslandCloudSurfaceApplied");
            Scribe_Values.Look(ref skywareChestApplied, "skyIslandChestApplied");
            Scribe_Values.Look(ref legacyVegetationRemoved, "skyIslandLegacyVegetationRemoved");
        }

        internal void MarkChestPlaced() => skywareChestApplied = true;
    }

    public sealed class GenStep_SkyIsland : GenStep
    {
        public override int SeedPart => 92117083;

        internal static SkyIslandKind RollIslandKind()
        {
            int roll = Rand.Range(0, 100);
            if (roll < 30) return SkyIslandKind.DraedonLab;
            return roll < 65 ? SkyIslandKind.House : SkyIslandKind.Lake;
        }

        public override void Generate(Map map, GenStepParams parms)
        {
            SkyIslandKind kind = PocketMapUtility.currentlyGeneratingPortal is SkyIslandPylon pylon
                ? pylon.GeneratingKind : RollIslandKind();
            map.GetComponent<SkyIslandLayoutState>().SetLayout(kind);

            IntVec3 center = map.Center;
            IntVec3 entry = center + new IntVec3(Rand.RangeInclusive(-4, 4), 0, -9);
            IntVec3 feature = center + new IntVec3(Rand.RangeInclusive(-2, 2), 0, 4);
            HashSet<IntVec3> land = MakeIsland(map, center);
            bool house = kind == SkyIslandKind.House;
            bool lab = kind == SkyIslandKind.DraedonLab;
            var room = new CellRect(feature.x - 4, feature.z - 3, 9, 7);
            CellRect labGround = lab ? SkyDraedonLab.Footprint(feature).ExpandedBy(2) : CellRect.Empty;
            if (lab)
                foreach (IntVec3 cell in labGround)
                    land.Add(cell);
            HashSet<IntVec3> water = kind == SkyIslandKind.Lake ? MakeLake(land, feature) : new();
            HashSet<IntVec3> roomWalls = new();
            IntVec3 door = new(feature.x, 0, room.minZ);
            if (house)
                foreach (IntVec3 cell in room)
                    if (cell != door && (cell.x == room.minX || cell.x == room.maxX ||
                                         cell.z == room.minZ || cell.z == room.maxZ))
                        roomWalls.Add(cell);

            var ridge = new HashSet<IntVec3>();
            var veins = new HashSet<IntVec3>();
            CellRect roomBuffer = house ? room.ExpandedBy(2) : labGround;
            foreach (int side in new[] { -1, 1 })
            {
                if (AddVein(side, center, entry, land, water, roomWalls, ridge, veins, roomBuffer) || !lab)
                    continue;
                // A large lab can leave less space for a normal-length mine face.
                if (!AddVein(side, center, entry, land, water, roomWalls, ridge, veins, roomBuffer, 6))
                    AddVein(side, center, entry, land, water, roomWalls, ridge, veins, roomBuffer, 4);
            }

            TerrainDef clouds = DefDatabase<TerrainDef>.GetNamed("RC_SkyIslandVoid");
            TerrainDef cloudFloor = DefDatabase<TerrainDef>.GetNamed(SkyIslandLayoutState.CloudFloorDefName);
            TerrainDef foundation = DefDatabase<TerrainDef>.GetNamed("RC_SkyIslandBedrock");
            TerrainDef woodFloor = DefDatabase<TerrainDef>.GetNamed("WoodPlankFloor");
            TerrainDef waterShallow = DefDatabase<TerrainDef>.GetNamed("WaterShallow");
            TerrainDef labRock = lab ? DefDatabase<TerrainDef>.GetNamed("RC_DraedonSkyRock") : null;
            foreach (IntVec3 cell in map.AllCells)
            {
                if (!land.Contains(cell))
                {
                    map.terrainGrid.SetTerrain(cell, clouds);
                    continue;
                }

                TerrainDef surface = cloudFloor;
                if (water.Contains(cell)) surface = waterShallow;
                else if (house && room.Contains(cell)) surface = woodFloor;
                else if (lab && labGround.Contains(cell)) surface = labRock;
                // Keep a separate foundation for the exposed side walls.
                map.terrainGrid.SetTerrain(cell, surface);
                if (IsExposedEdge(cell, land)) map.terrainGrid.SetFoundation(cell, foundation);
            }

            ThingDef sandstone = DefDatabase<ThingDef>.GetNamed("Sandstone");
            ThingDef ore = DefDatabase<ThingDef>.GetNamed(SkyAerialiteProgression.Unlocked
                ? "RC_AerialiteOreRock" : "RC_UnenchantedAerialiteOreRock");
            foreach (IntVec3 cell in ridge)
                GenSpawn.Spawn(veins.Contains(cell) ? ore : sandstone, cell, map);

            if (house) BuildHouse(map, room, roomWalls, door);
            else if (lab) SkyDraedonLab.Generate(map, feature);

            MapGenerator.PlayerStartSpot = entry;
            GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("RC_SkyIslandExit"), entry, map)
                .SetFaction(Faction.OfPlayer);
        }

        public override void PostMapInitialized(Map map, GenStepParams parms) => map.fogGrid.ClearAllFog();

        private static bool ContainsOrTouches(HashSet<IntVec3> cells, IntVec3 cell)
        {
            if (cells.Contains(cell)) return true;
            foreach (IntVec3 offset in GenAdj.CardinalDirections)
                if (cells.Contains(cell + offset)) return true;
            return false;
        }

        private static bool IsExposedEdge(IntVec3 cell, HashSet<IntVec3> land)
        {
            foreach (IntVec3 offset in GenAdj.CardinalDirections)
                if (!land.Contains(cell + offset)) return true;
            return false;
        }

        private static HashSet<IntVec3> MakeIsland(Map map, IntVec3 center)
        {
            float radiusX = Math.Min(26f + Rand.Range(-2f, 3f), center.x - 4f);
            float radiusZ = Math.Min(18f + Rand.Range(-1f, 2f), center.z - 4f);
            double phaseA = Rand.Range(0f, 6.2831855f), phaseB = Rand.Range(0f, 6.2831855f);
            double phaseC = Rand.Range(0f, 6.2831855f);
            var outline = new HashSet<IntVec3>();
            foreach (IntVec3 cell in map.AllCells)
            {
                if (cell.x < 3 || cell.z < 3 || cell.x >= map.Size.x - 3 || cell.z >= map.Size.z - 3)
                    continue;
                double x = (cell.x - center.x) / radiusX, z = (cell.z - center.z) / radiusZ;
                double angle = Math.Atan2(z, x);
                double edge = 1 + .105 * Math.Sin(angle * 3 + phaseA) +
                              .063 * Math.Sin(angle * 5 + phaseB) + .028 * Math.Sin(angle * 11 + phaseC);
                if (x * x + z * z <= edge * edge) outline.Add(cell);
            }
            return Flood(center, outline);
        }

        private static HashSet<IntVec3> MakeLake(HashSet<IntVec3> land, IntVec3 center)
        {
            var water = new HashSet<IntVec3>();
            float radiusX = Rand.Range(9f, 11.5f), radiusZ = Rand.Range(6f, 8f);
            float phase = Rand.Range(0f, 6.2831855f);
            foreach (IntVec3 cell in new CellRect(center.x - 13, center.z - 10, 27, 21))
            {
                double x = (cell.x - center.x) / radiusX, z = (cell.z - center.z) / radiusZ;
                double edge = 1 + .11 * Math.Sin(3 * Math.Atan2(z, x) + phase);
                if (x * x + z * z > edge * edge || !land.Contains(cell)) continue;
                // Keep at least two dry cells between the lake and open sky.
                bool enclosed = true;
                foreach (IntVec3 near in new CellRect(cell.x - 2, cell.z - 2, 5, 5))
                    if (!land.Contains(near)) { enclosed = false; break; }
                if (enclosed) water.Add(cell);
            }
            return Flood(center, water);
        }

        private static HashSet<IntVec3> Flood(IntVec3 start, HashSet<IntVec3> allowed,
            HashSet<IntVec3> water = null, HashSet<IntVec3> walls = null, HashSet<IntVec3> rock = null)
        {
            var reached = new HashSet<IntVec3>();
            if (!allowed.Contains(start)) return reached;
            var queue = new Queue<IntVec3>();
            reached.Add(start);
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                IntVec3 cell = queue.Dequeue();
                foreach (IntVec3 offset in GenAdj.CardinalDirections)
                {
                    IntVec3 next = cell + offset;
                    if (allowed.Contains(next) && water?.Contains(next) != true && walls?.Contains(next) != true &&
                        rock?.Contains(next) != true && reached.Add(next)) queue.Enqueue(next);
                }
            }
            return reached;
        }

        private static bool AddVein(int side, IntVec3 center, IntVec3 entry, HashSet<IntVec3> land,
            HashSet<IntVec3> water, HashSet<IntVec3> walls, HashSet<IntVec3> ridge, HashSet<IntVec3> veins,
            CellRect roomBuffer, int fixedWidth = 0)
        {
            IntVec3 focus = center + new IntVec3(side * 17, 0, Rand.RangeInclusive(-2, 6));
            HashSet<IntVec3> reachableBefore = Flood(entry, land, water, walls, ridge);
            foreach (IntVec3 anchor in GenRadial.RadialCellsAround(focus, 10f, true))
            {
                int width = fixedWidth > 0 ? fixedWidth : Rand.RangeInclusive(8, 11);
                var rock = new HashSet<IntVec3>();
                var fronts = new List<IntVec3>(width);
                int frontOffset = 0;
                for (int dx = 0; dx < width; dx++)
                {
                    // Keep neighboring columns joined, even where the face bends.
                    frontOffset = Math.Clamp(frontOffset + Rand.RangeInclusive(-1, 1), -2, 2);
                    IntVec3 front = anchor + new IntVec3(dx - width / 2, 0, frontOffset);
                    fronts.Add(front);
                    for (int depth = 0, height = Rand.RangeInclusive(2, 4); depth < height; depth++)
                        rock.Add(front + new IntVec3(0, 0, depth));
                }
                bool fits = true;
                foreach (IntVec3 cell in rock)
                    if (!land.Contains(cell) || ContainsOrTouches(water, cell) || ridge.Contains(cell) ||
                        roomBuffer.Contains(cell) || cell.DistanceToSquared(entry) < 36 ||
                        Math.Sign(cell.x - center.x) != side)
                    { fits = false; break; }
                if (!fits) continue;

                var obstacles = new HashSet<IntVec3>(ridge);
                obstacles.UnionWith(rock);
                HashSet<IntVec3> reached = Flood(entry, land, water, walls, obstacles);
                // Growing the ridges must not separate any remaining walkable land from the arrival point.
                int covered = 0;
                foreach (IntVec3 cell in rock)
                    if (reachableBefore.Contains(cell)) covered++;
                if (reached.Count != reachableBefore.Count - covered) continue;

                // Leave a mineable face on the connected dry path for every deposit.
                foreach (IntVec3 face in fronts)
                    if (!reached.Contains(face + new IntVec3(0, 0, -1))) { fits = false; break; }
                foreach (IntVec3 face in veins)
                    if (!reached.Contains(face + new IntVec3(0, 0, -1))) { fits = false; break; }
                if (!fits) continue;

                ridge.UnionWith(rock);
                veins.UnionWith(fronts);
                return true;
            }
            return false;
        }

        private static void BuildHouse(Map map, CellRect room, HashSet<IntVec3> walls, IntVec3 door)
        {
            foreach (IntVec3 cell in walls)
                GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog), cell, map);
            Thing entrance = ThingMaker.MakeThing(ThingDefOf.Door, ThingDefOf.WoodLog);
            entrance.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(entrance, door, map, Rot4.North);
            foreach (IntVec3 cell in room)
                map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);

            IntVec3 center = room.CenterCell;
            SpawnFurniture("Bed", center + new IntVec3(-2, 0, 1));
            SpawnFurniture("Table1x2c", center + new IntVec3(2, 0, 1));
            SpawnFurniture("Stool", center + new IntVec3(2, 0, -1));
            SkywareChest.Place(map, center + new IntVec3(-2, 0, -1));
            map.GetComponent<SkyIslandLayoutState>().MarkChestPlaced();

            void SpawnFurniture(string name, IntVec3 at)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(name);
                GenSpawn.Spawn(ThingMaker.MakeThing(def, ThingDefOf.WoodLog), at, map, Rot4.North);
            }
        }

    }
}
