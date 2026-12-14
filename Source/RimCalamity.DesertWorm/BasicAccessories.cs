using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimCalamity.Framework.Summoning;
using RimCalamity.Framework.Whips;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Groups describe inherited components, not whole categories: Hermes + Rocket
    // remains legal, but Spectre conflicts with either of its two components.
    public sealed class BasicAccessorySettings : DefModExtension
    {
        public List<string> conflictGroups;
        public bool sharkTooth, honeyComb, stableShield, regeneration, sprint, panic;

        internal static bool Conflicts(ThingDef first, ThingDef second)
        {
            var a = first?.GetModExtension<BasicAccessorySettings>()?.conflictGroups;
            var b = second?.GetModExtension<BasicAccessorySettings>()?.conflictGroups;
            if (a == null || b == null) return false;
            foreach (string group in a)
                if (!string.IsNullOrEmpty(group) && b.Contains(group)) return true;
            return false;
        }
    }

    public sealed class Apparel_HoneyComb : Apparel
    {
        internal const int CooldownTicks = 600;
        private int readyTick;
        internal bool Ready(int now) => now >= readyTick;
        internal void StartCooldown(int now) => readyTick = now + CooldownTicks;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyTick, "basicAccessoryHoneyReadyTick");
        }
    }

    // Each worn effect holds its actual item instead of searching all pawns or
    // rescanning the wardrobe every health tick. The apparel-change hook rebinds it.
    public abstract class Hediff_BasicAccessory : Hediff
    {
        protected Apparel source;
        public override bool ShouldRemove => base.ShouldRemove || pawn == null || pawn.Dead ||
            source == null || source.Destroyed || source.Wearer != pawn;

        internal virtual void Bind(Apparel apparel) => source = apparel;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref source, "basicAccessorySource");
        }
    }

    public sealed class Hediff_AccessoryRegeneration : Hediff_BasicAccessory { }

    [StaticConstructorOnStartup]
    internal static class BasicAccessories
    {
        private const float ArmorPenetrationBonus = .08f;
        private static readonly AccessTools.StructFieldRef<DamageInfo, float> Penetration =
            AccessTools.StructFieldRefAccess<DamageInfo, float>("armorPenetrationInt");
        private static readonly HediffDef Regeneration = DefDatabase<HediffDef>.GetNamed("RC_AccessoryRegeneration");
        private static readonly HediffDef Sprint = DefDatabase<HediffDef>.GetNamed("RC_AccessorySprint");
        private static readonly HediffDef Honey = DefDatabase<HediffDef>.GetNamed("RC_HoneyCombRecovery");

        static BasicAccessories()
        {
            var harmony = new Harmony("cross.rimcalamity.basicAccessories");
            var type = typeof(BasicAccessories);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.TakeDamage), new[] { typeof(DamageInfo) }),
                prefix: new HarmonyMethod(type, nameof(AddWeaponPenetration)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.PostApplyDamage),
                new[] { typeof(DamageInfo), typeof(float) }), postfix: new HarmonyMethod(type, nameof(ReleaseBees)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn_ApparelTracker), "Notify_ApparelChanged", Type.EmptyTypes),
                postfix: new HarmonyMethod(type, nameof(ApparelChanged)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData), Type.EmptyTypes),
                postfix: new HarmonyMethod(type, nameof(PawnLoaded)));
        }

        private static void AddWeaponPenetration(Thing __instance, ref DamageInfo __0)
        {
            // Hitboxes forward the unmodified DamageInfo to their real pawn. Apply
            // once there, to the native armor calculation, retaining every other field.
            if (__instance is DesertWormHitbox || !(__0.Amount > 0f) || __0.IgnoreArmor ||
                __0.Def?.harmsHealth != true || __0.Def.armorCategory == null ||
                __0.Category != DamageInfo.SourceCategory.ThingOrUnknown ||
                __0.Instigator is not Pawn attacker || __0.WeaponLinkedHediff != null ||
                !DirectWeaponHit(__instance, __0) || !HasSharkTooth(attacker)) return;
            ref float penetration = ref Penetration(ref __0);
            penetration = Mathf.Max(0f, penetration) + ArmorPenetrationBonus;
        }

        private static bool DirectWeaponHit(Thing victim, DamageInfo damage)
        {
            ThingDef weapon = damage.Weapon;
            // Summons also record their owner as instigator, so require an actual
            // non-summoning weapon. Apparel retaliation has an apparel source.
            if (weapon?.IsWeapon != true || weapon.GetModExtension<SummonStaffSettings>() != null ||
                weapon.GetModExtension<SentryWeaponSettings>() != null) return false;
            var whip = weapon.GetModExtension<WhipSettings>();
            // A whip's poison, explosive tag and meteors retain its weapon Def but
            // are not the direct lash. The lash records its intended hitbox/pawn.
            return whip == null || damage.IntendedTarget != null &&
                SummonerWhipWorld.Identity(damage.IntendedTarget) == SummonerWhipWorld.Identity(victim) &&
                damage.Def == (whip.damageDef ?? DamageDefOf.Cut);
        }

        private static bool HasSharkTooth(Pawn pawn)
        {
            var worn = pawn?.apparel?.WornApparel;
            if (worn == null || pawn.Dead) return false;
            foreach (Apparel apparel in worn)
                if (!apparel.Destroyed && apparel.Wearer == pawn &&
                    apparel.def.GetModExtension<BasicAccessorySettings>()?.sharkTooth == true) return true;
            return false;
        }

        private static void ReleaseBees(DamageInfo __0, float __1, Pawn ___pawn)
        {
            // Actual damage, after armor: blocked hits, friendly fire, self damage
            // and environmental/disease damage cannot produce bees or recovery.
            if (!(__1 >= 3f) || ___pawn is not { Spawned: true, Dead: false, Downed: false } ||
                __0.Def?.harmsHealth != true || __0.Category != DamageInfo.SourceCategory.ThingOrUnknown ||
                __0.Instigator is not { Spawned: true } attacker || attacker == ___pawn ||
                attacker.Map != ___pawn.Map || !___pawn.HostileTo(attacker) || ___pawn.apparel == null) return;
            int now = Find.TickManager.TicksGame;
            Apparel_HoneyComb source = null;
            foreach (Apparel item in ___pawn.apparel.WornApparel)
            {
                if (item is not Apparel_HoneyComb comb || comb.Destroyed || comb.Wearer != ___pawn ||
                    comb.def.GetModExtension<BasicAccessorySettings>()?.honeyComb != true) continue;
                if (!comb.Ready(now)) return;
                source ??= comb;
            }
            if (source == null) return;
            // Commit before spawning, including all externally permitted duplicates.
            foreach (Apparel item in ___pawn.apparel.WornApparel)
                if (item is Apparel_HoneyComb comb) comb.StartCooldown(now);
            RefreshHoney(___pawn);
            Map map = ___pawn.Map;
            Vector3 origin = ___pawn.Position.ToVector3Shifted().Yto0();
            Vector3 direction = (attacker.DrawPos.Yto0() - origin).normalized;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            ThingDef beeDef = DefDatabase<ThingDef>.GetNamed("RC_WeaponBee");
            for (int i = -1; i <= 1; i += 2)
            {
                Vector3 heading = Quaternion.AngleAxis(i * 40f, Vector3.up) * direction;
                Vector3 end = AerialiteShots.ClearEndpoint(map, origin, heading, 2.8f);
                var bee = (WeaponBeeProjectile)GenSpawn.Spawn(beeDef, ___pawn.Position, map);
                bee.LaunchFromArrow(___pawn, origin, end, source.def, QualityCategory.Normal);
            }
        }

        private static void RefreshHoney(Pawn pawn)
        {
            Hediff kept = null;
            var hediffs = pawn.health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                if (hediffs[i].def != Honey) continue;
                if (kept == null) kept = hediffs[i];
                else pawn.health.RemoveHediff(hediffs[i]);
            }
            if (kept == null)
            {
                kept = HediffMaker.MakeHediff(Honey, pawn);
                pawn.health.AddHediff(kept);
            }
            kept.Severity = 1f;
            kept.TryGetComp<HediffComp_Disappears>()?.SetDuration(300);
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
            if (pawn?.health?.hediffSet?.hediffs == null || Current.Game == null || Find.TickManager == null) return;
            Apparel regeneration = null, sprint = null;
            if (!pawn.Dead && pawn.apparel != null)
                foreach (Apparel item in pawn.apparel.WornApparel)
                {
                    if (item.Destroyed || item.Wearer != pawn) continue;
                    var settings = item.def.GetModExtension<BasicAccessorySettings>();
                    if (settings?.regeneration == true) regeneration ??= item;
                    if (settings?.sprint == true) sprint ??= item;
                }
            SynchronizeEffect(pawn, Regeneration, regeneration);
            SynchronizeEffect(pawn, Sprint, sprint);
        }

        private static void SynchronizeEffect(Pawn pawn, HediffDef def, Apparel source)
        {
            Hediff_BasicAccessory kept = null;
            var hediffs = pawn.health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                Hediff item = hediffs[i];
                if (item.def != def) continue;
                if (source != null && kept == null && item is Hediff_BasicAccessory effect) kept = effect;
                else pawn.health.RemoveHediff(item);
            }
            if (source == null) return;
            if (kept == null)
            {
                kept = (Hediff_BasicAccessory)HediffMaker.MakeHediff(def, pawn);
                kept.Bind(source);
                pawn.health.AddHediff(kept);
            }
            else kept.Bind(source);
        }
    }
}
