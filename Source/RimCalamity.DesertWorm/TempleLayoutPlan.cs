using System;
using System.Collections.Generic;

namespace RimCalamity
{
    // Pure grid planning: the exact same plan is checked offline without booting RimWorld.
    internal enum TempleFloorKind { Approach, Brick, Border, Mosaic, Pressure }
    internal readonly record struct TempleCell(int X, int Z);
    internal readonly record struct TempleDecoration(string DefName, int X, int Z, int Width = 1, int Depth = 1, bool FaceSouth = false);

    internal sealed class TempleLayoutPlan
    {
        private const int HallLeft = -19;
        private const int HallSouth = 75;
        private const int HallWidth = 65;
        private const int HallDepth = 36;
        private const int HallNorth = HallSouth + HallDepth - 1;
        internal const int ExtraMapDepth = 12;

        internal readonly Dictionary<TempleCell, TempleFloorKind> Floors = new();
        internal readonly HashSet<TempleCell> Walls = new();
        internal readonly HashSet<TempleCell> Route = new();
        internal readonly List<TempleDecoration> Decorations = new();
        internal readonly TempleCell Gate = new(38, 11);
        internal readonly TempleCell Altar = new(13, HallNorth - 4);
        internal readonly int[] TierZ = { 18, 34, 50, 66 };

        internal static TempleLayoutPlan Create(int seed)
        {
            var plan = new TempleLayoutPlan();
            var random = new Random(seed);
            // The returned portal remains in its original southern cavern. Its path
            // approaches the only temple entrance from below, outside the brick mass.
            plan.Rect(-5, -3, 11, 9, TempleFloorKind.Approach);
            plan.Rect(0, 2, 40, 5, TempleFloorKind.Approach);
            plan.Rect(34, 5, 10, 5, TempleFloorKind.Border);
            plan.Rect(38, 10, 2, 4, TempleFloorKind.Mosaic);
            plan.ReserveLine(0, 0, 0, 4, 1);
            plan.ReserveLine(0, 4, 38, 4, 1);
            plan.ReserveLine(38, 4, 38, 9, 1);
            plan.ReserveLine(38, 10, 39, 13, 0);

            // Four separate winding galleries. The maximum six-cell vertical
            // envelope leaves a solid gap between tiers; only the alternating
            // end connectors cross that gap.
            for (int tier = 0; tier < 4; tier++)
            {
                int baseline = plan.TierZ[tier];
                int[] bends = new int[11];
                for (int i = 1; i < bends.Length - 1; i++) bends[i] = random.Next(-2, 3);
                int[] centers = new int[81];
                for (int x = -40; x <= 40; x++)
                {
                    double u = (x + 40) / 8.0;
                    int segment = Math.Min(9, (int)u);
                    double blend = u - segment;
                    int bend = (int)Math.Round(bends[segment] * (1 - blend) + bends[segment + 1] * blend);
                    int center = baseline + bend;
                    centers[x + 40] = center;
                    int radius = 3 + ((segment + tier) % 3 == 0 ? 1 : 0);
                    for (int z = center - radius; z <= center + radius; z++)
                        plan.Floors[new TempleCell(x, z)] = TempleFloorKind.Brick;
                    for (int z = center - 1; z <= center + 1; z++) plan.Route.Add(new TempleCell(x, z));
                    if (x > -40)
                        plan.ReserveLine(x - 1, centers[x + 39], x, center, 1);
                }

                // Shallow side rooms make room for furnishings without taking any
                // cells away from the three-wide travel lane.
                for (int pocket = 0; pocket < 3; pocket++)
                {
                    int x = -25 + pocket * 25;
                    int sign = ((pocket + tier) % 2 == 0) ? 1 : -1;
                    plan.Rect(x - 5, baseline + (sign > 0 ? 2 : -6), 11, 5, TempleFloorKind.Brick);
                    plan.Rect(x - 4, baseline + (sign > 0 ? 5 : -6), 9, 2, TempleFloorKind.Border);
                }
                foreach (int x in tier % 2 == 0 ? new[] { -12, 13 } : new[] { -12 })
                {
                    int z = centers[x + 40] + 2;
                    plan.Floors[new TempleCell(x, z)] = TempleFloorKind.Pressure;
                    plan.Decorations.Add(new("TrapSpike", x, z));
                }

                if (tier < 3)
                {
                    int turnX = tier % 2 == 0 ? -40 : 40;
                    plan.Rect(turnX - 2, baseline - 2, 5, 21, TempleFloorKind.Brick);
                    plan.ReserveLine(turnX, baseline, turnX, baseline + 16, 1);
                }
            }
            plan.Rect(37, 13, 5, 6, TempleFloorKind.Brick);
            plan.ReserveLine(39, 13, 39, 18, 1);

            // The hall extends north, away from the fourth gallery. Two rows
            // of brick separate the two areas beside the hall entrance.
            plan.Rect(HallLeft, HallSouth, HallWidth, HallDepth, TempleFloorKind.Border);
            plan.Rect(HallLeft + 2, HallSouth + 2, HallWidth - 4, HallDepth - 4, TempleFloorKind.Brick);
            plan.Rect(37, 66, 8, 11, TempleFloorKind.Brick);
            plan.ReserveLine(40, 66, 40, 80, 1);
            const int arenaSouth = HallSouth + 4;
            int altarAisleSouth = HallNorth - 7;
            plan.Rect(-12, arenaSouth, 51, altarAisleSouth - arenaSouth, TempleFloorKind.Mosaic);
            plan.Rect(8, altarAisleSouth, 11, 5, TempleFloorKind.Mosaic);
            plan.ReserveLine(40, 80, plan.Altar.X, 80, 1);
            plan.ReserveLine(plan.Altar.X, 80, plan.Altar.X, plan.Altar.Z - 2, 1);

            // Fill the temple body with sealed masonry, not a one-tile skin around
            // mineable limestone. Cut corners make the exterior a stepped mass.
            for (int z = 12; z <= HallNorth + 2; z++)
                for (int x = -48; x <= 48; x++)
                {
                    int trim = z < 16 ? 4 : z > HallNorth ? 2 : 0;
                    if (x < -48 + trim || x > 48 - trim) continue;
                    if (z > HallSouth && x < HallLeft - 2) continue;
                    var cell = new TempleCell(x, z);
                    if (!plan.Floors.ContainsKey(cell)) plan.Walls.Add(cell);
                }
            // Two-thick masonry seals the mouth and corners of the entry neck.
            var floorSnapshot = new List<TempleCell>(plan.Floors.Keys);
            foreach (TempleCell cell in floorSnapshot)
            {
                if (cell.Z < 9) continue;
                for (int dz = -2; dz <= 2; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        var edge = new TempleCell(cell.X + dx, cell.Z + dz);
                        if (edge.Z >= 9 && !plan.Floors.ContainsKey(edge)) plan.Walls.Add(edge);
                    }
            }
            plan.AddFurnishings();
            return plan;
        }

