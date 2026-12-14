using System;
using System.Collections.Generic;

namespace RimCalamity
{
    public enum SulphurousTerrain : byte { Sand, Gravel, ShallowWater, DeepWater, Trench }

    // Pure geometry, deliberately independent of Verse/Unity so generation can be
    // checked over many seeds, rectangular maps and all four ocean directions.
    public sealed class SulphurousSeaLayout
    {
        public readonly int Width, Height, Seed, OceanDirection;
        public readonly SulphurousTerrain[,] Cells;
        public readonly bool[,] ClearRock;
        public readonly bool[,] ReservedDry;
        public readonly int IslandX, IslandZ;
        public readonly double IslandAlong;
        private readonly double phase, islandOut, islandAlongRadius, islandOutRadius;
        private readonly List<(double along, double outward, double radius)> pools = new();

        // OceanDirection follows Rot4: north=0, east=1, south=2, west=3.
        public SulphurousSeaLayout(int width, int height, int seed, int oceanDirection)
        {
            if (width < 32 || height < 32) throw new ArgumentOutOfRangeException(nameof(width), "A coastal map requires at least 32 cells on each axis.");
            if (oceanDirection < 0 || oceanDirection > 3) throw new ArgumentOutOfRangeException(nameof(oceanDirection));
            Width = width; Height = height; Seed = seed; OceanDirection = oceanDirection;
            Cells = new SulphurousTerrain[width, height];
            ClearRock = new bool[width, height];
            ReservedDry = new bool[width, height];
            var random = new Random(seed);
            phase = random.NextDouble() * Math.PI * 2;
            IslandAlong = random.Next(2) == 0 ? 0.29 + random.NextDouble() * 0.07 : 0.64 + random.NextDouble() * 0.07;
            islandOut = 0.865 + random.NextDouble() * 0.018;
            islandAlongRadius = 0.16 + random.NextDouble() * 0.025;
            islandOutRadius = 0.078 + random.NextDouble() * 0.015;
            (IslandX, IslandZ) = ToMap(IslandAlong, islandOut);

            // A few tidal depressions sit directly behind the coast; never pepper
            // the entire inland half with unrelated water-noise patches.
            int count = random.Next(4, 8);
            for (int i = 0; i < count; i++)
            {
                double along = 0.06 + random.NextDouble() * 0.88;
                pools.Add((along, ShorelineAt(along) - 0.025 - random.NextDouble() * 0.035,
                    0.010 + random.NextDouble() * 0.013));
            }

            for (int x = 0; x < width; x++)
                for (int z = 0; z < height; z++) GenerateCell(x, z);

            // Finite grids can leave a one-cell diagonal corner beside a shoal.
            // Reconnect only those tiny detached walkable fragments; retain water.
            ConnectWalkableFragments();
        }

        public bool IsWater(int x, int z) => Cells[x, z] >= SulphurousTerrain.ShallowWater;
        public bool IsWalkable(int x, int z) => Cells[x, z] <= SulphurousTerrain.ShallowWater;

        public double ShorelineAt(double along) => 0.605
            + 0.032 * Math.Sin(along * 8.1 + phase)
            + 0.020 * Math.Sin(along * 19.7 + phase * 0.7)
            + 0.009 * Math.Sin(along * 49.0 + phase * 1.3)
            + 0.004 * Math.Sin(along * 103.0 + phase);

        public void ToCoast(int x, int z, out double along, out double outward)
        {
            double nx = (double)x / (Width - 1), nz = (double)z / (Height - 1);
            switch (OceanDirection)
            {
                case 0: along = nx; outward = nz; break;
                case 1: along = nz; outward = nx; break;
                case 2: along = 1 - nx; outward = 1 - nz; break;
                default: along = 1 - nz; outward = 1 - nx; break;
            }
        }

