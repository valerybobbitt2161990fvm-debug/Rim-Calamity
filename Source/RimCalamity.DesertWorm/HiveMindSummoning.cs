using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class HiveMindEncounter : MapComponent
    {
        internal const string BossKind = "RC_HiveMindKind";
        private const int CheckInterval = 180;
        private const int PreferredArrivalDistance = 24;
        private const int MinimumPreferredDistance = 18;

        private sealed class Branch
        {
            public readonly string TriggerDef;
            public readonly string KindDef;
            public readonly Color Dust;

            public Branch(string triggerDef, string kindDef, Color dust)
            {
                TriggerDef = triggerDef;
                KindDef = kindDef;
                Dust = dust;
            }

            public string Text(string suffix) => (TriggerDef + "_" + suffix).Translate();
        }

        private static readonly Branch Corruption = new Branch("RC_HiveTumor", BossKind,
            new Color(.47f, .29f, .62f));
        private static readonly Branch Crimson = new Branch("RC_PerforatorCyst", "RC_PerforatorHiveKind",
            new Color(.72f, .20f, .23f));
        private enum SurfaceRoll { Unrolled, Absent, Present }

        private HiveTumor tumor;
        private IntVec3 pending = IntVec3.Invalid;
        private string pendingTrigger;
        private int nextCheck;
        private SurfaceRoll surfaceRoll;
        private bool surfaceTriggerPlaced;

        public HiveMindEncounter(Map map) : base(map) { }

        private Branch SurfaceBranch => map.IsPocketMap ? null : map.Biome?.defName switch
        {
            EvilSurfacePylon.CrimsonBiome => Crimson,
            EvilSurfacePylon.CorruptionBiome => Corruption,
            _ => null
        };
        private Branch LegacyPendingBranch => SurfaceBranch ??
            (EvilCavernUtility.AppliesTo(map) && !EvilCavernUtility.IsCrimson(map) ? Corruption : null);

        private static Branch BranchForTrigger(string defName) => defName switch
        {
            "RC_HiveTumor" => Corruption,
            "RC_PerforatorCyst" => Crimson,
            _ => null
        };

        internal bool ActiveOrPending => pending.IsValid || ActiveBoss;

        internal bool ActiveBoss
        {
            get
            {
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    if (!pawn.Dead && (pawn.kindDef?.defName == Corruption.KindDef ||
                        pawn.kindDef?.defName == Crimson.KindDef)) return true;
                return false;
            }
        }

        private bool AnotherEncounter
        {
            get
            {
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    if (pawn is EvilBossPawn { Dead: false, ShowBossBar: true }) return true;
                return false;
            }
        }

        internal AcceptanceReport CanChallenge(ThingDef trigger)
        {
            if (BranchForTrigger(trigger?.defName) == null) return false;
            if (ActiveOrPending || AnotherEncounter) return "RC_HiveTumor_OtherBoss".Translate().ToString();
            return true;
        }

        internal bool QueueChallenge(IntVec3 cell, ThingDef trigger)
        {
            if (!cell.InBounds(map) || !CanChallenge(trigger).Accepted) return false;
            pending = cell;
            pendingTrigger = trigger.defName;
            tumor = null;
            nextCheck = Find.TickManager.TicksGame + 1;
            return true;
        }

        internal static bool RollSurfaceTrigger(int worldSeed, int mapId) =>
            Rand.ChanceSeeded(.5f, Gen.HashCombineInt(Gen.HashCombineInt(worldSeed, mapId), 83261110));

        public override void MapGenerated()
        {
            Branch branch = SurfaceBranch;
            if (branch == null || surfaceRoll != SurfaceRoll.Unrolled) return;
            surfaceRoll = RollSurfaceTrigger(Find.World.info.Seed, map.uniqueID) ? SurfaceRoll.Present : SurfaceRoll.Absent;
            if (surfaceRoll == SurfaceRoll.Present) TryPlaceSurfaceTrigger(branch, MapGenerator.PlayerStartSpot);
        }

        public override void MapComponentTick()
        {
            if (!pending.IsValid && (surfaceRoll != SurfaceRoll.Present || surfaceTriggerPlaced)) return;
            int now = Find.TickManager.TicksGame;
            if (now < nextCheck) return;
            nextCheck = now + CheckInterval;
            if (pending.IsValid)
            {
                Branch branch = BranchForTrigger(pendingTrigger) ?? LegacyPendingBranch;
                if (branch != null) TrySpawnBoss(branch);
                else ClearPending();
                return;
            }
            if (SurfaceBranch is Branch surface) TryPlaceSurfaceTrigger(surface, map.Center);
        }

        private void TryPlaceSurfaceTrigger(Branch branch, IntVec3 fallbackStart)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(branch.TriggerDef);
            if (def == null) return;
            foreach (Thing existing in map.listerThings.ThingsOfDef(def))
                if (existing is HiveTumor trigger && trigger.Spawned)
                {
                    tumor = trigger;
                    surfaceTriggerPlaced = true;
                    return;
                }

            IntVec3 start = EvilCavernPortal.FindSurfaceEntrance(map)?.Position ?? fallbackStart;
            if (!start.InBounds(map) || !start.Standable(map)) start = map.Center;
            if (!start.Standable(map))
            {
                start = FindClearCell(start, 30);
                if (!start.IsValid) return;
            }
            IntVec3 offset = new IntVec3(branch == Crimson ? 27 : -27, 0, 19);
            IntVec3 cell = FindClearCell(start + offset, 24, start, 12);
            if (!cell.IsValid) cell = FindClearCell(start, 48, start, 7);
            if (!cell.IsValid) cell = FindClearCell(start, 48, start, 4, clearance: 1);
            if (!cell.IsValid) return;
            tumor = (HiveTumor)GenSpawn.Spawn(def, cell, map);
            surfaceTriggerPlaced = tumor.Spawned;
        }

        private void TrySpawnBoss(Branch branch)
        {
            // A save or extension can advance the pawn spawn before the ledger is finished.
            if (ActiveBoss)
            {
                ClearPending();
                return;
            }
            if (AnotherEncounter) return;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail(branch.KindDef);
            if (kind == null) return;
            IntVec3 cell = FindBossArrival();
            if (!cell.IsValid) return;
            try
            {
                Pawn boss = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
                GenSpawn.Spawn(boss, cell, map, Rot4.South);
                if (!boss.Spawned) return;
                ClearPending();
                if (map.flecks != null)
                    FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), map, 2f, branch.Dust);
                Find.LetterStack.ReceiveLetter(branch.Text("AlertTitle"), branch.Text("AlertText"),
                    LetterDefOf.ThreatBig, boss);
            }
            catch (Exception error)
            {
                Log.ErrorOnce("[Rim Calamity] " + branch.KindDef + " arrival failed: " + error,
                    GenText.StableStringHash(branch.KindDef));
            }
        }

        private void ClearPending()
        {
            pending = IntVec3.Invalid;
            pendingTrigger = null;
        }

        internal static int ArrivalDistanceScore(int nearestSquared)
        {
            int preferredSquared = PreferredArrivalDistance * PreferredArrivalDistance;
            int minimumSquared = MinimumPreferredDistance * MinimumPreferredDistance;
            return nearestSquared >= minimumSquared
                ? -Math.Abs(nearestSquared - preferredSquared)
                : int.MinValue / 2 + nearestSquared;
        }

        private IntVec3 FindBossArrival()
        {
            var colonistCells = new List<IntVec3>();
            var reachableFrom = new List<IntVec3>();
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
            {
                if (pawn.Dead) continue;
                colonistCells.Add(pawn.Position);
                if (!pawn.Downed) reachableFrom.Add(pawn.Position);
            }
            if (colonistCells.Count == 0) colonistCells.Add(pending);
            if (reachableFrom.Count == 0)
            {
                IntVec3 anchor = pending.InBounds(map) && pending.Standable(map) ? pending : FindClearCell(pending, 24, clearance: 1);
                if (!anchor.IsValid) return IntVec3.Invalid;
                reachableFrom.Add(anchor);
            }

            var traverse = TraverseParms.For(TraverseMode.PassDoors);
            IntVec3 best = IntVec3.Invalid;
            int bestScore = int.MinValue;
            int bestTriggerDistance = -1;
            foreach (IntVec3 candidate in map.AllCells)
            {
                if (candidate == pending) continue;
                int nearestSquared = int.MaxValue;
                foreach (IntVec3 colonist in colonistCells)
                    nearestSquared = Math.Min(nearestSquared, candidate.DistanceToSquared(colonist));

                int score = ArrivalDistanceScore(nearestSquared);
                int triggerDistance = candidate.DistanceToSquared(pending);
                if (score < bestScore || score == bestScore && triggerDistance <= bestTriggerDistance ||
                    !Clear(candidate, 1)) continue;

                foreach (IntVec3 anchor in reachableFrom)
                {
                    if (!map.reachability.CanReach(anchor, candidate, PathEndMode.OnCell, traverse)) continue;
                    best = candidate;
                    bestScore = score;
                    bestTriggerDistance = triggerDistance;
                    break;
                }
            }
            return best;
        }

        private IntVec3 FindClearCell(IntVec3 center, int radius, IntVec3? reachableFrom = null,
            int startSpacing = 0, int clearance = 2)
        {
            IntVec3 best = IntVec3.Invalid;
            int bestDistance = int.MaxValue;
            foreach (IntVec3 cell in CellRect.CenteredOn(center, radius).ClipInsideMap(map))
            {
                int distance = center.DistanceToSquared(cell);
                if (distance >= bestDistance || !Clear(cell, clearance)) continue;
                if (reachableFrom is { IsValid: true } entry && (entry.DistanceToSquared(cell) < startSpacing * startSpacing ||
                    !map.reachability.CanReach(entry, cell, PathEndMode.OnCell, TraverseParms.For(TraverseMode.PassDoors)))) continue;
                if (distance == 0) return cell;
                best = cell;
                bestDistance = distance;
            }
            return best;
        }

        private bool Clear(IntVec3 center, int clearance)
        {
            foreach (IntVec3 cell in CellRect.CenteredOn(center, clearance))
                if (!EvilBossPawn.Open(cell, map) || cell.GetFirstPawn(map) != null) return false;
            return true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref tumor, "rcHiveTumor");
            Scribe_Values.Look(ref pending, "rcHivePendingArrival", IntVec3.Invalid);
            Scribe_Values.Look(ref pendingTrigger, "rcEvilPendingTrigger");
            Scribe_Values.Look(ref nextCheck, "rcHiveNextCheck");
            Scribe_Values.Look(ref surfaceRoll, "rcEvilSurfaceTriggerRoll");
            Scribe_Values.Look(ref surfaceTriggerPlaced, "rcEvilSurfaceTriggerPlaced");
        }
    }

    public sealed class HiveTumor : Building
    {
        private int nextRejectedHit;

        private static bool PlayerDamage(DamageInfo? damage) =>
            damage?.Instigator?.Faction is Faction faction && faction == Faction.OfPlayer;

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (Spawned)
            {
                bool fromPlayer = PlayerDamage(dinfo);
                AcceptanceReport report = Map.GetComponent<HiveMindEncounter>()?.CanChallenge(def) ?? false;
                if (!fromPlayer || !report.Accepted)
                {
                    absorbed = true;
                    int now = Find.TickManager.TicksGame;
                    if (fromPlayer && now >= nextRejectedHit && !report.Reason.NullOrEmpty())
                    {
                        nextRejectedHit = now + 180;
                        Messages.Message(report.Reason, this, MessageTypeDefOf.RejectInput, false);
                    }
                    return;
                }
            }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            Map map = Map;
            IntVec3 cell = Position;
            bool playerDamage = Spawned && PlayerDamage(dinfo);
            base.Kill(dinfo, exactCulprit);
            if (playerDamage && Destroyed) map.GetComponent<HiveMindEncounter>()?.QueueChallenge(cell, def);
        }
    }

    public sealed class CompProperties_RuptureHiveTumor : CompProperties_UseEffect
    {
        public CompProperties_RuptureHiveTumor() => compClass = typeof(CompUseEffect_RuptureHiveTumor);
    }

    public sealed class CompUseEffect_RuptureHiveTumor : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            if (pawn?.Faction != Faction.OfPlayer || !parent.Spawned || pawn.Map != parent.Map)
                return "RC_HiveTumor_NeedColonist".Translate().ToString();
            if (pawn.WorkTagIsDisabled(WorkTags.Violent)) return "RC_HiveTumor_NeedViolent".Translate().ToString();
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            return parent.Map.GetComponent<HiveMindEncounter>()?.CanChallenge(parent.def) ?? false;
        }

        public override void DoEffect(Pawn usedBy)
        {
            if (!CanBeUsedBy(usedBy).Accepted) return;
            if (parent.Map.GetComponent<HiveMindEncounter>().QueueChallenge(parent.Position, parent.def))
                parent.Destroy(DestroyMode.Vanish);
        }
    }
}
