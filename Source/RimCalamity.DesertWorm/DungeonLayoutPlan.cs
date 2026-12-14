using System;
using System.Collections.Generic;

namespace RimCalamity
{
    internal enum DungeonTile { Outside, Rock, Courtyard, GateFloor, Floor, Inlay, Wall, CrackedWall, Garden, RuinWall, ArchiveNavy, ArchiveViolet }
    internal enum DungeonProp
    {
        Torch, Shelf, Chest, Rack, Bed, Stool, Bars, Pot, Door, Column, Sarcophagus, Candle,
        JungleChest, CorruptionChest, CrimsonChest, HallowedChest, AstralChest, BewitchingTable, AlchemyTable
    }
    internal readonly record struct DungeonCell(int X, int Z);
    internal readonly record struct DungeonFixture(DungeonProp Kind, int X, int Z, int Rotation = 0);

    // Grid coordinates match a 200 x 200 RimWorld map. North is increasing Z.
    internal sealed class DungeonLayoutPlan
    {
        internal const int Size = 200;
        internal const int GatehouseNorthZ = 77;
        internal static readonly DungeonCell Entry = new(100, 10);
        internal readonly List<DungeonFixture> Fixtures = new();
        private readonly DungeonTile[,] tiles = new DungeonTile[Size, Size];

        internal DungeonTile TileAt(int x, int z) => tiles[x, z];

        internal static DungeonLayoutPlan Create(int seed)
        {
            var plan = new DungeonLayoutPlan();
            var random = new Random(seed);
            plan.Mountainside(random);
            plan.Courtyard(random);
            plan.Gatehouse();
            plan.Galleries(random);
            plan.Archive();
            plan.LineWalls();
            return plan;
        }

        private void Mountainside(Random random)
        {
            // A gently broken cliff face conceals the underground galleries.
            // At the center the gatehouse is built directly into its foot.
            double phase = random.NextDouble() * 6;
            for (int x = 0; x < Size; x++)
            {
                int face = 65 + Math.Abs(x - Entry.X) / 10
                    + (int)(3 * Math.Sin(x * 0.12 + phase) + Math.Cos(x * 0.36));
                for (int z = face; z < Size; z++) tiles[x, z] = DungeonTile.Rock;
            }
        }

        private void Courtyard(Random random)
        {
            double phase = random.NextDouble() * Math.PI * 2;
            // The formal approach survives in strips. Earth has reclaimed both
            // flanks; traces of the garden paths and enclosure are still legible.
            for (int z = 3; z <= 57; z++)
            {
                for (int x = 60; x <= 140; x++)
                {
                    int dx = Math.Abs(x - Entry.X);
                    double edge = Math.Sin(phase + x * .42 + z * .25)
                        + .8 * Math.Sin(x * .17 - z * .38);
                    double terraceWidth = 17 + z * .37 + edge;
                    if (dx > terraceWidth) continue;
                    int avenue = z < 18 ? 6 : 4;
                    bool landing = z >= 48 - edge && dx < 29 + edge;
                    bool crossPath = (Math.Abs(z - 26) < 2 + edge * .6 ||
                        Math.Abs(z - 42) < 2 + edge * .6) && dx < 23 + edge;
                    bool gardenPath = Math.Abs(dx - 22 - Math.Sin(z * .15) * 1.6) < 1.5 + edge * .6
                        && z is >= 22 and <= 48;
                    bool paved = dx < avenue + edge || landing || crossPath || gardenPath;
                    tiles[x, z] = paved ? DungeonTile.Courtyard : DungeonTile.Garden;
                }
            }
            Chamber(93, 4, 15, 14, 4, DungeonTile.Courtyard);
            Rect(94, 51, 13, 10, DungeonTile.Courtyard);
            // Surviving corners of the perimeter wall and two broken terraces.
            Rect(69, 42, 1, 7, DungeonTile.RuinWall);
            Rect(69, 48, 8, 1, DungeonTile.RuinWall);
            Rect(71, 36, 1, 3, DungeonTile.RuinWall);
            Rect(122, 49, 9, 1, DungeonTile.RuinWall);
            Rect(130, 44, 1, 5, DungeonTile.RuinWall);
            Rect(127, 23, 1, 6, DungeonTile.RuinWall);
            Rect(123, 23, 4, 1, DungeonTile.RuinWall);
            for (int side = -1; side <= 1; side += 2)
            {
                int x = Entry.X + side * 12;
                Chamber(x - 2, 31, 5, 5, 1, DungeonTile.Courtyard);
                Prop(DungeonProp.Column, x, 33);
                Prop(DungeonProp.Pot, Entry.X + side * 7, 51);
            }
        }

