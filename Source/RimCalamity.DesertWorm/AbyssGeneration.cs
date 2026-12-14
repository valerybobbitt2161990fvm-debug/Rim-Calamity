using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public static class AbyssUtility
    {
        public const int MapWidth = 100;
        public const int MapHeight = 300;
        public const int LayerBoundary = 140;
        public const string MapDefName = "RC_AbyssMap";

        public static bool AppliesTo(Map map) => map?.Parent?.MapGeneratorDef?.defName == MapDefName;

        public static int LayerAt(Map map, IntVec3 cell) =>
            AppliesTo(map) && cell.InBounds(map) ? (cell.z >= LayerBoundary ? 1 : 2) : 0;

        public static IntVec3 LandingCell(Map map, int layer)
        {
            if (map == null) return IntVec3.Invalid;
            int z = layer == 2 ? Mathf.RoundToInt(map.Size.z * 0.4f) : map.Size.z - 18;
            return new IntVec3(map.Size.x / 2, 0, Mathf.Clamp(z, 8, map.Size.z - 9));
        }
    }

    // Both depth bands share one narrow map. The outline is generated once;
    // exploration and transit do not create a second map for the second layer.
    public sealed class GenStep_AbyssTerrain : GenStep
    {
        public override int SeedPart => 829212026;

        public override void Generate(Map map, GenStepParams parms)
        {
            if (!AbyssUtility.AppliesTo(map)) return;
            var layout = new AbyssTerrainLayout(map.Size.x, map.Size.z, Rand.Int);
            TerrainDef upperBed = DefDatabase<TerrainDef>.GetNamed("RC_AbyssUpperBed");
            TerrainDef lowerBed = DefDatabase<TerrainDef>.GetNamed("RC_AbyssLowerBed");
            TerrainDef upperShelf = DefDatabase<TerrainDef>.GetNamed("RC_AbyssUpperShelf");
            TerrainDef lowerShelf = DefDatabase<TerrainDef>.GetNamed("RC_AbyssLowerShelf");
            TerrainDef upperRock = DefDatabase<TerrainDef>.GetNamed("RC_AbyssShaleFloor");
            TerrainDef lowerRock = DefDatabase<TerrainDef>.GetNamed("RC_AbyssGravelFloor");
            ThingDef shale = DefDatabase<ThingDef>.GetNamed("RC_AbyssShaleRock");
            ThingDef gravel = DefDatabase<ThingDef>.GetNamed("RC_AbyssGravelRock");
            ThingDef steel = DefDatabase<ThingDef>.GetNamed("MineableSteel");

            using (map.pathing.DisableIncrementalScope())
                foreach (IntVec3 cell in map.AllCells)
                {
                    // A slightly broken geological boundary avoids a straight
                    // horizontal stripe while depth progression stays at z=140.
                    bool lower = cell.z < AbyssUtility.LayerBoundary +
                        Mathf.RoundToInt(3f * Mathf.Sin(cell.x * 0.19f));
                    bool wall = layout.Walls[cell.x, cell.z];
                    TerrainDef terrain = wall ? (lower ? lowerRock : upperRock) :
                        layout.NearRock(cell.x, cell.z, 2) ? (lower ? lowerShelf : upperShelf) :
                        (lower ? lowerBed : upperBed);
                    map.terrainGrid.SetTerrain(cell, terrain);
                    if (!wall) continue;
                    GenSpawn.Spawn(layout.Steel[cell.x, cell.z] ? steel : lower ? gravel : shale, cell, map);
                    // Only supported rock cells are roofed. A water column must
                    // not become an unsupported thick roof after a wall is mined.
                    map.roofGrid.SetRoof(cell, RoofDefOf.RoofRockThick);
                }

            ScatterDetails(map, layout);
            MapGenerator.PlayerStartSpot = AbyssUtility.LandingCell(map, 1);
            // Do not clear fog here. The exploration component owns local vision.
        }

        private static void ScatterDetails(Map map, AbyssTerrainLayout layout)
        {
            ThingDef coral = DefDatabase<ThingDef>.GetNamed("RC_AbyssCoral");
            ThingDef kelp = DefDatabase<ThingDef>.GetNamed("RC_AbyssKelp");
            ThingDef mush = DefDatabase<ThingDef>.GetNamed("RC_PlantyMushPatch");
            var used = new List<IntVec3>();
            // A bounded number of static props: no plant growth, spawn ticks,
            // oxygen simulation, or fauna population component is required.
            for (int group = 0; group < 3; group++)
            {
                int count = group == 0 ? 24 : group == 1 ? 28 : 26;
                int placed = 0;
                for (int attempt = 0; attempt < 1200 && placed < count; attempt++)
                {
                    IntVec3 c = new(Rand.Range(8, map.Size.x - 8), 0,
                        group == 0 ? Rand.Range(AbyssUtility.LayerBoundary + 7, map.Size.z - 12) :
                        Rand.Range(12, AbyssUtility.LayerBoundary - 7));
                    if (layout.Walls[c.x, c.z] || layout.Reserved(c.x, c.z) ||
                        !layout.NearRock(c.x, c.z, group == 2 ? 3 : 2) || !c.Standable(map) ||
                        used.Exists(p => p.DistanceToSquared(c) < 18)) continue;
                    GenSpawn.Spawn(group == 0 ? coral : group == 1 ? kelp : mush, c, map);
                    used.Add(c);
                    placed++;
                }
            }
        }
    }

    // Pure bounded layout data also allows route/landing validation without
    // instantiating any game things. North is shallow, south is deep.
    internal sealed class AbyssTerrainLayout
    {
        internal readonly bool[,] Walls;
        internal readonly bool[,] Steel;
        private readonly int width;
        private readonly int height;
        private readonly int[] spine;

        internal AbyssTerrainLayout(int width, int height, int seed)
        {
            this.width = width;
            this.height = height;
            Walls = new bool[width, height];
            Steel = new bool[width, height];
            spine = new int[height];
            var random = new System.Random(seed);
            double phase = random.NextDouble() * Math.PI * 2;
            for (int z = 0; z < height; z++)
            {
                double drift = 5 * Math.Sin(z / 27.0 + phase) + 3 * Math.Sin(z / 10.5 + phase * 2);
                int center = width / 2 + (int)Math.Round(drift);
                spine[z] = width / 2 + (int)Math.Round(4 * Math.Sin(z / 26.0 + phase));
                double breadth = 27 + 4 * Math.Sin(z / 19.0 + phase) + 3 * Math.Sin(z / 7.0);
                int left = center - (int)breadth;
                int right = center + (int)breadth;
                for (int x = 0; x < width; x++)
                    Walls[x, z] = x < left || x > right || z < 6 || z >= height - 6;
            }

            // Long broken side ledges are the dominant silhouette, not rooms.
            for (int z = 22, side = 0; z < height - 20; z += random.Next(13, 21), side++)
            {
                bool fromLeft = side % 2 == 0;
                int center = width / 2;
                int tip = fromLeft ? center - random.Next(5, 15) : center + random.Next(5, 15);
                int begin = fromLeft ? 9 : width - 10;
                int step = fromLeft ? 1 : -1;
                int bend = random.Next(-5, 6);
                int length = Math.Abs(tip - begin);
                for (int i = 0, x = begin; i <= length; i++, x += step)
                {
                    double t = i / (double)Math.Max(1, length);
                    int cz = z + (int)Math.Round(t * bend + 1.4 * Math.Sin(t * 5));
                    int radius = Math.Max(1, (int)Math.Round((1 - t) * 4 + random.NextDouble()));
                    for (int zz = cz - radius; zz <= cz + radius; zz++)
                        if (zz > 6 && zz < height - 6 && x > 4 && x < width - 5) Walls[x, zz] = true;
                }
                // An offset spur on some ledges gives a fractured layered edge.
                if (side % 3 == 0)
                    Ellipse(tip + (fromLeft ? -6 : 6), z + bend + 5, 7, 2, true);
            }

            for (int n = 0; n < 17; n++)
            {
                int z = random.Next(18, height - 22);
                int x = width / 2 + (n % 2 == 0 ? -1 : 1) * random.Next(8, 19);
                Ellipse(x, z, random.Next(3, 7), random.Next(2, 5), true);
            }

            // Reserve a continuous seven-cell channel. Consecutive spine
            // centers differ by at most one, retaining >5 cardinally joined cells.
            for (int z = 8; z < height - 8; z++)
                for (int x = spine[z] - 3; x <= spine[z] + 3; x++) Walls[x, z] = false;
            ClearLanding(height - 18);
            ClearLanding((int)Math.Round(height * 0.4));
            FillIsolatedPockets();

            // Six small, exposed steel seams. No hardmode materials or default
            // random ore step is used; the entire map contains at most 30 blocks.
            int seams = 0;
            for (int attempt = 0; attempt < 800 && seams < 6; attempt++)
            {
                int x = random.Next(10, width - 10);
                int z = random.Next(18, height - 18);
                if (!Walls[x, z] || !NearOpen(x, z) || Reserved(x, z)) continue;
                int added = 0;
                for (int dz = -1; dz <= 1 && added < 5; dz++)
                    for (int dx = -1; dx <= 1 && added < 5; dx++)
                        if (Walls[x + dx, z + dz] && !Steel[x + dx, z + dz])
                        { Steel[x + dx, z + dz] = true; added++; }
                seams++;
            }
        }

        private void Ellipse(int x, int z, int rx, int rz, bool rock)
        {
            for (int xx = Math.Max(5, x - rx); xx <= Math.Min(width - 6, x + rx); xx++)
                for (int zz = Math.Max(6, z - rz); zz <= Math.Min(height - 7, z + rz); zz++)
                    if ((xx - x) * (xx - x) / (float)(rx * rx) +
                        (zz - z) * (zz - z) / (float)(rz * rz) <= 1f)
                        Walls[xx, zz] = rock;
        }

        private void ClearLanding(int z)
        {
            // The landing square and its short join to the wandering channel.
            for (int zz = z - 4; zz <= z + 4; zz++)
            {
                int a = Math.Min(width / 2 - 4, spine[zz] - 3);
                int b = Math.Max(width / 2 + 4, spine[zz] + 3);
                for (int x = a; x <= b; x++) Walls[x, zz] = false;
            }
        }

        private void FillIsolatedPockets()
        {
            var seen = new bool[width, height];
            var pending = new Queue<int>();
            int startX = width / 2;
            int startZ = height - 18;
            seen[startX, startZ] = true;
            pending.Enqueue(startZ * width + startX);
            int[] dx = { -1, 1, 0, 0 };
            int[] dz = { 0, 0, -1, 1 };
            while (pending.Count > 0)
            {
                int index = pending.Dequeue();
                int x = index % width, z = index / width;
                for (int n = 0; n < 4; n++)
                {
                    int xx = x + dx[n], zz = z + dz[n];
                    if (xx < 0 || xx >= width || zz < 0 || zz >= height || seen[xx, zz] || Walls[xx, zz]) continue;
                    seen[xx, zz] = true;
                    pending.Enqueue(zz * width + xx);
                }
            }
            for (int x = 0; x < width; x++)
                for (int z = 0; z < height; z++)
                    if (!Walls[x, z] && !seen[x, z]) Walls[x, z] = true;
        }

        internal bool Reserved(int x, int z) =>
            Math.Abs(x - spine[z]) <= 3 ||
            (Math.Abs(x - width / 2) <= 5 &&
             (Math.Abs(z - (height - 18)) <= 5 || Math.Abs(z - (int)Math.Round(height * 0.4)) <= 5));

        internal bool NearRock(int x, int z, int radius)
        {
            for (int dx = -radius; dx <= radius; dx++)
                for (int dz = -radius; dz <= radius; dz++)
                    if (x + dx >= 0 && x + dx < width && z + dz >= 0 && z + dz < height && Walls[x + dx, z + dz])
                        return true;
            return false;
        }

        private bool NearOpen(int x, int z) => !Walls[x - 1, z] || !Walls[x + 1, z] ||
            !Walls[x, z - 1] || !Walls[x, z + 1];
    }
}
