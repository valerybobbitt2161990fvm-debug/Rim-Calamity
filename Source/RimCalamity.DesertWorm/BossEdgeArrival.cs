using System;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    internal static class BossEdgeArrival
    {
        // Keep the five-cell-wide spawn footprint inside the playable map.
        private const int Clearance = 2;
        private const int FirstInset = Clearance + 1;
        private const int LastInset = 12;

        internal static bool TryFind(Map map, IntVec3 origin, int originDistance, int colonistDistance,
            out IntVec3 selected)
        {
            selected = IntVec3.Invalid;
            if (!origin.InBounds(map)) return false;

            CellRect bounds = CellRect.WholeMap(map);
            int maxInset = Math.Min(LastInset, (Math.Min(bounds.Width, bounds.Height) - 1) / 2);
            // Search progressively farther in only when the previous edge band is blocked.
            for (int inset = FirstInset; inset <= maxInset; inset++)
            {
                int candidates = 0;
                foreach (IntVec3 cell in bounds.ContractedBy(inset).EdgeCells)
                {
                    if (cell.DistanceToSquared(origin) < originDistance * originDistance ||
                        !ClearArrival(map, cell, colonistDistance) ||
                        !map.reachability.CanReach(origin, cell, PathEndMode.OnCell,
                            TraverseParms.For(TraverseMode.PassDoors))) continue;
                    if (Rand.Range(0, ++candidates) == 0) selected = cell;
                }
                if (selected.IsValid) return true;
            }
            return false;
        }

        private static bool ClearArrival(Map map, IntVec3 center, int colonistDistance)
        {
            foreach (IntVec3 cell in CellRect.CenteredOn(center, Clearance))
                if (!cell.Standable(map) || cell.Roofed(map) || cell.GetEdifice(map) != null ||
                    cell.GetFirstPawn(map) != null) return false;
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
                if (pawn.Position.DistanceToSquared(center) < colonistDistance * colonistDistance) return false;
            return true;
        }
    }
}
