using System;
using System.Collections.Generic;

namespace RimCalamity
{
    // Pure layout data: deterministic within a map seed, testable without running Unity.
    public sealed class SunkenSeaLayout
    {
        public readonly int Size;
        public readonly byte[,] Cells; // 0 rock, 1 seabed, 2 sand, 3 pool, 4 shallows, 5 geode shell, 6 prism blocks
        public readonly List<(int x, int z, int radius)> Rooms = new();
        public readonly SunkenSeaLabLayout Laboratory;
        public int EntryX => Size / 2;
        public int EntryZ => Size / 10;
        public int MonumentRadius => 24;
        public int ShellThickness => 6;
        public int PrismThickness => 4;
        public int LabX => Laboratory.CenterX;
        public int LabZ => Laboratory.CenterZ;
        public bool InsideMonument(int x, int z) =>
            (x - Size / 2) * (x - Size / 2) + (z - Size / 2) * (z - Size / 2) < MonumentRadius * MonumentRadius;

        public SunkenSeaLayout(int size, int seed)
        {
            Size = size;
            Cells = new byte[size, size];
            Laboratory = new SunkenSeaLabLayout(size, seed);
            var random = new Random(seed);
            Rooms.Add((EntryX, EntryZ, 22));
            for (int row = 0; row < 4; row++)
                for (int col = 0; col < 4; col++)
                    Rooms.Add(((int)(size * (0.17 + 0.22 * col)) + random.Next(-6, 7),
                        (int)(size * (0.22 + 0.21 * row)) + random.Next(-5, 6), random.Next(27, 35)));
            Rooms.Add((size / 2, size / 2, 48));

            foreach (var room in Rooms)
                for (int x = Math.Max(3, room.x - room.radius - 2); x <= Math.Min(size - 4, room.x + room.radius + 2); x++)
                    for (int z = Math.Max(3, room.z - room.radius - 2); z <= Math.Min(size - 4, room.z + room.radius + 2); z++)
                    {
                        double angle = Math.Atan2(z - room.z, x - room.x);
                        double edge = room.radius + 1.6 * Math.Sin(angle * 5 + room.x);
                        double d = Math.Sqrt((x - room.x) * (x - room.x) + (z - room.z) * (z - room.z));
                        // Carve the complete floor first. Individual room rims must not
                        // leave sand seams inside overlapping chambers or at their exits.
                        if (d < edge) Cells[x, z] = 1;
                    }
            // Reserve the same random pool centers before generating the paths, so the
            // existing chamber/corridor layout stays unchanged for an existing map seed.
            var pools = new List<(int x, int z, int radius)>();
            for (int i = 1; i < Rooms.Count; i++)
            {
                var room = Rooms[i];
                int cx = room.x + random.Next(-4, 5), cz = room.z + random.Next(-4, 5);
                pools.Add((cx, cz, room.radius));
            }
            CarveConnection(0, 2, random);
            CarveConnection(0, 3, random);
            for (int i = 1; i <= 16; i++)
            {
                if ((i - 1) % 4 != 3) CarveConnection(i, i + 1, random);
                if (i <= 12) CarveConnection(i, i + 4, random);
            }
            foreach (int room in new[] { 6, 7, 10, 11 }) CarveConnection(room, 17, random);
            CarveLaboratoryApproach(seed);
            // Select only a few complete pools, independently of the travel routes.
            // Shuffle candidates so the same chambers do not always receive water.
            for (int i = pools.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (pools[i], pools[j]) = (pools[j], pools[i]);
            }
            int remainingPools = random.Next(4, 7);
            foreach (var pool in pools)
            {
                if (!TryCreatePool(pool.x, pool.z, pool.radius)) continue;
                if (--remainingPools == 0) break;
            }
            // Entry and landmark reservations are kept out of the pool footprints.
            PaintDisk(EntryX, EntryZ, 9, 1);
            CreateCentralGeode();
            PaintShoreSand(random.NextDouble() * Math.PI * 2);
        }

        private void CarveLaboratoryApproach(int seed)
        {
            // Follow the nonrectangular structure with a small exposed shoreline apron.
            for (int x = Laboratory.OriginX; x < Laboratory.OriginX + Laboratory.Width; x++)
                for (int z = Laboratory.OriginZ; z < Laboratory.OriginZ + Laboratory.Height; z++)
                    if (Laboratory.Tiles[x, z] != 0) PaintDisk(x, z, 3, 1);

            int facingZ = Laboratory.EntranceDirection == 0 ? 1 : -1;
            int entranceX = Laboratory.EntranceX, entranceZ = Laboratory.EntranceZ;
            int approachZ = entranceZ + facingZ * 10;
            for (int step = 0; step <= 10; step++) PaintDisk(entranceX, entranceZ + facingZ * step, 5, 1);
            int best = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < Rooms.Count; i++)
            {
                var room = Rooms[i];
                if (Laboratory.Contains(room.x, room.z, 3) || (room.z - entranceZ) * facingZ < 0) continue;
                double distance = (room.x - entranceX) * (room.x - entranceX) + (room.z - approachZ) * (room.z - approachZ);
                if (distance < bestDistance) { best = i; bestDistance = distance; }
            }
            if (best < 0) best = 0;
            var destination = Rooms[best];
            CarvePath(entranceX, approachZ, destination.x, destination.z, new Random(seed ^ 0x43B821D));
        }

