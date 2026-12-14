using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    // The existing surface-pylon lifecycle owns the expedition map, transit,
    // closing safeguards and cooldown. This pylon only narrows its destinations.
    public sealed class SulphurousSeaPylon : MushroomPylon
    {
        private static readonly ConditionalWeakTable<Map, HashSet<IntVec3>> dryLandAccess = new();

        protected override string DestinationBiome => WorldComponent_SulphurousSea.BiomeName;
        protected override string DestinationSite => "RC_SulphurousSeaPylonSite";
        protected override string Text(string suffix) => ("RC_SulphurousSeaPylon_" + suffix).Translate();

        protected override PlanetTile FindDestination()
        {
            SurfaceLayer surface = Find.WorldGrid.Surface;
            IReadOnlyList<int> coast = Find.World.GetComponent<WorldComponent_SulphurousSea>()?.SelectedTileIds;
            if (surface == null || coast == null) return PlanetTile.Invalid;

            // Never create or expand a biome from a building action. The world
            // component has already selected this world's finite coastal band.
            HashSet<PlanetTile> occupied = WorldComponent_SulphurousSea.OccupiedTiles();
            PlanetTile chosen = PlanetTile.Invalid;
            int available = 0;
            foreach (int id in coast)
                if (IsAvailableCoast(surface, id, occupied) && Rand.Range(0, ++available) == 0)
                    chosen = surface[id].tile;
            return chosen;
        }

        internal static bool IsAvailableCoast(SurfaceLayer surface, int id, HashSet<PlanetTile> occupied)
        {
            if (surface == null || id < 0 || id >= surface.TilesCount) return false;
            SurfaceTile tile = surface[id];
            return tile.PrimaryBiome?.defName == WorldComponent_SulphurousSea.BiomeName &&
                !tile.WaterCovered && tile.hilliness != Hilliness.Impassable && tile.Landmark == null &&
                !occupied.Contains(tile.tile) && !Find.WorldObjects.AnyWorldObjectAt(tile.tile) &&
                WorldComponent_SulphurousSea.IsOceanCoast(surface, id);
        }

        protected override bool CanCloseDestination(Map map, out string reason) =>
            AbyssSurfaceEntrance.CanRemoveSurface(map, out reason);

        protected override void PrepareDestination(Map map)
        {
            if (!GenStep_SulphurousSeaTerrain.AppliesTo(map) || !Find.World.CoastDirectionAt(map.Tile).IsValid)
                throw new InvalidOperationException("The sulphurous pylon destination is not a real sulphurous ocean coast.");
            HashSet<IntVec3> accessible = BuildDryLandAccess(map);
            if (accessible.Count == 0)
                throw new InvalidOperationException("The sulphurous coast has no safe dry route to its land edge.");
            dryLandAccess.Remove(map);
            dryLandAccess.Add(map, accessible);
        }

        protected override bool IsReturnGateCellReachable(Map map, IntVec3 position)
        {
            if (!dryLandAccess.TryGetValue(map, out HashSet<IntVec3> accessible)) return false;
            // The whole gate and a one-cell landing margin must stay on dry,
            // traversable mainland. A walkable acidic shoal is not safe ground.
            foreach (IntVec3 cell in GenAdj.OccupiedRect(position, Rot4.North, def.portal.exitDef.size).ExpandedBy(1))
                if (!accessible.Contains(cell) || cell.Fogged(map) || cell.Roofed(map)) return false;
            return true;
        }

        internal static HashSet<IntVec3> BuildDryLandAccess(Map map)
        {
            var reachable = new HashSet<IntVec3>();
            Rot4 coast = Find.World.CoastDirectionAt(map.Tile);
            if (!coast.IsValid) return reachable;
            var nearVent = new HashSet<IntVec3>();
            ThingDef ventDef = DefDatabase<ThingDef>.GetNamed("RC_SulphurousSteamVent");
            foreach (Thing vent in map.listerThings.ThingsOfDef(ventDef))
                if (vent.Spawned)
                    foreach (IntVec3 cell in GenRadial.RadialCellsAround(vent.Position, 3f, true))
                        if (cell.InBounds(map)) nearVent.Add(cell);

            bool Dry(IntVec3 cell) => cell.InBounds(map) && cell.Standable(map) &&
                cell.GetTerrain(map) is TerrainDef terrain && !terrain.IsWater && !nearVent.Contains(cell);

            bool InlandEdge(IntVec3 cell) => coast.AsInt switch
            {
                0 => cell.z == 0,
                1 => cell.x == 0,
                2 => cell.z == map.Size.z - 1,
                _ => cell.x == map.Size.x - 1
            };
            var pending = new Queue<IntVec3>();
            foreach (IntVec3 cell in map.AllCells)
            {
                if (!InlandEdge(cell)) continue;
                if (Dry(cell) && reachable.Add(cell)) pending.Enqueue(cell);
            }
            // Cardinal, dry-only connectivity also supplies a caravan escape
            // route if the colony or its entrance is lost during the expedition.
            while (pending.Count > 0)
            {
                IntVec3 current = pending.Dequeue();
                foreach (IntVec3 direction in GenAdj.CardinalDirections)
                {
                    IntVec3 next = current + direction;
                    if (!reachable.Contains(next) && Dry(next))
                    {
                        reachable.Add(next);
                        pending.Enqueue(next);
                    }
                }
            }
            return reachable;
        }
    }
}
