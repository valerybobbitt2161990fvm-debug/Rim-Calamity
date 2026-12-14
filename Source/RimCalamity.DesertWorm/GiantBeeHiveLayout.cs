using System;
using System.Collections.Generic;

namespace RimCalamity
{
    internal sealed class GiantBeeHiveLayout
    {
        internal enum Tile : byte
        {
            Rock,
            RootFloor,
            WaxFloor,
            Honey,
            WaxWall,
        }

        internal readonly Tile[,] Cells;
        internal readonly int EntryX;
        internal readonly int EntryZ;
        internal readonly int NestX;
        internal readonly int NestZ;

        private const double LayoutSize = 120d;
        private static readonly (int x, int z) NorthwestChamber = (17, 82);
        private static readonly (int x, int z) NortheastChamber = (87, 102);
        private static readonly (int x, int z) EastChamber = (105, 51);
        private static readonly (int x, int z)[] Adjacent = { (-1, 0), (1, 0), (0, -1), (0, 1) };

        internal static IEnumerable<(int x, int z)> SideChamberCenters(int width, int height, int entryX)
        {
            if (entryX == width / 2)
            {
                // The original two-room hive used a centered exit and a 96-cell layout.
                yield return Scale((17, 58), 96d);
                yield return Scale((81, 67), 96d);
                yield break;
            }

            yield return Scale(NorthwestChamber, LayoutSize);
            yield return Scale(NortheastChamber, LayoutSize);
            yield return Scale(EastChamber, LayoutSize);

            (int x, int z) Scale((int x, int z) center, double size) =>
                ((int)Math.Round(center.x * width / size), (int)Math.Round(center.z * height / size));
        }

        internal GiantBeeHiveLayout(int width, int height, int seed)
        {
            Cells = new Tile[width, height];
            var random = new Random(seed);
            double phase = random.NextDouble() * Math.PI * 2;
            double chamberX = 54 + random.NextDouble() * 3 - 1.5;
            double chamberZ = 61 + random.NextDouble() * 3 - 1.5;
            EntryX = (int)Math.Round(54 * width / LayoutSize);
            EntryZ = (int)Math.Round(13 * height / LayoutSize);
            NestX = (int)Math.Round(chamberX * width / LayoutSize);
            NestZ = (int)Math.Round(chamberZ * height / LayoutSize);

            for (int x = 2; x < width - 2; x++)
            for (int z = 2; z < height - 2; z++)
            {
                double scaledX = LayoutSize * x / width;
                double scaledZ = LayoutSize * z / height;
                bool northwestPassage = InPassage(scaledX, scaledZ, NorthwestChamber.x, NorthwestChamber.z, 30, 74, 3.4) ||
                    InPassage(scaledX, scaledZ, 30, 74, chamberX - 12, chamberZ + 7, 3.8);
                bool northeastPassage = InPassage(scaledX, scaledZ, NortheastChamber.x, NortheastChamber.z, 76, 86, 4.2) ||
                    InPassage(scaledX, scaledZ, 76, 86, chamberX + 12, chamberZ + 13, 3.9);
                bool eastPassage = InPassage(scaledX, scaledZ, EastChamber.x, EastChamber.z, 90, 55, 3.7) ||
                    InPassage(scaledX, scaledZ, 90, 55, chamberX + 11, chamberZ - 4, 4.2);
                bool onBranch = northwestPassage || northeastPassage || eastPassage;

                bool mainChamber = InChamber(scaledX, scaledZ, chamberX, chamberZ, 25, 30, phase);
                bool inHive = mainChamber || onBranch ||
                    InChamber(scaledX, scaledZ, NorthwestChamber.x, NorthwestChamber.z, 10, 11.5, phase + 1) ||
                    InChamber(scaledX, scaledZ, NortheastChamber.x, NortheastChamber.z, 13, 10, phase + 2) ||
                    InChamber(scaledX, scaledZ, EastChamber.x, EastChamber.z, 10, 9.5, phase + 3);
                bool inRoots = InChamber(scaledX, scaledZ, 54, 13, 8, 7, phase + 4) ||
                    InPassage(scaledX, scaledZ, 54, 13, 50, 24, 4.0) ||
                    InPassage(scaledX, scaledZ, 50, 24, chamberX, chamberZ - 12, 4.7);

                if (inHive)
                {
                    // Leave room to circle the nest and to cross the hall dry from any branch.
                    bool nearNest = Math.Abs(x - NestX) <= 6 && Math.Abs(z - NestZ) <= 6;
                    bool pool = mainChamber && !onBranch && !inRoots && !nearNest &&
                        (InChamber(scaledX, scaledZ, chamberX - 14, chamberZ - 15, 7, 5.5, phase) ||
                         InChamber(scaledX, scaledZ, chamberX + 14, chamberZ - 15, 6.5, 5.5, phase + 1) ||
                         InChamber(scaledX, scaledZ, chamberX - 7, chamberZ + 20, 8, 4.5, phase + 2));
                    Cells[x, z] = pool ? Tile.Honey : Tile.WaxFloor;
                }
                else if (inRoots)
                {
                    Cells[x, z] = Tile.RootFloor;
                }
            }

            RemoveDisconnectedDryCells(width, height);

            // Lay a continuous wax shell against the chambers, with natural rock behind it.
            for (int x = 2; x < width - 2; x++)
            for (int z = 2; z < height - 2; z++)
                if (Cells[x, z] == Tile.Rock && NearHive(x, z)) Cells[x, z] = Tile.WaxWall;
        }