        public (int x, int z) ToMap(double along, double outward)
        {
            double nx, nz;
            switch (OceanDirection)
            {
                case 0: nx = along; nz = outward; break;
                case 1: nx = outward; nz = along; break;
                case 2: nx = 1 - along; nz = 1 - outward; break;
                default: nx = 1 - outward; nz = 1 - along; break;
            }
            return (Math.Clamp((int)Math.Round(nx * (Width - 1)), 0, Width - 1),
                Math.Clamp((int)Math.Round(nz * (Height - 1)), 0, Height - 1));
        }

        private void GenerateCell(int x, int z)
        {
            ToCoast(x, z, out double along, out double outward);
            double shore = ShorelineAt(along);
            double fromShore = outward - shore;
            double grain = Fractal(along * 32, outward * 32, Seed);
            double islandDx = (along - IslandAlong) / islandAlongRadius;
            double islandDz = (outward - islandOut) / islandOutRadius;
            double islandAngle = Math.Atan2(islandDz, islandDx);
            double islandEdge = 1 + 0.11 * Math.Sin(islandAngle * 5 + phase)
                + 0.07 * Math.Sin(islandAngle * 9 - phase) + grain * 0.08;
            double islandDistance = Math.Sqrt(islandDx * islandDx + islandDz * islandDz) - islandEdge;
            bool islandLand = islandDistance <= 0;
            bool land = fromShore <= 0 || islandLand;
            double stone = Fractal(along * 9, outward * 9, Seed ^ 17489);
            SulphurousTerrain kind = land
                ? (stone > 0.18 && (fromShore < -0.035 || islandLand) ? SulphurousTerrain.Gravel : SulphurousTerrain.Sand)
                : (fromShore < 0.045 + grain * 0.013 || islandDistance < 0.26
                    ? SulphurousTerrain.ShallowWater : SulphurousTerrain.DeepWater);

            // Keep the seaward trench offset from the island and its approach.
            double trenchAlong = 1 - IslandAlong + 0.025 * Math.Sin(outward * 18 + phase);
            double trenchWidth = 0.026 + 0.012 * Math.Sin(Math.Clamp((outward - 0.74) / 0.26, 0, 1) * Math.PI);
            if (!land && kind == SulphurousTerrain.DeepWater && outward > 0.75 + grain * 0.02
                && Math.Abs(along - trenchAlong) < trenchWidth + grain * 0.006)
                kind = SulphurousTerrain.Trench;

            if (fromShore < -0.005 && fromShore > -0.095)
                foreach (var pool in pools)
                {
                    double dx = (along - pool.along) / pool.radius;
                    double dz = (outward - pool.outward) / (pool.radius * 0.75);
                    if (dx * dx + dz * dz < 1 + grain * 0.35) { kind = SulphurousTerrain.ShallowWater; break; }
                }

            // A curving, broad submerged sandbar joins the main offshore island.
            // It ends inside both land masses and cannot be cut by the trench.
            double approachStart = ShorelineAt(IslandAlong) - 0.035;
            double approachT = Math.Clamp((outward - approachStart) / (islandOut - approachStart), 0, 1);
            double approachAlong = IslandAlong + 0.045 * Math.Sin(approachT * Math.PI)
                + 0.012 * Math.Sin(approachT * Math.PI * 3);
            double approachWidth = Math.Max(0.021 + 0.010 * Math.Sin(approachT * Math.PI)
                + grain * 0.006, 2.5 / Math.Min(Width, Height));
            if (outward >= approachStart && outward <= islandOut
                && Math.Abs(along - approachAlong) < approachWidth && kind >= SulphurousTerrain.DeepWater)
                kind = SulphurousTerrain.ShallowWater;

            // Preserve normal central starts and a dry exit on the inland side.
            // This is terrain preparation, not an override of PlayerStartSpot.
            double centerDistance = Math.Sqrt((along - 0.5) * (along - 0.5) + (outward - 0.5) * (outward - 0.5));
            bool reserved = centerDistance < 0.092 || outward <= 0.5 && Math.Abs(along - 0.5) < 0.035;
            if (reserved && kind >= SulphurousTerrain.ShallowWater) kind = SulphurousTerrain.Sand;
            Cells[x, z] = kind;
            ReservedDry[x, z] = reserved;
            ClearRock[x, z] = reserved || kind >= SulphurousTerrain.ShallowWater || islandLand || fromShore > -0.07;
        }

