using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // First establishment only. Persisting the per-kind ledger prevents save/load from refilling hunted fauna.
    public sealed class SulphurousSeaPopulation : MapComponent
    {
        private List<string> seededKinds = new();
        private int nextAttempt = -1;
        private int attempts;
        public static readonly (string kind, int count)[] Population = {
            ("RC_AquaticUrchinKind", 5), ("RC_GnasherKind", 3),
            ("RC_ToxicatfishKind", 6), ("RC_TrasherKind", 2)
        };
        public bool PopulationReady => seededKinds.Count >= Population.Length;
        public SulphurousSeaPopulation(Map map) : base(map) { }
        public static bool EligibleMap(Map map) => map != null && !map.IsPocketMap && map.Biome?.defName == "RC_SulphurousSea";

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref seededKinds, "sulphurousSeaSeededKinds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) seededKinds ??= new();
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (!PopulationReady && EligibleMap(map)) nextAttempt = Find.TickManager.TicksGame + 1;
        }

        public override void MapComponentTick()
        {
            if (nextAttempt < 0 || Find.TickManager.TicksGame < nextAttempt) return;
            nextAttempt = -1;
            if (PopulationReady || !EligibleMap(map)) return;
            attempts++;
            try { SeedPopulation(); }
            catch (Exception exception)
            {
                Log.ErrorOnce("[RimCalamity] Sulphurous fauna population deferred: " + exception, unchecked(0x53FA9200 ^ map.uniqueID));
                if (attempts < 3) nextAttempt = Find.TickManager.TicksGame + 600;
            }
        }

        public int SeedPopulation()
        {
            if (!EligibleMap(map)) return 0;
            var exits = map.listerThings.AllThings.Where(t => t.def.defName == "RC_SulphurousSeaPylonExit").Select(t => t.Position).ToArray();
            var players = map.mapPawns.AllPawnsSpawned.Where(p => p.Faction == Faction.OfPlayer).ToArray();
            int added = 0;
            var random = new Random(unchecked(map.uniqueID * 397 ^ 0x53FA9201));
            foreach (var entry in Population)
            {
                if (seededKinds.Contains(entry.kind)) continue;
                PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed(entry.kind);
                SulphurousSeaCreatureSettings settings = kind.race.GetModExtension<SulphurousSeaCreatureSettings>();
                var habitat = new List<IntVec3>();
                foreach (IntVec3 cell in map.AllCells)
                    if (!cell.CloseToEdge(map, 4) && SulphurousSeaCreature.CanOccupy(map, cell, settings)) habitat.Add(cell);
                // A 200x200 generated coast has about 14k water cells; shore-dwelling gnashers have less habitat.
                double referenceArea = settings.amphibious && !settings.allowDeepWater ? 7500.0 : 14000.0;
                int wanted = habitat.Count == 0 ? 0 : Math.Max(1, (int)Math.Round(entry.count *
                    Math.Min(2.0, habitat.Count / referenceArea) * settings.populationWeight));
                int present = map.mapPawns.AllPawnsSpawned.Count(p => !p.Dead && p.kindDef == kind);
                for (int i = habitat.Count - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (habitat[i], habitat[j]) = (habitat[j], habitat[i]);
                }
                foreach (IntVec3 cell in habitat)
                {
                    if (present >= wanted) break;
                    if (!SafeSpawn(cell, settings, players, exits)) continue;
                    Pawn pawn = PawnGenerator.GeneratePawn(kind, null);
                    if (pawn.Faction != null) pawn.SetFaction(null);
                    GenSpawn.Spawn(pawn, cell, map, Rot4.South);
                    present++;
                    added++;
                }
                // Even an exhausted/absent habitat is a completed first establishment, not an infinite refill queue.
                seededKinds.Add(entry.kind);
            }
            if (added > 0) Log.Message("[RimCalamity] Established " + added + " neutral sulphurous fauna on map " + map.uniqueID + ".");
            return added;
        }

        private bool SafeSpawn(IntVec3 cell, SulphurousSeaCreatureSettings settings, Pawn[] players, IntVec3[] exits)
        {
            if (!SulphurousSeaCreature.CanOccupy(map, cell, settings) || cell.Fogged(map) || cell.GetZone(map) != null ||
                players.Any(p => p.Position.DistanceToSquared(cell) < 24 * 24) ||
                exits.Any(p => p.DistanceToSquared(cell) < 18 * 18)) return false;
            foreach (IntVec3 near in GenRadial.RadialCellsAround(cell, 5f, true))
            {
                if (!near.InBounds(map)) continue;
                if (map.areaManager.Home[near]) return false;
                if (near.GetFirstPawn(map) != null) return false;
                Building edifice = near.GetEdifice(map);
                if (edifice != null && edifice.Faction == Faction.OfPlayer) return false;
            }
            // Center plus neighbours keep newly generated animals out of tight rock crevices.
            foreach (IntVec3 offset in GenAdj.CardinalDirections)
                if (!SulphurousSeaCreature.CanOccupy(map, cell + offset, settings)) return false;
            return true;
        }
    }
}
