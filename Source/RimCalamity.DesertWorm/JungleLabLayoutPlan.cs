using System;
using System.Collections.Generic;

namespace RimCalamity
{
    internal enum JungleLabFloor { Earth, Moss, Scorched, Metal, Service, Hazard, Plagueplate, Shaft }

    internal readonly record struct JungleLabCell(int X, int Z);

    internal readonly record struct JungleLabFixture(string DefName, JungleLabCell Cell, int Width = 1,
        int Depth = 1, bool BlocksTravel = true, bool FacesEast = false);

    // Map coordinates relative to the entrance on X, and absolute on Z.
    internal sealed class JungleLabLayoutPlan
    {
        internal readonly Dictionary<JungleLabCell, JungleLabFloor> Floors = new();
        internal readonly HashSet<JungleLabCell> Walls = new();
        internal readonly List<JungleLabFixture> Fixtures = new();
        internal readonly HashSet<JungleLabCell> BreachRubble = new();
        internal readonly HashSet<JungleLabCell> BreachSlag = new();

        private const int West = -33;
        private const int East = 32;
        private const int South = 27;
        private const int North = 91;
        private const int ShaftLeft = -27;
        private const int ShaftRight = -19;
        private const int ControlsWall = 19;
        private const int EntranceX = -22;

        internal static JungleLabLayoutPlan Create(double phase)
        {
            var plan = new JungleLabLayoutPlan();
            plan.CarveCavern(phase);
            plan.BuildShell();
            plan.BuildPartitions();
            plan.CarveEscapeBreach();
            plan.PlaceMachinery();
            return plan;
        }

        private void CarveCavern(double phase)
        {
            for (int z = 5; z <= 102; z++)
            {
                for (int x = -49; x <= 49; x++)
                {
                    double xNorm = x / 45.0;
                    double zNorm = (z - 59) / 42.0;
                    double distance = xNorm * xNorm + zNorm * zNorm;
                    double rim = 1.04 + .11 * Math.Sin(x * .24 + phase) + .09 * Math.Cos(z * .29 - phase);
                    int approachX = z <= 12 ? 0 : z >= 24 ? EntranceX : EntranceX * (z - 12) / 12;
                    bool approach = z <= 30 && Math.Abs(x - approachX) <= 4;
                    if (!approach && distance >= rim) continue;

                    bool nearRock = distance >= rim - .19;
                    bool moss = nearRock && Math.Sin(x * .68 + phase) + Math.Cos(z * .73 - phase) > -.45;
                    bool scorched = x < -35 && z is >= 39 and <= 57 &&
                        ((x + 39) * (x + 39) + (z - 49) * (z - 49)) < 66;
                    Floors[new(x, z)] = scorched ? JungleLabFloor.Scorched :
                        moss ? JungleLabFloor.Moss : JungleLabFloor.Earth;
                }
            }
        }

        private void BuildShell()
        {
            for (int z = South; z <= North; z++)
            {
                int cornerInset = Math.Max(0, 4 - Math.Min(z - South, North - z));
                int left = West + cornerInset;
                int right = East - cornerInset;
                for (int x = left; x <= right; x++)
                {
                    var cell = new JungleLabCell(x, z);
                    bool chamferEdge = cornerInset > 0 && (x == left + 1 || x == right - 1);
                    bool boundary = x == left || x == right || z == South || z == North || chamferEdge;
                    Floors[cell] = boundary ? JungleLabFloor.Service : JungleLabFloor.Metal;
                    if (boundary) Walls.Add(cell);
                }
            }

            Door(EntranceX, South);
            for (int z = South + 1; z < North; z++)
            {
                SetFloor(ShaftLeft + 1, z, ShaftRight - 1, z, JungleLabFloor.Shaft);
                Floors[new(ShaftLeft + 1, z)] = JungleLabFloor.Service;
                Floors[new(ShaftRight - 1, z)] = JungleLabFloor.Service;
                if (z % 7 == 0) SetFloor(ShaftLeft + 2, z, ShaftRight - 2, z, JungleLabFloor.Hazard);
            }
            SetFloor(EntranceX - 2, South + 1, EntranceX + 2, South + 1, JungleLabFloor.Hazard);
            SetFloor(EntranceX - 2, South - 1, EntranceX + 2, South - 1, JungleLabFloor.Hazard);
        }