        private void RemoveDisconnectedDryCells(int width, int height)
        {
            // At grid resolution an irregular contour can leave tiny ledges connected only at a corner.
            var visited = new bool[width, height];
            var pending = new Queue<(int x, int z)>();
            pending.Enqueue((EntryX, EntryZ));
            visited[EntryX, EntryZ] = true;
            while (pending.TryDequeue(out var cell))
            {
                foreach (var direction in Adjacent)
                {
                    int x = cell.x + direction.x;
                    int z = cell.z + direction.z;
                    if (visited[x, z] || Cells[x, z] is not (Tile.RootFloor or Tile.WaxFloor)) continue;
                    visited[x, z] = true;
                    pending.Enqueue((x, z));
                }
            }

            for (int x = 2; x < width - 2; x++)
            for (int z = 2; z < height - 2; z++)
                if (!visited[x, z] && Cells[x, z] is Tile.RootFloor or Tile.WaxFloor) Cells[x, z] = Tile.Rock;
        }

        private bool NearHive(int x, int z)
        {
            for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
                if (dx * dx + dz * dz <= 5 && Cells[x + dx, z + dz] is Tile.WaxFloor or Tile.Honey)
                    return true;
            return false;
        }

        private static bool InChamber(double x, double z, double centerX, double centerZ, double radiusX, double radiusZ,
            double phase)
        {
            double dx = (x - centerX) / radiusX;
            double dz = (z - centerZ) / radiusZ;
            double angle = Math.Atan2(dz, dx);
            double outline = 1 + 0.07 * Math.Cos(5 * angle + phase) + 0.045 * Math.Sin(9 * angle - phase);
            return dx * dx + dz * dz <= outline * outline;
        }

        private static bool InPassage(double x, double z, double startX, double startZ, double endX, double endZ,
            double radius)
        {
            double dx = endX - startX;
            double dz = endZ - startZ;
            double progress = Math.Clamp(((x - startX) * dx + (z - startZ) * dz) / (dx * dx + dz * dz), 0, 1);
            double offsetX = x - (startX + progress * dx);
            double offsetZ = z - (startZ + progress * dz);
            return offsetX * offsetX + offsetZ * offsetZ <= radius * radius;
        }
    }
}
