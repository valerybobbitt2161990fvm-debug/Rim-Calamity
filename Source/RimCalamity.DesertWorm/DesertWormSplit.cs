using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed partial class DesertWorm
    {
        // 0 = original fight, 1 = concealed while minions live, 2 = resumed.
        private int splitState;
        private bool splitPrepared;
        private int minionsCreated;
        private List<DesertWorm> minions = new List<DesertWorm>();
        private DesertWorm master;
        internal bool Hidden => splitState == 1;

        private bool TickSplitPhase()
        {
            if (IsMinion)
            {
                if (master != null && (master.Dead || master.Destroyed))
                {
                    Destroy(DestroyMode.Vanish);
                    return true;
                }
                return false;
            }

            if (!CanSplitAtHalfHealth)
                return false;

            // Existing saves below half health enter the same one-time transition.
            if (splitState == 0 && CurrentBossHealth <= MaxBossHealth * 0.5f)
                splitState = 1;
            if (!Hidden)
                return false;

            if (!splitPrepared)
            {
                CancelLeap();
                jobs.StopAll();
                pather.StopDead();
                ReleaseAttackers();
                foreach (DesertWormHitbox part in hitboxes)
                    if (part?.Spawned == true) part.Destroy();
                hitboxes.Clear();
                Find.Selector.Deselect(this);
                FleckMaker.ThrowDustPuff(DrawPos, Map, 3f);
                splitPrepared = true;
            }

            while (minionsCreated < 2)
            {
                PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("HORG_DesertWormMinion");
                IntVec3 cell = CellFinder.RandomClosewalkCellNear(Position, Map, 12);
                var child = (DesertWorm)PawnGenerator.GeneratePawn(kind, Faction);
                child.master = this;
                child.SetEncounterDifficulty(EncounterDifficulty);
                GenSpawn.Spawn(child, cell, Map, new Rot4(Rand.Range(0, 4)));
                minions.Add(child);
                minionsCreated++;
                FleckMaker.ThrowDustPuff(child.DrawPos, Map, 2f);
            }

            foreach (DesertWorm child in minions)
                if (child != null && !child.Dead && !child.Destroyed)
                    return true;

            splitState = 2;
            nextLeapTick = Find.TickManager.TicksGame + 360;
            nextAttackTick = Find.TickManager.TicksGame + 120;
            ResetTrail(Flat(DrawPos));
            UpdateSegmentPoses();
            SyncHitboxes();
            FleckMaker.ThrowDustPuff(DrawPos, Map, 3f);
            return false;
        }

        private void ReleaseAttackers()
        {
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (pawn == this)
                    continue;
                bool TargetsUs(Thing thing) => thing == this ||
                    thing is DesertWormHitbox part && part.Owner == this;
                if (pawn.stances?.curStance is Stance_Busy busy && TargetsUs(busy.focusTarg.Thing))
                {
                    busy.verb?.Reset();
                    pawn.stances.CancelBusyStanceHard();
                }
                if (TargetsUs(pawn.mindState?.enemyTarget))
                    pawn.mindState.enemyTarget = null;
                if (pawn.CurJob is Job job && TargetsUs(job.targetA.Thing) &&
                    (job.def == JobDefOf.AttackStatic || job.def == JobDefOf.AttackMelee))
                    pawn.jobs.EndCurrentJob(JobCondition.Incompletable);
            }
        }

        private void ExposeSplitPhase()
        {
            Scribe_Values.Look(ref splitState, "desertWormSplitState");
            Scribe_Values.Look(ref splitPrepared, "desertWormSplitPrepared");
            Scribe_Values.Look(ref minionsCreated, "desertWormMinionsCreated");
            Scribe_Collections.Look(ref minions, "desertWormMinions", LookMode.Reference);
            Scribe_References.Look(ref master, "desertWormMaster");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                minions ??= new List<DesertWorm>();
        }
    }
}
