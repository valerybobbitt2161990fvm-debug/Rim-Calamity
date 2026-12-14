using System.Collections.Generic;
using Verse;

namespace RimCalamity
{
    // One entry gives a named item or a choice from a group. Counts are per selected item.
    public sealed class BossRewardEntry
    {
        public ThingDef item;
        public List<ThingDef> choices;
        public IntRange count = new(1, 1);
        // When set, roll each choice independently. A complete miss still awards one.
        public float rollEachChance = -1f;
        // 最低难度门槛：默认普通可掉落；设为 Revengeance 时仅复仇与死亡模式掉落
        public RCBossDifficulty minDifficulty = RCBossDifficulty.Normal;

        internal void Roll(List<PendingBossReward> result, IntVec3 cell, RCBossDifficulty difficulty)
        {
            if (difficulty < minDifficulty) return;
            if (item != null)
            {
                Add(result, item, cell);
                return;
            }
            int before = result.Count;
            if (rollEachChance >= 0f)
                foreach (ThingDef choice in choices)
                    if (Rand.Chance(rollEachChance)) Add(result, choice, cell);
            if (result.Count == before) Add(result, choices.RandomElement(), cell);
        }

        private void Add(List<PendingBossReward> result, ThingDef def, IntVec3 cell)
        {
            int amount = count.min == count.max ? count.min : count.RandomInRange;
            // Each entry stores the resolved item name and count so retries never reroll loot.
            result.Add(new PendingBossReward { defName = def.defName, count = amount, cell = cell });
        }
    }

    public sealed class BossRewardTableDef : Def
    {
        public List<BossRewardEntry> drops = new();

        // Use a stable ID for the whole encounter (e.g. the original head of a segmented worm).
        public bool TryAward(Map map, int encounterId, IntVec3 cell, bool placeImmediately = false)
            => map.GetComponent<BossRewardQueue>().TryAward(this, encounterId, cell, placeImmediately);

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors()) yield return error;
            if (drops == null || drops.Count == 0)
            {
                yield return "A boss reward table needs at least one drop.";
                yield break;
            }
            foreach (BossRewardEntry drop in drops)
            {
                if (drop == null || (drop.item != null) == (drop.choices?.Count > 0) ||
                    drop.choices?.Contains(null) == true)
                    yield return "Each drop needs either one item or a group of valid choices.";
                else if (drop.count.min < 1 || drop.count.max < drop.count.min)
                    yield return "Drop counts must be positive and ordered.";
                else if (drop.rollEachChance != -1f && (drop.item != null ||
                    !(drop.rollEachChance >= 0f && drop.rollEachChance <= 1f)))
                    yield return "rollEachChance requires choices and a probability from zero to one.";
            }
        }
    }
}