        private void BuildPartitions()
        {
            // The old lift shaft is a continuous walkable gantry. Doors link the
            // service gallery and test rooms on either side at distinct landings.
            WallLine(ShaftLeft, 31, ShaftLeft, 77);
            foreach (int z in new[] { 39, 56, 73 }) Door(ShaftLeft, z, facesEast: true);
            WallLine(ShaftRight, 28, ShaftRight, 77);
            foreach (int z in new[] { 34, 52, 70 }) Door(ShaftRight, z, facesEast: true);

            WallLine(ControlsWall, 28, ControlsWall, 90);
            foreach (int z in new[] { 34, 51, 70, 84 }) Door(ControlsWall, z, facesEast: true);
            foreach (int z in new[] { 41, 61, 77 })
            {
                WallLine(ShaftRight + 1, z, ControlsWall - 1, z);
                WallLine(ControlsWall + 1, z, East - 1, z);
                Door(-11, z);
                Door(11, z);
                Door(25, z);
            }

            SetFloor(-17, 29, 18, 40, JungleLabFloor.Service);
            SetFloor(-15, 43, 15, 59, JungleLabFloor.Plagueplate);
            SetFloor(-13, 63, 13, 75, JungleLabFloor.Plagueplate);
            SetFloor(-17, 79, -1, 88, JungleLabFloor.Plagueplate);
            SetFloor(21, 44, 30, 58, JungleLabFloor.Plagueplate);
            SetFloor(21, 63, 30, 75, JungleLabFloor.Service);
            SetFloor(21, 79, 30, 88, JungleLabFloor.Plagueplate);

            // Hazard paint frames the two sealed process vessels.
            for (int z = 42; z <= 60; z++)
                for (int x = -10; x <= 8; x++)
                {
                    int radius = Math.Abs(x + 1) + Math.Abs(z - 51);
                    if (radius is 8 or 9)
                        Floors[new(x, z)] = radius == 8 ? JungleLabFloor.Service : JungleLabFloor.Hazard;
                }
            SetFloor(-10, 67, 8, 72, JungleLabFloor.Hazard);
        }

        private void CarveEscapeBreach()
        {
            // The escape scar fans out through the last sample bay, clips both
            // sides of the corner and narrows into a cut in the cave rock.
            (int Left, int Right)[] rows =
            {
                (18, 20), (15, 24), (13, 26), (10, 29), (10, 31), (12, 32),
                (14, 34), (16, 34), (17, 36), (18, 36), (20, 38), (21, 39),
                (22, 40), (23, 41), (24, 42), (26, 42), (28, 43), (31, 44),
                (33, 45), (34, 46), (36, 47), (39, 48), (42, 47), (44, 46)
            };

            for (int i = 0; i < rows.Length; i++)
            {
                int z = 79 + i;
                var (left, right) = rows[i];
                for (int x = left; x <= right; x++)
                {
                    var cell = new JungleLabCell(x, z);
                    bool tornWall = Walls.Remove(cell);
                    bool edge = Math.Min(x - left, right - x) < 2;
                    int pattern = x * 17 + z * 31;

                    if (tornWall || !edge || !Floors.ContainsKey(cell))
                        Floors[cell] = edge && !tornWall ? JungleLabFloor.Earth : JungleLabFloor.Scorched;

                    if ((tornWall && pattern % 3 != 0) || pattern % (edge ? 5 : 13) == 0)
                        BreachRubble.Add(cell);
                }
            }

            // The damaged partition no longer has a working doorframe.
            Fixtures.RemoveAll(fixture => fixture.Cell == new JungleLabCell(ControlsWall, 84));
            foreach (var cell in new JungleLabCell[]
            {
                new(14, 83), new(18, 85), new(22, 82), new(24, 89),
                new(27, 85), new(29, 92), new(31, 89), new(33, 87),
                new(35, 94), new(37, 90), new(40, 96), new(45, 99)
            })
            {
                BreachRubble.Remove(cell);
                BreachSlag.Add(cell);
            }
        }

