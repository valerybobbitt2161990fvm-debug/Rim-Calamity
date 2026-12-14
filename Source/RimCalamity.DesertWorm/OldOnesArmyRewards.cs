using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimCalamity.Framework.Summoning;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class OldOnesArmyExchangeSettings : DefModExtension
    {
        public bool requiresVictory;
    }
    public sealed class OldOnesArmyAccessorySettings : DefModExtension { }
    public static class OldOnesArmyRewards
    {
        public static bool ExchangeUnlocked(RecipeDef recipe)
        {
            var gate = recipe?.GetModExtension<OldOnesArmyExchangeSettings>();
            return gate == null || OldOnesArmyProgress.Current?.Unlocked == true &&
                (!gate.requiresVictory || OldOnesArmyProgress.Current.TierOneCleared);
        }
    }
    public sealed class RecipeWorker_OldOnesArmyExchange : RecipeWorker
    {
        public override bool AvailableOnNow(Thing thing, BodyPartRecord part = null) => OldOnesArmyRewards.ExchangeUnlocked(recipe);
        public override AcceptanceReport AvailableReport(Thing thing, BodyPartRecord part = null) =>
            AvailableOnNow(thing, part) ? AcceptanceReport.WasAccepted : "RC_OOA_ExchangeLocked".Translate().ToString();
    }
    public sealed class Building_WarTable : Building
    {
        public static HediffDef BuffDef => DefDatabase<HediffDef>.GetNamed("RC_WarTableStrategy");
        public static bool HasBuff(Pawn pawn) => pawn?.health?.hediffSet.HasHediff(BuffDef) == true;
        public bool CanUse(Pawn pawn) => Spawned && Faction == Faction.OfPlayer && pawn?.Spawned == true && pawn.Map == Map &&
            pawn.IsColonistPlayerControlled && !pawn.Dead && !pawn.Downed && !this.IsForbidden(pawn);
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            foreach (var option in base.GetFloatMenuOptions(pawn)) yield return option;
            if (pawn?.IsColonistPlayerControlled != true) yield break;
            if (Faction != Faction.OfPlayer)
            { yield return new FloatMenuOption("RC_BewitchClaimFirst".Translate(), null); yield break; }
            if (!CanUse(pawn)) yield break;
            bool remove = HasBuff(pawn);
            string label = (remove ? "RC_OOA_WarTableRemove" : "RC_OOA_WarTableGain").Translate();
            if (!pawn.CanReach(this, PathEndMode.Touch, Danger.Some))
            { yield return new FloatMenuOption(label + " (" + "NoPath".Translate() + ")", null); yield break; }
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(label, () =>
            {
                var job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_UseWarTable"), this);
                job.count = remove ? 0 : 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            }), pawn, this);
        }
        public bool Apply(Pawn pawn, bool enable)
        {
            if (!CanUse(pawn) || !pawn.CanReachImmediate(this, PathEndMode.Touch)) return false;
            if (enable) { if (!HasBuff(pawn)) pawn.health.AddHediff(BuffDef); }
            else foreach (var effect in pawn.health.hediffSet.hediffs.Where(h => h.def == BuffDef).ToArray()) pawn.health.RemoveHediff(effect);
            SentryWorld.Instance?.Reconcile();
            return true;
        }
    }
    public sealed class JobDriver_UseWarTable : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => job.targetA.Thing is not Building_WarTable table || !table.CanUse(pawn));
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.Wait(60, TargetIndex.A);
            yield return Toils_General.Do(() => ((Building_WarTable)job.targetA.Thing).Apply(pawn, job.count != 0));
        }
    }
    [StaticConstructorOnStartup]
    internal static class OldOnesArmyRewardRules
    {
        static OldOnesArmyRewardRules()
        {
            var harmony = new Harmony("cross.rimcalamity.oldonesarmy.rewards");
            harmony.Patch(AccessTools.PropertyGetter(typeof(RecipeDef), nameof(RecipeDef.AvailableNow)),
                postfix: new HarmonyMethod(typeof(OldOnesArmyRewardRules), nameof(RecipeAvailable)));
        }
        private static void RecipeAvailable(RecipeDef __instance, ref bool __result)
        { if (__result && !OldOnesArmyRewards.ExchangeUnlocked(__instance)) __result = false; }
    }
}
