using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class DungeonLoot : MapComponent
    {
        private int goldRewardsGiven;
        private ThingDef firstGoldReward;
        // Record remaining grants, independently of the current location of a key.
        // A key carried back to the colony must not respawn on load or reconnect.
        private int goldKeysToPlace = -1;
        private List<ThingDef> pendingBiomeKeys;
        private bool retryPlacement;

        public DungeonLoot(Map map) : base(map) { }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref goldRewardsGiven, "rcDungeonGoldRewardsGiven");
            Scribe_Defs.Look(ref firstGoldReward, "rcDungeonFirstGoldReward");
            Scribe_Values.Look(ref goldKeysToPlace, "rcDungeonRemainingGoldKeys", -1);
            Scribe_Collections.Look(ref pendingBiomeKeys, "rcDungeonRemainingBiomeKeys", LookMode.Def);
        }

        internal bool TryGiveGoldReward(List<ThingDef> rewards, ThingOwner container)
        {
            if (rewards.Count < 2) return false;
            ThingDef reward = goldRewardsGiven switch
            {
                0 => Rand.Bool ? rewards[0] : rewards[1],
                1 => firstGoldReward == rewards[0] ? rewards[1] : rewards[0],
                _ => rewards.RandomElement()
            };
            var item = ThingMaker.MakeThing(reward, reward.MadeFromStuff ? GenStuff.DefaultStuffFor(reward) : null);
            item.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Outsider);
            if (!container.TryAdd(item))
            {
                item.Destroy();
                return false;
            }
            if (goldRewardsGiven++ == 0) firstGoldReward = reward;
            return true;
        }

        // Called after legacy chest fixtures are restored, and on the Plantera kill.
        internal void SupplyKeys()
        {
            if (map.Parent is not DungeonSite) return;
            ThingDef goldKey = DefDatabase<ThingDef>.GetNamed("RC_DungeonGoldKey");
            bool special = JungleProgression.PlanteraDefeated;
            if (goldKeysToPlace == 0 && (!special || pendingBiomeKeys is { Count: 0 })) return;
            if (goldKeysToPlace < 0 || (special && pendingBiomeKeys == null))
            {
                var chests = map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial)
                    .OfType<DungeonBiomeChest>().Where(c => !c.Unlocked && !c.Props.retired).ToList();
                if (goldKeysToPlace < 0)
                    goldKeysToPlace = System.Math.Max(0, chests.Count(c => c.Props.key == goldKey) - Existing(goldKey));
                if (special && pendingBiomeKeys == null)
                    pendingBiomeKeys = chests.Where(c => c.Props.requiresPlantera && c.Props.key != null)
                        .Select(c => c.Props.key).GroupBy(k => k)
                        .SelectMany(g => g.Skip(Existing(g.Key))).ToList();
            }
            if (goldKeysToPlace == 0 && (!special || pendingBiomeKeys.Count == 0)) { retryPlacement = false; return; }

            // Each accessible vaulted room is eligible. Ignore the fog flag: the
            // location is meant to be discovered as the player opens up the dungeon.
            IntVec3 gallery = map.Size.x == 150 ? new IntVec3(75,0,124) : new IntVec3(99,0,167);
            var cells = map.AllCells.Where(c => c.GetRoof(map) == RoofDefOf.RoofRockThick
                && c.GetTerrain(map).defName.StartsWith("RC_Dungeon", System.StringComparison.Ordinal)
                && c.GetThingList(map).Count == 0 && c.Standable(map)
                && !map.areaManager.Home[c] && c.GetZone(map) == null).ToList();
            cells.Shuffle();
            // One physical item per cell. Prefer spreading drops across different rooms.
            var chosen = new List<IntVec3>();
            foreach (int minDistance in new[] { 13, 0 })
            {
                foreach (IntVec3 cell in cells)
                {
                    if (goldKeysToPlace == 0 && (!special || pendingBiomeKeys.Count == 0)) break;
                    if (cell.GetThingList(map).Count != 0 || chosen.Any(other => other.InHorDistOf(cell,minDistance))
                        || !map.reachability.CanReach(gallery, cell, PathEndMode.OnCell, TraverseMode.PassDoors)) continue;
                    ThingDef next = goldKeysToPlace > 0 ? goldKey : pendingBiomeKeys[pendingBiomeKeys.Count - 1];
                    GenSpawn.Spawn(next, cell, map);
                    chosen.Add(cell);
                    if (goldKeysToPlace > 0) goldKeysToPlace--;
                    else pendingBiomeKeys.RemoveAt(pendingBiomeKeys.Count - 1);
                }
            }
            retryPlacement = goldKeysToPlace > 0 || special && pendingBiomeKeys.Count > 0;
        }

        private int Existing(ThingDef key)
        {
            int loose = map.listerThings.ThingsOfDef(key).Sum(t => t.stackCount);
            return loose + map.mapPawns.AllPawnsSpawned.Sum(p =>
                (p.inventory?.innerContainer.TotalStackCountOfDef(key) ?? 0) +
                (p.carryTracker?.CarriedThing?.def == key ? p.carryTracker.CarriedThing.stackCount : 0));
        }

        public override void MapComponentTick()
        {
            if (retryPlacement && map.IsHashIntervalTick(2500)) SupplyKeys();
        }
    }
}
