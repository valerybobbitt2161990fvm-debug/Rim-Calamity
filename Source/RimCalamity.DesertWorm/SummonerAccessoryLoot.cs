using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // This world flag outlives the disposable dunes map. Older saves recover it
    // from the Desert Scourge tale/research or its unique victory rewards.
    public sealed class SummonerLootProgress : GameComponent
    {
        private bool desertScourgeDefeated;
        public SummonerLootProgress(Game game) { }
        public static bool DesertScourgeDefeated =>
            Current.Game?.GetComponent<SummonerLootProgress>()?.desertScourgeDefeated == true ||
            DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_DesertScourge")?.IsFinished == true;

        public static void NotifyDesertScourgeDefeated()
        {
            var progress = Current.Game?.GetComponent<SummonerLootProgress>();
            if (progress != null) progress.desertScourgeDefeated = true;
        }

        public override void LoadedGame()
        {
            if (desertScourgeDefeated) return;
            if (DefDatabase<ResearchProjectDef>.GetNamedSilentFail("HORG_Research_DesertScourge")?.IsFinished == true)
            { desertScourgeDefeated = true; return; }
            var held = new List<Thing>();
            foreach (Map map in Find.Maps)
            {
                if (map.listerThings.AllThings.Exists(IsVictoryReward) ||
                    map.GetComponent<BossRewardQueue>()?.HasPending("HORG_Tale_DesertWorm") == true)
                { desertScourgeDefeated = true; return; }
                ThingOwnerUtility.GetAllThingsRecursively(map, ThingRequest.ForGroup(ThingRequestGroup.Everything),
                    held, allowUnreal: false, alsoGetSpawnedThings: false);
                if (held.Exists(IsVictoryReward)) { desertScourgeDefeated = true; return; }
                held.Clear();
            }
            foreach (var worldObject in Find.WorldObjects.AllWorldObjects)
            {
                if (worldObject is not IThingHolder holder) continue;
                ThingOwnerUtility.GetAllThingsRecursively(holder, held, allowUnreal: false);
                if (held.Exists(IsVictoryReward)) { desertScourgeDefeated = true; return; }
                held.Clear();
            }
        }

        private static bool IsVictoryReward(Thing thing)
        {
            if (thing is MinifiedThing packed) thing = packed.InnerThing;
            return thing?.def?.defName is "HORG_Tale_DesertWorm" or "RC_DesertWormRelic" or "HORG_DesertWormCarapace";
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref desertScourgeDefeated, "rcSummonerDesertScourgeDefeated");
        }
    }

    public static class SummonerAccessoryLoot
    {
        public static void DropWulfrumExtras(Map map, IntVec3 cell, DamageInfo? killingDamage)
        {
            var config = SummonerAccessoryUtility.Config("RC_WulfrumBattery");
            if (config == null || map == null) return;
            if (Rand.Chance(config.dropChance)) Drop(map, cell, "RC_WulfrumBattery");
            Thing source = killingDamage?.Instigator;
            if (source is Projectile projectile) source = projectile.Launcher;
            Pawn owner = source as Pawn ?? (source as SummonedSlime)?.Owner;
            if (SummonerAccessoryUtility.HasWulfrumBattery(owner) && Rand.Chance(config.extraScrapChance))
                Drop(map, cell, "RC_WulfrumMetalScrap");
        }

        public static void DropGhostBellLoot(Pawn bell, Map map, IntVec3 cell)
        {
            // The harmless baby is a separate PawnKind and never drops this accessory.
            if (map == null || bell?.kindDef?.defName != "RC_GhostBell" || !SummonerLootProgress.DesertScourgeDefeated) return;
            var config = SummonerAccessoryUtility.Config("RC_VoltaicJelly");
            if (config != null && Rand.Chance(config.dropChance)) Drop(map, cell, "RC_VoltaicJelly");
        }

        private static void Drop(Map map, IntVec3 cell, string name)
        {
            var item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(name));
            // The shared reward queue persists a blocked placement instead of losing it.
            if (GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near))
                item.SetForbidden(false, false);
            else
                map.GetComponent<BossRewardQueue>().RestorePending(new PendingBossReward
                { defName = name, count = 1, cell = cell, remaining = item, prepared = true });
        }
    }
}
