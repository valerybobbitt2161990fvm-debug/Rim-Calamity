using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    internal static class EvilBossDrawing
    {
        private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        internal static void Sprite(Vector3 point, string path, float size, float angle)
        {
            if (!materials.TryGetValue(path, out Material material)) materials[path] = material = MaterialPool.MatFrom(path, ShaderDatabase.Cutout);
            point.y += .02f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, Quaternion.Euler(0, angle, 0), new Vector3(size, 1, size)), material, 0, null, 0);
        }
    }

    public sealed class EvilBossDrop : IExposable
    {
        public IntVec3 Cell;
        public bool Crimson; // Used by saved ore drops queued before separate reward items were added.
        public string DefName;
        public int Count = 20;
        public Thing Item;
        public bool Initialized;

        internal bool RemovedSealWeapon => DefName is "RC_OrbMusket" or "RC_TheUndertaker" or "RC_RottedFork";
        public void ExposeData()
        {
            Scribe_Values.Look(ref Cell, "cell"); Scribe_Values.Look(ref Crimson, "crimson");
            Scribe_Values.Look(ref DefName, "defName"); Scribe_Values.Look(ref Count, "count", 20);
            Scribe_Values.Look(ref Initialized, "initialized");
            if (!RemovedSealWeapon) Scribe_Deep.Look(ref Item, "remainingItem");
        }
    }
    public sealed class EvilBossRewards : MapComponent
    {
        private List<int> settled = new List<int>();
        private List<EvilBossDrop> pending = new List<EvilBossDrop>();
        public EvilBossRewards(Map map) : base(map) { }

        // Old saves used one ID list for several bosses. Honor those IDs on their historical
        // entry points; new victories use the table-specific keys in BossRewardQueue.
        private bool Award(BossRewardTableDef table, int id, IntVec3 cell)
            => !settled.Contains(id) && table.TryAward(map, id, cell);

        public void Queue(int id, IntVec3 cell, bool crimson)
            => Award(crimson ? BossRewardTableDefOf.RC_Reward_BrainOfCthulhu :
                BossRewardTableDefOf.RC_Reward_EaterOfWorlds, id, cell);

        internal void QueueCrabulon(int id, IntVec3 cell)
            => Award(BossRewardTableDefOf.RC_Reward_Crabulon, id, cell);

        internal void QueueHiveMind(int id, IntVec3 cell)
        {
            if (Award(BossRewardTableDefOf.RC_Reward_HiveMind, id, cell))
                SkyAerialiteProgression.NotifyEvilBossDefeated();
        }

        internal void QueuePerforatorHive(int id, IntVec3 cell)
        {
            if (Award(BossRewardTableDefOf.RC_Reward_Perforators, id, cell))
                SkyAerialiteProgression.NotifyEvilBossDefeated();
        }

        internal void QueueQueenBee(int id, IntVec3 cell)
            => Award(BossRewardTableDefOf.RC_Reward_QueenBee, id, cell);

        internal void QueueSkeletron(IntVec3 cell, bool includeMementos, int id = -1)
            => (includeMementos ? BossRewardTableDefOf.RC_Reward_Skeletron :
                BossRewardTableDefOf.RC_Reward_SkeletronRematch).TryAward(map, id, cell);

        internal bool HasPendingSkyAerialiteDefeat =>
            pending.Exists(drop => drop?.DefName is "HORG_Tale_HiveMind" or "HORG_Tale_PerforatorHive") ||
            map.GetComponent<BossRewardQueue>().HasPending("HORG_Tale_HiveMind") ||
            map.GetComponent<BossRewardQueue>().HasPending("HORG_Tale_PerforatorHive");

        internal void QueueSealDrop(IntVec3 cell, string defName, int count = 1)
            => map.GetComponent<BossRewardQueue>().QueueItem(defName, count, cell);

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            var queue = map.GetComponent<BossRewardQueue>();
            foreach (EvilBossDrop old in pending)
            {
                if (old == null || old.RemovedSealWeapon) continue;
                queue.RestorePending(new PendingBossReward {
                    cell = old.Cell, count = old.Count, remaining = old.Item, prepared = old.Initialized,
                    defName = old.DefName ?? (old.Crimson ? "RC_CrimtaneOre" : "RC_DemoniteOre")
                });
            }
            pending.Clear();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref settled, "evilBossSettled", LookMode.Value);
            Scribe_Collections.Look(ref pending, "evilBossDrops", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                settled ??= new();
                pending ??= new();
            }
        }
    }
}
