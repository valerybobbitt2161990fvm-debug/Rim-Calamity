using System;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_GlowingMushroomGround : GenStep
    {
        public override int SeedPart => 194916640;

        public override void Generate(Map map, GenStepParams parms)
        {
            map.GetComponent<MushroomGroundCoverage>()?.ApplyIfNeeded();
        }
    }

    public sealed class MushroomGroundCoverage : MapComponent
    {
        private const int CurrentVersion = 1;
        private int appliedVersion;

        public MushroomGroundCoverage(Map map) : base(map) { }

        // Old maps did not run the pre-plant generation step. Migrate them once after load.
        public override void FinalizeInit() => ApplyIfNeeded();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref appliedVersion, "rcMushroomGroundCoverageVersion", 0);
        }

        internal void ApplyIfNeeded()
        {
            if (appliedVersion >= CurrentVersion || map.TileInfo?.PrimaryBiome?.defName != WorldGenStep_GlowingMushroom.BiomeName)
                return;

            TerrainDef grass = DefDatabase<TerrainDef>.GetNamed("RC_MushroomGrass");
            TerrainDef soil = DefDatabase<TerrainDef>.GetNamed("RC_MushroomSoil");
            TerrainGrid grid = map.terrainGrid;
            using (map.pathing.DisableIncrementalScope())
            {
                foreach (IntVec3 cell in map.AllCells)
                {
                    TerrainDef current = grid.TopTerrainAt(cell);
                    if (current == grass || current == soil || !IsDryNaturalGround(current) ||
                        grid.UnderTerrainAt(cell) != null || grid.FoundationAt(cell) != null || grid.TempTerrainAt(cell) != null ||
                        cell.Roofed(map) || HasStructure(cell)) continue;

                    TerrainDef replacement = current.IsRock || current.fertility < 0.75f ? soil : grass;
                    Plant plant = cell.GetPlant(map);
                    if (plant != null && !plant.def.plant.completelyIgnoreFertility &&
                        plant.def.plant.fertilityMin > replacement.fertility) continue;

                    grid.SetTerrain(cell, replacement);
                }
            }
            appliedVersion = CurrentVersion;
        }

        private bool HasStructure(IntVec3 cell)
        {
            foreach (Thing thing in cell.GetThingList(map))
                if (thing is Building or Blueprint or Frame) return true;
            return false;
        }

        internal static bool IsDryNaturalGround(TerrainDef terrain)
        {
            if (terrain == null || terrain.layerable || terrain.designationCategory != null ||
                terrain.IsFloor || terrain.IsRoad || terrain.IsWater || terrain.IsIce || terrain.IsFlood ||
                terrain.edgeType == TerrainDef.TerrainEdgeType.Water || terrain.waterBodyType != default ||
                terrain.HasTag("RavenLiquidLake") || terrain.passability == Traversability.Impassable) return false;

            // Native terrain generation chooses rock floors above its elevation threshold before biome soil.
            if (terrain.IsRock) return !terrain.defName.EndsWith("_Smooth", StringComparison.Ordinal);
            return terrain.natural && (terrain.IsSoil || terrain.categoryType is
                TerrainDef.TerrainCategoryType.Soil or TerrainDef.TerrainCategoryType.Sand);
        }
    }
}
