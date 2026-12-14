using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_SulphurousSeaDetails : GenStep
    {
        public override int SeedPart => 821201901;

        public override void Generate(Map map, GenStepParams parms)
        {
            if (!GenStep_SulphurousSeaTerrain.AppliesTo(map) || !Find.World.CoastDirectionAt(map.Tile).IsValid) return;
            SulphurousSeaLayout layout = GenStep_SulphurousSeaTerrain.GetLayout(map);
            IntVec3 start = MapGenerator.PlayerStartSpotValid ? MapGenerator.PlayerStartSpot : map.Center;
            ThingDef tree = DefDatabase<ThingDef>.GetNamed("RC_AcidwoodTree");
            // Native wildPlants already ran. Preserve the prepared central clearing
            // and inland exit, then top up the actual remaining tree count only.
            foreach (Thing existing in map.listerThings.ThingsOfDef(tree).ToArray())
                if (layout.ReservedDry[existing.Position.x, existing.Position.z]
                    || existing.Position.DistanceToSquared(start) < 18 * 18)
                    existing.Destroy();

            var dry = new List<IntVec3>();
            foreach (IntVec3 cell in map.AllCells)
                if (IsDryTerrain(cell.GetTerrain(map))) dry.Add(cell);
            Shuffle(dry);
            GrowAcidwood(map, layout, start, dry, tree);
            ScatterProps(map, layout, start, dry);
            ScatterRockOutcrops(map, layout, start, dry);
        }

        private static void GrowAcidwood(Map map, SulphurousSeaLayout layout, IntVec3 start,
            List<IntVec3> dry, ThingDef tree)
        {
            int target = (int)Math.Ceiling(dry.Count * 0.007);
            int present = map.listerThings.ThingsOfDef(tree).Count;
            foreach (IntVec3 cell in dry)
            {
                if (present >= target) break;
                if (!UnoccupiedDry(map, layout, cell, start, 18) || !RoomyDry(map, cell, 2)
                    || cell.GetTerrain(map).fertility < tree.plant.fertilityMin) continue;
                bool nearTree = false;
                foreach (IntVec3 other in GenRadial.RadialCellsAround(cell, 3.5f, false))
                    if (other.InBounds(map) && other.GetPlant(map)?.def.plant?.IsTree == true)
                    { nearTree = true; break; }
                if (nearTree) continue;
                Plant plant = (Plant)ThingMaker.MakeThing(tree);
                plant.Growth = Rand.Range(0.65f, 1f);
                GenSpawn.Spawn(plant, cell, map);
                present++;
            }
        }

        private static void ScatterProps(Map map, SulphurousSeaLayout layout, IntVec3 start, List<IntVec3> dry)
        {
            ThingDef fossil = DefDatabase<ThingDef>.GetNamed("RC_CorrodedFossil");
            ThingDef vent = DefDatabase<ThingDef>.GetNamed("RC_SulphurousSteamVent");
            int target = Math.Clamp((int)Math.Round(map.Size.x * map.Size.z * 12.0 / 62500), 3, 36);
            var used = new List<IntVec3>();
            foreach (IntVec3 cell in dry)
            {
                if (used.Count >= target) break;
                if (!UnoccupiedDry(map, layout, cell, start, 23) || !RoomyDry(map, cell, 2)) continue;
                layout.ToCoast(cell.x, cell.z, out double along, out double outward);
                double shore = layout.ShorelineAt(along);
                // Keep hazards off the island's only approach and central dry route.
                if (outward > shore - 0.012 || outward < shore - 0.13) continue;
                if (used.Any(other => cell.DistanceToSquared(other) < 11 * 11)) continue;
                bool steam = used.Count % 3 == 2;
                GenSpawn.Spawn(ThingMaker.MakeThing(steam ? vent : fossil), cell, map);
                used.Add(cell);
            }
        }

        private static void ScatterRockOutcrops(Map map, SulphurousSeaLayout layout, IntVec3 start, List<IntVec3> dry)
        {
            ThingDef rock = DefDatabase<ThingDef>.GetNamed("RC_SulphurousSandstone");
            int target = Math.Clamp((int)Math.Round(map.Size.x * map.Size.z * 7.0 / 62500), 2, 18);
            var centers = new List<IntVec3>();
            foreach (IntVec3 center in dry)
            {
                if (centers.Count >= target) break;
                if (!UnoccupiedDry(map, layout, center, start, 24) || !RoomyDry(map, center, 4)) continue;
                layout.ToCoast(center.x, center.z, out double along, out double outward);
                double shore = layout.ShorelineAt(along);
                if (outward > shore - 0.035 || outward < shore - 0.17) continue;
                if (centers.Any(other => center.DistanceToSquared(other) < 15 * 15)) continue;
                // Require the entire footprint to be open dry mainland. A small
                // eroded outcrop cannot plug a one-cell causeway or narrow island.
                var footprint = new List<IntVec3>();
                bool clear = true;
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 3f, true))
                {
                    if (!UnoccupiedDry(map, layout, cell, start, 24)) { clear = false; break; }
                    if (cell.DistanceToSquared(center) <= 6) footprint.Add(cell);
                }
                if (!clear) continue;
                Shuffle(footprint);
                int count = Math.Min(Rand.Range(3, 8), footprint.Count);
                for (int i = 0; i < count; i++) GenSpawn.Spawn(rock, footprint[i], map);
                centers.Add(center);
            }
        }

        private static bool UnoccupiedDry(Map map, SulphurousSeaLayout layout, IntVec3 cell, IntVec3 start, int radius) =>
            cell.InBounds(map) && !cell.CloseToEdge(map, 5) && !layout.ReservedDry[cell.x, cell.z]
            && cell.DistanceToSquared(start) >= radius * radius && cell.Standable(map) && !cell.Roofed(map)
            && IsDryTerrain(cell.GetTerrain(map)) && cell.GetThingList(map).Count == 0;

        private static bool RoomyDry(Map map, IntVec3 center, int radius)
        {
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, radius, false))
                if (!cell.InBounds(map) || !IsDryTerrain(cell.GetTerrain(map)) || cell.GetEdifice(map) != null) return false;
            return true;
        }

        private static bool IsDryTerrain(TerrainDef terrain) => terrain?.defName is "RC_SulphurousSand" or "RC_SulphurousGravel";

        private static void Shuffle(List<IntVec3> cells)
        {
            for (int i = cells.Count - 1; i > 0; i--)
            {
                int j = Rand.Range(0, i + 1);
                (cells[i], cells[j]) = (cells[j], cells[i]);
            }
        }
    }
}
