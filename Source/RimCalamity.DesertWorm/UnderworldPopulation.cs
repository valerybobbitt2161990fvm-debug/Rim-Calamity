using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class UnderworldPopulationDef : Def
    {
        public int maxMainMonsters = 20, initialMainCount = 16, replenishMainCount = 5;
        public int maxCragMonsters = 6, initialCragCount = 5, replenishCragCount = 2;
        public int replenishIntervalTicks = 24000, retryTicks = 1800;
        public float minimumPawnDistance = 22f;
        public int cragMaxX = 84;
        public List<PawnKindDef> mainKinds;
        public List<PawnKindDef> cragKinds;
    }

    // 地狱肉前全敌对生态刷新：主地狱区与左侧硫火之崖分区维护上限，仅在有活着的殖民者进入地狱时补怪
    public sealed class UnderworldPopulation : MapComponent
    {
        private int nextSpawnTick = -1, mainCursor, cragCursor;
        private bool initialized;

        public UnderworldPopulation(Map map) : base(map) { }

        public static UnderworldPopulationDef Settings =>
            DefDatabase<UnderworldPopulationDef>.GetNamedSilentFail("RC_UnderworldPopulation");

        public static bool IsUnderworld(Map map) =>
            map != null && (map.Parent is UnderworldSite || map.Biome?.defName == "RC_UnderworldBiome");

        public static bool IsLavaCell(Map map, IntVec3 c)
        {
            if (map == null || !c.InBounds(map)) return true;
            string name = c.GetTerrain(map)?.defName;
            return name == "RC_UnderworldLava" || name == "RC_BrimstoneLava";
        }

        public static bool IsDrySpawnCell(Map map, IntVec3 c) =>
            c.InBounds(map) && !c.CloseToEdge(map, 4) && c.Standable(map) && !IsLavaCell(map, c) &&
            c.GetEdifice(map) == null && c.GetZone(map) == null &&
            c.GetThingList(map).All(t => t is not Pawn && t is not Building && t.def.category != ThingCategory.Item);

        public static bool IsAirSpawnCell(Map map, IntVec3 c) =>
            c.InBounds(map) && !c.CloseToEdge(map, 5) && !c.Filled(map) && c.GetEdifice(map) == null;

        private static bool AwayFromPlayers(Map map, IntVec3 c, float minDist)
        {
            float minSq = minDist * minDist;
            foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                if (!p.Dead && (p.Position - c).LengthHorizontalSquared < minSq) return false;
            return true;
        }

        public override void MapComponentTick()
        {
            if (!map.IsHashIntervalTick(250) || !IsUnderworld(map)) return;
            // 血肉墙在场期间暂停地狱与硫火之崖刷怪，战后自动恢复
            if (WallOfFleshMouth.IsActiveOn(map))
            {
                nextSpawnTick = Math.Max(nextSpawnTick, Find.TickManager.TicksGame + 600);
                return;
            }
            UnderworldPopulationDef cfg = Settings;
            if (cfg == null) return;
            if (!map.mapPawns.FreeColonistsSpawned.Any(p => !p.Dead && !p.Downed)) return;
            int now = Find.TickManager.TicksGame;
            if (nextSpawnTick >= 0 && now < nextSpawnTick) return;
            int added = Populate(cfg);
            bool full = CountZone(true, cfg.cragMaxX) >= cfg.maxCragMonsters &&
                        CountZone(false, cfg.cragMaxX) >= cfg.maxMainMonsters;
            nextSpawnTick = now + (added > 0 || full ? cfg.replenishIntervalTicks : cfg.retryTicks);
        }

        private int CountZone(bool crag, int cragMaxX) =>
            map.mapPawns.AllPawnsSpawned.Count(p =>
                p is UnderworldMonster m && !m.Dead && (crag ? m.Home.x < cragMaxX : m.Home.x >= cragMaxX));

        private int Populate(UnderworldPopulationDef cfg)
        {
            int added = 0;
            added += PopulateZone(cfg, false, cfg.mainKinds, cfg.maxMainMonsters,
                initialized ? cfg.replenishMainCount : cfg.initialMainCount, ref mainCursor);
            added += PopulateZone(cfg, true, cfg.cragKinds, cfg.maxCragMonsters,
                initialized ? cfg.replenishCragCount : cfg.initialCragCount, ref cragCursor);
            if (added > 0) initialized = true;
            return added;
        }

        private int PopulateZone(UnderworldPopulationDef cfg, bool crag, List<PawnKindDef> pool, int cap, int batch, ref int cursor)
        {
            if (pool == null || pool.Count == 0) return 0;
            int wanted = Math.Min(batch, cap - CountZone(crag, cfg.cragMaxX));
            if (wanted <= 0) return 0;
            int minX = crag ? 6 : cfg.cragMaxX;
            int maxX = crag ? Math.Min(cfg.cragMaxX - 1, map.Size.x - 6) : map.Size.x - 6;
            if (maxX <= minX) return 0;

            int placed = 0;
            int attempts = wanted * 45;
            for (int i = 0; i < attempts && placed < wanted; i++)
            {
                PawnKindDef kind = pool[cursor % pool.Count];
                UnderworldMonsterProperties props = kind?.race?.GetModExtension<UnderworldMonsterProperties>();
                bool needDry = props == null || props.role is "Imp" or "LavaSlime" or "DespairStone";
                var cell = new IntVec3(Rand.RangeInclusive(minX, maxX), 0, Rand.RangeInclusive(6, map.Size.z - 6));
                if (needDry ? !IsDrySpawnCell(map, cell) : !IsAirSpawnCell(map, cell)) continue;
                if (!AwayFromPlayers(map, cell, cfg.minimumPawnDistance)) continue;
                if (map.mapPawns.AllPawnsSpawned.Any(p => p is UnderworldMonster && p.Position.InHorDistOf(cell, 5f))) continue;

                Pawn pawn = PawnGenerator.GeneratePawn(kind, Faction.OfAncientsHostile);
                GenSpawn.Spawn(pawn, cell, map, Rot4.South);
                cursor++;
                placed++;
            }
            return placed;
        }

        // 血肉墙降临时清场：移除地狱及硫火之崖所有野生怪物、史莱姆及其滞空弹幕，并暂缓补刷
        internal static void ClearHostilesForWallOfFlesh(Map map)
        {
            if (!IsUnderworld(map)) return;
            SlimePopulationDef slimeCfg = SlimePopulation.Settings;
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned.ToArray())
            {
                if (p == null || p.Destroyed || p.Faction == Faction.OfPlayer) continue;
                if (p is WallOfFleshMouth or WallOfFleshEye or WallOfFleshMinion) continue;
                bool isUnderworldMob = p is UnderworldMonster ||
                    (slimeCfg != null && SlimePopulation.IsConfiguredKind(slimeCfg, p.kindDef));
                if (isUnderworldMob) p.Destroy(DestroyMode.Vanish);
            }
            foreach (Thing t in map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile).ToArray())
            {
                if (t is UnderworldBurningSphere or UnderworldDemonScythe or UnderworldBrimstoneDart && !t.Destroyed)
                    t.Destroy(DestroyMode.Vanish);
            }
            UnderworldPopulation pop = map.GetComponent<UnderworldPopulation>();
            if (pop != null)
            {
                pop.initialized = true;
                pop.nextSpawnTick = Find.TickManager.TicksGame + 600;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nextSpawnTick, "rcUwPopNextSpawn", -1);
            Scribe_Values.Look(ref mainCursor, "rcUwPopMainCursor");
            Scribe_Values.Look(ref cragCursor, "rcUwPopCragCursor");
            Scribe_Values.Look(ref initialized, "rcUwPopInit");
        }
    }
}
