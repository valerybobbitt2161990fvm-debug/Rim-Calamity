using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class PendingBossReward : IExposable
    {
        public string defName;
        public int count;
        public IntVec3 cell;
        public Thing remaining;
        public bool prepared;

        public void ExposeData()
        {
            Scribe_Values.Look(ref defName, "defName");
            Scribe_Values.Look(ref count, "count", 1);
            Scribe_Values.Look(ref cell, "cell");
            Scribe_Values.Look(ref prepared, "prepared");
            Scribe_Deep.Look(ref remaining, "remaining");
        }
    }

    public sealed class BossRewardQueue : MapComponent
    {
        [ThreadStatic] private static RCBossDifficulty? scopedDifficulty;
        private List<PendingBossReward> pending = new();
        private HashSet<string> settled = new();

        public BossRewardQueue(Map map) : base(map) { }

        // 按 Boss 开战时锁定的难度结算奖励表，避免中途切换难度导致圣物漏掉或误刷
        public static void RunWithDifficulty(RCBossDifficulty difficulty, Action action)
        {
            if (action == null) return;
            RCBossDifficulty? previous = scopedDifficulty;
            scopedDifficulty = difficulty;
            try { action(); }
            finally { scopedDifficulty = previous; }
        }

        private static string Key(string tableName, int encounterId)
            => tableName + "/" + encounterId.ToString(CultureInfo.InvariantCulture);

        internal bool TryAward(BossRewardTableDef table, int encounterId, IntVec3 cell, bool placeImmediately)
        {
            string key = Key(table.defName, encounterId);
            if (settled.Contains(key)) return false;
            var batch = new List<PendingBossReward>(table.drops.Count);
            cell = RewardCell(cell);
            RCBossDifficulty difficulty = scopedDifficulty ?? RimCalamityCoreMod.Settings?.BossDifficulty ?? RCBossDifficulty.Normal;
            foreach (BossRewardEntry drop in table.drops) drop.Roll(batch, cell, difficulty);
            int first = pending.Count;
            pending.AddRange(batch);
            settled.Add(key);
            if (placeImmediately) PlacePending(first);
            return true;
        }

        public void QueueItem(string defName, int count, IntVec3 cell, bool placeImmediately = false)
        {
            pending.Add(new PendingBossReward { defName = defName, count = count, cell = RewardCell(cell) });
            if (placeImmediately) PlacePending(pending.Count - 1);
        }

        // Read-only progression query; works after the rewarded items are consumed.
        public bool HasSettledTable(string tableName)
        {
            foreach (string entry in settled)
                if (entry.StartsWith(tableName + "/", System.StringComparison.Ordinal)) return true;
            return false;
        }

        public bool HasPending(string defName) => pending.Exists(drop => drop.defName == defName);

        // Save bridges transfer the exact remaining Thing, including rolled quality and partially merged stacks.
        public void RestorePending(PendingBossReward drop) => pending.Add(drop);
        public void RestoreSettlement(string tableName, int id) => settled.Add(Key(tableName, id));

        private IntVec3 RewardCell(IntVec3 cell)
        {
            if (!cell.InBounds(map)) cell = map.Center;
            if (cell.Standable(map)) return cell;
            IntVec3 closest = cell;
            int best = int.MaxValue;
            foreach (IntVec3 candidate in map.AllCells)
            {
                int distance = candidate.DistanceToSquared(cell);
                if (distance >= best || !candidate.Standable(map)) continue;
                best = distance;
                closest = candidate;
            }
            return closest;
        }

        public override void MapComponentTick()
        {
            if (pending.Count > 0 && Find.TickManager.TicksGame % 60 == 0) PlacePending(0);
        }

        private void PlacePending(int first)
        {
            for (int i = pending.Count - 1; i >= first; i--)
            {
                PendingBossReward drop = pending[i];
                if (!drop.prepared)
                {
                    ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(drop.defName);
                    if (def == null) continue; // An optional content pack can be re-enabled later.
                    Thing item = ThingMaker.MakeThing(def);
                    item.stackCount = drop.count;
                    if (item is Building && def.Minifiable)
                    {
                        if (def.CanHaveFaction) item.SetFaction(Faction.OfPlayer);
                        item = item.MakeMinified();
                    }
                    drop.remaining = item;
                    drop.prepared = true;
                }
                Thing left = drop.remaining;
                if (left == null || left.Destroyed || left.Spawned ||
                    GenPlace.TryPlaceThing(left, drop.cell.InBounds(map) ? drop.cell : map.Center, map, ThingPlaceMode.Near))
                    pending.RemoveAt(i);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref pending, "rcBossPendingRewards", LookMode.Deep);
            Scribe_Collections.Look(ref settled, "rcBossRewardSettlements", LookMode.Value);
            if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
            pending ??= new();
            settled ??= new();
            pending.RemoveAll(drop => drop == null);
        }
    }
}
