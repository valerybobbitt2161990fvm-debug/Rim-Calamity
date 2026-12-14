using RimWorld;
using Verse;

namespace RimCalamity
{
    internal static class JungleUndergroundVernal
    {
        private static readonly IntVec3[] CabinOffsets =
        {
            new IntVec3(-29, 0, -17),
            new IntVec3(29, 0, -17),
            new IntVec3(-34, 0, 2),
            new IntVec3(34, 0, 2),
            new IntVec3(-25, 0, 22),
            new IntVec3(25, 0, 22),
        };

        internal static void Generate(Map map, IntVec3 entry)
        {
            IntVec3 chamber = new IntVec3(entry.x, 0, map.Size.z / 2 + 4);
            TerrainDef earth = DefDatabase<TerrainDef>.GetNamed("RC_JungleCaveEarth");
            TerrainDef vernalSoil = DefDatabase<TerrainDef>.GetNamed("RC_VernalSoil");
            TerrainDef shallowWater = DefDatabase<TerrainDef>.GetNamed("WaterShallow");
            TerrainDef woodFloor = DefDatabase<TerrainDef>.GetNamed("WoodPlankFloor");
            ThingDef vine = DefDatabase<ThingDef>.GetNamed("Plant_Chokevine");
            ThingDef fern = DefDatabase<ThingDef>.GetNamed("Plant_Alocasia");

            foreach (IntVec3 cell in map.AllCells)
            {
                bool inLandingPassage = cell.z >= entry.z - 4 && cell.z < chamber.z &&
                    System.Math.Abs(cell.x - entry.x) <= (cell.z >= chamber.z - 25 ? 6 : 3);
                if (!inLandingPassage && !InOval(cell, chamber, 42, 36) && !InCabinAlcove(cell, chamber)) continue;

                cell.GetEdifice(map)?.Destroy();
                TerrainDef floor = earth;
                if (InOval(cell, chamber + new IntVec3(0, 0, 5), 16, 11) ||
                    (InOval(cell, chamber, 42, 36) && !InOval(cell, chamber, 37, 31)))
                {
                    floor = vernalSoil;
                }
                else if (InOval(cell, chamber + new IntVec3(-19, 0, 13), 5, 3) ||
                         InOval(cell, chamber + new IntVec3(18, 0, -7), 6, 4))
                {
                    floor = shallowWater;
                }
                map.terrainGrid.SetTerrain(cell, floor);
            }

            Spawn("RC_VernalHollowMahogany", chamber + new IntVec3(0, 0, 10), map);
            Spawn("RC_VernalGiantBulb", chamber + new IntVec3(0, 0, 1), map);
            DecorateGrove(map, chamber, vernalSoil, vine, fern);

            for (int i = 0; i < CabinOffsets.Length; i++)
            {
                IntVec3 cabin = chamber + CabinOffsets[i];
                int towardChamber = CabinOffsets[i].x < 0 ? 1 : -1;
                PlaceCabin(map, cabin, towardChamber, woodFloor, vernalSoil, vine, fern, i);
            }
            JungleVernalContents.PlaceDuringGeneration(map, entry);
        }

        private static bool InCabinAlcove(IntVec3 cell, IntVec3 chamber)
        {
            foreach (IntVec3 offset in CabinOffsets)
                if (InOval(cell, chamber + offset, 10, 8))
                    return true;
            return false;
        }

        private static bool InOval(IntVec3 cell, IntVec3 center, int radiusX, int radiusZ)
        {
            float x = (cell.x - center.x) / (float)radiusX;
            float z = (cell.z - center.z) / (float)radiusZ;
            return x * x + z * z <= 1f;
        }

        private static void DecorateGrove(Map map, IntVec3 chamber, TerrainDef soil, ThingDef vine, ThingDef fern)
        {
            foreach (IntVec3 cell in CellRect.CenteredOn(chamber, 43).ClipInsideMap(map))
            {
                if (map.terrainGrid.TopTerrainAt(cell) != soil || cell.GetEdifice(map) != null) continue;
                bool nearTree = InOval(cell, chamber + new IntVec3(0, 0, 10), 10, 5);
                if (Rand.Chance(nearTree ? 0.23f : 0.10f))
                    PlantAt(map, cell, Rand.Chance(0.60f) ? vine : fern);
            }
        }

        private static void PlaceCabin(Map map, IntVec3 center, int innerEdge, TerrainDef woodFloor,
            TerrainDef soil, ThingDef vine, ThingDef fern, int index)
        {
            bool ruined = index == CabinOffsets.Length - 1;
            int halfWidth = index % 3 == 0 ? 4 : 3;
            var room = new CellRect(center.x - halfWidth, center.z - 2, halfWidth * 2 + 1, 5);
            IntVec3 doorway = center + new IntVec3(innerEdge * halfWidth, 0, 0);
            foreach (IntVec3 cell in room)
            {
                // Clear the vegetation generated before the cabins so nothing sticks through their floors.
                cell.GetPlant(map)?.Destroy();
                map.terrainGrid.SetTerrain(cell, woodFloor);
                bool wall = cell.x == room.minX || cell.x == room.maxX || cell.z == room.minZ || cell.z == room.maxZ;
                if (wall && cell != doorway && (!ruined || cell.z > room.minZ && cell.x != room.minX))
                    GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog), cell, map);
            }

