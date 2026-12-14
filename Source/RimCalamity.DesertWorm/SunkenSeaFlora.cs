using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Native Plant.Print forces square quads. These illustrated sprites have
    // different aspect ratios, so keep the native wind shader but honor both axes.
    public sealed class SunkenSeaPlant : Plant
    {
        private static readonly Color32[] windColors = new Color32[4];

        public override void Print(SectionLayer layer)
        {
            float scale = def.plant.visualSizeRange.LerpThroughRange(Growth);
            Vector2 size = def.graphicData.drawSize * scale;
            Vector3 position = DrawPos;
            position.z = Position.z + Math.Max(0.5f, size.y * 0.5f);
            PlantUtility.SetWindExposureColors(windColors, this);
            Printer_Plane.PrintPlane(layer, position, size, Graphic.MatSingleFor(this),
                0f, (thingIDNumber & 1) == 0, null, windColors, 0.1f, this.HashOffset() % 1024);
        }
    }

    internal static class SunkenSeaFlora
    {
        internal const int GenerationVersion = 2;
        private const int SectorSize = 30;
        private static readonly string[] FloraDefNames = {
            "RC_SeaGrass", "RC_SeaKelp", "RC_SeaKelpLong", "RC_SeaKelpShort"
        };

        private sealed class Sector
        {
            internal readonly int X, Z;
            internal readonly List<IntVec3> Cells = new();
            internal readonly List<IntVec3> ShoreCells = new();
            internal int Existing, Target;
            internal Sector(int x, int z) { X = x; Z = z; }
        }

        internal static int TargetCount(Map map) => Math.Min(1200, Math.Max(120, map.Size.x * map.Size.z / 90));
        internal static int MinimumDesiredCount(Map map) => TargetCount(map) * 4 / 5;

        internal static int CountExisting(Map map)
        {
            int count = 0;
            foreach (string name in FloraDefNames)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                if (def != null) count += map.listerThings.ThingsOfDef(def).Count;
            }
            return count;
        }

        // Seeded once per map by the saved environment component. Existing maps
        // gain vegetation without regenerating terrain, buildings or loot.
        internal static int Generate(Map map)
        {
            var defs = new ThingDef[FloraDefNames.Length];
            for (int i = 0; i < defs.Length; i++) defs[i] = DefDatabase<ThingDef>.GetNamed(FloraDefNames[i]);
            int originalCount = CountExisting(map), target = TargetCount(map);
            if (originalCount >= target) return 0;

            var random = new System.Random(unchecked(map.uniqueID * 397 ^ 0x53EA3002));
            int columns = (map.Size.x + SectorSize - 1) / SectorSize;
            int rows = (map.Size.z + SectorSize - 1) / SectorSize;
            var sectors = new Sector[columns, rows];
            for (int x = 0; x < columns; x++)
                for (int z = 0; z < rows; z++) sectors[x, z] = new Sector(x, z);
            foreach (ThingDef def in defs)
                foreach (Thing plant in map.listerThings.ThingsOfDef(def))
                    if (plant.Position.InBounds(map)) sectors[plant.Position.x / SectorSize, plant.Position.z / SectorSize].Existing++;

            // One bounded census per generation/upgrade. Allocate vegetation across
            // all open cavern sectors so one lucky shoreline cannot consume the budget.
            for (int x = 2; x < map.Size.x - 2; x++)
                for (int z = 2; z < map.Size.z - 2; z++)
                {
                    IntVec3 cell = new(x, 0, z);
                    if (!CanPlace(map, cell)) continue;
                    Sector sector = sectors[x / SectorSize, z / SectorSize];
                    sector.Cells.Add(cell);
                    if (NearShore(map, cell)) sector.ShoreCells.Add(cell);
                }
            var openSectors = new List<Sector>();
            double totalWeight = 0;
            foreach (Sector sector in sectors)
            {
                if (sector.Cells.Count == 0 && sector.Existing == 0) continue;
                openSectors.Add(sector);
                // Existing clusters remove nearby cells from the census; credit their
                // footprint so migration does not under-budget previously planted rooms.
                totalWeight += Math.Sqrt(sector.Cells.Count + sector.Existing * 9);
            }
            if (openSectors.Count == 0) return 0;
            Shuffle(openSectors, random);
            int assigned = 0;
            foreach (Sector sector in openSectors)
            {
                sector.Target = (int)Math.Floor(target * Math.Sqrt(sector.Cells.Count + sector.Existing * 9) / totalWeight);
                assigned += sector.Target;
            }
            for (int i = 0; assigned < target; i++, assigned++) openSectors[i % openSectors.Count].Target++;

            int plants = 0;
            for (int round = 0; round < 16 && originalCount + plants < target; round++)
            {
                int addedThisRound = 0;
                foreach (Sector sector in openSectors)
                {
                    int budget = Math.Min(sector.Target - sector.Existing, target - originalCount - plants);
                    if (budget <= 0 || sector.Cells.Count == 0) continue;
                    int added = AddCluster(map, sector, defs, random, Math.Min(budget, random.Next(7, 12)));
                    sector.Existing += added;
                    plants += added;
                    addedThisRound += added;
                }
                if (addedThisRound == 0) break;
            }
            return plants;
        }

        private static int AddCluster(Map map, Sector sector, ThingDef[] defs, System.Random random, int budget)
        {
            int added = 0;
            for (int attempt = 0; attempt < 12 && added < budget; attempt++)
            {
                List<IntVec3> candidates = sector.ShoreCells.Count > 0 && random.Next(4) != 0 ? sector.ShoreCells : sector.Cells;
                IntVec3 center = candidates[random.Next(candidates.Count)];
                if (!CanPlace(map, center)) continue;
                for (int member = 0; member < 30 && added < budget; member++)
                {
                    IntVec3 cell = member == 0 ? center : center + new IntVec3(random.Next(-5, 6), 0, random.Next(-5, 6));
                    if (cell.x / SectorSize != sector.X || cell.z / SectorSize != sector.Z || !CanPlace(map, cell)) continue;
                    int choice = random.Next(100);
                    ThingDef def = defs[choice < 40 ? 0 : choice < 60 ? 1 : choice < 72 ? 2 : 3];
                    var plant = (Plant)ThingMaker.MakeThing(def);
                    plant.Growth = (float)(0.90 + random.NextDouble() * 0.10);
                    GenSpawn.Spawn(plant, cell, map);
                    added++;
                }
            }
            return added;
        }

        private static void Shuffle<T>(List<T> list, System.Random random)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private static bool CanPlace(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map) || cell.x < 2 || cell.z < 2 || cell.x >= map.Size.x - 2 || cell.z >= map.Size.z - 2) return false;
            string terrain = cell.GetTerrain(map)?.defName;
            if (terrain is not ("RC_SeaBed" or "RC_SeaSand" or "RC_SeaShallows")) return false;
            // Preserve the central geode and its shallow interior, plus the hatch apron.
            if (cell.DistanceToSquared(new IntVec3(map.Size.x / 2, 0, map.Size.z / 2)) < 26 * 26 ||
                cell.DistanceToSquared(new IntVec3(map.Size.x / 2, 0, map.Size.z / 10)) < 10 * 10) return false;
            // Underground maps are covered by natural thick rock before FinalizeInit.
            // Aquatic foliage belongs below that roof; only man-made roofs exclude it.
            RoofDef roof = map.roofGrid.RoofAt(cell);
            if (roof != null && !roof.isNatural) return false;
            // Keep foliage away from already occupied cells, including corals,
            // dropped equipment and player construction on older expedition maps.
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if ((cell + new IntVec3(dx, 0, dz)).GetThingList(map).Count != 0) return false;
            return true;
        }

        private static bool NearShore(Map map, IntVec3 cell)
        {
            foreach (IntVec3 direction in GenAdj.CardinalDirections)
                for (int distance = 1; distance <= 5; distance++)
                {
                    IntVec3 sample = cell + direction * distance;
                    if (!sample.InBounds(map)) continue;
                    string terrain = sample.GetTerrain(map)?.defName;
                    if (terrain is "RC_SeaPool" or "RC_SeaShallows" or "RC_SeaRockFloor") return true;
                }
            return false;
        }
    }
}
