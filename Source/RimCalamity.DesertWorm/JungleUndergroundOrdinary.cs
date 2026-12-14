using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    internal static class JungleUndergroundOrdinary
    {
        internal static readonly IntVec3 ShrineChest = Point(29, 35);
        internal static readonly IntVec3 CabinChest = Point(80, 63);
        internal static readonly IntVec3 RootsChest = Point(24, 63);

        private readonly record struct Chamber(IntVec3 Center, float WidthRadius, float DepthRadius, float Phase)
        {
            internal bool Contains(IntVec3 cell)
            {
                float x = (cell.x - Center.x) / WidthRadius;
                float z = (cell.z - Center.z) / DepthRadius;
                float distance = x * x + z * z;
                if (distance > 1.35f) return false;
                if (distance < .69f) return true;
                float angle = Mathf.Atan2(z, x);
                float rim = 1f + .08f * Mathf.Cos(5 * angle + Phase) + .045f * Mathf.Sin(9 * angle - Phase);
                return distance <= rim * rim;
            }
        }

        private readonly record struct Passage(IntVec3 Start, IntVec3 End, float Radius)
        {
            internal bool Contains(IntVec3 cell)
            {
                float directionX = End.x - Start.x;
                float directionZ = End.z - Start.z;
                float x = cell.x - Start.x;
                float z = cell.z - Start.z;
                float along = Mathf.Clamp01((x * directionX + z * directionZ) /
                    (directionX * directionX + directionZ * directionZ));
                x -= directionX * along;
                z -= directionZ * along;
                return x * x + z * z <= Radius * Radius;
            }
        }

        internal static void Generate(Map map, IntVec3 entry)
        {
            int theme = Rand.Range(0, 3);
            float phase = Rand.Range(0f, Mathf.PI * 2);
            Chamber[] rooms = MakeChambers(entry, theme, phase);
            Passage[] branches = ConnectChambers(rooms, theme);
            Chamber[] pools = MakePools(rooms, theme, phase);
            TerrainDef mud = DefDatabase<TerrainDef>.GetNamed("Mud");
            TerrainDef moss = DefDatabase<TerrainDef>.GetNamed("RC_JungleCaveMoss");
            TerrainDef shallow = DefDatabase<TerrainDef>.GetNamed("WaterShallow");
            TerrainDef roots = DefDatabase<TerrainDef>.GetNamed("RC_HiveRootFloor");
            TerrainDef earth = DefDatabase<TerrainDef>.GetNamed("RC_JungleCaveEarth");
            var open = new HashSet<IntVec3>();

            foreach (IntVec3 cell in map.AllCells)
            {
                if (cell.CloseToEdge(map, 3)) continue;
                bool passage = Contains(branches, cell);
                if (!passage && !Contains(rooms, cell)) continue;

                cell.GetEdifice(map)?.Destroy(DestroyMode.Vanish);
                float cover = Mathf.PerlinNoise(cell.x * .13f + phase, cell.z * .13f + phase);
                TerrainDef terrain = !passage && Contains(pools, cell) ? shallow :
                    theme == 1 && cover > .65f ? roots :
                    theme == 2 && cover < .25f ? earth :
                    cover > (passage ? .62f : .36f) ? moss : mud;
                map.terrainGrid.SetTerrain(cell, terrain);
                open.Add(cell);
            }

            var treasureRooms = rooms.Skip(2).ToList();
            treasureRooms.Shuffle();
            int chestCount = Rand.RangeInclusive(4, 6);
            var chestCells = new List<IntVec3>();
            for (int i = 0; i < chestCount; i++)
            {
                IntVec3 center = treasureRooms[i].Center;
                int structure = i < 3 ? i : Rand.Range(0, 4);
                IntVec3 chestCell = structure switch
                {
                    0 => center + IntVec3.North,
                    1 => center + new IntVec3(-2, 0, -1),
                    2 => center + IntVec3.South,
                    _ => center
                };
                PrepareTreasureGround(map, center, earth);
                switch (structure)
                {
                    case 0: BuildShrine(map, center); break;
                    case 1: BuildCabin(map, center); break;
                    case 2: BuildRoots(map, center); break;
                    default: PlaceGreenTorch(map, center + new IntVec3(2, 0, 1)); break;
                }
                chestCells.Add(chestCell);
            }
            PlaceGreenTorch(map, entry + new IntVec3(3, 0, 4));
            GrowCavePlants(map, entry, open, moss, phase);
            PlaceExposedVein(map, open, rooms[4].Center, "MineableJade", Rand.RangeInclusive(4, 7));
            PlaceExposedVein(map, open, rooms[6].Center, "MineableSteel", Rand.RangeInclusive(6, 10));
            PlaceExposedVein(map, open, rooms[8].Center, "MineableSteel", Rand.RangeInclusive(6, 10));
            JungleOrdinaryContents.PlaceDuringGeneration(map, chestCells, entry);
        }

        private static Chamber[] MakeChambers(IntVec3 entry, int theme, float phase)
        {
            IntVec3[] centers = theme switch
            {
                0 => new[] { Point(49,25), Point(25,37), Point(80,34), Point(51,50), Point(24,65),
                    Point(81,65), Point(51,79), Point(25,92), Point(81,93) },
                1 => new[] { Point(34,24), Point(74,27), Point(25,48), Point(58,45), Point(88,50),
                    Point(36,72), Point(75,76), Point(24,92), Point(60,93), Point(90,92) },
                _ => new[] { Point(53,27), Point(25,27), Point(84,27), Point(51,53), Point(23,57),
                    Point(85,58), Point(34,82), Point(73,83), Point(51,95) }
            };
            var rooms = new List<Chamber> { new(entry, 6, 5, phase) };
            foreach (IntVec3 anchor in centers)
            {
                IntVec3 center = anchor + new IntVec3(Rand.RangeInclusive(-3, 3), 0, Rand.RangeInclusive(-3, 3));
                rooms.Add(new Chamber(center, Rand.Range(9f, theme == 0 ? 15f : 12f),
                    Rand.Range(8f, theme == 1 ? 10f : 12f), phase + rooms.Count));
            }
            return rooms.ToArray();
        }

        private static Passage[] ConnectChambers(Chamber[] rooms, int theme)
        {
            var passages = new List<Passage>();
            for (int i = 1; i < rooms.Length; i++)
            {
                IntVec3 start = rooms[i].Center;
                IntVec3 end = rooms.Take(i).OrderBy(room => start.DistanceToSquared(room.Center)).First().Center;
                AddConnection(passages, start, end, theme);
            }
            // Extra links turn branches into loops, so a defended room has more than one approach.
            for (int i = 2; i < rooms.Length - 1; i += 2)
                AddConnection(passages, rooms[i].Center, rooms[i + 1].Center, theme);
            return passages.ToArray();
        }

        private static void AddConnection(List<Passage> passages, IntVec3 start, IntVec3 end, int theme)
        {
            IntVec3 bend = Point((start.x + end.x) / 2 + Rand.RangeInclusive(-4, 4),
                (start.z + end.z) / 2 + Rand.RangeInclusive(-4, 4));
            float width = Rand.Range(theme == 1 ? 2.4f : 3f, 4f);
            if (start != bend) passages.Add(new Passage(start, bend, width));
            if (bend != end) passages.Add(new Passage(bend, end, width));
        }

        private static Chamber[] MakePools(Chamber[] rooms, int theme, float phase)
        {
            var pools = new List<Chamber>();
            for (int i = 2; i < rooms.Length; i++)
            {
                if (!Rand.Chance(theme == 0 ? .85f : .32f)) continue;
                IntVec3 center = rooms[i].Center + new IntVec3(Rand.RangeInclusive(-4, 4), 0, Rand.RangeInclusive(-3, 3));
                pools.Add(new Chamber(center, Rand.Range(3f, theme == 0 ? 9f : 5f), Rand.Range(2.5f, 5f), phase + i));
            }
            return pools.ToArray();
        }

        private static void PrepareTreasureGround(Map map, IntVec3 center, TerrainDef earth)
        {
            foreach (IntVec3 cell in CellRect.CenteredOn(center, 6))
            {
                if (cell.GetEdifice(map)?.def.building?.isNaturalRock == true)
                    cell.GetEdifice(map).Destroy(DestroyMode.Vanish);
                if (cell.GetTerrain(map).IsWater) map.terrainGrid.SetTerrain(cell, earth);
            }
        }

        private static bool Contains(Chamber[] rooms, IntVec3 cell)
        {
            foreach (Chamber room in rooms)
                if (room.Contains(cell)) return true;
            return false;
        }

        private static bool Contains(Passage[] passages, IntVec3 cell)
        {
            foreach (Passage passage in passages)
                if (passage.Contains(cell)) return true;
            return false;
        }

        private static IntVec3 Point(int x, int z) => new(x, 0, z);

        private static void BuildShrine(Map map, IntVec3 center)
        {
            ThingDef stone = DefDatabase<ThingDef>.GetNamed("BlocksSandstone");
            TerrainDef tile = DefDatabase<TerrainDef>.GetNamed("TileSandstone");
            CellRect room = CellRect.CenteredOn(center, 3);
            IntVec3 door = center + new IntVec3(0, 0, -3);
            foreach (IntVec3 cell in room)
            {
                map.terrainGrid.SetTerrain(cell, tile);
                if (room.IsOnEdge(cell) && cell != door)
                    Spawn(map, cell, "Wall", stone);
            }
            Spawn(map, center + new IntVec3(-2, 0, 1), "Urn", stone);
            PlaceGreenTorch(map, center + new IntVec3(2, 0, 1));
        }

        private static void BuildCabin(Map map, IntVec3 center)
        {
            TerrainDef plank = DefDatabase<TerrainDef>.GetNamed("WoodPlankFloor");
            CellRect room = CellRect.CenteredOn(center, 4, 3);
            IntVec3 door = center + new IntVec3(-4, 0, 0);
            IntVec3 collapsedCorner = center + new IntVec3(4, 0, 3);
            foreach (IntVec3 cell in room)
            {
                if (cell == collapsedCorner || cell == collapsedCorner + IntVec3.South) continue;
                map.terrainGrid.SetTerrain(cell, plank);
                if (room.IsOnEdge(cell) && cell != door)
                    Spawn(map, cell, "Wall", ThingDefOf.WoodLog);
            }
            Spawn(map, center + new IntVec3(-2, 0, 1), "Bed", ThingDefOf.WoodLog);
            Spawn(map, center + new IntVec3(2, 0, 0), "Table1x2c", ThingDefOf.WoodLog);
            Spawn(map, center + new IntVec3(1, 0, -1), "Stool", ThingDefOf.WoodLog);
            PlaceGreenTorch(map, center + new IntVec3(-3, 0, -2));
        }

        private static void BuildRoots(Map map, IntVec3 center)
        {
            TerrainDef roots = DefDatabase<TerrainDef>.GetNamed("RC_HiveRootFloor");
            var rootBed = new Chamber(center, 6, 5, 1f);
            foreach (IntVec3 cell in CellRect.CenteredOn(center, 6, 5))
                if (rootBed.Contains(cell)) map.terrainGrid.SetTerrain(cell, roots);

            IntVec3[] buttresses =
            {
                new(-5, 0, -2), new(-4, 0, -1), new(-3, 0, 0), new(-3, 0, 1),
                new(-4, 0, 3), new(-3, 0, 3), new(-2, 0, 2), new(-1, 0, 3),
                new(0, 0, 4), new(1, 0, 4), new(2, 0, 3), new(3, 0, 2),
                new(4, 0, 2), new(5, 0, 3), new(4, 0, 0), new(5, 0, -1),
                new(5, 0, -2),
            };
            foreach (IntVec3 offset in buttresses)
                Spawn(map, center + offset, "Wall", ThingDefOf.WoodLog);
            Spawn(map, center + new IntVec3(0, 0, 1), "RC_JungleCaveRootHollow");
            PlaceGreenTorch(map, center + new IntVec3(3, 0, -2));
        }

        private static void GrowCavePlants(Map map, IntVec3 entry, HashSet<IntVec3> open, TerrainDef moss, float phase)
        {
            ThingDef grass = DefDatabase<ThingDef>.GetNamed("Plant_Grass");
            ThingDef shrub = DefDatabase<ThingDef>.GetNamed("Plant_ShrubLow");
            ThingDef brambles = DefDatabase<ThingDef>.GetNamed("Plant_Brambles");
            ThingDef alocasia = DefDatabase<ThingDef>.GetNamed("Plant_Alocasia");
            ThingDef flowers = DefDatabase<ThingDef>.GetNamed("Plant_Clivia");
            ThingDef healroot = DefDatabase<ThingDef>.GetNamed("Plant_HealrootWild");
            foreach (IntVec3 cell in map.AllCells)
            {
                if (!open.Contains(cell) || cell.DistanceToSquared(entry) < 81 ||
                    cell.GetTerrain(map) != moss || cell.GetThingList(map).Count != 0) continue;
                float growthPatch = Mathf.PerlinNoise(cell.x * .16f - phase, cell.z * .16f + phase);
                if (!Rand.Chance(.13f + growthPatch * .30f)) continue;

                float roll = Rand.Value;
                ThingDef def = roll switch
                {
                    < .03f => healroot,
                    < .12f => flowers,
                    < .26f => alocasia,
                    < .43f => brambles,
                    < .64f => shrub,
                    _ => grass
                };
                var plant = (Plant)ThingMaker.MakeThing(def);
                plant.Growth = Rand.Range(.63f, 1f);
                GenSpawn.Spawn(plant, cell, map);
            }
        }

        private static void PlaceExposedVein(Map map, HashSet<IntVec3> open, IntVec3 center, string name, int count)
        {
            ThingDef ore = DefDatabase<ThingDef>.GetNamed(name);
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 16f, false))
            {
                if (count == 0) break;
                if (!cell.InBounds(map) || cell.CloseToEdge(map, 4) || open.Contains(cell)) continue;
                bool exposed = false;
                foreach (IntVec3 direction in GenAdj.CardinalDirections)
                    if (open.Contains(cell + direction))
                    {
                        exposed = true;
                        break;
                    }
                if (!exposed || cell.GetEdifice(map) is not Building rock || !rock.def.building.isNaturalRock) continue;
                rock.Destroy(DestroyMode.Vanish);
                GenSpawn.Spawn(ore, cell, map);
                count--;
            }
        }

        internal static void PlaceGreenTorch(Map map, IntVec3 cell) => Spawn(map, cell, "RC_JungleGreenTorch");

        private static void Spawn(Map map, IntVec3 cell, string defName, ThingDef stuff = null)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamed(defName);
            GenSpawn.Spawn(ThingMaker.MakeThing(def, def.MadeFromStuff ? stuff : null), cell, map, Rot4.North);
        }
    }
}
