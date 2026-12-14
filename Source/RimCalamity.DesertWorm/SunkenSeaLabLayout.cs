using System;
using System.Collections.Generic;

namespace RimCalamity
{
    public sealed class SunkenSeaLabPlacement
    {
        public readonly string DefName;
        public readonly int X, Z, Rotation, SizeX, SizeZ;
        public readonly int MinX, MinZ, OccupiedWidth, OccupiedHeight;

        // X/Z is the spawn anchor; sizes are the unrotated ThingDef dimensions.
        public SunkenSeaLabPlacement(string defName, int x, int z, int rotation, int sizeX, int sizeZ,
            int minX, int minZ, int occupiedWidth, int occupiedHeight)
        {
            DefName = defName; X = x; Z = z; Rotation = rotation;
            SizeX = sizeX; SizeZ = sizeZ;
            MinX = minX; MinZ = minZ; OccupiedWidth = occupiedWidth; OccupiedHeight = occupiedHeight;
        }
    }

    // A deterministic, multi-wing facility. All public coordinates are map cells.
    public sealed class SunkenSeaLabLayout
    {
        public const int FootprintWidth = 53;
        public const int FootprintHeight = 49;
        public int Width => FootprintWidth;
        public int Height => FootprintHeight;
        public readonly int OriginX, OriginZ, Corner, Rotation;
        public int CenterX => OriginX + Width / 2;
        public int CenterZ => OriginZ + Height / 2;
        public readonly int EntranceX, EntranceZ;
        public int EntranceDirection => Rotation == 0 ? 2 : 0;
        // 0 outside, 1 floor, 2 wall, 3 door, 4 water, 5 observation glass, 6 hazard floor.
        public readonly byte[,] Tiles;
        public readonly List<SunkenSeaLabPlacement> Placements = new();
        private readonly byte[,] blueprint = new byte[FootprintWidth, FootprintHeight];
        private readonly bool[,] occupied = new bool[FootprintWidth, FootprintHeight];

        public SunkenSeaLabLayout(int mapSize, int seed)
        {
            // Separate random stream leaves the accepted cave/pool random sequence intact.
            Corner = new Random(seed ^ 0x2D64A713).Next(4); // SW, SE, NW, NE
            OriginX = (Corner & 1) == 0 ? 12 : mapSize - Width - 12;
            OriginZ = Corner < 2 ? 12 : mapSize - Height - 12;
            Rotation = Corner < 2 ? 2 : 0;
            Tiles = new byte[mapSize, mapSize];
            (EntranceX, EntranceZ) = ToWorld(24, 1);
            BuildShell();
            for (int x = 0; x < Width; x++)
                for (int z = 0; z < Height; z++)
                {
                    var world = ToWorld(x, z);
                    Tiles[world.x, world.z] = blueprint[x, z];
                }
            Furnish();
        }

        public bool Contains(int x, int z, int padding = 0) =>
            x >= OriginX - padding && x < OriginX + Width + padding &&
            z >= OriginZ - padding && z < OriginZ + Height + padding;

        private (int x, int z) ToWorld(int x, int z) => Rotation == 0
            ? (OriginX + x, OriginZ + z)
            : (OriginX + Width - 1 - x, OriginZ + Height - 1 - z);

        private void BuildShell()
        {
            Room(1, 28, 16, 46);  // Large observation tank and two-sided viewing aisle.
            Room(19, 40, 36, 47); // Research/server gallery.
            Room(18, 16, 38, 36); // Four-sided circulation hall around the core.
            Room(42, 28, 51, 43); // Secondary cultivation and machinery wing.
            Room(2, 10, 13, 24);  // Stores and service room.
            Room(33, 2, 49, 13);  // Control and two distinct archive stations.
            Room(19, 1, 29, 12);  // Entrance airlock and reception vestibule.

            PassageHorizontal(16, 18, 33);
            PassageHorizontal(16, 19, 44);
            PassageHorizontal(38, 42, 33);
            PassageHorizontal(13, 18, 20);
            PassageHorizontal(13, 19, 11);
            PassageVertical(27, 36, 40);
            PassageVertical(25, 12, 16);
            PassageVertical(35, 13, 16);
            // Service doors reach the two small open-air courts enclosed by the loops.
            blueprint[22, 36] = 3;
            blueprint[21, 16] = 3;

            Room(24, 22, 32, 30);
            blueprint[28, 22] = 3;
            blueprint[28, 30] = 3;
            for (int x = 25; x <= 31; x++)
                for (int z = 23; z <= 29; z++)
                    if (x == 25 || x == 31 || z == 23 || z == 29) blueprint[x, z] = 6;

            // A physical water basin, bordered by glass; it is not a giant furniture sprite.
            for (int x = 4; x <= 13; x++)
                for (int z = 32; z <= 43; z++)
                    blueprint[x, z] = x == 4 || x == 13 || z == 32 || z == 43 ? (byte)5 : (byte)4;

            for (int x = 20; x <= 28; x++) blueprint[x, 6] = 2;
            blueprint[24, 6] = 3;
            blueprint[24, 1] = 3;
            for (int x = 21; x <= 27; x++) blueprint[x, 3] = 6;
        }

