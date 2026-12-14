using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_GlowingMushroomDetails : GenStep
    {
        public override int SeedPart => 194916641;

        public override void Generate(Map map, GenStepParams parms)
        {
            ThingDef tree = DefDatabase<ThingDef>.GetNamed("RC_GlowingMushroomTree");
            IntVec3 start = MapGenerator.PlayerStartSpot;
            if (!start.InBounds(map)) start = map.Center;

            // Ensure the main grove contains some mature caps even on a low-fertility seed.
            // Use real soil and preserve the landing area, water, structures and wild plants.
            CellRect grove = CellRect.CenteredOn(start, 25).ClipInsideMap(map);
            int mature = 0;
            foreach (IntVec3 cell in grove)
                if (cell.GetPlant(map) is Plant plant && plant.def == tree && plant.HarvestableNow)
                    mature++;
            while (mature < 12)
            {
                IntVec3 chosen = IntVec3.Invalid;
                int count = 0;
                foreach (IntVec3 cell in grove)
                {
                    if (cell.DistanceToSquared(start) < 36 || !cell.Standable(map) || cell.Roofed(map)
                        || cell.GetEdifice(map) != null || cell.GetPlant(map) != null)
                        continue;
                    TerrainDef ground = cell.GetTerrain(map);
                    if (ground.defName != "RC_MushroomGrass" && ground.defName != "RC_MushroomSoil")
                        continue;
                    bool nearTree = false;
                    foreach (IntVec3 offset in GenAdj.AdjacentCells)
                        if ((cell + offset).InBounds(map) && (cell + offset).GetPlant(map)?.def == tree)
                        { nearTree = true; break; }
                    if (!nearTree && Rand.Range(0, ++count) == 0) chosen = cell;
                }
                if (!chosen.IsValid) break;
                Plant cap = (Plant)ThingMaker.MakeThing(tree);
                cap.Growth = Rand.Range(0.9f, 1f);
                GenSpawn.Spawn(cap, chosen, map);
                mature++;
            }
        }
    }
}
