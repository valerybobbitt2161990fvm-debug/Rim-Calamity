using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class SkyAerialiteProgression : GameComponent
    {
        private const string DormantOre = "RC_UnenchantedAerialiteOreRock";
        private const string AerialiteOre = "RC_AerialiteOreRock";
        private static readonly System.Reflection.FieldInfo MiningYieldProgress =
            AccessTools.Field(typeof(Mineable), "yieldPct");

        private bool unlocked;
        private bool refreshDeposits;

        internal static bool Unlocked => Current.Game?.GetComponent<SkyAerialiteProgression>()?.unlocked == true;

        public SkyAerialiteProgression(Game game) { }

        internal static void NotifyEvilBossDefeated() => Current.Game?.GetComponent<SkyAerialiteProgression>()?.Unlock();

        private void Unlock()
        {
            if (unlocked) return;
            unlocked = true;
            refreshDeposits = true;
            Find.LetterStack.ReceiveLetter("RC_SkyAerialite_UnlockTitle".Translate(),
                "RC_SkyAerialite_UnlockText".Translate(), LetterDefOf.PositiveEvent);
        }

        public override void LoadedGame()
        {
            if (!unlocked && HasPriorVictory()) Unlock();
            refreshDeposits = unlocked;
        }

        public override void GameComponentTick()
        {
            if (!refreshDeposits) return;
            refreshDeposits = false;
            ThingDef dormant = DefDatabase<ThingDef>.GetNamed(DormantOre);
            ThingDef aerialite = DefDatabase<ThingDef>.GetNamed(AerialiteOre);
            foreach (Map map in Find.Maps)
            {
                if (map.Disposed || map.Parent?.MapGeneratorDef?.defName != "RC_SkyIslandPocket") continue;
                foreach (Thing thing in map.listerThings.ThingsOfDef(dormant).ToArray())
                {
                    if (thing is not Mineable { Spawned: true } deposit) continue;
                    EnchantDeposit(deposit, aerialite, map);
                }
            }
        }

        private static void EnchantDeposit(Mineable deposit, ThingDef aerialite, Map map)
        {
            IntVec3 cell = deposit.Position;
            Designation miningOrder = map.designationManager.DesignationAt(cell, DesignationDefOf.Mine);
            var charged = (Mineable)ThingMaker.MakeThing(aerialite);
            charged.HitPoints = Math.Clamp(deposit.HitPoints, 1, charged.MaxHitPoints);
            // Native mining tracks the cumulative yield independently from hit points.
            if (MiningYieldProgress != null)
                MiningYieldProgress.SetValue(charged, MiningYieldProgress.GetValue(deposit));
            deposit.Destroy(DestroyMode.Vanish);
            GenSpawn.Spawn(charged, cell, map);
            if (miningOrder != null && map.designationManager.DesignationAt(cell, DesignationDefOf.Mine) == null)
                map.designationManager.AddDesignation(miningOrder);
        }

        private static bool HasPriorVictory()
        {
            if (DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_HiveMind")?.IsFinished == true ||
                DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_PerforatorHive")?.IsFinished == true)
                return true;

            var heldThings = new List<Thing>();
            foreach (Map map in Find.Maps)
            {
                if (map.GetComponent<EvilBossRewards>()?.HasPendingSkyAerialiteDefeat == true ||
                    map.listerThings.AllThings.Exists(IsVictoryReward)) return true;

                ThingOwnerUtility.GetAllThingsRecursively(map, ThingRequest.ForGroup(ThingRequestGroup.Everything),
                    heldThings, allowUnreal: false, alsoGetSpawnedThings: false);
                if (heldThings.Exists(IsVictoryReward)) return true;
                heldThings.Clear();
            }
            return false;
        }

        private static bool IsVictoryReward(Thing thing)
        {
            if (thing is MinifiedThing packed) thing = packed.InnerThing;
            return thing?.def?.defName is "HORG_Tale_HiveMind" or "HORG_Tale_PerforatorHive" or
                "RC_HiveMindRelic" or "RC_PerforatorHiveRelic";
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref unlocked, "rcSkyAerialiteUnlocked");
        }
    }
}
