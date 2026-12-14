using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // 所有接入三档难度（普通 / 复仇 / 死亡）的 Boss 及 Boss 核心实体均实现此接口
    public interface IBossDifficultyEncounter
    {
        RCBossDifficulty EncounterDifficulty { get; }
        bool AppliesBossDifficultyScaling { get; }
    }

    public static class BossDifficultyRules
    {
        public static RCBossDifficulty Current =>
            RimCalamityCoreMod.Settings?.BossDifficulty ?? RCBossDifficulty.Normal;

        public static float HealthMultiplier(RCBossDifficulty mode) => mode switch
        {
            RCBossDifficulty.Revengeance => 1.35f,
            RCBossDifficulty.Death => 1.50f,
            _ => 1.00f
        };

        public static float DamageMultiplier(RCBossDifficulty mode) => mode switch
        {
            RCBossDifficulty.Revengeance => 1.25f,
            RCBossDifficulty.Death => 1.50f,
            _ => 1.00f
        };

        public static float ScaleHealth(float baseHealth, RCBossDifficulty mode) =>
            baseHealth * HealthMultiplier(mode);

        public static float ScaleDamage(float baseDamage, RCBossDifficulty mode) =>
            baseDamage * DamageMultiplier(mode);

        public static RCBossDifficulty DifficultyOf(Thing source) =>
            source is IBossDifficultyEncounter encounter ? encounter.EncounterDifficulty : Current;
    }

    // 统一在 Thing.TakeDamage 入口按 Boss 开战时锁定的难度放大 Boss 造成的伤害（覆盖近战撞击、激光、弹幕、地刺等所有以 Boss 为伤害源的攻击）
    [StaticConstructorOnStartup]
    internal static class BossDifficultyDamageHook
    {
        static BossDifficultyDamageHook()
        {
            var harmony = new Harmony("cross.rimcalamity.bossdifficulty.damage");
            harmony.Patch(
                AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage)),
                prefix: new HarmonyMethod(typeof(BossDifficultyDamageHook), nameof(ScaleBossDamage)));
            harmony.Patch(
                AccessTools.Method(typeof(StatWorker), nameof(StatWorker.GetValueUnfinalized),
                    new[] { typeof(StatRequest), typeof(bool) }),
                postfix: new HarmonyMethod(typeof(BossDifficultyDamageHook), nameof(ScaleBossMoveSpeed)));
        }

        private static void ScaleBossDamage(Thing __instance, ref DamageInfo dinfo)
        {
            if (dinfo.Amount <= 0f || __instance is IBossHealthPool) return;
            if (dinfo.Instigator is not IBossDifficultyEncounter { AppliesBossDifficultyScaling: true } boss) return;
            float mult = BossDifficultyRules.DamageMultiplier(boss.EncounterDifficulty);
            if (mult > 1f) dinfo.SetAmount(dinfo.Amount * mult);
        }

        // 死亡难度：荒漠灾虫本体与小灾虫移速小幅提升（+18%，7.5 -> 8.85）
        private static void ScaleBossMoveSpeed(StatDef ___stat, StatRequest req, ref float __result)
        {
            if (___stat != StatDefOf.MoveSpeed) return;
            if (req.Thing is DesertWorm { EncounterDifficulty: RCBossDifficulty.Death })
                __result *= 1.18f;
        }
    }
}