        private void Room(int minX, int minZ, int maxX, int maxZ)
        {
            for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                    blueprint[x, z] = x == minX || x == maxX || z == minZ || z == maxZ ? (byte)2 : (byte)1;
        }

        private void PassageHorizontal(int fromX, int toX, int z)
        {
            for (int x = fromX + 1; x < toX; x++)
                for (int dz = -2; dz <= 2; dz++)
                    blueprint[x, z + dz] = Math.Abs(dz) == 2 ? (byte)2 : (byte)1;
            blueprint[fromX, z] = 3;
            blueprint[toX, z] = 3;
        }

        private void PassageVertical(int x, int fromZ, int toZ)
        {
            for (int z = fromZ + 1; z < toZ; z++)
                for (int dx = -2; dx <= 2; dx++)
                    blueprint[x + dx, z] = Math.Abs(dx) == 2 ? (byte)2 : (byte)1;
            blueprint[x, fromZ] = 3;
            blueprint[x, toZ] = 3;
        }

        private void Furnish()
        {
            AddMachine("RC_LabReactor", 28, 26, 3, 3);
            AddMachine("RC_LabConsole", 27, 19, 2, 1);
            AddMachine("RC_DraedonMonitor", 26, 5, 2, 1);

            // Place the observation station beside the basin, leaving both side aisles free.
            AddMachine("RC_DraedonSeaPrismRig", 9, 30, 3, 2);
            AddMachine("RC_DraedonSeaPump", 12, 31, 2, 1);
            AddMachine("RC_DraedonHologram", 4, 30, 1, 1);
            AddMachine("RC_DraedonMonitor", 5, 29, 2, 1);

            // Cultivation and research each have a place to handle specimens.
            AddMachine("RC_LabTank", 45, 33, 3, 3);
            AddMachine("RC_LabTank", 48, 39, 3, 3);
            AddMachine("RC_DraedonSampleBench", 44, 41, 2, 1);
            AddMachine("RC_DraedonSampleCabinet", 47, 41, 1, 1);
            AddMachine("RC_DraedonSampleCabinet", 43, 38, 1, 1);

            AddMachine("RC_LabConsole", 23, 42, 2, 1);
            AddMachine("RC_DraedonSampleBench", 30, 42, 2, 1);
            AddMachine("RC_LabServer", 21, 46, 2, 1);
            AddMachine("RC_LabServer", 26, 46, 2, 1);
            AddMachine("RC_LabServer", 31, 46, 2, 1);

            // Schematic first, research log second: both in the control/archive room.
            AddMachine("RC_LabConsole", 37, 10, 2, 1);
            AddMachine("RC_DraedonMonitor", 44, 10, 2, 1);
            AddMachine("RC_DraedonSampleCabinet", 38, 5, 1, 1);
            AddMachine("RC_DraedonSampleCabinet", 46, 5, 1, 1);
            Add("RC_LabArchive", 40, 5, 0, 1, 1);
            Add("RC_LabArchive", 44, 5, 0, 1, 1);

            AddMachine("RC_DraedonPowerCellFactory", 4, 22, 2, 2);
            AddMachine("RC_DraedonCharger", 8, 22, 2, 1);
            Add("RC_LabSupplyCrate", 5, 14, 0, 1, 1);
            Add("RC_LabSupplyCrate", 9, 14, 0, 1, 1);
            Add("RC_LabSupplyCrate", 5, 18, 0, 1, 1);

            Add("RC_LabWaterTurret", 21, 26, 3, 1, 1);
            Add("RC_LabWaterTurret", 35, 26, 1, 1, 1);
            Add("RC_LabWaterTurret", 30, 18, 2, 1, 1);
            Add("RC_LabWaterTurret", 30, 34, 0, 1, 1);

            // Low floor conduits and flush vents leave the broad aisles traversable.
            foreach (var vent in new[] { (21, 8), (27, 8), (4, 12), (11, 18), (21, 32), (35, 20), (43, 30), (50, 35), (34, 44), (3, 30), (14, 44) })
                AddDecoration("RC_LabVent", vent.Item1, vent.Item2);
            foreach (var light in new[] { (21, 4), (27, 4), (20, 10), (28, 10), (3, 16), (12, 23), (20, 18), (36, 18), (20, 34), (36, 34), (25, 26), (31, 26), (2, 30), (15, 30), (2, 45), (15, 45), (20, 41), (35, 46), (43, 29), (50, 42), (34, 4), (48, 4), (34, 12), (48, 12) })
                AddDecoration("RC_LabLight", light.Item1, light.Item2);
            for (int x = 19; x <= 37; x++) AddDecoration("RC_LabPipe", x, 35, 1);
            for (int z = 18; z <= 34; z++) AddDecoration("RC_LabPipe", 37, z, 0);
            for (int z = 18; z <= 34; z++) AddDecoration("RC_LabPipe", 19, z, 0);
            for (int x = 35; x <= 47; x++) AddDecoration("RC_LabPipe", x, 3, 1);
            for (int z = 31; z <= 44; z++) AddDecoration("RC_LabPipe", 2, z, 0);
            for (int z = 30; z <= 41; z++) AddDecoration("RC_LabPipe", 50, z, 0);
        }

