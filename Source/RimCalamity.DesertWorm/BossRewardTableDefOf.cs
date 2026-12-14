using RimWorld;

namespace RimCalamity
{
    [DefOf]
    public static class BossRewardTableDefOf
    {
        public static BossRewardTableDef RC_Reward_KingSlime;
        public static BossRewardTableDef RC_Reward_SlimeGod;
        public static BossRewardTableDef RC_Reward_DesertScourge;
        public static BossRewardTableDef RC_Reward_EyeOfCthulhu;
        public static BossRewardTableDef RC_Reward_BrainOfCthulhu;
        public static BossRewardTableDef RC_Reward_EaterOfWorlds;
        public static BossRewardTableDef RC_Reward_Crabulon;
        public static BossRewardTableDef RC_Reward_HiveMind;
        public static BossRewardTableDef RC_Reward_Perforators;
        public static BossRewardTableDef RC_Reward_QueenBee;
        public static BossRewardTableDef RC_Reward_WallOfFleshLore;
        public static BossRewardTableDef RC_Reward_Skeletron;
        public static BossRewardTableDef RC_Reward_SkeletronRematch;
        public static BossRewardTableDef RC_Reward_GiantClam;

        static BossRewardTableDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(BossRewardTableDefOf));
    }
}
