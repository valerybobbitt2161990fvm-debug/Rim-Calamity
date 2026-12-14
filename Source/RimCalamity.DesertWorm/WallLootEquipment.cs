using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class WallEmblemSettings : DefModExtension
    {
        public string damageClass;
        public float bonus = .15f;
    }

    public sealed class CompProperties_DemonHeart : CompProperties_UseEffect
    {
        public CompProperties_DemonHeart() => compClass = typeof(CompUseEffect_DemonHeart);
    }

    public sealed class CompUseEffect_DemonHeart : CompUseEffect
    {
        internal static bool Used(Pawn pawn) => pawn?.health?.hediffSet.HasHediff(
            DefDatabase<HediffDef>.GetNamed("RC_DemonHeartCapacity")) == true;

        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.Faction != Faction.OfPlayer || !pawn.RaceProps.Humanlike || pawn.Dead || pawn.Downed)
                return "RC_DemonHeartColonist".Translate();
            if (Used(pawn)) return "RC_DemonHeartAlready".Translate();
            return true;
        }

        public override void DoEffect(Pawn usedBy)
        {
            if (!CanBeUsedBy(usedBy).Accepted) return;
            usedBy.health.AddHediff(DefDatabase<HediffDef>.GetNamed("RC_DemonHeartCapacity"));
            // 物品不消耗：同一颗可依次给多名殖民者使用
            Messages.Message("RC_DemonHeartUsed".Translate(usedBy.LabelShort), usedBy, MessageTypeDefOf.PositiveEvent);
        }
    }

    // Class bonuses use the actual damage source; changing the held weapon cannot
    // change the class of an in-flight projectile. Forwarded worm damage is scaled once.
    [StaticConstructorOnStartup]
    internal static class WallLootEquipment
    {
        static WallLootEquipment()
        {
            var h = new Harmony("cross.rimcalamity.wallloot");
            h.Patch(AccessTools.Method(typeof(VerbProperties), nameof(VerbProperties.GetDamageFactorFor), new[] { typeof(Tool), typeof(Pawn), typeof(HediffComp_VerbGiver) }),
                postfix: new HarmonyMethod(typeof(WallLootEquipment), nameof(MeleeFactor)));
            h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage)),
                prefix: new HarmonyMethod(typeof(WallLootEquipment), nameof(BeforeDamage)),
                postfix: new HarmonyMethod(typeof(WallLootEquipment), nameof(AfterDamage)));
        }

        internal static float Bonus(Pawn pawn, string kind)
        {
            if (pawn?.apparel == null) return 0f;
            float amount = 0f;
            foreach (Apparel item in pawn.apparel.WornApparel)
            {
                var cfg = item.def.GetModExtension<WallEmblemSettings>();
                if (cfg?.damageClass == kind) amount = Mathf.Max(amount, cfg.bonus);
            }
            return amount;
        }

        private static void MeleeFactor(VerbProperties __instance, Pawn __1, ref float __result)
        { if (__instance.IsMeleeAttack) __result *= 1f + Bonus(__1, "Melee"); }

        internal sealed class HitState
        {
            internal Pawn victim, attacker;
            internal Map map;
            internal IntVec3 cell;
            internal ThingDef weapon;
        }

        private static void BeforeDamage(Thing __instance, ref DamageInfo __0, out HitState __state)
        {
            __state = null;
            if (__instance is DesertWormHitbox || __0.Instigator is not Pawn attacker ||
                __0.Amount <= 0f || __0.Def?.harmsHealth != true || __0.WeaponLinkedHediff != null ||
                __0.Category != DamageInfo.SourceCategory.ThingOrUnknown) return;
            ThingDef weapon = __0.Weapon;
            string kind = weapon?.GetModExtension<AbyssWeaponSettings>()?.damageClass;
            if (__0.Tool == null && __0.WeaponBodyPartGroup == null)
            {
                if (kind is "Ranged" or "Magic" or "Rogue") __0.SetAmount(__0.Amount * (1f + Bonus(attacker, kind)));
                else if (kind == null && weapon?.IsRangedWeapon == true &&
                    weapon.GetModExtension<RimCalamity.Framework.Whips.WhipSettings>() == null &&
                    weapon.GetModExtension<SummonStaffSettings>() == null)
                    __0.SetAmount(__0.Amount * (1f + Bonus(attacker, "Ranged")));
            }
            if (__0.Tool == null || __instance is not Pawn victim || victim.Dead) return;
            float healthRatio = victim is IBossHealthPool pool && pool.MaxBossHealth > 0f
                ? pool.CurrentBossHealth / pool.MaxBossHealth : victim.health.summaryHealth.SummaryHealthPercent;
            if (weapon?.defName == "RC_BreakerBlade" && healthRatio > .9f)
                __0.SetAmount(__0.Amount * 2.5f);
            if (weapon?.defName == "RC_Carnage" && victim.Spawned && victim.HostileTo(attacker))
                __state = new HitState { victim = victim, attacker = attacker, map = victim.Map, cell = victim.Position, weapon = weapon };
        }

        private static void AfterDamage(DamageWorker.DamageResult __result, HitState __state)
        {
            if (__state == null || !(__result.totalDamageDealt > 0f)) return;
            var s = __state;
            if (!s.victim.Dead)
            { Hediff_WallWound.Apply(s.victim, s.attacker, s.weapon, "RC_CarnageBleeding", 120, 1f); return; }
            if (s.attacker?.Spawned != true || s.attacker.Map != s.map) return;
            for (int i = 0; i < 6; i++)
            {
                Vector3 direction = Quaternion.AngleAxis(i * 60f, Vector3.up) * Vector3.forward;
                AbyssWeaponCombat.Launch("RC_CarnageBlood", s.map, s.cell.ToVector3Shifted(), direction,
                    s.attacker, s.weapon, QualityCategory.Normal, null, 9f, 1f + Bonus(s.attacker, "Melee"));
            }
        }

        internal static void Heal(Pawn pawn, float amount)
        {
            if (pawn?.health == null || pawn.Dead || amount <= 0) return;
            var wound = pawn.health.hediffSet.hediffs.OfType<Hediff_Injury>()
                .Where(h => !h.IsPermanent()).OrderByDescending(h => h.Severity).FirstOrDefault();
            wound?.Heal(Math.Min(wound.Severity, amount));
        }
    }

    public sealed class Hediff_WallWound : Hediff
    {
        private Pawn source;
        private ThingDef weapon;
        private int until, nextPulse;
        private float damage;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame >= until;
        internal static void Apply(Pawn target, Pawn caster, ThingDef item, string name, int ticks, float amount)
        {
            if (target.Dead || !target.RaceProps.IsFlesh) return;
            var d = DefDatabase<HediffDef>.GetNamed(name);
            var h = target.health.hediffSet.GetFirstHediffOfDef(d) as Hediff_WallWound;
            if (h == null)
            {
                h = (Hediff_WallWound)HediffMaker.MakeHediff(d, target);
                h.nextPulse = Find.TickManager.TicksGame + 60; target.health.AddHediff(h);
            }
            h.source = caster; h.weapon = item; h.until = Find.TickManager.TicksGame + ticks; h.damage = amount;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextPulse || now > until || pawn.Dead) return;
            nextPulse = now + 60;
            var info = new DamageInfo(def.defName == "RC_CarnageBleeding" ? DamageDefOf.Cut : DamageDefOf.Burn,
                damage, 0f, -1f, source, weapon: weapon);
            info.SetWeaponHediff(def); pawn.TakeDamage(info);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "source"); Scribe_Defs.Look(ref weapon, "weapon");
            Scribe_Values.Look(ref until, "until"); Scribe_Values.Look(ref nextPulse, "nextPulse"); Scribe_Values.Look(ref damage, "damage");
        }
    }

    public sealed class Verb_Meowthrower : Verb_Shoot
    {
        private int shots;
        protected override bool TryCastShot()
        {
            if (!base.TryCastShot()) return false;
            var p = CasterPawn; if (p?.Spawned != true) return true;
            Vector3 aim = (currentTarget.CenterVector3 - p.DrawPos).Yto0().normalized;
            var eq = EquipmentSource; eq.TryGetQuality(out QualityCategory quality);
            if (++shots % 3 == 0)
                AbyssWeaponCombat.Launch("RC_MeowCreature", p.Map, p.DrawPos.Yto0(), aim, p, eq.def, quality, currentTarget.Thing, 18f);
            return true;
        }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref shots, "rcMeowShots"); }
    }
}