            if (!ruined)
            {
                PlaceIvyChest(map, center + new IntVec3(-innerEdge, 0, 0), JungleVernalContents.Rewards(index));
                GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Stool, ThingDefOf.WoodLog),
                    center + new IntVec3(0, 0, 1), map);
            }
            JungleUndergroundOrdinary.PlaceGreenTorch(map, center + new IntVec3(innerEdge, 0, -1));

            foreach (IntVec3 cell in room.ExpandedBy(1).EdgeCells)
            {
                if (!cell.Standable(map) || cell == doorway + new IntVec3(innerEdge, 0, 0) ||
                    cell.GetPlant(map) != null || !Rand.Chance(0.42f)) continue;
                map.terrainGrid.SetTerrain(cell, soil);
                PlantAt(map, cell, Rand.Chance(0.80f) ? vine : fern);
            }
        }

        private static void Spawn(string defName, IntVec3 cell, Map map) =>
            GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed(defName), cell, map, Rot4.North);

        private static void PlantAt(Map map, IntVec3 cell, ThingDef def)
        {
            Plant plant = (Plant)ThingMaker.MakeThing(def);
            plant.Growth = Rand.Range(0.72f, 0.99f);
            GenSpawn.Spawn(plant, cell, map);
        }

        internal static void PlaceIvyChest(Map map, IntVec3 cell, params ThingDefCountClass[] rewards)
        {
            var chest = (JungleIvyChest)GenSpawn.Spawn(
                DefDatabase<ThingDef>.GetNamed("RC_JungleIvyChest"), cell, map, Rot4.North);
            chest.Fill(rewards);
        }
    }

    public sealed class JungleIvyChest : Building_Crate
    {
        internal void UpgradeVernalRewards(ThingDefCountClass[] rewards)
        {
            // Only untouched original cabin loot is eligible. Opened/emptied chests
            // and player-added contents must never be refilled or overwritten.
            if (contentsKnown || innerContainer.Count != 2) return;
            bool OriginalPair(string firstName, int firstCount, string secondName, int secondCount)
            {
                Thing first = innerContainer[0];
                Thing second = innerContainer[1];
                if (first.def.defName == secondName) (first, second) = (second, first);
                return first.def.defName == firstName && first.stackCount == firstCount &&
                    second.def.defName == secondName && second.stackCount == secondCount;
            }
            if (!OriginalPair("MedicineHerbal", 4, "MealSurvivalPack", 3) &&
                !OriginalPair("Jade", 10, "ComponentIndustrial", 2)) return;

            Thing oldFirst = innerContainer[0];
            Thing oldSecond = innerContainer[1];
            var added = new System.Collections.Generic.List<Thing>();
            foreach (ThingDefCountClass reward in rewards)
            {
                Thing item = ThingMaker.MakeThing(reward.thingDef);
                item.stackCount = reward.count;
                if (!innerContainer.TryAdd(item))
                {
                    item.Destroy();
                    foreach (Thing rollback in added) rollback.Destroy();
                    return;
                }
                added.Add(item);
            }
            oldFirst.Destroy();
            oldSecond.Destroy();
            BroadcastCompSignal("CrateContentsChanged");
        }

        internal void UpgradeRewards(ThingDef reward, ThingDef oldFirst, int firstCount, ThingDef oldSecond, int secondCount)
        {
            if (contentsKnown || innerContainer.Count != 2) return;
            Thing first = innerContainer[0];
            Thing second = innerContainer[1];
            if (first.def == oldSecond)
                (first, second) = (second, first);
            if (first.def != oldFirst || first.stackCount != firstCount ||
                second.def != oldSecond || second.stackCount != secondCount) return;

            Thing item = ThingMaker.MakeThing(reward);
            if (!innerContainer.TryAdd(item))
            {
                item.Destroy();
                return;
            }
            first.Destroy();
            second.Destroy();
            BroadcastCompSignal("CrateContentsChanged");
        }

        internal void Fill(ThingDefCountClass[] rewards)
        {
            foreach (ThingDefCountClass reward in rewards)
            {
                Thing item = ThingMaker.MakeThing(reward.thingDef);
                item.stackCount = reward.count;
                if (!innerContainer.TryAdd(item))
                    item.Destroy();
            }
            BroadcastCompSignal("CrateContentsChanged");
        }
    }
}
