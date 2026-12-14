using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    public sealed class WorldGenStep_EvilBiomes : WorldGenStep
    {
        internal const string CorruptionName = "RC_CorruptionSurface";
        internal const string CrimsonName = "RC_CrimsonSurface";
        private const int EligibleTilesPerRegion = 1400;
        private const int MinimumRegionsPerBiome = 2;
        private const int MaximumRegionsPerBiome = 32;
        private const int MinimumRegionSize = 12;
        private const int MaximumRegionSize = 24;
        internal const int GenerationSeed = 20820110;
        public override int SeedPart => GenerationSeed;

        public override void GenerateFresh(string seed, PlanetLayer layer)
        {
            if (layer is SurfaceLayer surface && surface.IsRootSurface)
                Find.World.GetComponent<WorldComponent_EvilBiomeDistribution>().EnsureGenerated(surface, seed, false);
        }

        internal static int ExpandDistribution(SurfaceLayer surface, string seed)
        {
            BiomeDef[] biomes = { DefDatabase<BiomeDef>.GetNamed(CorruptionName), DefDatabase<BiomeDef>.GetNamed(CrimsonName) };
            HashSet<PlanetTile> occupied = WorldComponent_SulphurousSea.OccupiedTiles();
            var eligible = new HashSet<int>();
            var anchors = new List<int>();
            var used = new HashSet<int>();
            var reserved = new HashSet<int>();
            var counts = new int[2];
            var neighbors = new List<PlanetTile>(6);
            for (int id = 0; id < surface.TilesCount; id++)
            {
                SurfaceTile tile = surface[id];
                int kind = tile.PrimaryBiome == biomes[0] ? 0 : tile.PrimaryBiome == biomes[1] ? 1 : -1;
                if (kind >= 0)
                {
                    counts[kind]++;
                    Reserve(id);
                }
                else if (CanReplace(tile) && !occupied.Contains(tile.tile) &&
                    !WorldComponent_SulphurousSea.IsOceanCoast(surface, id))
                {
                    eligible.Add(id);
                    anchors.Add(id);
                }
            }
            if (anchors.Count < 2) return 0;
            var random = new Random(GenText.StableStringHash(seed ?? string.Empty) ^ GenerationSeed);
            Shuffle(anchors, random);
            int regions = Math.Clamp((eligible.Count + counts[0] + counts[1]) / EligibleTilesPerRegion,
                MinimumRegionsPerBiome, MaximumRegionsPerBiome);
            // Existing tiles count towards the same finite area budget during a one-time migration.
            int target = regions * ((MinimumRegionSize + MaximumRegionSize) / 2);
            target = Math.Min(target, Math.Max(2, (eligible.Count + counts[0] + counts[1]) / 10));
            int[] remaining = { Math.Max(0, target - counts[0]), Math.Max(0, target - counts[1]) };
            int first = random.Next(2), added = 0;
            bool progress;
            do
            {
                progress = false;
                for (int n = 0; n < 2; n++)
                {
                    int kind = (first + n) % 2;
                    if (remaining[kind] < 2) continue;
                    int minimum = Math.Min(MinimumRegionSize, remaining[kind]);
                    int maximum = Math.Min(MaximumRegionSize, remaining[kind]);
                    List<int> patch = PickPatch(reserved, minimum, maximum);
                    // Only an absent biome may use the tiny-landmass fallback; ordinary bands stay separated.
                    if (patch == null && counts[kind] == 0)
                        patch = PickPatch(used, 2, maximum);
                    if (patch == null) { remaining[kind] = 0; continue; }
                    foreach (int id in patch)
                    {
                        surface[id].PrimaryBiome = biomes[kind];
                        Reserve(id);
                    }
                    counts[kind] += patch.Count;
                    remaining[kind] -= patch.Count;
                    added += patch.Count;
                    progress = true;
                }
            } while (progress);
            return added;

            List<int> PickPatch(HashSet<int> excluded, int minimum, int maximum)
            {
                foreach (int anchor in anchors)
                {
                    if (excluded.Contains(anchor) || used.Contains(anchor)) continue;
                    int wanted = random.Next(minimum, maximum + 1);
                    var patch = new List<int>(wanted) { anchor };
                    var seen = new HashSet<int> { anchor };
                    var frontier = new List<int>(12);
                    AddNeighbors(anchor);
                    while (patch.Count < wanted && frontier.Count > 0)
                    {
                        int at = random.Next(frontier.Count);
                        int id = frontier[at];
                        frontier[at] = frontier[frontier.Count - 1];
                        frontier.RemoveAt(frontier.Count - 1);
                        patch.Add(id);
                        AddNeighbors(id);
                    }
                    if (patch.Count >= minimum) return patch;

                    void AddNeighbors(int id)
                    {
                        surface.GetTileNeighbors(id, neighbors);
                        foreach (PlanetTile neighbor in neighbors)
                            if (eligible.Contains(neighbor.tileId) && !used.Contains(neighbor.tileId) &&
                                !excluded.Contains(neighbor.tileId) && seen.Add(neighbor.tileId)) frontier.Add(neighbor.tileId);
                    }
                }
                return null;
            }

            void Reserve(int id)
            {
                used.Add(id);
                reserved.Add(id);
                surface.GetTileNeighbors(id, neighbors);
                foreach (PlanetTile neighbor in neighbors) reserved.Add(neighbor.tileId);
            }
        }

        private static void Shuffle(List<int> values, Random random)
        {
            for (int i = values.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }
        }

        internal static bool CanReplace(SurfaceTile tile)
        {
            BiomeDef biome = tile.PrimaryBiome;
            return biome?.modContentPack?.IsCoreMod == true && biome.canBuildBase && !biome.isExtremeBiome &&
                !biome.impassable && !biome.isWaterBiome && !tile.WaterCovered &&
                tile.hilliness is Hilliness.Flat or Hilliness.SmallHills or Hilliness.LargeHills &&
                tile.Landmark == null && (tile.feature == null || tile.feature.def?.modContentPack?.IsCoreMod == true) &&
                tile.Mutators.Count == 0 &&
                tile.potentialRoads.NullOrEmpty() && tile.potentialRivers.NullOrEmpty();
        }
    }

    public sealed class WorldComponent_EvilBiomeDistribution : WorldComponent
    {
        private const int CurrentVersion = 1;
        private int generationVersion;
        public WorldComponent_EvilBiomeDistribution(World world) : base(world) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref generationVersion, "rcEvilBiomeDistributionVersion");
        }

        internal int EnsureGenerated(SurfaceLayer surface, string seed, bool refreshCaches)
        {
            if (generationVersion >= CurrentVersion || surface == null || !surface.IsRootSurface || !surface.HasWorldData) return 0;
            int added = WorldGenStep_EvilBiomes.ExpandDistribution(surface, seed);
            generationVersion = CurrentVersion;
            if (added > 0 && refreshCaches)
            {
                surface.FastTileFinder.DirtyCache();
                world.pathGrid.RecalculateLayerPerceivedPathCosts(surface);
                world.renderer.SetDirty<WorldDrawLayer_Terrain>(surface);
            }
            return added;
        }
    }

    public sealed class EvilBiomeDistributionMigration : GameComponent
    {
        public EvilBiomeDistributionMigration(Game game) { }
        public override void LoadedGame() => Schedule();
        public override void StartedNewGame() => Schedule();

        private static void Schedule()
        {
            World loadedWorld = Find.World;
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (Find.World == loadedWorld && loadedWorld != null)
                    loadedWorld.GetComponent<WorldComponent_EvilBiomeDistribution>().EnsureGenerated(
                        loadedWorld.grid.Surface, loadedWorld.info.seedString, true);
            });
        }
    }
}
