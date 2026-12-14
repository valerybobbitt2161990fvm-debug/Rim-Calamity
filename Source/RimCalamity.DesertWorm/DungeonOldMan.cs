using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    public static class DungeonOldMan
    {
        public static bool IsKeeper(Pawn p) => p?.kindDef?.defName == "RC_DungeonOldMan";
        static DungeonOldMan()
        {
            var h = new Harmony("cross.rimcalamity.dungeonKeeper");
            void Before(System.Type t, string method, string hook) => h.Patch(
                AccessTools.DeclaredMethod(t,method),prefix:new HarmonyMethod(typeof(DungeonOldMan),hook));
            // His real human race and renderer remain active, but his post does not use
            // ordinary pawn needs, wandering, aging, disease or mental-state simulation.
            foreach (string method in new[]{"Tick","TickRare","TickInterval",nameof(Pawn.Kill)})
                Before(typeof(Pawn),method,nameof(AllowPawn));
            Before(typeof(Pawn),nameof(Pawn.SetFaction),nameof(AllowPawn));
            Before(typeof(Pawn_GuestTracker),nameof(Pawn_GuestTracker.SetGuestStatus),nameof(AllowState));
            Before(typeof(MentalStateHandler),nameof(MentalStateHandler.TryStartMentalState),nameof(AllowState));
            Before(typeof(FloatMenuOptionProvider_Arrest),"GetSingleOptionFor",nameof(AllowTarget));
            foreach(var method in AccessTools.GetDeclaredMethods(typeof(Pawn_CarryTracker)))
                if(method.Name == nameof(Pawn_CarryTracker.TryStartCarry))
                    h.Patch(method,prefix:new HarmonyMethod(typeof(DungeonOldMan),nameof(AllowCarrying)));
            var add = AccessTools.Method(typeof(Pawn_HealthTracker),nameof(Pawn_HealthTracker.AddHediff),
                new[]{typeof(Hediff),typeof(BodyPartRecord),typeof(DamageInfo?),typeof(DamageWorker.DamageResult)});
            h.Patch(add,prefix:new HarmonyMethod(typeof(DungeonOldMan),nameof(AllowHediff)));
        }
        private static bool AllowPawn(Pawn __instance) => !IsKeeper(__instance) || !__instance.Spawned;
        private static bool AllowState(Pawn ___pawn) => !IsKeeper(___pawn) || !___pawn.Spawned;
        private static bool AllowTarget(Pawn __0) => !IsKeeper(__0);
        private static bool AllowCarrying(Thing __0) => __0 is not Pawn p || !IsKeeper(p);
        private static bool AllowHediff(Pawn ___pawn,Hediff __0) =>
            !IsKeeper(___pawn) || !___pawn.Spawned || !__0.def.isBad;

        internal static Pawn Generate(Map map)
        {
            var kind=DefDatabase<PawnKindDef>.GetNamed("RC_DungeonOldMan");
            Pawn p=PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind,null,PawnGenerationContext.NonPlayer,
                map.Tile,forceGenerateNewPawn:true,canGeneratePawnRelations:false,allowAddictions:false,
                fixedBiologicalAge:76f,fixedChronologicalAge:76f,fixedGender:Gender.Male,forceNoGear:true,
                forceNoIdeo:true,forbidAnyTitle:true,forceBaselinerChance:1f));
            p.Name = new NameSingle("RC_DungeonOldManTitle".Translate());
            p.story.headType=DefDatabase<HeadTypeDef>.GetNamed("Male_AverageNormal");
            p.story.bodyType=BodyTypeDefOf.Thin;
            p.story.hairDef=DefDatabase<HairDef>.GetNamed("Elder");
            p.story.HairColor=new Color(.93f,.92f,.88f);
            p.story.skinColorOverride=new Color(.82f,.68f,.55f);
            p.style.beardDef=DefDatabase<BeardDef>.GetNamed("Wizard");
            // Old age may generate permanent injuries, including missing limbs, during generation.
            p.health.Reset();
            foreach (string name in new[]{"Apparel_Pants","Apparel_BasicShirt","Apparel_Duster"})
            {
                var clothing=(Apparel)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(name), ThingDefOf.Cloth);
                clothing.SetColor(name=="Apparel_Duster" ? new Color(.42f,.33f,.48f) : new Color(.32f,.30f,.29f));
                p.apparel.Wear(clothing);
            }
            p.health.AddHediff(DefDatabase<HediffDef>.GetNamed("RC_DungeonKeeperWard"));
            p.Drawer.renderer.SetAllGraphicsDirty();
            return p;
        }
        internal static void Talk(Pawn oldMan,Pawn speaker)
        {
            DungeonCurse curse = oldMan?.Map?.GetComponent<DungeonCurse>();
            if (curse == null || !curse.CanChallenge(oldMan, speaker)) return;
            Find.WindowStack.Add(new Dialog_MessageBox("RC_DungeonOldManSpeech".Translate(),
                "RC_DungeonAcceptCurse".Translate(), () => curse.Begin(oldMan, speaker),
                "RC_DungeonDeclineCurse".Translate(),null,"RC_DungeonOldManTitle".Translate()));
        }
    }
    public sealed class FloatMenuOptionProvider_DungeonTalk : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;
        protected override FloatMenuOption GetSingleOptionFor(Pawn clickedPawn,FloatMenuContext context)
        {
            Pawn speaker=context.FirstSelectedPawn;
            if (!DungeonOldMan.IsKeeper(clickedPawn)) return null;
            DungeonCurse curse = clickedPawn.Map?.GetComponent<DungeonCurse>();
            if (curse == null || !curse.CanChallenge(clickedPawn, speaker)) return null;
            string label="RC_DungeonTalk".Translate();
            if (!speaker.CanReserveAndReach(clickedPawn,PathEndMode.Touch,Danger.Deadly))
                return new FloatMenuOption(label,null);
            return new FloatMenuOption(label, () =>
            {
                if (curse.CanChallenge(clickedPawn, speaker) && speaker.CanReserveAndReach(clickedPawn, PathEndMode.Touch, Danger.Deadly))
                    speaker.jobs.TryTakeOrderedJob(JobMaker.MakeJob(
                        DefDatabase<JobDef>.GetNamed("RC_DungeonTalkToOldMan"), clickedPawn), JobTag.Misc);
            });
        }
    }
}
