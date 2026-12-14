using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    /// <summary>
    /// Optional interface for bosses that can exist on a map in a dormant/non-combat state
    /// (for example, a sleeping Giant Clam) before the encounter actually starts.
    /// </summary>
    public interface IConditionalBossEncounter
    {
        bool IsBossBattleActive { get; }
    }
    /// <summary>
    /// Data-driven list of pawn kinds and things that count as an active boss encounter.
    /// Kinds listed here trigger the boss battle buff for player pawns on the same map.
    /// Old Gods bosses are detected through their existing DefModExtension_OldGodKind.
    /// </summary>
    public sealed class BossBattleDef : Def
    {
        public List<PawnKindDef> kinds = new List<PawnKindDef>();
        public List<ThingDef> things = new List<ThingDef>();
    }

    public static class RCBossBattle
    {
        public const string BuffDefName = "RC_BossBattleFocus";
        private static float nextGlobalCheckTime = -1f;
        private static bool cachedAnyBossActive;

        private static BossBattleDef Settings =>
            DefDatabase<BossBattleDef>.GetNamedSilentFail("RC_BossBattles");

        public static HediffDef BuffDef =>
            DefDatabase<HediffDef>.GetNamedSilentFail(BuffDefName);

        /// <summary>
        /// True while any active RC or Old Gods boss encounter exists on any loaded map.
        /// Cached briefly in real time so GUI code can poll safely even while paused.
        /// </summary>
        public static bool AnyBossActive()
        {
            if (Current.Game == null || Find.Maps == null)
            {
                cachedAnyBossActive = false;
                return false;
            }
            float now = Time.realtimeSinceStartup;
            if (now < nextGlobalCheckTime) return cachedAnyBossActive;
            nextGlobalCheckTime = now + .2f;
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                if (BossPresent(maps[i]))
                {
                    cachedAnyBossActive = true;
                    return true;
                }
            }
            cachedAnyBossActive = false;
            return false;
        }

        /// <summary>
        /// True while any registered boss pawn or encounter core is spawned on the map.
        /// </summary>
        public static bool BossPresent(Map map)
        {
            if (map == null || map.Disposed || map.mapPawns == null) return false;
            BossBattleDef config = Settings;
            List<PawnKindDef> kinds = config?.kinds;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed || pawn.kindDef == null) continue;
                if (pawn is IConditionalBossEncounter conditional && !conditional.IsBossBattleActive) continue;
                if (kinds != null && kinds.Contains(pawn.kindDef)) return true;
                // Shared by Old Gods bosses and the RC bosses that use the old-god extension
                if (pawn.kindDef.HasModExtension<DefModExtension_OldGodKind>()) return true;
            }

            List<ThingDef> things = config?.things;
            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    ThingDef def = things[i];
                    if (def == null) continue;
                    List<Thing> spawned = map.listerThings.ThingsOfDef(def);
                    for (int j = 0; j < spawned.Count; j++)
                    {
                        Thing thing = spawned[j];
                        if (thing != null && !thing.Destroyed && thing.Spawned) return true;
                    }
                }
            }
            return false;
        }

        public static bool EligiblePawn(Pawn pawn, Faction player)
        {
            return pawn != null && !pawn.Dead && !pawn.Destroyed && pawn.Spawned &&
                   pawn.Faction == player && pawn.RaceProps.Humanlike &&
                   pawn.health?.hediffSet != null;
        }
    }

    /// <summary>
    /// Adds one shared combat hediff to every colonist while a boss is present on
    /// their map, and removes it as soon as the encounter leaves the map.
    /// </summary>
    public sealed class BossBattleAura : MapComponent
    {
        private const int CheckIntervalTicks = 30;
        private int nextCheckTick = -1;

        public BossBattleAura(Map map) : base(map) { }

        public override void MapComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now < nextCheckTick) return;
            nextCheckTick = now + CheckIntervalTicks;
            TickAura();
        }

        private void TickAura()
        {
            Faction player = Faction.OfPlayerSilentFail;
            if (player == null) return;
            List<Pawn> players = map.mapPawns.SpawnedPawnsInFaction(player);
            if (players.Count == 0) return;
            HediffDef def = RCBossBattle.BuffDef;
            if (def == null) return;
            bool bossPresent = RCBossBattle.BossPresent(map);
            for (int i = 0; i < players.Count; i++)
            {
                Pawn pawn = players[i];
                if (!RCBossBattle.EligiblePawn(pawn, player)) continue;
                if (bossPresent) EnsureBuff(pawn, def);
                else RemoveBuff(pawn, def);
            }
        }

        private static void EnsureBuff(Pawn pawn, HediffDef def)
        {
            if (pawn.health.hediffSet.GetFirstHediffOfDef(def) != null) return;
            pawn.health.AddHediff(HediffMaker.MakeHediff(def, pawn));
        }

        private static void RemoveBuff(Pawn pawn, HediffDef def)
        {
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = hediffs.Count - 1; i >= 0; i--)
                if (hediffs[i].def == def)
                    pawn.health.RemoveHediff(hediffs[i]);
        }
    }

    /// <summary>
    /// The buff is map-bound: if its pawn leaves the map (caravan, pod, etc.)
    /// the hediff removes itself instead of leaking into an off-map encounter.
    /// </summary>
    public sealed class Hediff_BossBattleAura : Hediff
    {
        public override bool ShouldRemove =>
            base.ShouldRemove || pawn == null || pawn.MapHeld == null;
    }
}
