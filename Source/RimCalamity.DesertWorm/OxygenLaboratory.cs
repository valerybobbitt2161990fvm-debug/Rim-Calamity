using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed partial class OxygenMap
    {
        private HashSet<IntVec3> laboratoryAirCells = new();
        private bool laboratoryAirRecorded;
        private bool retireLaboratoryStations;

        public void RegisterLaboratory(SunkenSeaLabLayout layout)
        {
            if (!SunkenSeaEnvironment.AppliesTo(map)) return;
            laboratoryAirCells.Clear();
            for (int x = layout.OriginX; x < layout.OriginX + layout.Width; x++)
                for (int z = layout.OriginZ; z < layout.OriginZ + layout.Height; z++)
                    if (layout.Tiles[x, z] != 0) laboratoryAirCells.Add(new IntVec3(x, 0, z));
            laboratoryAirRecorded = true;
        }

        public bool LaboratorySupplied(IntVec3 cell) => SunkenSeaEnvironment.AppliesTo(map) &&
            cell.InBounds(map) && laboratoryAirCells.Contains(cell) && cell.Roofed(map);

        private void InitializeLaboratoryAir()
        {
            if (!SunkenSeaEnvironment.AppliesTo(map)) return;
            retireLaboratoryStations |= stations.Any(s => s.Spawned && s.sourceKind == "Laboratory");
            if (laboratoryAirRecorded) return;
            // Old saves lack the generated footprint. Reconstruct it ONCE from
            // surviving lab floors/fixtures and their connected constructed roof.
            // Natural cavern roofs do not join the facility's air area.
            var open = new Queue<IntVec3>();
            void Seed(IntVec3 c)
            {
                if (c.InBounds(map) && c.GetRoof(map) == RoofDefOf.RoofConstructed && laboratoryAirCells.Add(c)) open.Enqueue(c);
            }
            foreach (IntVec3 c in map.AllCells)
                if (c.GetTerrain(map)?.defName is "RC_LabFloor" or "RC_LabServiceFloor" or "RC_LabHazardFloor") Seed(c);
            foreach (Building building in map.listerThings.AllThings.OfType<Building>())
                if (building.def.defName.StartsWith("RC_Lab") || building is OxygenAirStation { sourceKind: "Laboratory" })
                    foreach (IntVec3 c in building.OccupiedRect()) Seed(c);
            while (open.Count > 0)
            {
                IntVec3 c = open.Dequeue();
                foreach (IntVec3 offset in GenAdj.CardinalDirections) Seed(c + offset);
            }
            laboratoryAirRecorded = true;
        }

        private void RetireLaboratoryStations()
        {
            if (!retireLaboratoryStations) return;
            retireLaboratoryStations = false;
            // Despawning invalidates any old recovery job through its native
            // FailOnDespawnedOrNull condition. No laboratory target is recreated.
            foreach (OxygenAirStation station in stations.Where(s => s.Spawned && s.sourceKind == "Laboratory").ToList())
            {
                // These fixed outlets are normally indestructible. Use the
                // native migration override only for this retired instance.
                bool previous = Thing.allowDestroyNonDestroyable;
                try { Thing.allowDestroyNonDestroyable = true; station.Destroy(DestroyMode.Vanish); }
                finally { Thing.allowDestroyNonDestroyable = previous; }
            }
        }

        private void ExposeLaboratoryAir()
        {
            Scribe_Values.Look(ref laboratoryAirRecorded, "oxygenLaboratoryAirRecorded");
            Scribe_Collections.Look(ref laboratoryAirCells, "oxygenLaboratoryAirCells", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) laboratoryAirCells ??= new();
        }
    }
}
