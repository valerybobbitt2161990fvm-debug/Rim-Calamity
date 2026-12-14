using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // A finite population for the existing two-band map. Layer-qualified ledger
    // entries preserve successful establishment independently of later hunting.
    public sealed class AbyssPopulation : MapComponent
    {
        public static readonly (string kind, int layer, int count)[] Population = {
            ("RC_AbyssAquaticUrchinKind", 1, 3), ("RC_AbyssBabyCannonballJellyfishKind", 1, 2),
            ("RC_AbyssBoxJellyfishKind", 1, 2), ("RC_AbyssCannonballJellyfishKind", 1, 1),
            ("RC_AbyssMorayEelKind", 1, 2), ("RC_AbyssSlabCrabKind", 1, 2),
            ("RC_AbyssSulflounderKind", 1, 2), ("RC_AbyssToxicatfishKind", 1, 2),
            ("RC_AbyssToxicMinnowKind", 1, 2), ("RC_AbyssToxicMinnowKind", 2, 3),
            ("RC_AbyssCuttlefishKind", 2, 2), ("RC_AbyssLuminousCorvinaKind", 2, 3),
            ("RC_AbyssLaserfishKind", 2, 2), ("RC_AbyssOarfishKind", 2, 1),
            ("RC_AbyssViperfishKind", 2, 3)
        };
        private List<string> seededGroups = new();
        private int nextAttempt = -1, attempts;
        public bool PopulationReady => seededGroups.Count >= Population.Length;
        public AbyssPopulation(Map map) : base(map) { }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Collections.Look(ref seededGroups, "abyssSeededFaunaGroups", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) seededGroups ??= new();
        }
        public override void FinalizeInit()
        {
            // Constructors run before map parent references are restored.
            if (!PopulationReady && AbyssUtility.AppliesTo(map)) nextAttempt = Find.TickManager.TicksGame + 1;
        }
        public override void MapComponentTick()
        {
            if (nextAttempt < 0 || Find.TickManager.TicksGame < nextAttempt) return;
            nextAttempt = -1;
            if (PopulationReady || !AbyssUtility.AppliesTo(map)) return;
            attempts++;
            try { SeedPopulation(); }
            catch (Exception exception)
            {
                Log.ErrorOnce("[Rim Calamity] Abyss fauna establishment deferred: " + exception, unchecked(0x3ABF1202 ^ map.uniqueID));
                if (attempts < 3) nextAttempt = Find.TickManager.TicksGame + 600;
            }
        }

        public int SeedPopulation()
        {
            if (!AbyssUtility.AppliesTo(map) || PopulationReady) return 0;
            var players = map.mapPawns.AllPawnsSpawned.Where(p => p.Faction == Faction.OfPlayer).ToArray();
            var portals = map.listerThings.AllThings.Where(t => t is MapPortal or PocketMapExit ||
                t.def.defName == "RC_AbyssDescentPlaceholder").Select(t => t.Position).ToArray();
            var reachable = BuildReachable(map);
            var byLayer = new[] { new List<IntVec3>(), new List<IntVec3>(), new List<IntVec3>() };
            foreach (IntVec3 cell in reachable)
                if (!cell.CloseToEdge(map, 5)) byLayer[AbyssUtility.LayerAt(map, cell)].Add(cell);
            var random = new Random(unchecked(map.uniqueID * 397 ^ 0x3ABF1203));
            int added = 0;
            foreach (var entry in Population)
            {
                string key = entry.kind + ":" + entry.layer;
                if (seededGroups.Contains(key)) continue;
                PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed(entry.kind);
                AbyssCreatureSettings settings = kind.race.GetModExtension<AbyssCreatureSettings>();
                var candidates = byLayer[entry.layer];
                Shuffle(candidates, random);
                int present = map.mapPawns.AllPawnsSpawned.Count(p => !p.Dead && p.kindDef == kind &&
                    (entry.kind == "RC_AbyssOarfishKind" || AbyssUtility.LayerAt(map, p.Position) == entry.layer));
                foreach (IntVec3 cell in candidates)
                {
                    if (present >= entry.count) break;
                    if (!SafeSpawn(map, cell, settings, players, portals)) continue;
                    Pawn animal = PawnGenerator.GeneratePawn(kind, null);
                    if (animal.Faction != null) animal.SetFaction(null);
                    GenSpawn.Spawn(animal, cell, map, Rot4.South);
                    added++; present++;
                }
                // Even an exhausted protected habitat counts as an attempted
                // establishment. Returning/reloading must never refill a hunted map.
                seededGroups.Add(key);
            }
            if (added > 0) Log.Message("[Rim Calamity] Established " + added + " neutral Abyss animals on map " + map.uniqueID + ".");
            return added;
        }

        private static HashSet<IntVec3> BuildReachable(Map map)
        {
            var visited = new HashSet<IntVec3>();
            var queue = new Queue<IntVec3>();
            foreach (int layer in new[] { 1, 2 })
            {
                IntVec3 origin = AbyssUtility.LandingCell(map, layer);
                // An old settlement may cover the exact landing tile. Begin at
                // its nearest unblocked neighbour without removing player things.
                foreach (IntVec3 c in GenRadial.RadialCellsAround(origin, 5f, true))
                    if (c.InBounds(map) && c.Standable(map) && visited.Add(c)) { queue.Enqueue(c); break; }
            }
            while (queue.Count > 0)
            {
                IntVec3 current = queue.Dequeue();
                foreach (IntVec3 dir in GenAdj.CardinalDirections)
                {
                    IntVec3 next = current + dir;
                    if (!next.InBounds(map) || visited.Contains(next) || !next.Standable(map)) continue;
                    visited.Add(next); queue.Enqueue(next);
                }
            }
            return visited;
        }

        private static bool SafeSpawn(Map map, IntVec3 cell, AbyssCreatureSettings settings, Pawn[] players, IntVec3[] portals)
        {
            if (!AbyssCreature.CanOccupy(map, cell, settings) || cell.Fogged(map) || cell.GetZone(map) != null ||
                players.Any(p => p.Position.DistanceToSquared(cell) < 22 * 22) ||
                portals.Any(p => p.DistanceToSquared(cell) < 14 * 14) ||
                cell.DistanceToSquared(AbyssUtility.LandingCell(map, 1)) < 18 * 18 ||
                cell.DistanceToSquared(AbyssUtility.LandingCell(map, 2)) < 18 * 18) return false;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(cell, 3f, true))
            {
                if (!c.InBounds(map)) continue;
                if (map.areaManager.Home[c] || c.GetFirstPawn(map) != null || c.GetZone(map) != null) return false;
                foreach (Thing thing in c.GetThingList(map))
                    if (thing.def.category == ThingCategory.Item || thing.Faction == Faction.OfPlayer) return false;
            }
            foreach (IntVec3 offset in GenAdj.AdjacentCellsAndInside)
                if (!AbyssCreature.CanOccupy(map, cell + offset, settings) || (cell + offset).GetEdifice(map) != null) return false;
            return true;
        }
        private static void Shuffle<T>(List<T> list, Random random)
        {
            for (int i = list.Count - 1; i > 0; i--)
            { int j = random.Next(i + 1); (list[i], list[j]) = (list[j], list[i]); }
        }
    }
}
