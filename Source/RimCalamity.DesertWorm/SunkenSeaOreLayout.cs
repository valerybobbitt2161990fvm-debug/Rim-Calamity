using System;
using System.Collections.Generic;

namespace RimCalamity
{
    // Generation-only overlay: leaves the cave's terrain and landmark layout intact.
    public sealed class SunkenSeaOreLayout
    {
        public static readonly string[] DefNames = {
            null, "MineableSteel", "MineableComponentsIndustrial", "MineableSilver",
            "MineableGold", "MineableUranium", "MineablePlasteel", "MineableJade"
        };
        private static readonly (int x, int z)[] Neighbors = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        public readonly byte[,] Cells;

        public SunkenSeaOreLayout(SunkenSeaLayout layout, int seed)
        {
            int size = layout.Size;
            Cells = new byte[size, size];
            var distance = new int[size, size];
            var queue = new Queue<(int x, int z)>();
            for (int x = 0; x < size; x++)
                for (int z = 0; z < size; z++)
                {
                    distance[x, z] = int.MaxValue;
                    if (layout.Cells[x, z] is 1 or 2 or 3 or 4)
                    {
                        distance[x, z] = 0;
                        queue.Enqueue((x, z));
                    }
                }
            // Keep deposits in mineable cavern walls, rather than the far map perimeter.
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                if (distance[cell.x, cell.z] >= 18) continue;
                foreach (var delta in Neighbors)
                {
                    int x = cell.x + delta.x, z = cell.z + delta.z;
                    if (x < 0 || z < 0 || x >= size || z >= size || layout.Cells[x, z] != 0 ||
                        distance[x, z] != int.MaxValue) continue;
                    distance[x, z] = distance[cell.x, cell.z] + 1;
                    queue.Enqueue((x, z));
                }
            }

            var candidates = new List<(int x, int z)>();
            for (int x = 8; x < size - 8; x++)
                for (int z = 8; z < size - 8; z++)
                    if (layout.Cells[x, z] == 0 && distance[x, z] >= 2 && distance[x, z] <= 14)
                        candidates.Add((x, z));
            if (candidates.Count == 0) return;

            var random = new Random(seed);
            var reserved = new bool[size, size];
            bool Eligible(int x, int z) => x >= 8 && z >= 8 && x < size - 8 && z < size - 8 &&
                layout.Cells[x, z] == 0 && distance[x, z] <= 18 && !reserved[x, z];
            int veinCount = random.Next(12, 19);
            for (int vein = 0; vein < veinCount; vein++)
            {
                int roll = random.Next(100);
                byte type = roll < 55 ? (byte)1 : roll < 80 ? (byte)2 : roll < 86 ? (byte)3 :
                    roll < 90 ? (byte)4 : roll < 94 ? (byte)5 : roll < 97 ? (byte)6 : (byte)7;
                int length = type == 1 ? random.Next(6, 13) : type == 2 ? random.Next(3, 6) : random.Next(2, 5);
                for (int attempt = 0; attempt < 128; attempt++)
                {
                    var start = candidates[random.Next(candidates.Count)];
                    if (!Eligible(start.x, start.z)) continue;
                    var frontier = new List<(int x, int z)> { start };
                    var visited = new HashSet<(int x, int z)> { start };
                    var deposit = new List<(int x, int z)>();
                    while (frontier.Count > 0 && deposit.Count < length)
                    {
                        int index = random.Next(frontier.Count);
                        var cell = frontier[index];
                        frontier.RemoveAt(index);
                        deposit.Add(cell);
                        foreach (var delta in Neighbors)
                        {
                            var next = (x: cell.x + delta.x, z: cell.z + delta.z);
                            if (Eligible(next.x, next.z) && visited.Add(next)) frontier.Add(next);
                        }
                    }
                    if (deposit.Count != length) continue;
                    foreach (var cell in deposit)
                    {
                        Cells[cell.x, cell.z] = type;
                        // A little ordinary stone separates neighbouring veins.
                        for (int dx = -2; dx <= 2; dx++)
                            for (int dz = -2; dz <= 2; dz++) reserved[cell.x + dx, cell.z + dz] = true;
                    }
                    break;
                }
            }
        }
    }
}
