using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimCalamity.Framework.Summoning;
using RimCalamity.Framework.Whips;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class Building_SharpeningStation : Building
    {
        public static HediffDef BuffDef => DefDatabase<HediffDef>.GetNamed("RC_Sharpened");
        public static bool HasBuff(Pawn pawn) => pawn?.health?.hediffSet.HasHediff(BuffDef) == true;
        public bool CanUse(Pawn pawn) => Spawned && Faction == Faction.OfPlayer && pawn?.Spawned == true &&
            pawn.Map == Map && pawn.IsColonistPlayerControlled && !pawn.Dead && !pawn.Downed && !this.IsForbidden(pawn);
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            foreach (var option in base.GetFloatMenuOptions(pawn)) yield return option;
            if (pawn?.IsColonistPlayerControlled != true) yield break;
            if (Faction != Faction.OfPlayer)
            { yield return new FloatMenuOption("RC_SharpenClaimFirst".Translate(), null); yield break; }
            if (!CanUse(pawn)) yield break;
            bool remove = HasBuff(pawn);
            string label = (remove ? "RC_SharpenRemove" : "RC_SharpenGain").Translate();
            if (!pawn.CanReach(this, PathEndMode.Touch, Danger.Some))
            { yield return new FloatMenuOption(label + " (" + "NoPath".Translate() + ")", null); yield break; }
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(label, () =>
            {
                var job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_UseSharpeningStation"), this);
                job.count = remove ? 0 : 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            }), pawn, this);
        }
        public bool Apply(Pawn pawn, bool enable)
        {
            if (!CanUse(pawn) || !pawn.CanReachImmediate(this, PathEndMode.Touch)) return false;
            if (enable) { if (!HasBuff(pawn)) pawn.health.AddHediff(BuffDef); }
            else foreach (var buff in pawn.health.hediffSet.hediffs.Where(h => h.def == BuffDef).ToArray()) pawn.health.RemoveHediff(buff);
            return true;
        }
    }

    public sealed class JobDriver_UseSharpeningStation : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => job.targetA.Thing is not Building_SharpeningStation station || !station.CanUse(pawn));
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.Wait(120, TargetIndex.A);
            yield return Toils_General.Do(() => ((Building_SharpeningStation)job.targetA.Thing).Apply(pawn, job.count != 0));
        }
    }

    [StaticConstructorOnStartup]
    internal static class SharpenedMelee
    {
        private static readonly AccessTools.StructFieldRef<DamageInfo, float> Penetration =
            AccessTools.StructFieldRefAccess<DamageInfo, float>("armorPenetrationInt");
        static SharpenedMelee() => new Harmony("cross.rimcalamity.sharpeningStation").Patch(
            AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.TakeDamage), new[] { typeof(DamageInfo) }),
            prefix: new HarmonyMethod(typeof(SharpenedMelee), nameof(Apply)));
        private static void Apply(Thing __instance, ref DamageInfo __0)
        {
            // Boss hitboxes forward to the real pawn; modify the damage only once.
            // Check the held weapon so poison, retaliation and summoned melee hits cannot inherit this bonus.
            if (__instance is DesertWormHitbox || !(__0.Amount > 0) || __0.IgnoreArmor ||
                __0.Def?.harmsHealth != true || __0.Def.armorCategory == null ||
                __0.Category != DamageInfo.SourceCategory.ThingOrUnknown || __0.WeaponLinkedHediff != null ||
                __0.Instigator is not Pawn attacker || attacker.Dead || !Building_SharpeningStation.HasBuff(attacker)) return;
            var weapon = __0.Weapon;
            if (weapon?.IsMeleeWeapon != true || weapon.GetModExtension<WhipSettings>() != null ||
                weapon.GetModExtension<SummonStaffSettings>() != null || weapon.GetModExtension<SentryWeaponSettings>() != null ||
                attacker.equipment?.AllEquipmentListForReading.Any(e => e.def == weapon) != true) return;
            ref float value = ref Penetration(ref __0);
            value = Mathf.Max(0, value) + .12f;
        }
    }

    public sealed class Building_HeartLantern : Building
    {
        public const float Radius = 8f;
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        { base.SpawnSetup(map, respawningAfterLoad); map.GetComponent<HeartLanternField>().Register(this); }
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        { Map?.GetComponent<HeartLanternField>().Unregister(this); base.DeSpawn(mode); }
        public bool Covers(Pawn pawn) => Spawned && Faction == Faction.OfPlayer && pawn?.Spawned == true &&
            !pawn.Dead && pawn.Faction == Faction.OfPlayer && pawn.Map == Map && pawn.Position.InHorDistOf(Position, Radius);
        public override void DrawExtraSelectionOverlays()
        { base.DrawExtraSelectionOverlays(); if (Spawned) GenDraw.DrawRadiusRing(Position, Radius); }
    }

    public sealed class Hediff_HeartLantern : Hediff
    {
        private Building_HeartLantern source;
        private int refreshed;
        public void Bind(Building_HeartLantern lamp) { source = lamp; refreshed = Find.TickManager.TicksGame; }
        public override bool ShouldRemove => base.ShouldRemove || source == null || !source.Covers(pawn) ||
            Find.TickManager.TicksGame - refreshed > 300;
        public override void ExposeData()
        { base.ExposeData(); Scribe_References.Look(ref source, "heartLanternSource"); Scribe_Values.Look(ref refreshed, "heartLanternRefreshed"); }
    }

    public sealed class HeartLanternField : MapComponent
    {
        private readonly List<Building_HeartLantern> lamps = new List<Building_HeartLantern>();
        private int nextPulse;
        public HeartLanternField(Map map) : base(map) { }
        public void Register(Building_HeartLantern lamp) { if (!lamps.Contains(lamp)) lamps.Add(lamp); nextPulse = 0; }
        public void Unregister(Building_HeartLantern lamp) { lamps.Remove(lamp); nextPulse = 0; }
        public override void MapComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now < nextPulse || lamps.Count == 0) return;
            nextPulse = now + 250;
            Refresh();
        }
        public void Refresh()
        {
            var buffDef = DefDatabase<HediffDef>.GetNamed("RC_HeartLamp");
            // Only a registered lamp list and native colonist list, once per 250 ticks.
            // Distance culls expensive sight checks; overlapping lamps never add multiple effects.
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
            {
                Building_HeartLantern source = null;
                foreach (var lamp in lamps)
                    if (lamp.Covers(pawn) && GenSight.LineOfSight(lamp.Position, pawn.Position, map)) { source = lamp; break; }
                var buff = pawn.health.hediffSet.GetFirstHediffOfDef(buffDef) as Hediff_HeartLantern;
                if (source == null) { if (buff != null) pawn.health.RemoveHediff(buff); continue; }
                if (buff == null) { buff = (Hediff_HeartLantern)HediffMaker.MakeHediff(buffDef, pawn); buff.Bind(source); pawn.health.AddHediff(buff); }
                else buff.Bind(source);
            }
        }
    }
}
