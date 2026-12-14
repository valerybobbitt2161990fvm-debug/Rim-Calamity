using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Deliberately a plain Building: this marker cannot create or enter a map.
    public sealed class Building_AbyssDescentPlaceholder : Building
    {
        public override string GetInspectString() => "RC_AbyssDescent_Unavailable".Translate();
    }

    // Ordinary components are constructed before a map has its parent/biome.
    // Resolve the map type only after initialization, including for old saves.
    public sealed class AbyssDescentPlaceholder : MapComponent
    {
        public const string PassageDefName = "RC_AbyssDescentPlaceholder";
        private bool passagePlaced;
        private bool applies;
        private int nextAttemptTick;
        private bool warned;

        public AbyssDescentPlaceholder(Map map) : base(map) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref passagePlaced, "abyssDescentPlaceholderPlaced");
        }

        public override void FinalizeInit()
        {
            applies = AbyssUtility.AppliesTo(map);
            if (!applies) return;

            // Reconcile once per load. The invulnerable marker normally remains;
            // a debug-deleted marker can be restored without a permanent scan.
            passagePlaced = false;
            TryPlacePassage();
        }

        public override void MapComponentTick()
        {
            if (!applies || passagePlaced || Find.TickManager.TicksGame < nextAttemptTick) return;
            TryPlacePassage();
        }

        public bool TryPlacePassage()
        {
            if (passagePlaced) return true;
            if (!AbyssUtility.AppliesTo(map)) return false;
            nextAttemptTick = (Find.TickManager?.TicksGame ?? 0) + 600;

            ThingDef passageDef = DefDatabase<ThingDef>.GetNamedSilentFail(PassageDefName);
            if (passageDef == null) return false;
            if (map.listerThings.ThingsOfDef(passageDef).Count != 0)
                return passagePlaced = true;

            IntVec3 cell = FindPassageCell(map, passageDef);
            if (!cell.IsValid)
            {
                if (!warned)
                {
                    warned = true;
                    Log.Warning("[Rim Calamity] No clear, reachable position for the sealed Abyss descent; will retry without removing terrain or things.");
                }
                return false;
            }

            GenSpawn.Spawn(passageDef, cell, map, Rot4.North);
            passagePlaced = true;
            return true;
        }

        public static IntVec3 FindPassageCell(Map map, ThingDef passageDef)
        {
            if (map == null || passageDef == null || !AbyssUtility.AppliesTo(map))
                return IntVec3.Invalid;

            IntVec3 landing = AbyssUtility.LandingCell(map, 2);
            if (!landing.InBounds(map) || !landing.Standable(map)) return IntVec3.Invalid;

            // One cardinal flood from the existing second-layer arrival point.
            // Merely being standable does not prove that a bottom pocket is reachable.
            var reachable = new HashSet<IntVec3> { landing };
            var pending = new Queue<IntVec3>();
            pending.Enqueue(landing);
            while (pending.Count != 0)
            {
                IntVec3 current = pending.Dequeue();
                foreach (IntVec3 direction in GenAdj.CardinalDirections)
                {
                    IntVec3 next = current + direction;
                    if (!next.InBounds(map) || next.z >= AbyssUtility.LayerBoundary ||
                        reachable.Contains(next) || !next.Standable(map)) continue;
                    reachable.Add(next);
                    pending.Enqueue(next);
                }
            }

            // South is deeper. Stay in the lowest tenth and search bottom first,
            // preferring the central water column over side pockets at equal depth.
            int maxZ = System.Math.Min(map.Size.z / 10, AbyssUtility.LayerBoundary - 1);
            int centerX = map.Size.x / 2;
            for (int z = 8; z <= maxZ; z++)
                for (int offset = 0; offset < map.Size.x; offset++)
                {
                    int x = centerX + (offset % 2 == 0 ? offset / 2 : -(offset + 1) / 2);
                    IntVec3 cell = new IntVec3(x, 0, z);
                    if (IsClearPosition(map, passageDef, cell, reachable)) return cell;
                }
            return IntVec3.Invalid;
        }

        private static bool IsClearPosition(Map map, ThingDef def, IntVec3 center, HashSet<IntVec3> reachable)
        {
            // Reserve a clear rim too, so the 3x3 image does not cover a resource,
            // another building or a pawn. GenSpawn never has to wipe anything.
            CellRect area = GenAdj.OccupiedRect(center, Rot4.North, def.size).ExpandedBy(1);
            foreach (IntVec3 cell in area)
            {
                if (!cell.InBounds(map) || !reachable.Contains(cell)) return false;
                if (cell.GetThingList(map).Count != 0) return false;
            }
            return true;
        }
    }
}
