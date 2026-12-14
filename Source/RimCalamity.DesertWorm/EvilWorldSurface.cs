using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class EvilSurfaceFlora : MapComponent
    {
        private bool replacedLegacyBrambles;

        public EvilSurfaceFlora(Map map) : base(map) { }

        public override void FinalizeInit()
        {
            if (replacedLegacyBrambles || map.IsPocketMap) return;
            string grassName = map.Biome?.defName switch
            {
                WorldGenStep_EvilBiomes.CorruptionName => "RC_CorruptionSurfaceThorn",
                WorldGenStep_EvilBiomes.CrimsonName => "RC_CrimsonSurfaceBriar",
                _ => null
            };
            if (grassName == null) return;

            ThingDef brambles = DefDatabase<ThingDef>.GetNamed("Plant_Brambles");
            ThingDef grass = DefDatabase<ThingDef>.GetNamed(grassName);
            foreach (Plant oldPlant in map.listerThings.ThingsOfDef(brambles).OfType<Plant>().ToArray())
            {
                IntVec3 cell = oldPlant.Position;
                if (map.areaManager.Home[cell] || map.zoneManager.ZoneAt(cell) != null) continue;
                float growth = oldPlant.Growth;
                oldPlant.Destroy();
                var replacement = (Plant)ThingMaker.MakeThing(grass);
                replacement.Growth = growth;
                GenSpawn.Spawn(replacement, cell, map);
            }
            replacedLegacyBrambles = true;
        }

        public override void ExposeData() => Scribe_Values.Look(ref replacedLegacyBrambles, "replacedLegacyBrambles");
    }

    public sealed class GenStep_EvilSurfaceDetails : GenStep
    {
        public override int SeedPart => 821101114;

        public override void Generate(Map map, GenStepParams parms)
        {
            string biome = map.Biome?.defName;
            if (map.IsPocketMap || (biome != WorldGenStep_EvilBiomes.CrimsonName &&
                biome != WorldGenStep_EvilBiomes.CorruptionName)) return;
            bool crimson = biome == WorldGenStep_EvilBiomes.CrimsonName;
            IntVec3 start = MapGenerator.PlayerStartSpot;
            if (!start.InBounds(map) || !start.Standable(map)) start = map.Center;

            var outcrops = new List<IntVec3>();
            SpawnOutcrops(map, crimson, start, outcrops);
            SpawnFauna(map, crimson, start);
            if (!EvilCavernPortal.EnsureSurfaceEntrance(map, start) && PrepareEntranceFootprint(map, start))
                EvilCavernPortal.EnsureSurfaceEntrance(map, start);
        }

        private static void SpawnOutcrops(Map map, bool crimson, IntVec3 start, List<IntVec3> occupied)
        {
            ThingDef rock = DefDatabase<ThingDef>.GetNamed(crimson ? "RC_Crimstone" : "RC_Ebonstone");
            ThingDef ore = DefDatabase<ThingDef>.GetNamed(crimson ? "RC_MineableCrimtane" : "RC_MineableDemonite");
            int count = Rand.Range(6, 10);
            for (int i = 0; i < count; i++)
            {
                if (!CellFinder.TryFindRandomCell(map, cell =>
                    IsClearFloor(map, cell, start, 13) && AwayFrom(cell, occupied, 100), out IntVec3 center)) break;
                occupied.Add(center);
                GenSpawn.Spawn(i < 4 ? ore : rock, center, map);
                int size = Rand.Range(2, 6);
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, crimson ? 2.4f : 2.7f, false))
                {
                    if (size <= 0) break;
                    if (!IsClearFloor(map, cell, start, 13) || !Rand.Chance(.43f)) continue;
                    GenSpawn.Spawn(rock, cell, map);
                    size--;
                }
            }
        }

        private static void SpawnFauna(Map map, bool crimson, IntVec3 start)
        {
            PawnKindDef first = DefDatabase<PawnKindDef>.GetNamed(crimson ? "RC_CrimeraKind" : "RC_EaterOfSoulsKind");
            PawnKindDef second = crimson ? DefDatabase<PawnKindDef>.GetNamed("RC_BloodCrawlerKind") : first;
            var used = new List<IntVec3>();
            int count = Rand.Range(4, 7);
            for (int i = 0; i < count; i++)
            {
                if (!CellFinder.TryFindRandomCell(map, candidate =>
                    IsClearFloor(map, candidate, start, 25) && AwayFrom(candidate, used, 196), out IntVec3 cell)) break;
                Pawn pawn = PawnGenerator.GeneratePawn(i % 2 == 0 ? first : second, Faction.OfInsects);
                GenSpawn.Spawn(pawn, cell, map);
                used.Add(cell);
            }
        }

        private static bool IsClearFloor(Map map, IntVec3 cell, IntVec3 start, int clearance) =>
            cell.InBounds(map) && !cell.CloseToEdge(map, 6) && cell.Standable(map) && !cell.Roofed(map) &&
            cell.DistanceToSquared(start) >= clearance * clearance && cell.DistanceToSquared(map.Center) >= clearance * clearance &&
            IsEvilGround(cell.GetTerrain(map)) && cell.GetThingList(map).Count == 0;

        private static bool IsEvilGround(TerrainDef terrain) => terrain.defName is "RC_CorruptionSurfaceSoil" or
            "RC_CorruptionSurfaceStone" or "RC_CrimsonSurfaceSoil" or "RC_CrimsonSurfaceStone";

        private static bool AwayFrom(IntVec3 cell, List<IntVec3> otherCells, int distanceSquared)
        {
            foreach (IntVec3 other in otherCells)
                if (cell.DistanceToSquared(other) < distanceSquared) return false;
            return true;
        }

        private static bool PrepareEntranceFootprint(Map map, IntVec3 start)
        {
            // A generation-only fallback for a dense hill seed. Keep all fixtures and
            // resources intact, and clear just wild growth on a walkable approach.
            foreach (IntVec3 candidate in GenRadial.RadialCellsAround(start, 29f, true))
            {
                if (!candidate.InBounds(map) || candidate.CloseToEdge(map, 6) ||
                    candidate.DistanceToSquared(start) < 64 ||
                    !map.reachability.CanReach(start, candidate, PathEndMode.OnCell,
                        TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly))) continue;
                CellRect footprint = CellRect.CenteredOn(candidate, 5, 5);
                bool safe = true;
                foreach (IntVec3 cell in footprint)
                {
                    if (!cell.InBounds(map) || !cell.Standable(map) || cell.Roofed(map) || !IsEvilGround(cell.GetTerrain(map)) ||
                        map.zoneManager.ZoneAt(cell) != null)
                    {
                        safe = false;
                        break;
                    }
                    foreach (Thing item in cell.GetThingList(map))
                        if (item is not Plant) { safe = false; break; }
                    if (!safe) break;
                }
                if (!safe) continue;
                foreach (IntVec3 cell in footprint)
                    cell.GetPlant(map)?.Destroy();
                return true;
            }
            return false;
        }
    }
}
