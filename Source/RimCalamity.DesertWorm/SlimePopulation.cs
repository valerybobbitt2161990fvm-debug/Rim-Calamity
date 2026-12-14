using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // One weighted spawn entry. onlyBiomes limits the kind to those biomes,
    // boostBiomes raises its weight on the matching terrain.
    public sealed class SlimeKindEntry
    {
        public PawnKindDef kind;
        public float weight = 1f;
        public List<string> onlyBiomes;
        public List<string> boostBiomes;
        public float boostMultiplier = 1f;
        public float rainMultiplier = 1f;
        /// <summary>Plain surface slimes stay out of pocket caverns.</summary>
        public bool surfaceOnly;
    }

    public sealed class SlimePopulationDef : Def
    {
        public PawnKindDef slimeKind;
        public List<SlimeKindEntry> kinds;
        public int maximumSlimes = 18;
        public int initialCount = 12;
        public int replenishCount = 6;
        public int packMin = 2, packMax = 4;
        public float packRadius = 4f;
        public int initialDelayTicks = 600;
        public int replenishIntervalTicks = 30000;
        public int retryTicks = 1800;
        public float minimumPawnDistance = 30f;
        public float minimumHomeDistance = 12f;
        /// <summary>Allow every non-RC biome on colony maps. The biomes list is only used when this is false.</summary>
        public bool anyBiome;
        public List<string> biomes;
        /// <summary>Also seed the explicitly listed RC pocket biomes.</summary>
        public bool allowPocketMaps;
    }

    // Surface slimes are a capped local population independent of wildlife density,
    // so gel supply no longer depends on random animal spawn rolls.
    public sealed class SlimePopulation : MapComponent
    {
        private int nextSpawnTick = -1;
        private bool initialized;
        public SlimePopulation(Map map) : base(map) { }
        public static SlimePopulationDef Settings => DefDatabase<SlimePopulationDef>.GetNamed("RC_SlimeSurfacePopulation");

        public static bool EligibleMap(Map map)
        {
            SlimePopulationDef cfg = Settings;
            if (map == null || cfg == null || map.Size.x < 40 || map.Size.z < 40 ||
                map.Biome == null || map.Parent == null)
                return false;
            // Space stations are player homes too, but are not slime country.
            if (map.Tile.Valid && map.Tile.LayerDef.isSpace) return false;
            string biome = map.Biome.defName;
            bool listed = cfg.biomes != null && cfg.biomes.Contains(biome);
            if (map.IsPlayerHome)
            {
                // Explicit biome entries cover colonies on RC corruption and crimson soil.
                if (listed) return HasEligibleKind(map);
                if (biome.StartsWith("RC_", StringComparison.Ordinal)) return false;
                return cfg.anyBiome && HasEligibleKind(map);
            }
            // Only explicitly configured RC pocket biomes, so ordinary quest maps stay empty.
            return cfg.allowPocketMaps && listed && biome.StartsWith("RC_", StringComparison.Ordinal) &&
                HasEligibleKind(map);
        }

        private static bool HasEligibleKind(Map map)
        {
            SlimePopulationDef cfg = Settings;
            if (cfg == null) return false;
            if (cfg.kinds == null || cfg.kinds.Count == 0) return cfg.slimeKind != null;
            string biome = map.Biome?.defName;
            foreach (SlimeKindEntry entry in cfg.kinds)
                if (WeightFor(entry, map, biome) > 0f) return true;
            return false;
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (nextSpawnTick < 0 && EligibleMap(map)) nextSpawnTick = Find.TickManager.TicksGame + Settings.initialDelayTicks;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nextSpawnTick, "rcSlimeNextSpawn", -1);
            Scribe_Values.Look(ref initialized, "rcSlimeSeeded");
        }

        public override void MapComponentTick()
        {
            if (nextSpawnTick < 0 || Find.TickManager.TicksGame < nextSpawnTick) return;
            if (!EligibleMap(map)) { nextSpawnTick = -1; return; }
            if (UnderworldPopulation.IsUnderworld(map) && WallOfFleshMouth.IsActiveOn(map))
            {
                nextSpawnTick = Find.TickManager.TicksGame + 600;
                return;
            }
            SlimePopulationDef cfg = Settings;
            if (cfg == null || (cfg.slimeKind == null && (cfg.kinds == null || cfg.kinds.Count == 0)))
            { nextSpawnTick = -1; return; }
            nextSpawnTick = Find.TickManager.TicksGame + cfg.retryTicks;
            if (map.mapPawns.FreeColonistsSpawned.Count == 0) return;
            int added = TrySpawnPack(map, !initialized);
            if (added > 0) initialized = true;
            if (added > 0 || Count(map, cfg) >= cfg.maximumSlimes)
                nextSpawnTick = Find.TickManager.TicksGame + cfg.replenishIntervalTicks;
        }

        public static int Count(Map map, SlimePopulationDef cfg)
        {
            if (map == null || cfg == null) return 0;
            int count = 0;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (!pawn.Dead && IsConfiguredKind(cfg, pawn.kindDef)) count++;
            return count;
        }

        internal static bool IsConfiguredKind(SlimePopulationDef cfg, PawnKindDef kind)
        {
            if (kind == null) return false;
            if (kind == cfg.slimeKind) return true;
            if (cfg.kinds == null) return false;
            foreach (SlimeKindEntry entry in cfg.kinds)
                if (entry != null && entry.kind == kind) return true;
            return false;
        }

        public static int TrySpawnPack(Map map, bool initial = false)
        {
            if (!EligibleMap(map)) return 0;
            SlimePopulationDef cfg = Settings;
            if (cfg == null) return 0;
            int wanted = Math.Min(initial ? cfg.initialCount : cfg.replenishCount, cfg.maximumSlimes - Count(map, cfg));
            if (wanted <= 0) return 0;
            var sites = new List<IntVec3>();
            for (int i = 0; i < 500; i++)
            {
                IntVec3 candidate = new IntVec3(Rand.Range(5, map.Size.x - 5), 0, Rand.Range(5, map.Size.z - 5));
                if (SafeSpawn(map, candidate, cfg)) sites.Add(candidate);
            }
            if (sites.Count == 0) return 0;
            int placed = 0;
            while (placed < wanted && sites.Count > 0)
            {
                IntVec3 anchor = sites.Pop();
                if (!SafeSpawn(map, anchor, cfg)) continue;
                int pack = Math.Min(wanted - placed, Rand.Range(cfg.packMin, cfg.packMax + 1));
                if (pack <= 0) break;
                var cells = new List<IntVec3> { anchor };
                foreach (IntVec3 c in GenRadial.RadialCellsAround(anchor, cfg.packRadius, false).InRandomOrder())
                {
                    if (cells.Count >= pack) break;
                    if (SpawnCellFree(map, c) && (c - anchor).LengthHorizontalSquared >= 1) cells.Add(c);
                }
                foreach (IntVec3 c in cells)
                {
                    PawnKindDef kind = PickKind(map);
                    if (kind == null) return placed;
                    Pawn pawn = PawnGenerator.GeneratePawn(kind, null);
                    GenSpawn.Spawn(pawn, c, map, Rot4.South);
                    placed++;
                    if (placed >= wanted) break;
                }
            }
            return placed;
        }

        private static PawnKindDef PickKind(Map map)
        {
            SlimePopulationDef cfg = Settings;
            if (cfg == null) return null;
            if (cfg.kinds == null || cfg.kinds.Count == 0) return cfg.slimeKind;
            string biome = map.Biome?.defName;
            PawnKindDef chosen = null;
            float total = 0f;
            foreach (SlimeKindEntry entry in cfg.kinds)
            {
                float weight = WeightFor(entry, map, biome);
                if (weight <= 0f) continue;
                total += weight;
                if (Rand.Value * total < weight) chosen = entry.kind;
            }
            return chosen;
        }

        private static float WeightFor(SlimeKindEntry entry, Map map, string biome)
        {
            if (entry?.kind == null) return 0f;
            if (entry.surfaceOnly && !map.IsPlayerHome) return 0f;
            if (entry.onlyBiomes != null && entry.onlyBiomes.Count > 0 &&
                (biome == null || !entry.onlyBiomes.Contains(biome))) return 0f;
            float weight = entry.weight;
            if (weight <= 0f) return 0f;
            if (entry.boostBiomes != null && biome != null && entry.boostBiomes.Contains(biome))
                weight *= Math.Max(1f, entry.boostMultiplier);
            if (entry.rainMultiplier > 1f && map.weatherManager != null && map.weatherManager.RainRate > .1f)
                weight *= entry.rainMultiplier;
            return weight;
        }

        private static bool SpawnCellFree(Map map, IntVec3 c) =>
            c.InBounds(map) && !c.CloseToEdge(map, 4) && c.Standable(map) && !c.Fogged(map) && !c.Roofed(map) &&
            !c.GetTerrain(map).IsWater && c.GetEdifice(map) == null && c.GetFirstPawn(map) == null &&
            c.GetZone(map) == null && !map.areaManager.Home[c];

        private static bool SafeSpawn(Map map, IntVec3 c, SlimePopulationDef cfg)
        {
            if (!SpawnCellFree(map, c)) return false;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (pawn.Faction == Faction.OfPlayer && pawn.Position.DistanceToSquared(c) < cfg.minimumPawnDistance * cfg.minimumPawnDistance) return false;
            foreach (IntVec3 near in GenRadial.RadialCellsAround(c, cfg.minimumHomeDistance, true))
                if (near.InBounds(map) && map.areaManager.Home[near]) return false;
            return true;
        }
    }

    [StaticConstructorOnStartup]
    internal static class SlimeButcheryFix
    {
        static SlimeButcheryFix()
        {
            // ButcherCorpseFlesh's fixed filter runs disallowDoesntProduceMeat, which removes
            // every corpse whose race has no meat - including the gel-only slimes. Re-allow only
            // corpses of slime races that actually yield gel.
            RecipeDef recipe = DefDatabase<RecipeDef>.GetNamedSilentFail("ButcherCorpseFlesh");
            if (recipe?.fixedIngredientFilter == null) return;
            foreach (ThingDef race in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (race.race?.body?.defName != "RC_SlimeBody" || race.butcherProducts == null) continue;
                bool yieldsGel = false;
                foreach (ThingDefCountClass product in race.butcherProducts)
                    if (product.thingDef?.defName == "RC_Gel") { yieldsGel = true; break; }
                if (!yieldsGel) continue;
                ThingDef corpse = DefDatabase<ThingDef>.GetNamedSilentFail("Corpse_" + race.defName);
                if (corpse != null) recipe.fixedIngredientFilter.SetAllow(corpse, true);
            }
        }
    }
}
