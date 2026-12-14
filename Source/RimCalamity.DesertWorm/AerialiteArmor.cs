using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // XML 中声明的 <renderNodeProperties> 默认由所有殖民者共享同一份 ThingDef 单例。
    // 原版 PawnRenderNodeProperties.SubWorkers 会在首次绘制时将 subworkerClasses 惰性缓存为空列表；
    // 后续任意 Mod（如 RJW / 换装 / 隐藏衣物类 Mod）在 InitializeAncestors 中往 node.Props.subworkerClasses
    // 动态追加隐藏 SubWorker 时，缓存不会刷新，还会污染共享 ThingDef。
    // 为每个服装节点克隆独立 Props 并清空 subWorkers 缓存，使其行为与原版 wornGraphicPath 服装完全一致。
    internal static class ApparelRenderPropsCloner
    {
        private static readonly MethodInfo CloneMethod =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo[] SubWorkerCacheFields =
            AccessTools.GetDeclaredFields(typeof(PawnRenderNodeProperties))
                .Where(f => !f.IsStatic && typeof(IEnumerable<PawnRenderSubWorker>).IsAssignableFrom(f.FieldType))
                .ToArray();

        internal static PawnRenderNodeProperties CloneForNode(PawnRenderNodeProperties props)
        {
            if (props == null || CloneMethod == null) return props;
            var clone = (PawnRenderNodeProperties)CloneMethod.Invoke(props, null);
            clone.subworkerClasses = props.subworkerClasses != null
                ? new List<Type>(props.subworkerClasses)
                : null;
            for (int i = 0; i < SubWorkerCacheFields.Length; i++)
                SubWorkerCacheFields[i].SetValue(clone, null);
            return clone;
        }
    }

    public sealed class PawnRenderNode_ClonedApparel : PawnRenderNode
    {
        public PawnRenderNode_ClonedApparel(Pawn pawn, PawnRenderNodeProperties props, PawnRenderTree tree)
            : base(pawn, ApparelRenderPropsCloner.CloneForNode(props), tree) { }
    }

    // Keep a real apparel node for the native body worker's checked apparel cast,
    // while selecting explicit three-facing textures for each supported body type.
    public sealed class PawnRenderNode_AerialiteArmor : PawnRenderNode_Apparel
    {
        public PawnRenderNode_AerialiteArmor(Pawn pawn, PawnRenderNodeProperties props, PawnRenderTree tree)
            : base(pawn, ApparelRenderPropsCloner.CloneForNode(props), tree) { }

        protected override string TexPathFor(Pawn pawn)
        {
            string basePath = base.TexPathFor(pawn);
            string bodyType = pawn?.story?.bodyType?.defName;
            if (basePath.NullOrEmpty() || bodyType is not ("Male" or "Female" or "Thin" or "Hulk" or "Fat"))
                return basePath;

            string bodyPath = basePath + "_" + bodyType;
            // Choose a complete directional set. Custom bodies and incomplete asset
            // sets retain the existing base textures rather than mixed-facing graphics.
            // ContentFinder caches these lookups; they run during graphic initialization.
            if (ContentFinder<Texture2D>.Get(bodyPath + "_south", false) == null ||
                ContentFinder<Texture2D>.Get(bodyPath + "_north", false) == null ||
                ContentFinder<Texture2D>.Get(bodyPath + "_east", false) == null)
                return basePath;
            return bodyPath;
        }

        protected override IEnumerable<Graphic> GraphicsFor(Pawn pawn)
        {
            Graphic graphic = GraphicFor(pawn);
            if (graphic != null) yield return graphic;
        }
    }

    public sealed class Apparel_AerialiteBreastplate : Apparel
    {
        private int retaliationReadyTick;
        internal bool Ready(int now) => now >= retaliationReadyTick;
        internal void StartCooldown(int now) => retaliationReadyTick = now + 480;
        internal int CooldownRemaining => Mathf.Max(0, retaliationReadyTick - (Find.TickManager?.TicksGame ?? 0));

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref retaliationReadyTick, "aerialiteRetaliationReadyTick");
        }
    }

    // The health entry is a readout; actual bonuses always inspect currently worn gear.
    public sealed class Hediff_AerialiteArmorSet : Hediff
    {
        public override bool ShouldRemove => base.ShouldRemove ||
            AerialiteArmorRuntime.StatusName(AerialiteArmorRuntime.SetFor(pawn)) != def.defName;

        public override string TipStringExtra
        {
            get
            {
                Apparel_AerialiteBreastplate chest = AerialiteArmorRuntime.ChestFor(pawn);
                return base.TipStringExtra + "\n" + (chest?.CooldownRemaining > 0
                    ? "RC_AerialiteRetaliationCooldown".Translate(Mathf.CeilToInt(chest.CooldownRemaining / 60f))
                    : "RC_AerialiteRetaliationReady".Translate());
            }
        }
    }

    [StaticConstructorOnStartup]
    internal static class AerialiteArmorRuntime
    {
        internal const string ChestName = "RC_AerospecBreastplate";
        private const string LegsName = "RC_AerospecLeggings";
        private const string MeleeName = "RC_AerospecHelm";
        private const string RangedName = "RC_AerospecHelmet";
        private const string RogueName = "RC_AerospecHeadgear";
        private const string MeleeStatus = "RC_AerospecMeleeSet";
        private const string RangedStatus = "RC_AerospecRangedSet";
        private const string RogueStatus = "RC_AerospecRogueSet";
        private const float RetaliationRange = 24f;

        static AerialiteArmorRuntime()
        {
            var harmony = new Harmony("cross.rimcalamity.aerialiteArmor");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(VerbProperties), nameof(VerbProperties.GetDamageFactorFor),
                new[] { typeof(Tool), typeof(Pawn), typeof(HediffComp_VerbGiver) }),
                postfix: new HarmonyMethod(typeof(AerialiteArmorRuntime), nameof(MeleeDamage)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.TakeDamage), new[] { typeof(DamageInfo) }),
                prefix: new HarmonyMethod(typeof(AerialiteArmorRuntime), nameof(RangedDamage)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.PostApplyDamage),
                new[] { typeof(DamageInfo), typeof(float) }),
                postfix: new HarmonyMethod(typeof(AerialiteArmorRuntime), nameof(Retaliate)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn_ApparelTracker), "Notify_ApparelChanged", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(AerialiteArmorRuntime), nameof(ApparelChanged)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData), Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(AerialiteArmorRuntime), nameof(PawnLoaded)));
        }

        // 0: incomplete; 1: melee; 2: ranged; 3: rogue. Multiple headpieces cannot stack bonuses.
        internal static int SetFor(Pawn pawn)
        {
            if (pawn?.apparel == null) return 0;
            bool chest = false, legs = false, melee = false, ranged = false, rogue = false;
            foreach (Apparel item in pawn.apparel.WornApparel)
            {
                if (item.Destroyed || item.Wearer != pawn) continue;
                switch (item.def.defName)
                {
                    case ChestName: chest |= item is Apparel_AerialiteBreastplate; break;
                    case LegsName: legs = true; break;
                    case MeleeName: melee = true; break;
                    case RangedName: ranged = true; break;
                    case RogueName: rogue = true; break;
                }
            }
            int helms = (melee ? 1 : 0) + (ranged ? 1 : 0) + (rogue ? 1 : 0);
            if (!chest || !legs || helms != 1) return 0;
            return melee ? 1 : ranged ? 2 : 3;
        }

        internal static Apparel_AerialiteBreastplate ChestFor(Pawn pawn)
        {
            if (pawn?.apparel != null)
                foreach (Apparel item in pawn.apparel.WornApparel)
                    if (item is Apparel_AerialiteBreastplate chest && !chest.Destroyed && chest.Wearer == pawn)
                        return chest;
            return null;
        }

        internal static string StatusName(int set) => set == 1 ? MeleeStatus : set == 2 ? RangedStatus : set == 3 ? RogueStatus : null;

        private static void MeleeDamage(VerbProperties __instance, Pawn __1, ref float __result)
        {
            if (__instance.IsMeleeAttack && SetFor(__1) == 1) __result *= 1.12f;
        }

        private static void RangedDamage(Thing __instance, ref DamageInfo __0)
        {
            // A worm hitbox forwards its damage to the real pawn; scale that final call only.
            if (__instance is DesertWormHitbox || __0.Instigator is not Pawn attacker ||
                !(__0.Amount > 0f) || __0.Def?.harmsHealth != true ||
                __0.Category != DamageInfo.SourceCategory.ThingOrUnknown || SetFor(attacker) != 2) return;
            ThingDef weapon = __0.Weapon;
            // Apparel counterattacks and health damage have no ranged weapon source.
            if (__0.Tool == null && __0.WeaponBodyPartGroup == null && __0.WeaponLinkedHediff == null &&
                (weapon?.IsRangedWeapon == true || weapon?.projectile != null))
                __0.SetAmount(__0.Amount * 1.12f);
        }

        private static void Retaliate(DamageInfo __0, float __1, Pawn ___pawn)
        {
            // PostApplyDamage's second argument is actual health damage, after armor and shields.
            // Neither environmental harm, friendly fire nor our own counterattack can activate it.
            if (!(__1 >= 12f) || ___pawn is not { Spawned: true, Dead: false, Downed: false } ||
                __0.Def?.harmsHealth != true || __0.Category != DamageInfo.SourceCategory.ThingOrUnknown ||
                __0.Weapon?.defName == ChestName || __0.Instigator is not { Spawned: true } attacker ||
                attacker == ___pawn || attacker.Map != ___pawn.Map || !___pawn.HostileTo(attacker) ||
                SetFor(___pawn) == 0 || (attacker.Position - ___pawn.Position).LengthHorizontalSquared > RetaliationRange * RetaliationRange ||
                !GenSight.LineOfSight(___pawn.Position, attacker.Position, ___pawn.Map)) return;
            if (!AerialiteRetaliationFeather.ValidTarget(attacker, ___pawn, ___pawn.Map)) return;
            int now = Find.TickManager.TicksGame;
            Apparel_AerialiteBreastplate source = null;
            foreach (Apparel item in ___pawn.apparel.WornApparel)
            {
                if (item is not Apparel_AerialiteBreastplate chest) continue;
                if (!chest.Ready(now)) return;
                source ??= chest;
            }
            if (source == null) return;
            ThingDef featherDef = DefDatabase<ThingDef>.GetNamed("RC_AerialiteRetaliationFeather");
            // Set before launching to cover reentrant damage. The chest owns this timer through
            // helmet swaps, removal, transfer and saving; changing equipment cannot reset it.
            foreach (Apparel item in ___pawn.apparel.WornApparel)
                if (item is Apparel_AerialiteBreastplate chest) chest.StartCooldown(now);
            for (int i = 0; i < 3; i++)
            {
                var feather = (AerialiteRetaliationFeather)ThingMaker.MakeThing(featherDef);
                GenSpawn.Spawn(feather, ___pawn.Position, ___pawn.Map);
                feather.LaunchFeather(___pawn, attacker, source, i);
            }
        }

        private static void ApparelChanged(Pawn ___pawn)
        {
            if (Scribe.mode == LoadSaveMode.Inactive) Synchronize(___pawn);
        }

        private static void PawnLoaded(Pawn __instance)
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit) Synchronize(__instance);
        }

        private static void Synchronize(Pawn pawn)
        {
            var health = pawn?.health;
            if (health?.hediffSet?.hediffs == null || pawn.Dead || Current.Game == null || Find.TickManager == null) return;
            string desired = StatusName(SetFor(pawn));
            bool keep = false;
            var hediffs = health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                Hediff entry = hediffs[i];
                string name = entry.def?.defName;
                if (name != MeleeStatus && name != RangedStatus && name != RogueStatus) continue;
                if (!keep && name == desired && entry is Hediff_AerialiteArmorSet && !entry.ShouldRemove) keep = true;
                else health.RemoveHediff(entry);
            }
            if (!keep && desired != null) health.AddHediff(DefDatabase<HediffDef>.GetNamed(desired));
        }
    }

    public sealed class AerialiteRetaliationFeather : AstralShieldBullet
    {
        private Thing homingTarget;
        private Vector3 segmentStart;
        private Vector3 flightDirection;
        private Vector3 launchPoint;
        private int segmentTicks;
        private int age;
        private int featherIndex;
        private bool initialized;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal static bool ValidTarget(Thing target, Thing owner, Map map) =>
            target is { Spawned: true } && owner is { Spawned: true } && target != owner &&
            owner.Map == map && target.Map == map && owner.HostileTo(target) &&
            target is not Pawn { Dead: true } && target is not Pawn { Downed: true } &&
            owner is not Pawn { Dead: true } &&
            !(target is DesertWorm worm && worm.Untargetable) &&
            !(target is GiantClam clam && clam.Airborne) &&
            !(target is KingSlime slime && slime.Airborne) &&
            !(RaceBossIntegration.IsAirborne?.Invoke(target) == true);

        internal void LaunchFeather(Pawn owner, Thing target, Apparel source, int index)
        {
            homingTarget = target;
            featherIndex = index;
            launchPoint = owner.Position.ToVector3Shifted();
            Launch(owner, launchPoint, target, target,
                ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld, true, source);
            initialized = true;
            AimFrom(launchPoint);
        }

        private void AimFrom(Vector3 from)
        {
            segmentStart = from.Yto0();
            // Preserve native origin: resetting it would repeatedly grant the near-launch
            // collision exemption while homing. Only the moving segment is re-aimed.
            destination = homingTarget.Position.ToVector3Shifted();
            Vector3 difference = (destination - segmentStart).Yto0();
            segmentTicks = Mathf.Max(1, Mathf.CeilToInt(difference.magnitude / (.34f + featherIndex * .025f)));
            ticksToImpact = segmentTicks;
            flightDirection = difference / segmentTicks;
            usedTarget = intendedTarget = homingTarget;
        }

        public override Vector3 ExactPosition => !initialized ? base.ExactPosition :
            segmentStart + flightDirection * Mathf.Clamp(segmentTicks - ticksToImpact, 0, segmentTicks) + Vector3.up * def.Altitude;

        public override Quaternion ExactRotation => !initialized || flightDirection.sqrMagnitude < .00001f
            ? base.ExactRotation : Quaternion.LookRotation(flightDirection);

        protected override void TickInterval(int delta)
        {
            if (!initialized) { base.TickInterval(delta); return; }
            if (!ValidTarget(homingTarget, launcher, Map) || age >= 150 ||
                (homingTarget.Position.ToVector3Shifted() - launchPoint).sqrMagnitude > 36f * 36f)
            { Destroy(); return; }
            Vector3 from = ExactPosition;
            AimFrom(from);
            Vector3 next = segmentStart + flightDirection * Mathf.Min(delta, segmentTicks);
            if (!InsideMargin(from, Map) || !InsideMargin(next, Map)) { Destroy(); return; }
            age += delta;
            base.TickInterval(delta);
        }

        private static bool InsideMargin(Vector3 point, Map map) => map != null &&
            point.x >= .4f && point.z >= .4f && point.x <= map.Size.x - .4f && point.z <= map.Size.z - .4f;

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 point = ExactPosition;
            float remaining = ticksToImpact / (float)Mathf.Max(1, age + ticksToImpact);
            point.z += (3.5f + featherIndex * .55f) * remaining * remaining;
            point.x += (featherIndex - 1) * .7f * remaining;
            Vector3 direction = flightDirection;
            direction.z -= .12f * remaining;
            Quaternion rotation = direction.sqrMagnitude < .00001f ? ExactRotation : Quaternion.LookRotation(direction);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, rotation, new Vector3(.7f, 1f, .7f)), Graphic.MatSingle, 0);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (blockedByShield || (hitThing != null && !ValidTarget(hitThing, launcher, Map)))
            {
                // Native Bullet.Impact forwards blockedByShield to its base but still damages
                // a supplied hitThing afterwards, so a blocked feather must pass no victim.
                // Neutral buildings also intercept the feather without suffering damage.
                base.Impact(null, blockedByShield);
                return;
            }
            base.Impact(hitThing, blockedByShield);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref homingTarget, "aerialiteHomingTarget");
            Scribe_Values.Look(ref segmentStart, "aerialiteSegmentStart");
            Scribe_Values.Look(ref flightDirection, "aerialiteFlightDirection");
            Scribe_Values.Look(ref launchPoint, "aerialiteLaunchPoint");
            Scribe_Values.Look(ref segmentTicks, "aerialiteSegmentTicks");
            Scribe_Values.Look(ref age, "aerialiteAge");
            Scribe_Values.Look(ref featherIndex, "aerialiteFeatherIndex");
            Scribe_Values.Look(ref initialized, "aerialiteInitialized");
        }
    }
}
