using LudeonTK;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Future Wall of Flesh/Plantera/Golem encounter rewards call these notifications
    // after confirming a real defeat. Research/tale reading never grants access.
    public sealed class JungleProgression : GameComponent
    {
        private bool hardmode;
        private bool wallTalesAwarded;
        private bool planteraDefeated;
        private bool golemDefeated;

        public JungleProgression(Game game) { }

        public static bool Hardmode => Current.Game?.GetComponent<JungleProgression>()?.hardmode == true;
        public static bool PlanteraDefeated => Current.Game?.GetComponent<JungleProgression>()?.planteraDefeated == true;
        public static bool GolemDefeated => Current.Game?.GetComponent<JungleProgression>()?.golemDefeated == true;

        public static void NotifyWallOfFleshDefeated()
        {
            JungleProgression progress = Current.Game?.GetComponent<JungleProgression>();
            if (progress != null) progress.hardmode = true;
        }

        internal static void TryAwardWallTales(Map map, int encounterId, IntVec3 cell)
        {
            JungleProgression progress = Current.Game.GetComponent<JungleProgression>();
            if (!progress.wallTalesAwarded)
                progress.wallTalesAwarded = BossRewardTableDefOf.RC_Reward_WallOfFleshLore.TryAward(
                    map, encounterId, cell, placeImmediately: true);
        }

        public static void NotifyPlanteraDefeated(Map map, IntVec3 rewardCell)
        {
            JungleProgression progress = Current.Game?.GetComponent<JungleProgression>();
            if (progress == null) return;
            progress.hardmode = true;
            progress.planteraDefeated = true;
            SupplyDungeonKeys();
            if (map == null || map.Disposed || !rewardCell.InBounds(map)) return;
            Thing key = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_TempleKey"));
            GenPlace.TryPlaceThing(key, rewardCell, map, ThingPlaceMode.Near);
        }

        public static void NotifyGolemDefeated()
        {
            JungleProgression progress = Current.Game?.GetComponent<JungleProgression>();
            if (progress == null) return;
            progress.hardmode = true;
            progress.planteraDefeated = true;
            progress.golemDefeated = true;
            SupplyDungeonKeys();
        }

        private static void SupplyDungeonKeys()
        {
            foreach (Map dungeon in Find.Maps)
                if (dungeon.Parent is DungeonSite) dungeon.GetComponent<DungeonLoot>().SupplyKeys();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref hardmode, "rcJungleHardmode");
            Scribe_Values.Look(ref wallTalesAwarded, "rcWallTalesAwarded");
            Scribe_Values.Look(ref planteraDefeated, "rcJunglePlanteraDefeated");
            Scribe_Values.Look(ref golemDefeated, "rcJungleGolemDefeated");
        }

        [DebugAction("Rim Calamity", "Jungle: simulate Wall of Flesh defeat", actionType = DebugActionType.Action,
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DebugHardmode()
        {
            NotifyWallOfFleshDefeated();
            Messages.Message("RC_JungleProgression_DebugHardmode".Translate(), MessageTypeDefOf.TaskCompletion, false);
        }

        [DebugAction("Rim Calamity", "Jungle: simulate Plantera defeat + key", actionType = DebugActionType.ToolMap,
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DebugPlantera()
        {
            NotifyPlanteraDefeated(Find.CurrentMap, UI.MouseCell());
            Messages.Message("RC_JungleProgression_DebugPlantera".Translate(), MessageTypeDefOf.TaskCompletion, false);
        }

        [DebugAction("Rim Calamity", "Jungle: simulate Golem defeat", actionType = DebugActionType.Action,
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DebugGolem()
        {
            NotifyGolemDefeated();
            Messages.Message("RC_JungleProgression_DebugGolem".Translate(), MessageTypeDefOf.TaskCompletion, false);
        }
    }
}
