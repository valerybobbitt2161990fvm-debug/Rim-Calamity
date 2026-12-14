using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class SulphurousRustyChest : Building_Crate
    {
        private bool stocked;
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            // Destruction and opening use the native crate's physical contents. Never restock.
            if (stocked) return;
            stocked = true;
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_RustyBeaconPrototype"));
            if (!innerContainer.TryAdd(item)) item.Destroy();
        }
        public override void ExposeData()
        { base.ExposeData(); Scribe_Values.Look(ref stocked, "rcRustyChestStocked"); }
    }

    public sealed class CoastalSentryCaches : MapComponent
    {
        private bool initialized;
        public bool Initialized => initialized;
        public CoastalSentryCaches(Map map) : base(map) { }
        public override void FinalizeInit()
        {
            base.FinalizeInit();
            LongEventHandler.ExecuteWhenFinished(EnsureCaches);
        }
        // One bounded pass per map, including an existing save's first load after upgrading.
        public void EnsureCaches()
        {
            if (initialized) return;
            initialized = true;
            if (!GenStep_SulphurousSeaTerrain.AppliesTo(map)) return;
            ThingDef chest = DefDatabase<ThingDef>.GetNamed("RC_SulphurousRustyChest");
            int wanted = Math.Clamp((int)Math.Round(map.Size.x * map.Size.z * 2d / 62500), 1, 3);
            var placed = map.listerThings.ThingsOfDef(chest).Select(t => t.Position).ToList();
            if (placed.Count >= wanted) return;
            var candidates = new List<IntVec3>();
            foreach (var cell in map.AllCells)
            {
                string terrain = cell.GetTerrain(map)?.defName;
                if (terrain != "RC_SulphurousSand" && terrain != "RC_SulphurousGravel") continue;
                if (cell.CloseToEdge(map, 12) || !cell.Standable(map) || cell.Roofed(map) ||
                    map.areaManager.Home[cell] || cell.GetEdifice(map) != null || cell.GetPlant(map) != null ||
                    cell.GetThingList(map).Any(t => t is Blueprint || t is Frame || t is Pawn)) continue;
                if (map.mapPawns.FreeColonistsSpawned.Any(p => p.Position.DistanceToSquared(cell) < 15 * 15)) continue;
                bool shore = false;
                foreach (var near in GenRadial.RadialCellsAround(cell, 5f, false))
                    if (near.InBounds(map) && near.GetTerrain(map)?.defName == "RC_SulphurousWaterShallow" &&
                        GenSight.LineOfSight(cell, near, map, true)) { shore = true; break; }
                if (shore) candidates.Add(cell);
            }
            Rand.PushState(Gen.HashCombineInt(map.uniqueID, 82120451));
            try
            {
                // Shuffle without perturbing the game's random stream.
                for (int i = candidates.Count - 1; i > 0; i--)
                { int j = Rand.RangeInclusive(0, i); (candidates[i], candidates[j]) = (candidates[j], candidates[i]); }
                foreach (var cell in candidates)
                {
                    if (placed.Count >= wanted) break;
                    if (placed.Any(p => p.DistanceToSquared(cell) < 18 * 18)) continue;
                    GenSpawn.Spawn(ThingMaker.MakeThing(chest), cell, map); placed.Add(cell);
                }
            }
            finally { Rand.PopState(); }
        }
        public override void ExposeData()
        { base.ExposeData(); Scribe_Values.Look(ref initialized, "rcCoastalCachesInitialized"); }
    }
}
