using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class AccessoryCraftGate : DefModExtension
    {
        public List<string> anyOfRewardTables;
    }

    // Unlike the map reward ledger, this survives abandoning expedition maps.
    // Research is consulted only while importing a save predating this component.
    public sealed class AccessoryCraftProgress : GameComponent
    {
        private const string LegacyEvilPair = "legacy:anyEaterOrBrain";
        private const string LegacyAerialitePair = "legacy:anyHiveMindOrPerforators";
        private readonly Game game;
        private HashSet<string> victories = new(StringComparer.Ordinal);
        private bool legacyMigrationComplete;
        private bool migrationPending;

        private static readonly (string research, string reward)[] LegacyResearch =
        {
            ("HORG_Research_KingSlime", "RC_Reward_KingSlime"),
            ("HORG_Research_DesertScourge", "RC_Reward_DesertScourge"),
            ("HORG_Research_EyeOfCthulhu", "RC_Reward_EyeOfCthulhu"),
            ("HORG_Research_Crabulon", "RC_Reward_Crabulon"),
            ("HORG_Research_EaterOfWorlds", "RC_Reward_EaterOfWorlds"),
            ("HORG_Research_BrainOfCthulhu", "RC_Reward_BrainOfCthulhu"),
            ("HORG_Research_HiveMind", "RC_Reward_HiveMind"),
            ("HORG_Research_PerforatorHive", "RC_Reward_Perforators"),
            ("HORG_Research_QueenBee", "RC_Reward_QueenBee"),
            ("RC_SkeletronTaleResearch", "RC_Reward_Skeletron"),
            ("RC_SlimeGodTaleResearch", "RC_Reward_SlimeGod")
        };

        public AccessoryCraftProgress(Game game) { this.game = game; }
        public static AccessoryCraftProgress Current => Verse.Current.Game?.GetComponent<AccessoryCraftProgress>();

        public void NotifyVictory(string rewardTable)
        {
            if (string.IsNullOrEmpty(rewardTable)) return;
            victories.Add(CanonicalTable(rewardTable));
        }

        public bool HasVictory(string rewardTable) => !string.IsNullOrEmpty(rewardTable) &&
            victories.Contains(CanonicalTable(rewardTable));

        private static string CanonicalTable(string table) => table switch
        {
            "RC_Reward_SkeletronRematch" => "RC_Reward_Skeletron",
            "RC_Reward_WallOfFleshLore" => "RC_Reward_WallOfFleshEquipment",
            _ => table
        };

        public bool AnyVictory(IReadOnlyList<string> alternatives)
        {
            if (migrationPending) MigrateLegacyOnce();
            if (alternatives == null || alternatives.Count == 0) return false;
            bool eater = false, brain = false, hive = false, perforators = false;
            for (int i = 0; i < alternatives.Count; i++)
            {
                string table = alternatives[i];
                if (HasVictory(table)) return true;
                eater |= table == "RC_Reward_EaterOfWorlds";
                brain |= table == "RC_Reward_BrainOfCthulhu";
                hive |= table == "RC_Reward_HiveMind";
                perforators |= table == "RC_Reward_Perforators";
            }
            // Old combined flags cannot identify which boss died. Preserve the OR
            // milestone without fabricating either individual boss's defeat.
            return eater && brain && victories.Contains(LegacyEvilPair) ||
                hive && perforators && victories.Contains(LegacyAerialitePair);
        }

        public static AccessoryCraftGate GateFor(RecipeDef recipe)
        {
            var direct = recipe?.GetModExtension<AccessoryCraftGate>();
            if (direct != null) return direct;
            // recipeMaker-generated recipes retain their existing IDs and costs.
            return recipe?.products is { Count: 1 } products ?
                products[0].thingDef?.GetModExtension<AccessoryCraftGate>() : null;
        }

        public static bool IsUnlocked(RecipeDef recipe)
        {
            AccessoryCraftGate gate = GateFor(recipe);
            return gate == null || Current?.AnyVictory(gate.anyOfRewardTables) == true;
        }

        public override void StartedNewGame()
        {
            legacyMigrationComplete = true;
            migrationPending = false;
        }

        public override void LoadedGame()
        {
            if (legacyMigrationComplete) return;
            migrationPending = true;
            // Other components restore their old milestone flags during loading.
            // No recurring map scan or GameComponentTick is required afterwards.
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (ReferenceEquals(game, Verse.Current.Game)) MigrateLegacyOnce();
            });
        }

        private void MigrateLegacyOnce()
        {
            if (legacyMigrationComplete) { migrationPending = false; return; }
            foreach (Map map in Find.Maps)
            {
                if (map.Disposed) continue;
                BossRewardQueue ledger = map.GetComponent<BossRewardQueue>();
                if (ledger == null) continue;
                foreach (BossRewardTableDef table in DefDatabase<BossRewardTableDef>.AllDefsListForReading)
                    if (ledger.HasSettledTable(table.defName)) NotifyVictory(table.defName);
            }
            foreach (var entry in LegacyResearch)
                if (DefDatabase<ResearchProjectDef>.GetNamedSilentFail(entry.research)?.IsFinished == true)
                    NotifyVictory(entry.reward);
            if (SummonerLootProgress.DesertScourgeDefeated) NotifyVictory("RC_Reward_DesertScourge");
            if (SkeletronProgression.Defeated) NotifyVictory("RC_Reward_Skeletron");
            if (game.GetComponent<SunkenSeaFaunaProgress>()?.GiantClamDefeated == true)
                NotifyVictory("RC_Reward_GiantClam");
            if (game.GetComponent<AbyssNetwork>()?.SlimeGodDefeated == true)
                NotifyVictory("RC_Reward_SlimeGod");
            if (JungleProgression.Hardmode) NotifyVictory("RC_Reward_WallOfFleshEquipment");
            var events = game.GetComponent<PrehardEventWorld>();
            if (events?.EyeDefeated == true) NotifyVictory("RC_Reward_EyeOfCthulhu");
            if (events?.EvilDefeated == true || game.GetComponent<OldOnesArmyProgress>()?.Unlocked == true)
                victories.Add(LegacyEvilPair);
            if (SkyAerialiteProgression.Unlocked) victories.Add(LegacyAerialitePair);
            legacyMigrationComplete = true;
            migrationPending = false;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref victories, "rcAccessoryCraftVictories", LookMode.Value);
            Scribe_Values.Look(ref legacyMigrationComplete, "rcAccessoryCraftMigrationComplete");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                victories ??= new HashSet<string>(StringComparer.Ordinal);
                victories.RemoveWhere(string.IsNullOrEmpty);
            }
        }
    }

    public sealed class RecipeWorker_AccessoryCraftGate : RecipeWorker
    {
        public override bool AvailableOnNow(Thing thing, BodyPartRecord part = null) =>
            base.AvailableOnNow(thing, part) && AccessoryCraftProgress.IsUnlocked(recipe);

        public override AcceptanceReport AvailableReport(Thing thing, BodyPartRecord part = null) =>
            AccessoryCraftProgress.IsUnlocked(recipe) ? base.AvailableReport(thing, part) :
                "需要先击败此配方对应阶段的 Boss；击败后会在工匠作坊直接解锁";
    }

    [StaticConstructorOnStartup]
    internal static class AccessoryCraftProgressHooks
    {
        static AccessoryCraftProgressHooks()
        {
            var harmony = new Harmony("cross.rimcalamity.accessoryCraftProgress");
            harmony.Patch(AccessTools.Method(typeof(BossRewardQueue), "TryAward"),
                postfix: new HarmonyMethod(typeof(AccessoryCraftProgressHooks), nameof(Awarded)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(RecipeDef), nameof(RecipeDef.AvailableNow)),
                postfix: new HarmonyMethod(typeof(AccessoryCraftProgressHooks), nameof(RecipeAvailable)));
            // recipeMaker recipes use the native worker. Cover existing bills
            // without replacing their worker class or generated recipe IDs.
            harmony.Patch(AccessTools.Method(typeof(RecipeWorker), nameof(RecipeWorker.AvailableOnNow)),
                postfix: new HarmonyMethod(typeof(AccessoryCraftProgressHooks), nameof(WorkerAvailable)));
        }

        private static void Awarded(BossRewardTableDef __0, bool __result)
        {
            if (__result) AccessoryCraftProgress.Current?.NotifyVictory(__0?.defName);
        }

        private static void RecipeAvailable(RecipeDef __instance, ref bool __result)
        {
            if (__result && !AccessoryCraftProgress.IsUnlocked(__instance)) __result = false;
        }

        private static void WorkerAvailable(RecipeWorker __instance, ref bool __result)
        {
            if (__result && !AccessoryCraftProgress.IsUnlocked(__instance.recipe)) __result = false;
        }
    }
}
