using Verse;

namespace RimCalamity
{
    // 将肉前内容包（DesertWorm）的盗贼武器判定、潜伏齐射与旧弹幕桥接注册进 RC 核心框架
    [StaticConstructorOnStartup]
    internal static class RoguePreHardRegistration
    {
        static RoguePreHardRegistration()
        {
            // 兼容肉前既有武器沿用的 AbyssWeaponSettings（damageClass == Rogue）
            RogueStealthUtility.RegisterWeaponPredicate(w => w?.GetModExtension<AbyssWeaponSettings>()?.damageClass == "Rogue");

            // 排除荒漠灾虫虚拟体节命中箱的重复增伤
            RogueStealthUtility.RegisterDamageTargetExcluder(t => t is DesertWormHitbox);

            // 注册肉前盗贼武器的潜伏扇形齐射角
            RogueStealthUtility.RegisterStealthVolley("HORG_ScourgeSpear", new[] { -10f, 10f });
            RogueStealthUtility.RegisterStealthVolley("RC_FeatherKnife", new[] { -14f, -7f, 7f, 14f });
            RogueStealthUtility.RegisterStealthVolley("RC_GelDart", new[] { -9f, 9f });

            // 兼容尚未改写为 IRogueStealthProjectile 的既有肉前弹幕
            RogueStealthUtility.RegisterProjectileMarker(shot =>
            {
                if (shot is InfestedClawFlight claw) claw.stealthStrike = true;
                else if (shot is TurbulanceProjectile turb) turb.stealthStrike = true;
                else if (shot is RicochetProjectile rico && shot.def.defName == "RC_GelDartProjectile") rico.stealthStrike = true;
                else if (shot is AbyssWeaponProjectile abyss) abyss.stealthStrike = true;
                else if (shot is DungeonStardiskBullet disk) disk.stealthStrike = true;
            });
        }
    }
}