        private void AddFurnishings()
        {
            Decorations.Add(new("RC_TempleGate", Gate.X, Gate.Z, 2, 3));
            Decorations.Add(new("RC_TempleAltar", Altar.X, Altar.Z, 3, 3));
            for (int tier = 0; tier < 4; tier++)
            {
                int z = TierZ[tier];
                for (int pocket = 0; pocket < 3; pocket++)
                {
                    int x = -25 + pocket * 25;
                    int sign = (pocket + tier) % 2 == 0 ? 1 : -1;
                    int outer = z + sign * 5;
                    Decorations.Add(new("RC_TempleBrazier", x - 4, outer));
                    if (pocket == tier % 3) Decorations.Add(new("RC_TempleChest", x + 3, outer));
                    switch ((tier * 3 + pocket) % 8)
                    {
                        case 0:
                            Decorations.Add(new("RC_TempleWorkBench", x - 1, outer, 2, 1));
                            Decorations.Add(new("RC_TemplePot", x + 2, outer));
                            break;
                        case 1:
                            Decorations.Add(new("RC_TempleTable", x, outer, 2, 1));
                            Decorations.Add(new("RC_TempleChair", x, outer - sign, FaceSouth: sign < 0));
                            break;
                        case 2: Decorations.Add(new("RC_TempleStatue", x, outer)); break;
                        case 3: Decorations.Add(new("RC_TempleGuardianStatue", x, outer)); break;
                        case 4: Decorations.Add(new("RC_TempleWatcherStatue", x, outer)); break;
                        case 5: Decorations.Add(new("RC_TempleLizardKingMural", x - 1, outer, 2, 1)); break;
                        default:
                            Decorations.Add(new("RC_TemplePot", x - 1, outer));
                            Decorations.Add(new("RC_TemplePot", x + 1, outer));
                            break;
                    }
                }
            }
            // Keep the floor between the entrance and altar free for combat.
            foreach (TempleCell cell in new[] { new TempleCell(-17, 79), new(43, 79), new(-17, 92), new(43, 92), new(-17, HallNorth - 4), new(43, HallNorth - 4) })
                Decorations.Add(new("RC_TempleColumn", cell.X, cell.Z));
            foreach (TempleCell cell in new[] { new TempleCell(-10, HallNorth - 2), new(36, HallNorth - 2) })
                Decorations.Add(new("RC_TempleChest", cell.X, cell.Z));
            foreach (TempleCell cell in new[] { new TempleCell(-16, 86), new(42, 86), new(-16, 100), new(42, 100), new(2, HallNorth - 2), new(24, HallNorth - 2), new(35, 8), new(42, 8) })
                Decorations.Add(new("RC_TempleBrazier", cell.X, cell.Z));
            Decorations.Add(new("RC_TempleGuardianStatue", -16, 96));
            Decorations.Add(new("RC_TempleGuardianStatue", 42, 96));
            Decorations.Add(new("RC_TempleWatcherStatue", 7, HallNorth - 2));
            Decorations.Add(new("RC_TempleWatcherStatue", 19, HallNorth - 2));
            Decorations.Add(new("RC_TempleLizardKingMural", 12, HallNorth - 1, 2, 1));
        }

        private void Rect(int x, int z, int width, int depth, TempleFloorKind kind)
        {
            for (int dz = 0; dz < depth; dz++)
                for (int dx = 0; dx < width; dx++) Floors[new TempleCell(x + dx, z + dz)] = kind;
        }

        private void ReserveLine(int x0, int z0, int x1, int z1, int radius)
        {
            int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0));
            for (int step = 0; step <= steps; step++)
            {
                double t = steps == 0 ? 0 : step / (double)steps;
                int x = (int)Math.Round(x0 + (x1 - x0) * t);
                int z = (int)Math.Round(z0 + (z1 - z0) * t);
                for (int dz = -radius; dz <= radius; dz++)
                    for (int dx = -radius; dx <= radius; dx++) Route.Add(new TempleCell(x + dx, z + dz));
            }
        }
    }
}
