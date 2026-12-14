using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_SulphurousSeaTerrain : GenStep
    {
        public const string BiomeName = "RC_SulphurousSea";
        private static readonly ConditionalWeakTable<Map, SulphurousSeaLayout> layouts = new();
        public override int SeedPart => 821201231;

        public static bool AppliesTo(Map map) => map != null && !map.IsPocketMap && map.Biome?.defName == BiomeName;

        public static SulphurousSeaLayout GetLayout(Map map) => layouts.GetValue(map, CreateLayout);

        private static SulphurousSeaLayout CreateLayout(Map map)
        {
            Rot4 direction = Find.World.CoastDirectionAt(map.Tile);
            if (!direction.IsValid)
                throw new System.InvalidOperationException("Sulphurous Sea generation requires an ocean-adjacent world tile.");
            int seed = Gen.HashCombineInt(Gen.HashCombineInt(Find.World.info.Seed, map.Tile.GetHashCode()), 821201231);
            return new SulphurousSeaLayout(map.Size.x, map.Size.z, seed, direction.AsInt);
        }

        public override void Generate(Map map, GenStepParams parms)
        {
            if (!AppliesTo(map)) return;
            if (!Find.World.CoastDirectionAt(map.Tile).IsValid)
            {
                // An obsolete/edited world tile must not invent an east-facing sea.
                // Leave its ordinary biome ground intact and make the cause visible.
                Log.Warning("[RimCalamity] Skipped Sulphurous Sea coast: tile has no adjacent ocean.");
                return;
            }
            SulphurousSeaLayout layout = GetLayout(map);
            var terrain = new[]
            {
                DefDatabase<TerrainDef>.GetNamed("RC_SulphurousSand"),
                DefDatabase<TerrainDef>.GetNamed("RC_SulphurousGravel"),
                DefDatabase<TerrainDef>.GetNamed("RC_SulphurousWaterShallow"),
                DefDatabase<TerrainDef>.GetNamed("RC_SulphurousWaterDeep"),
                DefDatabase<TerrainDef>.GetNamed("RC_SulphurousTrench")
            };
            MapGenFloatGrid elevation = MapGenerator.Elevation;
            using (map.pathing.DisableIncrementalScope())
                foreach (IntVec3 cell in map.AllCells)
                {
                    if (layout.ClearRock[cell.x, cell.z])
                    {
                        // Core rocks are generated at 200, before Terrain (210)
                        // and this coast (245). Lowering elevation alone is late.
                        // Clear only generated natural rock in the new sea/shore
                        // and protected routes, retaining buildings and inland ore.
                        Building rock = cell.GetEdifice(map);
                        if (rock?.def.building != null &&
                            (rock.def.building.isNaturalRock || rock.def.building.isResourceRock))
                            rock.Destroy(DestroyMode.Vanish);
                        if (cell.GetRoof(map)?.isNatural == true) map.roofGrid.SetRoof(cell, null);
                        elevation[cell] = 0f;
                    }
                    map.terrainGrid.SetTerrain(cell, terrain[(int)layout.Cells[cell.x, cell.z]]);
                }
        }
    }
}
