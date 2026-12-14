using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public static class EvilWeaponStatus
    {
        public static void ApplyBrainRot(Pawn target, Thing instigator, ThingDef weapon = null) =>
            Apply(target, instigator, weapon, "RC_BrainRot");

        internal static void ApplyBurningBlood(Pawn target, Thing instigator, ThingDef weapon) =>
            Apply(target, instigator, weapon, "RC_BurningBlood");

        private static void Apply(Pawn target, Thing instigator, ThingDef weapon, string statusName)
        {
            if (target?.Dead != false || target.health == null) return;
            HediffDef def = DefDatabase<HediffDef>.GetNamed(statusName);
            Hediff status = target.health.hediffSet.GetFirstHediffOfDef(def);
            if (status == null)
            {
                status = HediffMaker.MakeHediff(def, target);
                target.health.AddHediff(status);
            }
            status.TryGetComp<HediffComp_EvilWeaponDamage>()?.Refresh(instigator, weapon);
        }
    }

    public sealed class HediffCompProperties_EvilWeaponDamage : HediffCompProperties
    {
        public DamageDef damageDef;
        public float damageAmount;

        public HediffCompProperties_EvilWeaponDamage() => compClass = typeof(HediffComp_EvilWeaponDamage);
    }

    public sealed class HediffComp_EvilWeaponDamage : HediffComp
    {
        private const int Duration = 240;
        private const int Interval = 60;
        private int remaining = Duration;
        private int untilDamage = Interval;
        private Thing instigator;
        private ThingDef weapon;

        public override bool CompShouldRemove => remaining <= 0;

        internal void Refresh(Thing source, ThingDef sourceWeapon)
        {
            remaining = Duration;
            instigator = source;
            weapon = sourceWeapon;
        }

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            int elapsed = System.Math.Min(remaining, delta);
            remaining -= elapsed;
            untilDamage -= elapsed;
            while (untilDamage <= 0 && !Pawn.Dead)
            {
                untilDamage += Interval;
                var config = (HediffCompProperties_EvilWeaponDamage)props;
                var damage = new DamageInfo(config.damageDef, config.damageAmount, instigator: instigator, weapon: weapon);
                damage.SetIgnoreArmor(true);
                Pawn.TakeDamage(damage);
            }
        }

        public override void CompExposeData()
        {
            Scribe_Values.Look(ref remaining, "evilWeaponStatusRemaining", Duration);
            Scribe_Values.Look(ref untilDamage, "evilWeaponStatusUntilDamage", Interval);
            Scribe_References.Look(ref instigator, "evilWeaponStatusInstigator");
            Scribe_Defs.Look(ref weapon, "evilWeaponStatusWeapon");
        }
    }

    [StaticConstructorOnStartup]
    internal static class EvilWeaponMeleeStatus
    {
        static EvilWeaponMeleeStatus()
        {
            new Harmony("cross.rimcalamity.evilWeaponMeleeStatus").Patch(
                AccessTools.DeclaredMethod(typeof(Verb_MeleeAttackDamage), "ApplyMeleeDamageToTarget"),
                postfix: new HarmonyMethod(typeof(EvilWeaponMeleeStatus), nameof(ApplyOnHit)));
        }

        private static void ApplyOnHit(Verb_MeleeAttackDamage __instance, LocalTargetInfo target,
            DamageWorker.DamageResult __result)
        {
            if (__result == null || __result.totalDamageDealt <= 0f || target.Thing is not Pawn pawn) return;
            ThingDef weapon = __instance.EquipmentSource?.def;
            switch (weapon?.defName)
            {
                case "RC_PerfectDark":
                    EvilWeaponStatus.ApplyBrainRot(pawn, __instance.Caster, weapon);
                    break;
                case "RC_VeinBurster":
                    EvilWeaponStatus.ApplyBurningBlood(pawn, __instance.Caster, weapon);
                    break;
            }
        }
    }
}