        private void Gatehouse()
        {
            // Octagonal towers flank a roofed gate gallery. The projecting
            // buttresses and alternating merlons give the outer face a silhouette.
            Chamber(68, 58, 18, 16, 3, DungeonTile.GateFloor);
            Chamber(114, 58, 18, 16, 3, DungeonTile.GateFloor);
            Rect(77, 62, 46, 8, DungeonTile.GateFloor);
            Rect(96, 58, 9, GatehouseNorthZ - 58, DungeonTile.GateFloor);
            for (int i = 0; i < 2; i++)
            {
                int towerX = 68 + 46 * i;
                for (int dx = 2; dx <= 14; dx += 3)
                    Rect(towerX + dx, 56, 2, 2, DungeonTile.Wall);
                Prop(DungeonProp.Torch, towerX + 5, 63);
                Prop(DungeonProp.Rack, towerX + 8, 70);
            }
            Prop(DungeonProp.Torch, 92, 64);
            Prop(DungeonProp.Torch, 108, 64);
        }

        private void Galleries(Random random)
        {
            int forkX = random.Next(95, 106);
            Rect(98, 75, 5, 13);
            Axial(100, 86, forkX, 86, 2);
            Axial(forkX, 86, forkX, 94, 2);
            Doorway(100, 80, true);
            Chamber(forkX - 11, 88, 23, 16, 3);
            Chamber(forkX - 4, 92, 9, 7, 1, DungeonTile.Inlay);
            Prop(DungeonProp.Torch, forkX - 9, 99);
            Prop(DungeonProp.Torch, forkX + 9, 99);

            // Each wing runs from the fork to a separate archive entrance.
            // The cracked cross passage between them can become a return shortcut.
            int leftX = random.Next(31, 43);
            int rightX = random.Next(148, 158);
            int lowerLeft = random.Next(92, 98), lowerRight = random.Next(92, 98);
            int upperLeft = random.Next(126, 133), upperRight = random.Next(126, 133);
            Wing(-1, forkX, leftX, lowerLeft, upperLeft, random);
            Wing(1, forkX, rightX, lowerRight, upperRight, random);
            int crossover = random.Next(113, 119);
            Axial(leftX, crossover, rightX, crossover, 1);
            Rect(forkX, crossover - 1, 1, 3, DungeonTile.CrackedWall);

            bool libraryFirst = random.Next(2) == 0;
            FurnishLibrary(leftX, libraryFirst ? lowerLeft : upperLeft);
            FurnishArmory(leftX, libraryFirst ? upperLeft : lowerLeft);
            bool cellsFirst = random.Next(2) == 0;
            FurnishCells(rightX, cellsFirst ? lowerRight : upperRight);
            int galleryZ = cellsFirst ? upperRight : lowerRight;
            Prop(DungeonProp.Pot, rightX - 9, galleryZ + 6);
            Prop(DungeonProp.Torch, rightX + 9, galleryZ + 6);
            // The eastern vault is a real blind pocket. A single thin course of
            // cracked bricks divides it from the adjacent three-wide passage.
            Axial(rightX + 10, galleryZ, 182, galleryZ, 1);
            Chamber(179, galleryZ - 5, 13, 11, 2);
            Rect(175, galleryZ - 1, 1, 3, DungeonTile.CrackedWall);
            Prop(DungeonProp.Chest, 185, galleryZ);
            Prop(DungeonProp.Pot, 187, galleryZ + 3);
            WesternCatacombs(leftX, upperLeft);
            EasternReliquaries(rightX, upperRight);
            CrossGallery(crossover);
        }