        private static double Fractal(double x, double z, int seed) =>
            ValueNoise(x, z, seed) * 0.67 + ValueNoise(x * 2.07, z * 2.07, seed ^ 89153) * 0.33;

        private static double ValueNoise(double x, double z, int seed)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            double fx = x - ix, fz = z - iz;
            fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
            double low = Lerp(Hash(ix, iz, seed), Hash(ix + 1, iz, seed), fx);
            double high = Lerp(Hash(ix, iz + 1, seed), Hash(ix + 1, iz + 1, seed), fx);
            return Lerp(low, high, fz);
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        private static double Hash(int x, int z, int seed)
        {
            unchecked
            {
                uint n = (uint)(x * 374761393 + z * 668265263) ^ (uint)seed;
                n = (n ^ (n >> 13)) * 1274126177;
                return ((n ^ (n >> 16)) & 0xFFFFFF) / 8388607.5 - 1;
            }
        }

        private bool[,] ReachableFromCenter(out int count)
        {
            var reached = new bool[Width, Height];
            var pending = new Queue<(int x, int z)>();
            pending.Enqueue((Width / 2, Height / 2));
            reached[Width / 2, Height / 2] = true;
            count = 0;
            while (pending.Count > 0)
            {
                var cell = pending.Dequeue(); count++;
                Visit(cell.x - 1, cell.z); Visit(cell.x + 1, cell.z);
                Visit(cell.x, cell.z - 1); Visit(cell.x, cell.z + 1);
            }
            return reached;

            void Visit(int x, int z)
            {
                if (x < 0 || z < 0 || x >= Width || z >= Height || reached[x, z] || !IsWalkable(x, z)) return;
                reached[x, z] = true; pending.Enqueue((x, z));
            }
        }

        private void ConnectWalkableFragments()
        {
            bool[,] reachable = ReachableFromCenter(out _);
            // Tiny disconnected shoals are submerged; no colonist can subsequently
            // spawn on a standable tile with no route back to the mainland.
            for (int x = 0; x < Width; x++)
                for (int z = 0; z < Height; z++)
                    if (IsWalkable(x, z) && !reachable[x, z])
                    {
                        Cells[x, z] = SulphurousTerrain.DeepWater;
                        ClearRock[x, z] = true;
                    }
        }

        public SulphurousSeaDiagnostics Diagnose()
        {
            var result = new SulphurousSeaDiagnostics();
            bool[,] reached = ReachableFromCenter(out result.ReachableWalkableCells);
            result.IslandReachable = reached[IslandX, IslandZ];
            for (int x = 0; x < Width; x++)
                for (int z = 0; z < Height; z++)
                {
                    SulphurousTerrain kind = Cells[x, z];
                    result.TerrainCounts[(int)kind]++;
                    if (IsWalkable(x, z)) result.WalkableCells++;
                    if (ReservedDry[x, z] && kind >= SulphurousTerrain.ShallowWater) result.WetReservedCells++;
                    if (reached[x, z] && (x == 0 || x == Width - 1 || z == 0 || z == Height - 1)) result.ReachableEdgeCells++;
                }
            return result;
        }
    }

    public sealed class SulphurousSeaDiagnostics
    {
        public readonly int[] TerrainCounts = new int[5];
        public int WalkableCells, ReachableWalkableCells, WetReservedCells, ReachableEdgeCells;
        public bool IslandReachable;
        public bool AllWalkableConnected => WalkableCells == ReachableWalkableCells;
    }
}
