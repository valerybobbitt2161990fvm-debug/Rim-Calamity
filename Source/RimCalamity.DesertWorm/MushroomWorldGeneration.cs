using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    public sealed class WorldGenStep_GlowingMushroom : WorldGenStep
    {
        public const string BiomeName = "RC_GlowingMushroomBiome";
        private const int EligibleTilesPerPatch = 1100;
        private const int MaximumPatches = 48;
        public override int SeedPart => 20261109;

        public override void GenerateFresh(string seed, PlanetLayer layer)
        {
            if (layer is not SurfaceLayer surface || !surface.IsRootSurface) return;
            BiomeDef mushroom = DefDatabase<BiomeDef>.GetNamed(BiomeName);
            var candidates = new List<int>();
            for (int tileId = 0; tileId < surface.TilesCount; tileId++)
            {
                SurfaceTile tile = surface[tileId];
                BiomeDef biome = tile.PrimaryBiome;
                if (!IsPassableLand(tile) || biome == mushroom || !biome.canBuildBase || biome.isExtremeBiome ||
                    tile.temperature < -2f || tile.temperature > 30f || tile.rainfall < 250f) continue;
                candidates.Add(tileId);
            }
            if (candidates.Count == 0) return;

            int remaining = Math.Clamp(candidates.Count / EligibleTilesPerPatch, 1, MaximumPatches);
            var random = new Random(GenText.StableStringHash(seed) ^ SeedPart);
            var neighbors = new List<PlanetTile>(6);
            while (remaining > 0 && candidates.Count > 0)
            {
                int index = random.Next(candidates.Count);
                int tileId = candidates[index];
                candidates[index] = candidates[candidates.Count - 1];
                candidates.RemoveAt(candidates.Count - 1);

                neighbors.Clear();
                surface.GetTileNeighbors(tileId, neighbors);
                bool hasLandNeighbor = false;
                bool bordersMushroom = false;
                foreach (PlanetTile neighbor in neighbors)
                {
                    SurfaceTile tile = surface[neighbor];
                    if (tile.PrimaryBiome == mushroom)
                    {
                        bordersMushroom = true;
                        break;
                    }
                    hasLandNeighbor |= IsPassableLand(tile);
                }
                if (bordersMushroom || !hasLandNeighbor) continue;

                surface[tileId].PrimaryBiome = mushroom;
                remaining--;
            }
        }

        private static bool IsPassableLand(SurfaceTile tile) =>
            !tile.WaterCovered && tile.PrimaryBiome is { impassable: false, isWaterBiome: false } &&
            tile.hilliness != Hilliness.Impassable;
    }
}