        private void AddDecoration(string name, int x, int z, int rotation = 0)
        {
            if (blueprint[x, z] is 1 or 6 && !occupied[x, z]) Add(name, x, z, rotation, 1, 1);
        }

        private void AddMachine(string name, int x, int z, int sizeX, int sizeZ) =>
            Add(name, x, z, 0, sizeX, sizeZ, faceCamera: true);

        private void Add(string name, int x, int z, int rotation, int sizeX, int sizeZ, bool faceCamera = false)
        {
            int width = (rotation & 1) == 0 ? sizeX : sizeZ;
            int height = (rotation & 1) == 0 ? sizeZ : sizeX;
            int minX = x - (width - 1) / 2, minZ = z - (height - 1) / 2;
            for (int px = minX; px < minX + width; px++)
                for (int pz = minZ; pz < minZ + height; pz++)
                {
                    if (blueprint[px, pz] is not (1 or 6) || occupied[px, pz])
                        throw new InvalidOperationException("Invalid laboratory fixture placement: " + name + " at " + x + "," + z);
                    occupied[px, pz] = true;
                }
            // First transform the intended occupied rectangle, then invert RimWorld's
            // GenAdj.AdjustForRotation anchor shift for even dimensions. Rot1/Rot2
            // shift an even Z extent -1; Rot2/Rot3 shift an even X extent -1.
            int worldMinX = Rotation == 0 ? OriginX + minX : OriginX + Width - minX - width;
            int worldMinZ = Rotation == 0 ? OriginZ + minZ : OriginZ + Height - minZ - height;
            // The rooms rotate to face the cave, but illustrated machines always face
            // the camera. Keep the transformed rectangle and solve its North anchor.
            // Directional floor conduits, turrets and other structural details still rotate.
            int worldRotation = faceCamera ? 0 : (rotation + Rotation) % 4;
            int anchorX = worldMinX + (width - 1) / 2;
            int anchorZ = worldMinZ + (height - 1) / 2;
            if ((width & 1) == 0 && (worldRotation == 2 || worldRotation == 3)) anchorX++;
            if ((height & 1) == 0 && (worldRotation == 1 || worldRotation == 2)) anchorZ++;
            Placements.Add(new SunkenSeaLabPlacement(name, anchorX, anchorZ, worldRotation, sizeX, sizeZ,
                worldMinX, worldMinZ, width, height));
        }
    }
}
