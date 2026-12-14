using System;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_JungleUnderground : GenStep
    {
        internal const string MapDefName = "RC_JungleUndergroundMap";
        public override int SeedPart => 194657832;

        public override void Generate(Map map, GenStepParams parms)
        {
            if (PocketMapUtility.currentlyGeneratingPortal is not JungleUndergroundEntrance entrance)
                throw new InvalidOperationException("Jungle underground generation requires an entrance.");

            TerrainDef earth = DefDatabase<TerrainDef>.GetNamed("RC_JungleCaveEarth");
            ThingDef rock = DefDatabase<ThingDef>.GetNamed("Limestone");
            var entry = new IntVec3(map.Center.x, 0, 9);

            foreach (IntVec3 cell in map.AllCells)
            {
                map.terrainGrid.SetTerrain(cell, earth);
                GenSpawn.Spawn(rock, cell, map);
            }

            switch (entrance.Kind)
            {
                case JungleUndergroundKind.Vernal:
                    JungleUndergroundVernal.Generate(map, entry);
                    break;
                case JungleUndergroundKind.Temple:
                    JungleUndergroundTemple.Generate(map, entry);
                    break;
                case JungleUndergroundKind.Laboratory:
                    JungleUndergroundLaboratory.Generate(map, entry);
                    break;
                default:
                    JungleUndergroundOrdinary.Generate(map, entry);
                    break;
            }

            ThingDef exit = entrance.def.portal.exitDef;
            foreach (IntVec3 cell in GenAdj.OccupiedRect(entry, Rot4.North, exit.size))
            {
                if (cell.GetEdifice(map) is Building rockWall && rockWall.def.building.isNaturalRock)
                    rockWall.Destroy();
                cell.GetPlant(map)?.Destroy();
                map.terrainGrid.SetTerrain(cell, earth);
            }
            MapGenerator.PlayerStartSpot = entry;
            GenSpawn.Spawn(exit, entry, map).SetFaction(Faction.OfPlayer);

            // The dug-out passages must not create unsupported thick roofs.
            foreach (IntVec3 cell in map.AllCells)
                if (cell.GetEdifice(map)?.def.building?.isNaturalRock == true)
                    map.roofGrid.SetRoof(cell, RoofDefOf.RoofRockThick);
        }

        public override void PostMapInitialized(Map map, GenStepParams parms) => map.fogGrid.ClearAllFog();
    }
}