        private void WesternCatacombs(int wingX, int galleryZ)
        {
            // A narrow side passage opens onto the jungle cloister.
            Axial(wingX, galleryZ + 11, wingX, 145, 1);
            Axial(wingX, 145, 17, 145, 1);
            Axial(17, 145, 17, 151, 1);
            Chamber(6, 149, 23, 17, 4);
            Chamber(10, 153, 15, 9, 3, DungeonTile.Inlay);
            Prop(DungeonProp.JungleChest, 17, 158);
            Prop(DungeonProp.Pot, 11, 159);
            Prop(DungeonProp.Pot, 23, 155);
            Prop(DungeonProp.Torch, 10, 153);
        }

        private void EasternReliquaries(int wingX, int galleryZ)
        {
            Axial(wingX, galleryZ + 10, wingX, 143, 1);
            Axial(wingX, 143, 181, 143, 1);
            Axial(181, 143, 181, 150, 1);
            Chamber(169, 148, 24, 18, 2);
            Rect(170, 155, 22, 3, DungeonTile.Inlay);
            Prop(DungeonProp.CrimsonChest, 186, 156);
            for (int x = 173; x <= 185; x += 5)
            {
                Prop(DungeonProp.Rack, x, 162);
                Prop(DungeonProp.Sarcophagus, x, 151);
            }
            Prop(DungeonProp.Torch, 190, 160);
            Axial(173, 164, 173, 173, 1);
            Axial(157, 173, 173, 173, 1);
            Axial(157, 173, 157, 180, 1);
            Chamber(143, 177, 29, 16, 4);
            Chamber(166, 181, 18, 9, 2);
            Chamber(149, 180, 17, 10, 3, DungeonTile.Inlay);
            Prop(DungeonProp.HallowedChest, 157, 185);
            Prop(DungeonProp.Column, 151, 182);
            Prop(DungeonProp.Column, 163, 182);
            Prop(DungeonProp.Column, 151, 188);
            Prop(DungeonProp.Column, 163, 188);
            Prop(DungeonProp.Pot, 178, 187);
            Prop(DungeonProp.Torch, 177, 183);
        }

        private void CrossGallery(int crossover)
        {
            // Two chapels occupy the rock between the old cross passage and
            // the archive. Both legs join the same loop around the central shrine.
            Axial(69, crossover, 69, 131, 1);
            Chamber(59, 123, 21, 16, 3);
            Chamber(59, 127, 11, 7, 2, DungeonTile.Inlay);
            Prop(DungeonProp.CorruptionChest, 64, 130);
            Prop(DungeonProp.Shelf, 62, 136);
            Prop(DungeonProp.Shelf, 68, 136);
            Prop(DungeonProp.Torch, 76, 126);
            Axial(76, 131, 93, 131, 1);
            Chamber(91, 121, 18, 20, 5);
            Chamber(94, 125, 12, 12, 4, DungeonTile.Inlay);
            Prop(DungeonProp.AstralChest, 100, 131);
            Prop(DungeonProp.Torch, 100, 138);
            Prop(DungeonProp.Column, 95, 126);
            Prop(DungeonProp.Column, 105, 126);
            Axial(106, 131, 126, 131, 1);
            Axial(126, crossover, 126, 131, 1);
        }

