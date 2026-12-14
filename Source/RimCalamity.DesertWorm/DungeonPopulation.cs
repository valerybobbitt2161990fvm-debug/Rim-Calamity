using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class DungeonPopulationDef : Def
    {
        public int maximumMonsters = 24, initialCount = 24, replenishCount = 6;
        public int replenishIntervalTicks = 60000, retryTicks = 2500;
        public float minimumPawnDistance = 18f, minimumHomeDistance = 8f;
        public List<PawnKindDef> kinds;
    }
    public sealed class DungeonPopulation : MapComponent
    {
        private int nextSpawnTick = -1, kindCursor;
        private bool initialized;
        public DungeonPopulation(Map map) : base(map) { }
        public static DungeonPopulationDef Settings => DefDatabase<DungeonPopulationDef>.GetNamed("RC_DungeonPopulation");
        public static int Count(Map map) => map.mapPawns.AllPawnsSpawned.Count(p => p is DungeonMonster && !p.Dead);
        public static bool IsInterior(Map map, IntVec3 c) => map != null && c.InBounds(map) && c.Standable(map) &&
            c.z > (map.Size.x == 150 ? 65 : 87) && c.GetRoof(map) == RoofDefOf.RoofRockThick &&
            c.GetTerrain(map).defName.StartsWith("RC_Dungeon", StringComparison.Ordinal);
        public static bool SafeSpawn(Map map, IntVec3 c)
        {
            if (!IsInterior(map,c) || c.GetZone(map) != null || map.areaManager.Home[c] ||
                c.GetThingList(map).Any(t => t is Pawn || t is Building || t.def.category == ThingCategory.Item)) return false;
            if (map.mapPawns.AllPawnsSpawned.Any(p => p.Faction?.IsPlayer == true && p.Position.InHorDistOf(c,Settings.minimumPawnDistance))) return false;
            return !GenRadial.RadialCellsAround(c,Settings.minimumHomeDistance,true).Any(n => n.InBounds(map) && map.areaManager.Home[n]);
        }
        public override void MapComponentTick()
        {
            if (!map.IsHashIntervalTick(250) || !DungeonCurse.CanSpawnDungeonEnemies(map)) return;
            if (!map.mapPawns.FreeColonistsSpawned.Any(p => !p.Dead && !p.Downed)) return;
            int now = Find.TickManager.TicksGame;
            if (nextSpawnTick >= 0 && now < nextSpawnTick) return;
            int added = Populate();
            nextSpawnTick = now + (added > 0 || Count(map) >= Settings.maximumMonsters ? Settings.replenishIntervalTicks : Settings.retryTicks);
        }
        public int Populate()
        {
            if (!DungeonCurse.CanSpawnDungeonEnemies(map) || !map.mapPawns.FreeColonistsSpawned.Any(p => !p.Downed && !p.Dead)) return 0;
            var cfg = Settings;
            int wanted = Math.Min(initialized ? cfg.replenishCount : cfg.initialCount, cfg.maximumMonsters - Count(map));
            if (wanted <= 0 || cfg.kinds == null || cfg.kinds.Count == 0) return 0;
            var cells = map.AllCells.Where(c => SafeSpawn(map,c)).ToList(); cells.Shuffle();
            int added = 0;
            foreach (IntVec3 c in cells)
            {
                if (added >= wanted) break;
                if (!SafeSpawn(map,c) || map.mapPawns.AllPawnsSpawned.Any(p => p is DungeonMonster && p.Position.InHorDistOf(c,3f))) continue;
                var pawn = PawnGenerator.GeneratePawn(cfg.kinds[kindCursor % cfg.kinds.Count], Faction.OfAncientsHostile);
                GenSpawn.Spawn(pawn,c,map,Rot4.South); kindCursor++; added++;
            }
            if (added > 0) initialized = true;
            return added;
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref nextSpawnTick,"rcDungeonMonstersNextSpawn",-1);
            Scribe_Values.Look(ref kindCursor,"rcDungeonMonstersKindCursor"); Scribe_Values.Look(ref initialized,"rcDungeonMonstersInitialized");
        }
    }
}