        private void PlaceMachinery()
        {
            Place("RC_JunglePlagueCore", -1, 51, 9, 9);
            Place("RC_JungleRedReservoir", -1, 69, 17, 4);

            // Workstations and intact biological samples occupy the north lab.
            Place("RC_JungleContainmentVat", -8, 84, 4, 3);
            Place("RC_DraedonHologram", -22, 87);
            Place("RC_DraedonMonitor", -30, 87, 2, 1);
            Place("RC_DraedonMonitor", -12, 87, 2, 1);
            Place("RC_DraedonSampleBench", 2, 85, 2, 1);
            Place("RC_DraedonSampleBench", 7, 87, 2, 1);
            Place("RC_DraedonSampleCabinet", 10, 88);
            Place("RC_JungleSampleCapsule", -15, 83, 2, 2);
            Place("RC_JungleSampleCapsule", -15, 87, 2, 2);
            Place("RC_JungleSampleCapsule", -4, 86, 2, 2);
            Place("RC_JungleSampleCapsule", 13, 89, 2, 2);
            Light(-13, 80);
            Light(6, 88);
            Light(16, 90);

            // Three side bays house process controls and the secure archive.
            Place("RC_LabConsole", 26, 56, 2, 1);
            Place("RC_LabConsole", 23, 72, 2, 1);
            Place("RC_DraedonMonitor", 29, 72, 2, 1);
            Place("RC_DraedonJungleArchive", 28, 67);
            Place("RC_LabServer", 29, 53, 2, 1);
            Place("RC_LabServer", 29, 79, 2, 1);
            Place("RC_LabServer", 28, 46, 2, 1);
            Place("RC_DraedonJungleTurret", 14, 48, 2, 2);
            Place("RC_DraedonJungleTurret", 12, 70, 2, 2);
            Light(22, 47);
            Light(25, 65);
            Light(30, 75);

            // Spare parts and power equipment stay in the accessible lower bays.
            Place("RC_DraedonPowerCellFactory", -11, 36, 2, 2);
            Place("RC_DraedonCharger", 10, 36, 2, 1);
            Place("RC_LabSupplyCrate", -15, 36);
            Place("RC_LabSupplyCrate", 26, 36);
            Place("RC_LabServer", -5, 38, 2, 1);
            Place("RC_LabServer", 0, 38, 2, 1);
            Place("RC_LabServer", 5, 38, 2, 1);
            Place("RC_LabServer", 24, 31, 2, 1);
            Place("RC_LabServer", 28, 31, 2, 1);
            Detail("RC_LabVent", 15, 34, facesEast: true);
            Detail("RC_LabWarning", -17, 34, facesEast: true);
            Light(-8, 32);
            Light(7, 32);
            Light(29, 37);

            foreach (int z in new[] { 34, 45, 56, 67, 76 })
            {
                Place("RC_LabServer", -31, z, 2, 1);
                Detail("RC_LabPipe", -29, z);
            }
            foreach (int z in new[] { 33, 42, 51, 60, 69, 78, 86 })
            {
                Light(ShaftLeft + 1, z);
                Light(ShaftRight - 1, z);
                Detail("RC_LabPipe", ShaftLeft + 1, z + 1);
                Detail("RC_LabPipe", ShaftRight - 1, z + 1);
            }
            foreach (int z in new[] { 44, 57, 65, 74 })
            {
                Light(-8, z);
                Light(6, z);
            }
        }

        private void SetFloor(int minX, int minZ, int maxX, int maxZ, JungleLabFloor floor)
        {
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    var cell = new JungleLabCell(x, z);
                    if (!Walls.Contains(cell)) Floors[cell] = floor;
                }
        }

        private void WallLine(int minX, int minZ, int maxX, int maxZ)
        {
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    var cell = new JungleLabCell(x, z);
                    Walls.Add(cell);
                    Floors[cell] = JungleLabFloor.Service;
                }
        }

        private void Door(int x, int z, bool facesEast = false)
        {
            var cell = new JungleLabCell(x, z);
            Walls.Remove(cell);
            Floors[cell] = JungleLabFloor.Hazard;
            Fixtures.Add(new JungleLabFixture("RC_LabDoor", cell, BlocksTravel: false, FacesEast: facesEast));
        }

        private void Light(int x, int z) => Detail("RC_JungleLabLight", x, z);

        private void Detail(string defName, int x, int z, bool facesEast = false) =>
            Fixtures.Add(new JungleLabFixture(defName, new JungleLabCell(x, z), BlocksTravel: false, FacesEast: facesEast));

        private void Place(string defName, int x, int z, int width = 1, int depth = 1) =>
            Fixtures.Add(new JungleLabFixture(defName, new JungleLabCell(x, z), width, depth));
    }
}