        private void Wing(int side, int forkX, int x, int lower, int upper, Random random)
        {
            int elbow = forkX + side * random.Next(26, 33);
            Axial(forkX, 95, elbow, 95, 2);
            Axial(elbow, 95, elbow, lower, 2);
            Axial(elbow, lower, x, lower, 2);
            Chamber(x - 14, lower - 8, 29, 17, 3);
            int midway = random.Next(106, 110);
            int bypassX = x + side * random.Next(5, 10);
            Axial(x, lower, x, midway, 1);
            Axial(x, midway, bypassX, midway, 1);
            Axial(bypassX, midway, bypassX, 122, 1);
            Axial(bypassX, 122, x, 122, 1);
            Axial(x, 122, x, upper, 1);
            // Widen the bend into a landing where the cross passage meets the wing.
            Chamber(Math.Min(x, bypassX) - 2, 111, Math.Abs(x - bypassX) + 5, 10, 2);
            Chamber(x - 15, upper - 8, 31, 18, 3);
            int archiveEntry = random.Next(157, 175);
            Axial(x, upper, x, archiveEntry, 2);
            Axial(x, archiveEntry, side < 0 ? 68 : 131, archiveEntry, 2);
            Doorway(forkX + 16 * side, 95, false);
            Doorway(side < 0 ? 65 : 134, archiveEntry, false);
            int alcoveX = elbow;
            Axial(alcoveX, lower, alcoveX, lower - 9, 1);
            Chamber(alcoveX - 4, lower - 14, 9, 8, 2);
            Prop(DungeonProp.Pot, alcoveX - side * 2, lower - 11);
        }

        private void FurnishLibrary(int x, int z)
        {
            Prop(DungeonProp.BewitchingTable, x + 2, z - 4);
            Prop(DungeonProp.AlchemyTable, x + 6, z - 4);
            for (int dx = -10; dx <= 10; dx += 5)
                Prop(DungeonProp.Shelf, x + dx, z + 6);
            Prop(DungeonProp.Shelf, x - 10, z - 5);
            Prop(DungeonProp.Shelf, x - 6, z - 5);
            Prop(DungeonProp.Stool, x - 3, z - 4);
            Prop(DungeonProp.Torch, x + 10, z - 5);
        }

        private void FurnishArmory(int x, int z)
        {
            Prop(DungeonProp.Rack, x - 10, z + 5);
            Prop(DungeonProp.Rack, x - 6, z + 5);
            Prop(DungeonProp.Rack, x - 2, z + 5);
            Prop(DungeonProp.Chest, x + 9, z + 4);
            Prop(DungeonProp.Pot, x - 9, z - 5);
            Prop(DungeonProp.Torch, x + 10, z - 5);
        }

