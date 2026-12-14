using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // A finite population per expedition. The ledger is saved independently of
    // surviving pawns, so loading a save cannot refill harvested or defeated fauna.
    public sealed class SunkenSeaFaunaPopulation : CustomMapComponent
    {
        private List<string> seededKinds = new();
        private bool populationReady;
        private int attempts;
        private int nextAttempt = -1;
        internal static readonly (string kind, int count)[] Population = {
            ("RC_GiantClam", 1), ("RC_SeaClam", 8), ("RC_GhostBell", 8),
            ("RC_PrismBack", 6), ("RC_EutrophicRay", 6), ("RC_SeaMinnow", 18),
            ("RC_BabyGhostBell", 8), ("RC_SeaFloaty", 8)
        };

        public SunkenSeaFaunaPopulation(Map map) : base(map) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref seededKinds, "sunkenSeaSeededFaunaKinds", LookMode.Value);
            Scribe_Values.Look(ref populationReady, "sunkenSeaFaunaReady");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) seededKinds ??= new();
        }

        public override void FinalizeInit()
        {
            if (!populationReady && SunkenSeaEnvironment.AppliesTo(map))
                nextAttempt = Find.TickManager.TicksGame + 1;
        }

        public override void MapComponentTick()
        {
            if (nextAttempt < 0 || Find.TickManager.TicksGame < nextAttempt) return;
            nextAttempt = -1;
            if (populationReady || !SunkenSeaEnvironment.AppliesTo(map)) return;
            attempts++;
            try
            {
                SeedPopulation();
                populationReady = seededKinds.Count >= Population.Length;
                if (populationReady)
                    Log.Message("[Rim Calamity] Sunken Sea fauna established on map " + map.uniqueID + ".");
            }
            catch (Exception error)
            {
                Log.ErrorOnce("[Rim Calamity] Sunken Sea fauna placement deferred: " + error,
                    unchecked(0x53FA3100 ^ map.uniqueID));
            }
            if (!populationReady && attempts < 3)
                nextAttempt = Find.TickManager.TicksGame + 600;
        }

        private void SeedPopulation()
        {
            var candidates = BuildCandidates(map);
            if (candidates.Count == 0) return;
            var random = new Random(unchecked(map.uniqueID * 397 ^ 0x53FA3101));
            Shuffle(candidates, random);
            foreach (var entry in Population)
            {
                if (seededKinds.Contains(entry.kind)) continue;
                PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed(entry.kind);
                int count = 0;
                // Adopt a partially generated population without duplicating it.
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    if (pawn.kindDef == kind) count++;
                int desired = entry.kind == "RC_GiantClam" ? 1 :
                    Math.Max(2, (int)Math.Round(entry.count * Math.Min(1.0, map.Size.x * map.Size.z / 90000.0)));
                foreach (IntVec3 cell in candidates)
                {
                    if (count >= desired) break;
                    bool giant = entry.kind == "RC_GiantClam";
                    if (!CanSpawn(map, cell, giant)) continue;
                    Pawn pawn = PawnGenerator.GeneratePawn(kind, null);
                    if (pawn == null) throw new InvalidOperationException("Pawn generation returned null: " + entry.kind);
                    // AnimalKindBase can have a default faction. The wildlife must
                    // be genuinely neutral until its own provocation rule activates.
                    if (pawn.Faction != null) pawn.SetFaction(null);
                    GenSpawn.Spawn(pawn, cell, map, Rot4.South);
                    count++;
                }
                if (count >= desired) seededKinds.Add(entry.kind);
                Shuffle(candidates, random);
            }
        }

        internal static bool IsHabitat(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map) || !cell.Standable(map)) return false;
            string terrain = cell.GetTerrain(map)?.defName;
            if (terrain is not ("RC_SeaBed" or "RC_SeaSand" or "RC_SeaShallows")) return false;
            RoofDef roof = map.roofGrid.RoofAt(cell);
            return roof == null || roof.isNatural;
        }

        // Flood-fill from the hatch once. An attractive but sealed chamber must
        // never receive the only miniboss on the map.
        internal static List<IntVec3> BuildCandidates(Map map)
        {
            var result = new List<IntVec3>();
            int width = map.Size.x, height = map.Size.z;
            IntVec3 entrance = new(width / 2, 0, height / 10);
            foreach (Thing thing in map.listerThings.AllThings)
                if (thing.def.defName == "RC_SunkenSeaExit") { entrance = thing.Position; break; }
            if (!entrance.InBounds(map) || !entrance.Walkable(map)) return result;
            var visited = new bool[width * height];
            var excluded = new bool[visited.Length];
            foreach (Thing thing in map.listerThings.AllThings)
            {
                if (!thing.def.defName.StartsWith("RC_Lab", StringComparison.Ordinal)) continue;
                CellRect rect = GenAdj.OccupiedRect(thing).ExpandedBy(7).ClipInsideMap(map);
                foreach (IntVec3 cell in rect) excluded[cell.z * width + cell.x] = true;
            }
            IntVec3 center = new(width / 2, 0, height / 2);
            var queue = new Queue<IntVec3>();
            queue.Enqueue(entrance);
            visited[entrance.z * width + entrance.x] = true;
            while (queue.Count > 0)
            {
                IntVec3 cell = queue.Dequeue();
                if (!excluded[cell.z * width + cell.x] && cell.DistanceToSquared(entrance) >= 28 * 28 &&
                    cell.DistanceToSquared(center) >= 29 * 29 && IsHabitat(map, cell)) result.Add(cell);
                foreach (IntVec3 dir in GenAdj.CardinalDirections)
                {
                    IntVec3 next = cell + dir;
                    if (!next.InBounds(map)) continue;
                    int index = next.z * width + next.x;
                    if (visited[index]) continue;
                    visited[index] = true;
                    if (next.Walkable(map)) queue.Enqueue(next);
                }
            }
            return result;
        }

        private static bool CanSpawn(Map map, IntVec3 cell, bool giant)
        {
            int radius = giant ? (int)Math.Ceiling(ClamCombatState.GiantLandingClearance) : 1;
            // The large shell needs an actual open footprint, not merely a free
            // center tile beside a rock wall or laboratory furnishing.
            for (int dx = -radius; dx <= radius; dx++)
                for (int dz = -radius; dz <= radius; dz++)
                {
                    IntVec3 check = cell + new IntVec3(dx, 0, dz);
                    if (!IsHabitat(map, check) || check.GetEdifice(map) != null) return false;
                    foreach (Thing thing in check.GetThingList(map))
                        if (thing is Pawn) return false;
                }
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                int clearance = pawn.Faction?.IsPlayer == true ? (giant ? 32 : 8) : (giant ? 8 : 3);
                if (pawn.Position.DistanceToSquared(cell) < clearance * clearance) return false;
            }
            return true;
        }

        private static void Shuffle<T>(List<T> list, Random random)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
