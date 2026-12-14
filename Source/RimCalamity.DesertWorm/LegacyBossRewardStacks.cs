using System.Collections.Generic;
using Verse;

namespace RimCalamity
{
    // Old maps can hold partially merged Things; transfer them intact after loading.
    public abstract class LegacyBossRewardStacks : MapComponent
    {
        private List<Thing> pending;
        private List<IntVec3> cells;
        private List<int> settled;
        private readonly string itemsKey, cellsKey, idsKey, tableName;

        protected LegacyBossRewardStacks(Map map, string itemsKey, string cellsKey,
            string idsKey = null, string tableName = null) : base(map)
        {
            this.itemsKey = itemsKey;
            this.cellsKey = cellsKey;
            this.idsKey = idsKey;
            this.tableName = tableName;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving && pending == null && settled == null) return;
            Scribe_Collections.Look(ref pending, itemsKey, LookMode.Deep);
            Scribe_Collections.Look(ref cells, cellsKey, LookMode.Value);
            if (idsKey != null) Scribe_Collections.Look(ref settled, idsKey, LookMode.Value);
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (pending == null && settled == null) return;
            var queue = map.GetComponent<BossRewardQueue>();
            if (settled != null)
                foreach (int id in settled) queue.RestoreSettlement(tableName, id);
            for (int i = 0; i < (pending?.Count ?? 0); i++)
            {
                Thing left = pending[i];
                if (left == null || left.Spawned || left.Destroyed) continue;
                queue.RestorePending(new PendingBossReward {
                    remaining = left, prepared = true, defName = left.def.defName,
                    cell = cells != null && i < cells.Count ? cells[i] : map.Center
                });
            }
            settled = null;
            pending = null;
            cells = null;
        }
    }
}