        private void CarveConnection(int a, int b, Random random)
        {
            var from = Rooms[a]; var to = Rooms[b];
            CarvePath(from.x, from.z, to.x, to.z, random);
        }

        private void CarvePath(int fromX, int fromZ, int toX, int toZ, Random random)
        {
            double dx = toX - fromX, dz = toZ - fromZ;
            double length = Math.Sqrt(dx * dx + dz * dz);
            double bend = random.Next(-9, 10);
            for (int step = 0; step <= (int)(length * 2); step++)
            {
                double t = step / (double)(int)(length * 2);
                double offset = Math.Sin(t * Math.PI) * bend;
                int x = (int)Math.Round(fromX + dx * t - dz / length * offset);
                int z = (int)Math.Round(fromZ + dz * t + dx / length * offset);
                PaintDisk(x, z, 7, 1);
            }
        }

        private void CreateCentralGeode()
        {
            int center = Size / 2;
            // An excavatable geode: six stone layers, four prism layers, and an
            // entirely shallow lagoon of radius 14. Ordinary routes pass around it.
            for (int x = center - MonumentRadius - 8; x <= center + MonumentRadius + 8; x++)
                for (int z = center - MonumentRadius - 8; z <= center + MonumentRadius + 8; z++)
                {
                    double d = Math.Sqrt((x-center)*(x-center)+(z-center)*(z-center));
                    if (d >= MonumentRadius + 8) continue;
                    Cells[x,z] = d >= MonumentRadius ? (byte)1 :
                        d >= MonumentRadius - ShellThickness ? (byte)5 :
                        d >= MonumentRadius - ShellThickness - PrismThickness ? (byte)6 :
                        (byte)4;
                }
        }

        private bool TryCreatePool(int cx, int cz, int radius)
        {
            // Mildly irregular shorelines retain a compact, unbroken pool and a broad
            // walkable bank. Reduce a whole pool near a landmark instead of clipping it
            // with the laboratory clearing or central ring in a later terrain pass.
            double rx = radius * 0.48, rz = radius * 0.36;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (rx < 6 || rz < 4.5) break;
                if (PoolFits(cx, cz, rx, rz))
                {
                    int extent = (int)Math.Ceiling(Math.Max(rx, rz) * 1.18);
                    for (int x = cx - extent; x <= cx + extent; x++)
                        for (int z = cz - extent; z <= cz + extent; z++)
                        {
                            byte water = PoolCell(cx, cz, x, z, rx, rz);
                            if (water != 0) Cells[x, z] = water;
                        }
                    return true;
                }
                rx *= 0.9;
                rz *= 0.9;
            }
            return false;
        }

        private bool PoolFits(int cx, int cz, double rx, double rz)
        {
            int extent = (int)Math.Ceiling(Math.Max(rx, rz) * 1.18);
            int center = Size / 2;
            int monumentBank = MonumentRadius + 10;
            for (int x = cx - extent; x <= cx + extent; x++)
                for (int z = cz - extent; z <= cz + extent; z++)
                {
                    if (PoolCell(cx, cz, x, z, rx, rz) == 0) continue;
                    if (x < 3 || z < 3 || x >= Size - 3 || z >= Size - 3 || Cells[x, z] is 0 or 3 or 4) return false;
                    if ((x - center) * (x - center) + (z - center) * (z - center) < monumentBank * monumentBank) return false;
                    if (Laboratory.Contains(x, z, 4)) return false;
                    if ((x - EntryX) * (x - EntryX) + (z - EntryZ) * (z - EntryZ) < 13 * 13) return false;
                }
            return true;
        }

        private static byte PoolCell(int cx, int cz, int x, int z, double rx, double rz)
        {
            double dx = (x - cx) / rx, dz = (z - cz) / rz;
            double angle = Math.Atan2(dz, dx);
            double edge = 1.095 + 0.045 * Math.Sin(angle * 3 + cx) + 0.025 * Math.Cos(angle * 5 + cz);
            double distance = Math.Sqrt(dx * dx + dz * dz) / edge;
            return distance >= 1 ? (byte)0 : distance < 0.78 ? (byte)3 : (byte)4;
        }

        private void PaintShoreSand(double phase)
        {
            // A thin, gently varying deposit follows actual rock edges only. Painting
            // corridors or each room separately produced the old sliced-floor pattern.
            // No rock, water, or passability is changed by this finishing pass.
            for (int x = 3; x < Size - 3; x++)
                for (int z = 3; z < Size - 3; z++)
                {
                    if (Cells[x, z] != 1) continue;
                    double width = 1.5 + 0.42 * Math.Sin(x * 0.13 + phase)
                        + 0.25 * Math.Cos(z * 0.17 - phase);
                    bool nearRock = false;
                    for (int dx = -2; dx <= 2 && !nearRock; dx++)
                        for (int dz = -2; dz <= 2; dz++)
                            if (dx * dx + dz * dz <= width * width &&
                                Cells[x + dx, z + dz] is 0 or 5 or 6)
                            {
                                nearRock = true;
                                break;
                            }
                    if (nearRock) Cells[x, z] = 2;
                }
        }

        private void PaintDisk(int cx, int cz, int radius, byte value)
        {
            for (int x = Math.Max(3, cx - radius); x <= Math.Min(Size - 4, cx + radius); x++)
                for (int z = Math.Max(3, cz - radius); z <= Math.Min(Size - 4, cz + radius); z++)
                    if ((x - cx) * (x - cx) + (z - cz) * (z - cz) <= radius * radius) Cells[x, z] = value;
        }
    }
}
