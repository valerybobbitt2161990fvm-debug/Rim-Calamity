using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    // RC框架·盗贼潜伏体系：支持外部扩展包/肉后内容仅靠 XML 与接口无缝接入新盗贼套装、饰品与盗贼武器
    public sealed class RogueArmorSetDef : Def
    {
        public List<ThingDef> pieces = new();
        public float baseMaxStealth = 70f;
        public float standRegenPerSec = 26f;
        public float moveRegenPerSec = 12f;
        public float stealthStrikeArmorPenBonus = .15f;
        public float rogueDamageBonus;
    }

    // 可选 XML 扩展：任意新盗贼武器挂上此扩展即可自动纳入盗贼体系并配置潜伏扇形齐射，无需修改 Core 代码
    public sealed class RogueWeaponExtension : DefModExtension
    {
        public bool isRogue = true;
        public List<float> stealthSpreadAngles;
    }

    // 盗贼弹幕接口：实现此接口的弹幕在满潜伏发射时会自动收到潜伏打击标记
    public interface IRogueStealthProjectile
    {
        bool StealthStrike { get; set; }
    }

    public sealed class Hediff_RogueStealth : Hediff
    {
        private string activeSetDefName;
        private float stealth;
        private int regenResumeTick;
        private bool holdForFullStealth;

        // 潜伏打击运行时窗口（支持贯通、弹射、回旋、副弹幕与连发潜伏窗口）
        private ThingDef strikeWeapon;
        private float strikeMultiplier = 1f;
        private float strikeArmorPenBonus;
        private int strikeWindowUntil;
        private int burstStealthUntil;
        private bool nonStealthShotAfter;

        public RogueArmorSetDef ActiveSet => activeSetDefName.NullOrEmpty()
            ? null
            : DefDatabase<RogueArmorSetDef>.GetNamedSilentFail(activeSetDefName);

        public float MaxStealth => RogueStealthUtility.MaxStealthFor(pawn, ActiveSet);
        public float RegenFactor => RogueStealthUtility.RegenFactorFor(pawn);
        public float CurrentStealth => Mathf.Clamp(stealth, 0f, MaxStealth);
        public float FillPercent => MaxStealth > .01f ? Mathf.Clamp01(CurrentStealth / MaxStealth) : 0f;
        public bool IsFull => MaxStealth > .01f && CurrentStealth >= MaxStealth - .05f;
        public bool HoldForFullStealth { get => holdForFullStealth; set => holdForFullStealth = value; }
        public float DamageMultiplier => RogueStealthUtility.DamageMultiplierForMaxStealth(MaxStealth);
        public float ArmorPenBonus => ActiveSet?.stealthStrikeArmorPenBonus ?? .15f;
        public float StandRegenPerSec => (ActiveSet?.standRegenPerSec ?? 26f) * RegenFactor;
        public float MoveRegenPerSec => (ActiveSet?.moveRegenPerSec ?? 12f) * RegenFactor;

        internal void BindSet(RogueArmorSetDef set)
        {
            string nextName = set?.defName;
            if (activeSetDefName != nextName)
            {
                activeSetDefName = nextName;
                stealth = Mathf.Min(stealth, MaxStealth);
            }
        }

        public override bool ShouldRemove
        {
            get
            {
                if (base.ShouldRemove || pawn == null || pawn.Dead) return true;
                RogueArmorSetDef matched = RogueStealthUtility.FindActiveSet(pawn);
                return matched == null || matched.defName != activeSetDefName;
            }
        }

        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            if (pawn == null || !pawn.Spawned || pawn.Dead) return;
            float max = MaxStealth;
            if (max <= 0f) { stealth = 0f; return; }
            if (pawn.Downed)
            {
                stealth = Mathf.Max(0f, stealth - max * .35f * (delta / 60f));
                return;
            }
            if (stealth > max) stealth = max;
            int now = Find.TickManager.TicksGame;
            if (now < regenResumeTick || stealth >= max) return;

            bool moving = pawn.pather?.MovingNow == true;
            float rate = moving ? MoveRegenPerSec : StandRegenPerSec;
            float before = stealth;
            stealth = Mathf.Min(max, stealth + rate * (delta / 60f));
            if (before < max - .05f && stealth >= max - .05f && !pawn.Position.Fogged(pawn.Map))
            {
                FleckMaker.ThrowMicroSparks(pawn.DrawPos, pawn.Map);
            }
        }

        public void RestorePercent(float fraction)
        {
            float max = MaxStealth;
            if (max <= 0f || fraction <= 0f) return;
            stealth = Mathf.Min(max, stealth + max * fraction);
        }

        internal void ConsumeStealthStrike(ThingDef weapon, int now, bool isBurstWeapon = false)
        {
            float max = MaxStealth;
            strikeWeapon = weapon;
            strikeMultiplier = RogueStealthUtility.DamageMultiplierForMaxStealth(max);
            strikeArmorPenBonus = ArmorPenBonus;
            strikeWindowUntil = now + 180;
            burstStealthUntil = isBurstWeapon ? now + 26 : 0;
            nonStealthShotAfter = false;
            stealth = 0f;
            regenResumeTick = now + 45;
        }

        public bool TryGetBurstStealth(ThingDef weapon, int now, out float mult, out float apBonus)
        {
            if (now <= burstStealthUntil && weapon != null && weapon == strikeWeapon && strikeMultiplier > 1f)
            {
                mult = strikeMultiplier;
                apBonus = strikeArmorPenBonus;
                return true;
            }
            mult = 1f;
            apBonus = 0f;
            return false;
        }

        internal void OnNonStealthAttack(int now)
        {
            float max = MaxStealth;
            nonStealthShotAfter = true;
            stealth = Mathf.Max(0f, stealth - max * .15f);
            regenResumeTick = Math.Max(regenResumeTick, now + 24);
        }

        internal bool TryGetWindowStrike(ThingDef weapon, int now, out float mult, out float apBonus)
        {
            if (!nonStealthShotAfter && now <= strikeWindowUntil && weapon != null && weapon == strikeWeapon && strikeMultiplier > 1f)
            {
                mult = strikeMultiplier;
                apBonus = strikeArmorPenBonus;
                return true;
            }
            mult = 1f;
            apBonus = 0f;
            return false;
        }

        public override string LabelInBrackets => $"{Mathf.FloorToInt(CurrentStealth)}/{Mathf.RoundToInt(MaxStealth)}";

        public override string TipStringExtra
        {
            get
            {
                RogueArmorSetDef set = ActiveSet;
                if (set == null) return base.TipStringExtra;
                string state = IsFull
                    ? "RC_RogueStealthReady".Translate().ToString()
                    : "RC_RogueStealthCharging".Translate(Mathf.RoundToInt(FillPercent * 100f)).ToString();
                return "RC_RogueStealthHediffTip".Translate(
                    set.LabelCap,
                    Mathf.FloorToInt(CurrentStealth),
                    Mathf.RoundToInt(MaxStealth),
                    state,
                    StandRegenPerSec.ToString("F1"),
                    MoveRegenPerSec.ToString("F1"),
                    RegenFactor.ToStringPercent("F0"),
                    DamageMultiplier.ToString("F2"),
                    ArmorPenBonus.ToStringPercent("F0")).ToString();
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref activeSetDefName, "rcRogueSet");
            Scribe_Values.Look(ref stealth, "rcRogueStealth");
            Scribe_Values.Look(ref regenResumeTick, "rcRogueResumeTick");
            Scribe_Values.Look(ref holdForFullStealth, "rcRogueHoldFull");
        }
    }

    public static class RogueStealthUtility
    {
        public const string StatusHediffDefName = "RC_RogueStealthStatus";
        public const string MaxStealthStatDefName = "RC_MaxStealth";
        public const string RegenFactorStatDefName = "RC_StealthRegenFactor";
        public const float FullStealthAccuracyBonus = .25f;

        private static StatDef maxStealthStat;
        private static StatDef regenFactorStat;
        private static HediffDef statusHediffDef;

        private static readonly List<Func<ThingDef, bool>> WeaponPredicates = new();
        private static readonly Dictionary<string, float[]> RegisteredVolleys = new();
        private static readonly List<Action<Projectile>> ProjectileMarkers = new();
        private static readonly List<Func<Thing, bool>> ExcludedDamageTargets = new();

        public static event Action<Pawn, ThingDef, float> OnStealthStrikeFired;

        public static void RegisterWeaponPredicate(Func<ThingDef, bool> predicate)
        {
            if (predicate != null && !WeaponPredicates.Contains(predicate))
                WeaponPredicates.Add(predicate);
        }

        public static void RegisterStealthVolley(string weaponDefName, float[] spreadAngles)
        {
            if (!weaponDefName.NullOrEmpty() && spreadAngles != null && spreadAngles.Length > 0)
                RegisteredVolleys[weaponDefName] = spreadAngles;
        }

        public static void RegisterProjectileMarker(Action<Projectile> marker)
        {
            if (marker != null && !ProjectileMarkers.Contains(marker))
                ProjectileMarkers.Add(marker);
        }

        public static void RegisterDamageTargetExcluder(Func<Thing, bool> predicate)
        {
            if (predicate != null && !ExcludedDamageTargets.Contains(predicate))
                ExcludedDamageTargets.Add(predicate);
        }

        public static bool IsPendingStealthCast(Thing launcher, ThingDef weapon = null) =>
            RogueStealthHooks.IsPendingStealthCast(launcher, weapon);

        internal static void RaiseStealthStrikeFired(Pawn pawn, ThingDef weapon, float maxStealth) =>
            OnStealthStrikeFired?.Invoke(pawn, weapon, maxStealth);

        internal static bool IsExcludedDamageTarget(Thing target)
        {
            for (int i = 0; i < ExcludedDamageTargets.Count; i++)
                if (ExcludedDamageTargets[i](target)) return true;
            return false;
        }

        internal static float[] GetStealthVolleyAngles(ThingDef weapon)
        {
            if (weapon == null) return null;
            RogueWeaponExtension ext = weapon.GetModExtension<RogueWeaponExtension>();
            if (ext?.stealthSpreadAngles != null && ext.stealthSpreadAngles.Count > 0)
                return ext.stealthSpreadAngles.ToArray();
            return RegisteredVolleys.TryGetValue(weapon.defName, out float[] angles) ? angles : null;
        }

        internal static void ApplyRegisteredProjectileMarkers(Projectile shot)
        {
            for (int i = 0; i < ProjectileMarkers.Count; i++)
                ProjectileMarkers[i](shot);
        }

        public static bool IsRogueWeapon(ThingDef weapon)
        {
            if (weapon == null) return false;
            if (weapon.GetModExtension<RogueWeaponExtension>()?.isRogue == true) return true;
            for (int i = 0; i < WeaponPredicates.Count; i++)
                if (WeaponPredicates[i](weapon)) return true;
            return false;
        }

        public static RogueArmorSetDef FindActiveSet(Pawn pawn)
        {
            if (pawn?.apparel == null || pawn.Dead) return null;
            List<RogueArmorSetDef> defs = DefDatabase<RogueArmorSetDef>.AllDefsListForReading;
            if (defs.Count == 0) return null;
            List<Apparel> worn = pawn.apparel.WornApparel;
            if (worn == null || worn.Count == 0) return null;

            for (int i = 0; i < defs.Count; i++)
            {
                RogueArmorSetDef set = defs[i];
                if (set.pieces == null || set.pieces.Count == 0) continue;
                bool matchedAll = true;
                for (int j = 0; j < set.pieces.Count; j++)
                {
                    ThingDef required = set.pieces[j];
                    bool hasPiece = false;
                    for (int k = 0; k < worn.Count; k++)
                    {
                        Apparel item = worn[k];
                        if (!item.Destroyed && item.Wearer == pawn && item.def == required)
                        {
                            hasPiece = true;
                            break;
                        }
                    }
                    if (!hasPiece) { matchedAll = false; break; }
                }
                if (matchedAll) return set;
            }
            return null;
        }

        public static Hediff_RogueStealth GetStealthHediff(Pawn pawn)
        {
            List<Hediff> hediffs = pawn?.health?.hediffSet?.hediffs;
            if (hediffs == null) return null;
            for (int i = 0; i < hediffs.Count; i++)
                if (hediffs[i] is Hediff_RogueStealth h && !h.ShouldRemove) return h;
            return null;
        }

        public static float MaxStealthFor(Pawn pawn, RogueArmorSetDef set)
        {
            if (pawn == null || set == null) return 0f;
            maxStealthStat ??= DefDatabase<StatDef>.GetNamedSilentFail(MaxStealthStatDefName);
            float extra = maxStealthStat != null ? pawn.GetStatValue(maxStealthStat) : 0f;
            return Mathf.Max(10f, set.baseMaxStealth + extra);
        }

        public static float RegenFactorFor(Pawn pawn)
        {
            if (pawn == null) return 1f;
            regenFactorStat ??= DefDatabase<StatDef>.GetNamedSilentFail(RegenFactorStatDefName);
            float factor = regenFactorStat != null ? pawn.GetStatValue(regenFactorStat) : 1f;
            return Mathf.Clamp(factor, .25f, 5f);
        }

        // 潜伏值越高敌人索敌优先级越低，满潜伏等效距离放大至3倍
        public static float AggroDistanceFactor(Pawn pawn)
        {
            Hediff_RogueStealth stealth = GetStealthHediff(pawn);
            if (stealth == null || stealth.FillPercent <= .1f) return 1f;
            return stealth.IsFull ? 3.0f : 1f + stealth.FillPercent * 1.4f;
        }

        public static float EffectiveDistSq(Pawn candidate, float rawDistSq)
        {
            float factor = AggroDistanceFactor(candidate);
            return rawDistSq * factor * factor;
        }

        // 仅保留「最大潜伏值越高伤害越高」，回复速度提升不降伤
        public static float DamageMultiplierForMaxStealth(float maxStealth) =>
            1.35f + Mathf.Max(0f, maxStealth) * .01f;

        public static void Synchronize(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null || pawn.Dead || Current.Game == null) return;
            RogueArmorSetDef activeSet = FindActiveSet(pawn);
            statusHediffDef ??= DefDatabase<HediffDef>.GetNamedSilentFail(StatusHediffDefName);
            if (statusHediffDef == null) return;

            List<Hediff> list = pawn.health.hediffSet.hediffs;
            bool kept = false;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] is not Hediff_RogueStealth h) continue;
                if (activeSet != null && !kept)
                {
                    h.BindSet(activeSet);
                    kept = true;
                }
                else
                {
                    pawn.health.RemoveHediff(h);
                }
            }
            if (activeSet != null && !kept)
            {
                var created = (Hediff_RogueStealth)HediffMaker.MakeHediff(statusHediffDef, pawn);
                created.BindSet(activeSet);
                pawn.health.AddHediff(created);
            }
        }
    }

    internal struct StealthStrikeTag
    {
        internal Pawn attacker;
        internal ThingDef weapon;
        internal float multiplier;
        internal float armorPenBonus;
        internal int expireTick;
    }

    [StaticConstructorOnStartup]
    public static class RogueStealthHooks
    {
        private static readonly AccessTools.StructFieldRef<DamageInfo, float> PenetrationRef =
            AccessTools.StructFieldRefAccess<DamageInfo, float>("armorPenetrationInt");
        private static readonly AccessTools.StructFieldRef<ShotReport, float> EquipAccuracyRef =
            AccessTools.StructFieldRefAccess<ShotReport, float>("factorFromEquipment");
        private static readonly AccessTools.StructFieldRef<ShotReport, float> DarknessOffsetRef =
            AccessTools.StructFieldRefAccess<ShotReport, float>("offsetFromDarkness");
        private static readonly Dictionary<int, StealthStrikeTag> ProjectileTags = new();
        private static readonly Color StealthSparkColor = new Color(.98f, .84f, .34f, 1f);
        private static StealthStrikeTag? pendingCastTag;
        private static StealthStrikeTag? activeImpactTag;
        private static bool spawningStealthExtras;
        private static int lastPruneTick;

        public static bool IsPendingStealthCast(Thing launcher, ThingDef weapon = null) =>
            pendingCastTag.HasValue && pendingCastTag.Value.attacker == launcher &&
            (weapon == null || pendingCastTag.Value.weapon == weapon);

        static RogueStealthHooks()
        {
            var h = new Harmony("cross.rimcalamity.roguestealth");
            var t = typeof(RogueStealthHooks);

            h.Patch(AccessTools.DeclaredMethod(typeof(Pawn_ApparelTracker), "Notify_ApparelChanged", Type.EmptyTypes),
                postfix: new HarmonyMethod(t, nameof(OnApparelChanged)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData), Type.EmptyTypes),
                postfix: new HarmonyMethod(t, nameof(OnPawnLoaded)));

            h.Patch(AccessTools.Method(typeof(Verb), nameof(Verb.TryStartCastOn),
                new[] { typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(bool), typeof(bool), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(t, nameof(BeforeStartCast)));

            h.Patch(AccessTools.Method(typeof(Verb_LaunchProjectile), "TryCastShot"),
                prefix: new HarmonyMethod(t, nameof(BeforeCastShot)),
                postfix: new HarmonyMethod(t, nameof(AfterCastShot)));

            h.Patch(AccessTools.Method(typeof(Projectile), nameof(Projectile.Launch),
                new[] { typeof(Thing), typeof(Vector3), typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(ProjectileHitFlags), typeof(bool), typeof(Thing), typeof(ThingDef) }),
                postfix: new HarmonyMethod(t, nameof(AfterProjectileLaunch)));

            h.Patch(AccessTools.Method(typeof(Projectile), "Impact", new[] { typeof(Thing), typeof(bool) }),
                prefix: new HarmonyMethod(t, nameof(BeforeProjectileImpact)),
                finalizer: new HarmonyMethod(t, nameof(AfterProjectileImpact)));

            h.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.TakeDamage), new[] { typeof(DamageInfo) }),
                prefix: new HarmonyMethod(t, nameof(BeforeTakeDamage)));

            var shootScore = AccessTools.Method(typeof(Verse.AI.AttackTargetFinder), "GetShootingTargetScore");
            if (shootScore != null)
                h.Patch(shootScore, postfix: new HarmonyMethod(t, nameof(AdjustShootingTargetScore)));

            h.Patch(AccessTools.Method(typeof(ShotReport), nameof(ShotReport.HitReportFor)),
                postfix: new HarmonyMethod(t, nameof(BoostFullStealthAccuracy)));
        }

        // 满潜伏时使用盗贼武器（含连发潜伏窗口内）额外提供 +25% 命中率
        private static void BoostFullStealthAccuracy(Thing caster, Verb verb, ref ShotReport __result)
        {
            if (caster is not Pawn pawn || verb == null) return;
            ThingDef weapon = verb.EquipmentSource?.def;
            if (!RogueStealthUtility.IsRogueWeapon(weapon)) return;
            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(pawn);
            if (stealth == null) return;
            if (!stealth.IsFull && !stealth.TryGetBurstStealth(weapon, Find.TickManager.TicksGame, out _, out _)) return;

            float curAim = __result.AimOnTargetChance_IgnoringPosture;
            if (curAim >= .999f) return;
            ref float eq = ref EquipAccuracyRef(ref __result);
            if (eq <= .001f) return;
            float dark = DarknessOffsetRef(ref __result);
            float baseProd = Mathf.Max(.0201f, curAim - dark);
            float targetAim = Mathf.Min(1f, curAim + RogueStealthUtility.FullStealthAccuracyBonus);
            float targetProd = Mathf.Max(baseProd, targetAim - dark);
            eq *= targetProd / baseProd;
        }

        private static void AdjustShootingTargetScore(Verse.AI.IAttackTarget target, ref float __result)
        {
            if (target?.Thing is not Pawn pawn) return;
            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(pawn);
            if (stealth == null || stealth.FillPercent <= .1f) return;
            __result -= stealth.IsFull ? 42f : stealth.FillPercent * 24f;
        }

        private static void OnApparelChanged(Pawn ___pawn)
        {
            if (Scribe.mode == LoadSaveMode.Inactive) RogueStealthUtility.Synchronize(___pawn);
        }

        private static void OnPawnLoaded(Pawn __instance)
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit) RogueStealthUtility.Synchronize(__instance);
        }

        private static bool BeforeStartCast(Verb __instance, ref bool __result)
        {
            if (__instance is not Verb_LaunchProjectile) return true;
            Pawn caster = __instance.CasterPawn;
            if (caster == null || !caster.IsColonistPlayerControlled) return true;
            ThingDef weapon = __instance.EquipmentSource?.def;
            if (!RogueStealthUtility.IsRogueWeapon(weapon)) return true;
            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(caster);
            if (stealth == null || !stealth.HoldForFullStealth || stealth.IsFull) return true;
            __result = false;
            return false;
        }

        private static void BeforeCastShot(Verb_LaunchProjectile __instance, out int __state)
        {
            __state = 0;
            pendingCastTag = null;
            Pawn caster = __instance.CasterPawn;
            if (caster == null) return;
            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(caster);
            if (stealth == null) return;
            ThingDef weapon = __instance.EquipmentSource?.def;
            if (!RogueStealthUtility.IsRogueWeapon(weapon)) return;

            int now = Find.TickManager.TicksGame;
            if (stealth.IsFull)
            {
                pendingCastTag = new StealthStrikeTag
                {
                    attacker = caster,
                    weapon = weapon,
                    multiplier = stealth.DamageMultiplier,
                    armorPenBonus = stealth.ArmorPenBonus,
                    expireTick = now + 480
                };
                __state = 1;
            }
            else if (stealth.TryGetBurstStealth(weapon, now, out float bMult, out float bAp))
            {
                pendingCastTag = new StealthStrikeTag
                {
                    attacker = caster,
                    weapon = weapon,
                    multiplier = bMult,
                    armorPenBonus = bAp,
                    expireTick = now + 480
                };
                __state = 2;
            }
        }

        private static void AfterProjectileLaunch(Projectile __instance, Thing launcher, Vector3 origin,
            LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags,
            bool preventFriendlyFire, Thing equipment, ThingDef targetCoverDef)
        {
            if (!pendingCastTag.HasValue || __instance == null) return;
            StealthStrikeTag tag = pendingCastTag.Value;
            if (launcher != tag.attacker) return;
            PruneRegistry();
            ProjectileTags[__instance.thingIDNumber] = tag;

            if (__instance is IRogueStealthProjectile rogueProj) rogueProj.StealthStrike = true;
            RogueStealthUtility.ApplyRegisteredProjectileMarkers(__instance);

            if (spawningStealthExtras || !__instance.Spawned || __instance.Map == null) return;

            float[] volleyAngles = RogueStealthUtility.GetStealthVolleyAngles(tag.weapon);
            if (volleyAngles == null || volleyAngles.Length == 0) return;

            spawningStealthExtras = true;
            try
            {
                SpawnSpreadVolley(__instance, launcher, origin, usedTarget, intendedTarget, hitFlags,
                    preventFriendlyFire, equipment, targetCoverDef, volleyAngles);
            }
            finally
            {
                spawningStealthExtras = false;
            }
        }

        private static void SpawnSpreadVolley(Projectile primary, Thing launcher, Vector3 origin,
            LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags,
            bool preventFriendlyFire, Thing equipment, ThingDef targetCoverDef, float[] angles)
        {
            Map map = primary.Map;
            Vector3 baseVec = (usedTarget.CenterVector3 - origin).Yto0();
            if (baseVec.sqrMagnitude < .25f) return;
            float dist = Mathf.Clamp(baseVec.magnitude, 2f, 30f);
            Vector3 baseDir = baseVec.normalized;
            IntVec3 spawnCell = origin.ToIntVec3();
            if (!spawnCell.InBounds(map)) spawnCell = primary.Position;

            for (int i = 0; i < angles.Length; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(angles[i], Vector3.up) * baseDir;
                Vector3 aimPoint = origin.Yto0() + dir * dist;
                IntVec3 aimCell = new IntVec3(
                    Mathf.Clamp(Mathf.RoundToInt(aimPoint.x), 0, map.Size.x - 1),
                    0,
                    Mathf.Clamp(Mathf.RoundToInt(aimPoint.z), 0, map.Size.z - 1));
                var extra = (Projectile)GenSpawn.Spawn(primary.def, spawnCell, map);
                var targetInfo = new LocalTargetInfo(aimCell);
                extra.Launch(launcher, origin, targetInfo, intendedTarget.IsValid ? intendedTarget : targetInfo,
                    hitFlags | ProjectileHitFlags.NonTargetPawns, preventFriendlyFire, equipment, targetCoverDef);
            }
        }

        private static void AfterCastShot(Verb_LaunchProjectile __instance, bool __result, int __state)
        {
            pendingCastTag = null;
            if (!__result) return;
            Pawn caster = __instance.CasterPawn;
            if (caster == null) return;
            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(caster);
            if (stealth == null) return;

            int now = Find.TickManager.TicksGame;
            ThingDef weapon = __instance.EquipmentSource?.def;
            if (__state == 1 && RogueStealthUtility.IsRogueWeapon(weapon))
            {
                float maxAtCast = stealth.MaxStealth;
                bool isBurst = (__instance.verbProps?.burstShotCount ?? 1) > 1;
                stealth.ConsumeStealthStrike(weapon, now, isBurst);
                PlayStealthStrikeFeedback(caster);
                RogueStealthUtility.RaiseStealthStrikeFired(caster, weapon, maxAtCast);
            }
            else if (__state == 0)
            {
                stealth.OnNonStealthAttack(now);
            }
        }

        private static void BeforeProjectileImpact(Projectile __instance)
        {
            if (__instance != null && ProjectileTags.TryGetValue(__instance.thingIDNumber, out StealthStrikeTag tag))
            {
                activeImpactTag = tag;
            }
        }

        private static void AfterProjectileImpact(Projectile __instance)
        {
            activeImpactTag = null;
            if (__instance != null && __instance.Destroyed) ProjectileTags.Remove(__instance.thingIDNumber);
        }

        private static void BeforeTakeDamage(Thing __instance, ref DamageInfo __0)
        {
            if (RogueStealthUtility.IsExcludedDamageTarget(__instance) || __0.Instigator is not Pawn attacker ||
                __0.Amount <= 0f || __0.Def?.harmsHealth != true || __0.WeaponLinkedHediff != null ||
                __0.Category != DamageInfo.SourceCategory.ThingOrUnknown ||
                __0.Tool != null || __0.WeaponBodyPartGroup != null) return;

            ThingDef weapon = __0.Weapon;
            if (!RogueStealthUtility.IsRogueWeapon(weapon)) return;

            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(attacker);
            float passiveBonus = stealth?.ActiveSet?.rogueDamageBonus ?? 0f;
            if (passiveBonus > 0f) __0.SetAmount(__0.Amount * (1f + passiveBonus));

            float mult = 1f;
            float apBonus = 0f;
            if (activeImpactTag.HasValue && activeImpactTag.Value.attacker == attacker && activeImpactTag.Value.weapon == weapon)
            {
                mult = activeImpactTag.Value.multiplier;
                apBonus = activeImpactTag.Value.armorPenBonus;
            }
            else if (stealth == null || !stealth.TryGetWindowStrike(weapon, Find.TickManager.TicksGame, out mult, out apBonus))
            {
                return;
            }

            if (mult > 1f) __0.SetAmount(__0.Amount * mult);
            if (apBonus > 0f && !__0.IgnoreArmor && __0.Def.armorCategory != null)
            {
                ref float pen = ref PenetrationRef(ref __0);
                pen = Mathf.Max(0f, pen) + apBonus;
            }

            if (__instance.Spawned && __instance.Map != null && !__instance.Position.Fogged(__instance.Map))
                FleckMaker.ThrowMicroSparks(__instance.DrawPos, __instance.Map);
        }

        private static void PlayStealthStrikeFeedback(Pawn caster)
        {
            if (!caster.Spawned || caster.Map == null || caster.Position.Fogged(caster.Map)) return;
            Vector3 pos = caster.DrawPos;
            for (int i = 0; i < 4; i++) FleckMaker.ThrowMicroSparks(pos, caster.Map);
            FleckMaker.ThrowDustPuffThick(pos, caster.Map, .85f, new Color(.68f, .44f, .96f, .75f));
            MoteMaker.ThrowText(pos + new Vector3(0f, 0f, .35f), caster.Map,
                "RC_RogueStealthStrikeText".Translate(), StealthSparkColor, 1.65f);
            SoundDef sound = DefDatabase<SoundDef>.GetNamedSilentFail("Psycast_Skip_Entry")
                ?? DefDatabase<SoundDef>.GetNamedSilentFail("Bow_Small");
            sound?.PlayOneShot(new TargetInfo(caster.Position, caster.Map));
        }

        private static void PruneRegistry()
        {
            int now = Find.TickManager?.TicksGame ?? 0;
            if (now - lastPruneTick < 120 || ProjectileTags.Count == 0) return;
            lastPruneTick = now;
            var expired = new List<int>();
            foreach (var kv in ProjectileTags)
                if (kv.Value.expireTick < now) expired.Add(kv.Key);
            for (int i = 0; i < expired.Count; i++) ProjectileTags.Remove(expired[i]);
        }
    }
}
