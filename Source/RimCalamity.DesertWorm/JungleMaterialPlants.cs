using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    internal static class JungleMaterialPlants
    {
        internal static void Place(Map map, IntVec3 entry)
        {
            var cells = new List<IntVec3>();
            foreach (IntVec3 cell in map.AllCells)
            {
                string terrain = cell.GetTerrain(map).defName;
                if (terrain != "RC_JungleCaveMoss" && terrain != "Mud" && terrain != "Soil") continue;
                if (cell.DistanceToSquared(entry) < 64 || !cell.Standable(map) ||
                    cell.GetZone(map) != null || map.areaManager.Home[cell] || cell.GetThingList(map).Count != 0) continue;
                cells.Add(cell);
            }
            cells.Shuffle();
            int spores = Rand.RangeInclusive(14, 20);
            int vines = Rand.RangeInclusive(10, 16);
            ThingDef sporePlant = DefDatabase<ThingDef>.GetNamed("RC_JungleSporeCluster");
            ThingDef vinePlant = DefDatabase<ThingDef>.GetNamed("RC_JungleVinePatch");
            var occupied = new List<IntVec3>();
            foreach (IntVec3 cell in cells)
            {
                if (spores == 0 && vines == 0) break;
                if (occupied.Exists(other => other.DistanceToSquared(cell) < 9)) continue;
                bool chooseSpore = spores > 0 && (vines == 0 || Rand.Value < (float)spores / (spores + vines));
                var plant = (Plant)ThingMaker.MakeThing(chooseSpore ? sporePlant : vinePlant);
                plant.Growth = 1f;
                GenSpawn.Spawn(plant, cell, map);
                occupied.Add(cell);
                if (chooseSpore) spores--;
                else vines--;
            }
        }
    }
}