        private void FurnishCells(int x, int z)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                int cellX = x + side * 7;
                Prop(DungeonProp.Bed, cellX, z + 5, 1);
                for (int i = -3; i <= 3; i++)
                    if (i != 0) Prop(DungeonProp.Bars, cellX + i, z + 3);
            }
            Prop(DungeonProp.Torch, x - 9, z - 5);
        }

        private void Archive()
        {
            Chamber(68, 144, 64, 48, 5);
            for (int x = 68; x <= 131; x++)
                for (int z = 144; z <= 191; z++)
                    if (tiles[x, z] == DungeonTile.Floor) tiles[x, z] = ArchivePaving(x, z);

            Prop(DungeonProp.Chest, 96, 167);
            Prop(DungeonProp.Chest, 103, 167);
            Fixtures.AddRange(ArchiveFurnishings());
        }

        internal static DungeonTile ArchivePaving(int x, int z)
        {
            double dx = Math.Abs(x - 99.5);
            double dz = Math.Abs(z - 167);
            double lid = 6.4 * (1 - Math.Pow(dx / 13, 1.65));
            if (dx < 13 && dz <= lid + .45)
            {
                double iris = dx * dx / 17 + dz * dz / 10;
                if (dz > lid - .85 || (iris > .55 && iris <= 1.35))
                    return DungeonTile.ArchiveViolet;
                return DungeonTile.ArchiveNavy;
            }
            // The chain descends from the eye along the nave.
            if (z < 162 && (dx < 1 || (z == 149 && dx < 6)))
                return DungeonTile.ArchiveViolet;
            if (dx is >= 6 and < 7 || dx is >= 20 and < 21)
                return DungeonTile.ArchiveViolet;
            return dx < 6 || dx is >= 17 and < 20 || dx >= 29
                ? DungeonTile.ArchiveNavy : DungeonTile.Floor;
        }

        internal static IEnumerable<DungeonFixture> ArchiveFurnishings()
        {
            // Short stacks on four alternating lines leave an open central nave
            // and a cross aisle between the two side entrances.
            int[] rows = { 148, 155, 161, 172, 179, 186 };
            foreach (bool east in new[] { false, true })
            {
                int Mirror(int west) => east ? 199 - west : west;
                DungeonFixture At(DungeonProp kind, int x, int z) => new(kind, Mirror(x), z);
                for (int i = 0; i < rows.Length; i++)
                {
                    int z = rows[i];
                    int outer = i % 2 == 0 ? 74 : 76;
                    yield return At(DungeonProp.Shelf, outer, z);
                    if (i is 1 or 3 or 5) yield return At(DungeonProp.Shelf, outer + 3, z);
                    if (i is 0 or 2 or 4) yield return At(DungeonProp.Candle, outer + 3, z);

                    int inner = i % 2 == 0 ? 86 : 85;
                    int innerZ = z + (i < 3 ? 2 : -2);
                    yield return At(DungeonProp.Shelf, inner, innerZ);
                    if (i is 0 or 4) yield return At(DungeonProp.Shelf, inner + 3, innerZ);
                    else if (i is 1 or 3 or 5) yield return At(DungeonProp.Candle, inner + 3, innerZ);
                }
                yield return At(DungeonProp.Candle, 93, 167);
                // Four columns tangent to the eye leave the gold chests visible
                // and carry its roof before the general vault supports are added.
                yield return At(DungeonProp.Column, 96, 162);
                yield return At(DungeonProp.Column, 96, 172);
            }
        }

        private void LineWalls()
        {
            // Leave natural stone between chambers. Only their exposed walls
            // and the free-standing gatehouse need actual blue dungeon bricks.
            for (int x = 1; x < Size - 1; x++)
                for (int z = 1; z < Size - 1; z++)
                {
                    DungeonTile tile = tiles[x, z];
                    if (tile != DungeonTile.Rock && tile != DungeonTile.Outside) continue;
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dz = -1; dz <= 1; dz++)
                            if (tiles[x + dx, z + dz] is DungeonTile.GateFloor or DungeonTile.Floor or DungeonTile.Inlay
                                or DungeonTile.ArchiveNavy or DungeonTile.ArchiveViolet)
                                tiles[x, z] = DungeonTile.Wall;
                }
        }

        private void Chamber(int x, int z, int width, int depth, int cut, DungeonTile tile = DungeonTile.Floor)
        {
            for (int row = 0; row < depth; row++)
            {
                int trim = Math.Max(0, cut - Math.Min(row, depth - row - 1));
                Rect(x + trim, z + row, width - 2 * trim, 1, tile);
            }
        }

        private void Axial(int x1, int z1, int x2, int z2, int radius)
        {
            Rect(Math.Min(x1, x2) - radius, Math.Min(z1, z2) - radius,
                Math.Abs(x2 - x1) + radius * 2 + 1, Math.Abs(z2 - z1) + radius * 2 + 1);
        }

        private void Doorway(int x, int z, bool northSouthTravel)
        {
            if (northSouthTravel) Rect(x - 2, z, 5, 1, DungeonTile.Wall);
            else Rect(x, z - 2, 1, 5, DungeonTile.Wall);
            tiles[x, z] = DungeonTile.Floor;
            Prop(DungeonProp.Door, x, z, northSouthTravel ? 0 : 1);
        }

        private void Rect(int x, int z, int width, int depth, DungeonTile tile = DungeonTile.Floor)
        {
            for (int xx = x; xx < x + width; xx++)
                for (int zz = z; zz < z + depth; zz++)
                    tiles[xx, zz] = tile;
        }

        private void Prop(DungeonProp kind, int x, int z, int rotation = 0)
            => Fixtures.Add(new DungeonFixture(kind, x, z, rotation));
    }
}
