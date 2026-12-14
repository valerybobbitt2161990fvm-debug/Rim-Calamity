using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    public sealed class WorldGenStep_SulphurousSea : WorldGenStep
    {
        internal const int GenerationSeed = 20261201;
        public override int SeedPart => GenerationSeed;

        public override void GenerateFresh(string seed, PlanetLayer layer)
        {
            if (layer is SurfaceLayer surface && surface.IsRootSurface)
                Find.World.GetComponent<WorldComponent_SulphurousSea>().EnsureGenerated(surface, seed, false);
        }
    }

    // The selected coast survives saves independently of whether its dungeon has
    // been discovered. Only untouched, unoccupied world tiles are ever converted.
    public sealed class WorldComponent_SulphurousSea : WorldComponent
    {
        internal const string BiomeName = "RC_SulphurousSea";
        private const int CurrentVersion = 2;
        private const int MinimumBands = 3;
        private const int MaximumBands = 5;
        private const int CoastTilesPerBand = 400;
        private int generationVersion;
        private int anchorTileId = -1;
        private List<int> selectedTileIds = new List<int>();

        private static readonly HashSet<string> NaturalBiomes = new HashSet<string>(StringComparer.Ordinal)
        {
            "TemperateForest", "TemperateSwamp", "TropicalRainforest", "TropicalSwamp",
            "AridShrubland", "Desert", "BorealForest", "Tundra", "ColdBog"
        };

        public WorldComponent_SulphurousSea(World world) : base(world) { }

        internal int GenerationVersion => generationVersion;
        internal IReadOnlyList<int> SelectedTileIds => selectedTileIds;
        internal PlanetTile AnchorTile
        {
            get
            {
                SurfaceLayer surface = world.grid.Surface;
                return surface != null && anchorTileId >= 0 && anchorTileId < surface.TilesCount
                    ? surface[anchorTileId].tile : PlanetTile.Invalid;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref generationVersion, "rcSulphurousSeaWorldVersion");
            Scribe_Values.Look(ref anchorTileId, "rcSulphurousSeaAnchor", -1);
            Scribe_Collections.Look(ref selectedTileIds, "rcSulphurousSeaTiles", LookMode.Value);
            if (selectedTileIds == null) selectedTileIds = new List<int>();
        }

        internal bool EnsureGenerated()
        {
            return EnsureGenerated(world.grid.Surface, world.info.seedString, true);
        }

        internal bool EnsureGenerated(SurfaceLayer surface, string seed, bool refreshCaches)
        {
            if (surface == null || !surface.IsRootSurface || !surface.HasWorldData) return false;
            BiomeDef biome = DefDatabase<BiomeDef>.GetNamedSilentFail(BiomeName);
            if (biome == null) return false;
            if (generationVersion >= CurrentVersion)
                return AnchorTile.Valid && AnchorTile.Tile.PrimaryBiome == biome;

            // Preserve established tiles and the dungeon-facing primary anchor.
            var existing = new HashSet<int>();
            for (int id = 0; id < surface.TilesCount; id++)
                if (surface[id].PrimaryBiome == biome) existing.Add(id);
            if (!existing.Contains(anchorTileId)) anchorTileId = existing.Count > 0 ? existing.Min() : -1;

            HashSet<PlanetTile> occupied = OccupiedTiles();
            Dictionary<int, List<int>> graph = BuildCoastGraph(surface, occupied);
            // Existing sulphur tiles are traversal seeds only, even if occupied.
            // Only safe natural coast entries from BuildCoastGraph may be added.
            foreach (int id in existing) graph[id] = new List<int>();
            var neighbors = new List<PlanetTile>(6);
            foreach (var entry in graph)
            {
                entry.Value.Clear();
                surface.GetTileNeighbors(entry.Key, neighbors);
                foreach (PlanetTile neighbor in neighbors)
                    if (graph.ContainsKey(neighbor.tileId)) entry.Value.Add(neighbor.tileId);
                entry.Value.Sort();
            }
            int targetBands = Math.Clamp(graph.Count / CoastTilesPerBand, MinimumBands, MaximumBands);
            int stableSeed = GenText.StableStringHash(seed ?? string.Empty) ^ WorldGenStep_SulphurousSea.GenerationSeed;
            var random = new Random(stableSeed);
            var selected = new HashSet<int>(existing);
            var groups = SulphurousSeaCoastSelection.ConnectedGroups(graph, existing);
            foreach (List<int> group in groups)
            {
                var others = new HashSet<int>(selected);
                others.ExceptWith(group);
                var available = SulphurousSeaCoastSelection.WithoutBands(graph, others);
                int wanted = random.Next(SulphurousSeaCoastSelection.TargetMinimumSize,
                    SulphurousSeaCoastSelection.MaximumSize + 1);
                var queue = new Queue<int>(group);
                var visited = new HashSet<int>(group);
                while (queue.Count > 0 && group.Count < wanted)
                {
                    int id = queue.Dequeue();
                    if (!available.TryGetValue(id, out List<int> adjacent)) continue;
                    foreach (int next in adjacent)
                    {
                        if (!visited.Add(next)) continue;
                        queue.Enqueue(next);
                        group.Add(next);
                        selected.Add(next);
                        if (group.Count >= wanted) break;
                    }
                }
            }
            PlanetTile dungeon = ExistingDungeonTile(surface);
            while (groups.Count < targetBands)
            {
                var available = SulphurousSeaCoastSelection.WithoutBands(graph, selected);
                // First coast remains paired with the dungeon. Extra bands are
                // spread across distant coasts, without creating extra dungeons.
                Func<int, double> preference = groups.Count > 0
                    ? id => -groups.Min(g => surface.ApproxDistanceInTiles(surface[id].tile, surface[g[0]].tile))
                    : dungeon.Valid ? id => surface.ApproxDistanceInTiles(surface[id].tile, dungeon) : null;
                Predicate<int> anchorAllowed = groups.Count == 0 && !dungeon.Valid
                    ? id => FindInlandCandidates(surface, surface[id].tile, occupied).Count > 0 : null;
                List<int> band = SulphurousSeaCoastSelection.SelectConnectedBand(available, random.Next(),
                    out int anchor, preference, anchorAllowed);
                if (band.Count == 0) break;
                if (anchorTileId < 0) anchorTileId = anchor;
                groups.Add(band);
                selected.UnionWith(band);
            }
            selectedTileIds = selected.OrderBy(id => id).ToList();
            generationVersion = CurrentVersion;
            if (selected.Count == 0)
            {
                Log.Warning("[Rim Calamity] No continuous, unoccupied ocean coast of at least 8 safe tiles was available for the Sulphurous Sea. Existing maps and sites were preserved.");
                return false;
            }
            foreach (int id in selected)
            {
                if (existing.Contains(id)) continue;
                SurfaceTile tile = surface[id];
                tile.PrimaryBiome = biome;
                if (!tile.Mutators.Contains(TileMutatorDefOf.Coast)) tile.AddMutator(TileMutatorDefOf.Coast);
            }
            if (refreshCaches && selected.Count > existing.Count)
            {
                surface.FastTileFinder.DirtyCache();
                world.pathGrid.RecalculateLayerPerceivedPathCosts(surface);
                world.renderer.SetDirty<WorldDrawLayer_Terrain>(surface);
            }
            return true;
        }

        internal bool TryFindDungeonTile(out PlanetTile tile)
        {
            tile = PlanetTile.Invalid;
            if (!EnsureGenerated() || !AnchorTile.Valid) return false;
            SurfaceLayer surface = world.grid.Surface;
            HashSet<int> inland = FindInlandCandidates(surface, AnchorTile, OccupiedTiles());
            if (inland.Count == 0) return false;
            // Native selection also checks settlement adjacency and reachability.
            return TileFinder.TryFindNewSiteTile(out tile, AnchorTile, 1, 5,
                selectLandmarkChance: 0f, layer: surface,
                validator: candidate => inland.Contains(candidate.tileId));
        }

        internal static HashSet<PlanetTile> OccupiedTiles()
        {
            var occupied = new HashSet<PlanetTile>();
            if (Find.WorldObjects != null)
                foreach (WorldObject item in Find.WorldObjects.AllWorldObjects)
                    if (item.Tile.Valid) occupied.Add(item.Tile);
            if (Find.Maps != null)
                foreach (Map map in Find.Maps)
                    if (map.Tile.Valid) occupied.Add(map.Tile);
            return occupied;
        }

        private PlanetTile ExistingDungeonTile(SurfaceLayer surface)
        {
            foreach (Site site in world.worldObjects.Sites)
                if (site is DungeonSite && site.Tile.Valid && site.Tile.Layer == surface) return site.Tile;
            return PlanetTile.Invalid;
        }

        internal static bool CanReplace(SurfaceTile tile, HashSet<PlanetTile> occupied)
        {
            // Core feature names (forest, peninsula, etc.) cover most ordinary
            // land after worldgen; keep those names without treating them as
            // landmarks. Mod-defined features retain their protection.
            return (tile.feature == null || tile.feature.def?.modContentPack?.IsCoreMod == true) &&
                CanPlaceDungeon(tile, occupied);
        }

        internal static bool CanPlaceDungeon(SurfaceTile tile, HashSet<PlanetTile> occupied)
        {
            BiomeDef biome = tile.PrimaryBiome;
            if (biome == null || biome.modContentPack?.IsCoreMod != true ||
                !NaturalBiomes.Contains(biome.defName) || !biome.canBuildBase || !biome.implemented ||
                biome.isExtremeBiome || biome.impassable || biome.isWaterBiome || tile.WaterCovered ||
                occupied.Contains(tile.tile) || tile.Landmark != null ||
                !tile.potentialRoads.NullOrEmpty() || !tile.potentialRivers.NullOrEmpty()) return false;
            if (tile.hilliness != Hilliness.Flat && tile.hilliness != Hilliness.SmallHills &&
                tile.hilliness != Hilliness.LargeHills) return false;
            foreach (TileMutatorDef mutator in tile.Mutators)
                if (mutator != TileMutatorDefOf.Coast) return false;
            return true;
        }

        internal static bool IsOceanCoast(SurfaceLayer surface, int id)
        {
            var neighbors = new List<PlanetTile>(6);
            surface.GetTileNeighbors(id, neighbors);
            foreach (PlanetTile neighbor in neighbors)
                if (surface[neighbor].PrimaryBiome == BiomeDefOf.Ocean) return true;
            return false;
        }

        internal static Dictionary<int, List<int>> BuildCoastGraph(SurfaceLayer surface,
            HashSet<PlanetTile> occupied)
        {
            var graph = new Dictionary<int, List<int>>();
            for (int id = 0; id < surface.TilesCount; id++)
                if (CanReplace(surface[id], occupied) && IsOceanCoast(surface, id))
                    graph.Add(id, new List<int>(6));
            var neighbors = new List<PlanetTile>(6);
            foreach (KeyValuePair<int, List<int>> entry in graph)
            {
                surface.GetTileNeighbors(entry.Key, neighbors);
                foreach (PlanetTile neighbor in neighbors)
                    if (graph.ContainsKey(neighbor.tileId)) entry.Value.Add(neighbor.tileId);
                entry.Value.Sort();
            }
            return graph;
        }

        internal static HashSet<int> FindInlandCandidates(SurfaceLayer surface, PlanetTile anchor,
            HashSet<PlanetTile> occupied)
        {
            var result = new HashSet<int>();
            var visited = new HashSet<int> { anchor.tileId };
            var queue = new Queue<(int id, int distance)>();
            var neighbors = new List<PlanetTile>(6);
            queue.Enqueue((anchor.tileId, 0));
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (current.distance == 5) continue;
                surface.GetTileNeighbors(current.id, neighbors);
                foreach (PlanetTile neighbor in neighbors)
                {
                    if (!visited.Add(neighbor.tileId)) continue;
                    SurfaceTile next = surface[neighbor];
                    if (next.WaterCovered || next.PrimaryBiome.isWaterBiome || next.PrimaryBiome.impassable ||
                        next.hilliness == Hilliness.Impassable) continue;
                    queue.Enqueue((neighbor.tileId, current.distance + 1));
                    // Features are world-map names assigned after our worldgen step.
                    // A named plain is still a valid site; actual landmarks stay protected.
                    if (CanPlaceDungeon(next, occupied) && !IsOceanCoast(surface, neighbor.tileId) &&
                        TileFinder.IsValidTileForNewSettlement(neighbor)) result.Add(neighbor.tileId);
                }
            }
            return result;
        }
    }

    public sealed class SulphurousSeaDiscovery : GameComponent
    {
        public SulphurousSeaDiscovery(Game game) { }

        public override void LoadedGame() => ScheduleGeneration();
        public override void StartedNewGame() => ScheduleGeneration();

        private static void ScheduleGeneration()
        {
            World loadedWorld = Find.World;
            // World.FinalizeInit runs before maps are loaded. Wait until map loading
            // and all other components' legacy cleanup have finished before migration.
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (Find.World == loadedWorld)
                    loadedWorld?.GetComponent<WorldComponent_SulphurousSea>()?.EnsureGenerated();
            });
        }
    }

    // Pure graph selection: no game state, RNG state, tile mutations or Unity APIs.
    internal static class SulphurousSeaCoastSelection
    {
        internal const int MinimumSize = 8;
        internal const int TargetMinimumSize = 24;
        internal const int MaximumSize = 40;

        internal static List<List<int>> ConnectedGroups(IDictionary<int, List<int>> graph, HashSet<int> selected)
        {
            var groups = new List<List<int>>();
            var visited = new HashSet<int>();
            foreach (int root in selected.OrderBy(id => id))
            {
                if (!visited.Add(root)) continue;
                var group = new List<int>();
                var queue = new Queue<int>();
                queue.Enqueue(root);
                while (queue.Count > 0)
                {
                    int id = queue.Dequeue();
                    group.Add(id);
                    foreach (int next in graph[id])
                        if (selected.Contains(next) && visited.Add(next)) queue.Enqueue(next);
                }
                groups.Add(group);
            }
            return groups;
        }

        internal static Dictionary<int, List<int>> WithoutBands(IDictionary<int, List<int>> graph, HashSet<int> selected)
        {
            var excluded = new HashSet<int>(selected);
            foreach (int id in selected)
                if (graph.TryGetValue(id, out List<int> adjacent)) excluded.UnionWith(adjacent);
            return graph.Where(e => !excluded.Contains(e.Key)).ToDictionary(e => e.Key,
                e => e.Value.Where(id => !excluded.Contains(id)).ToList());
        }

        internal static List<int> SelectConnectedBand(IDictionary<int, List<int>> graph, int seed,
            out int anchor, Func<int, double> preferredDistance = null, Predicate<int> anchorAllowed = null)
        {
            anchor = -1;
            var candidates = new List<int>();
            var componentSizes = new Dictionary<int, int>();
            var roots = new List<int>(graph.Keys);
            roots.Sort();
            var visited = new HashSet<int>();
            var queue = new Queue<int>();
            foreach (int root in roots)
            {
                if (!visited.Add(root)) continue;
                var component = new List<int>();
                queue.Enqueue(root);
                while (queue.Count > 0)
                {
                    int id = queue.Dequeue();
                    component.Add(id);
                    foreach (int neighbor in graph[id])
                        if (graph.ContainsKey(neighbor) && visited.Add(neighbor)) queue.Enqueue(neighbor);
                }
                if (component.Count >= MinimumSize)
                {
                    candidates.AddRange(component);
                    foreach (int id in component) componentSizes[id] = component.Count;
                }
            }
            if (candidates.Count == 0) return new List<int>();
            candidates.Sort();
            var random = new Random(seed);
            Shuffle(candidates, random);
            var randomOrder = candidates.Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index);
            candidates.Sort((a, b) =>
            {
                // Prefer a coast that can support the target size; when none
                // can, use the largest safe fragments before shorter ones.
                int compare = Math.Min(componentSizes[b], TargetMinimumSize).CompareTo(
                    Math.Min(componentSizes[a], TargetMinimumSize));
                if (compare != 0) return compare;
                compare = preferredDistance != null ? preferredDistance(a).CompareTo(preferredDistance(b)) : 0;
                return compare != 0 ? compare : randomOrder[a].CompareTo(randomOrder[b]);
            });
            foreach (int candidate in candidates)
                if (anchorAllowed == null || anchorAllowed(candidate))
                {
                    anchor = candidate;
                    break;
                }
            if (anchor < 0) return new List<int>();

            int wanted = random.Next(TargetMinimumSize, MaximumSize + 1);
            var band = new List<int>(wanted);
            visited.Clear();
            visited.Add(anchor);
            queue.Enqueue(anchor);
            while (queue.Count > 0 && band.Count < wanted)
            {
                int id = queue.Dequeue();
                band.Add(id);
                var neighbors = new List<int>(graph[id]);
                neighbors.Sort();
                Shuffle(neighbors, random);
                foreach (int neighbor in neighbors)
                    if (graph.ContainsKey(neighbor) && visited.Add(neighbor)) queue.Enqueue(neighbor);
            }
            return band;
        }

        private static void Shuffle(List<int> values, Random random)
        {
            for (int i = values.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }
        }
    }
}
