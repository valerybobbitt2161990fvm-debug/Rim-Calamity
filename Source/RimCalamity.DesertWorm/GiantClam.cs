using System;
using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace RimCalamity
{
    public sealed class GiantClam : ClamPawn
    {
        public override bool IsGiant => true;
    }

    public sealed class SeaClam : ClamPawn
    {
        public override bool IsGiant => false;
    }

    // Only the giant kind carries the boss-bar extension; small clams use the same post-armor
    // health routing without being registered as bosses or receiving random vital-part deaths.
    public abstract partial class ClamPawn : Pawn, IBossHealthPool, IBossDifficultyEncounter, IConditionalBossEncounter
    {
        private ClamCombatState combat = new ClamCombatState();
        private RCBossDifficulty encounterDifficulty;
        private bool difficultyAssigned;
        private GiantClam summoner;
        private Thing lastAttacker;
        private IntVec3 actionTarget = IntVec3.Invalid;
        private Vector3 actionOrigin;
        private int lastTargetId = -1;
        private int lastHitTick = -9999;
        private List<IntVec3> warningCells;
        public abstract bool IsGiant { get; }
        public bool IsAngry => combat.Angry;
        public bool IsBossBattleActive => IsGiant && IsAngry;
        public bool IsSummoned => combat.Summoned;
        public bool Airborne => combat.Action == ClamAction.Slam;
        public RCBossDifficulty EncounterDifficulty => difficultyAssigned ? encounterDifficulty : BossDifficultyRules.Current;
        public bool AppliesBossDifficultyScaling => true;
        public float MaxBossHealth => BossDifficultyRules.ScaleHealth(IsGiant ? 200f : 30f, EncounterDifficulty);
        public float CurrentBossHealth => combat.CurrentHealth(MaxBossHealth);
        internal void SetEncounterDifficulty(RCBossDifficulty mode) { encounterDifficulty = mode; difficultyAssigned = true; }
        public GiantClam Summoner => summoner;
        public bool ClosedShell => !IsAngry || combat.Action == ClamAction.CallClams;
        private int Now => Find.TickManager.TicksGame;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!difficultyAssigned)
            {
                encounterDifficulty = respawningAfterLoad ? RCBossDifficulty.Normal : BossDifficultyRules.Current;
                difficultyAssigned = true;
            }
            if (!float.IsFinite(combat.Health) || combat.Health < 0) combat.Health = MaxBossHealth;
            combat.Health = Mathf.Clamp(combat.Health, 0, MaxBossHealth);
            if (!respawningAfterLoad) combat.NextAction = Now + Rand.RangeInclusive(120, 240);
            SetCombatFaction();
            if (combat.Action != ClamAction.Idle && combat.Action != ClamAction.Recover &&
                (!actionTarget.IsValid || !actionTarget.InBounds(map)))
                FinishAction(60);
        }

        private void SetCombatFaction()
        {
            Faction desired = IsAngry ? Faction.OfInsects : null;
            if (Faction != desired) SetFaction(desired);
        }

        public void MarkSummoned(GiantClam owner)
        {
            summoner = owner;
            combat.Summoned = true;
            combat.Angry = true;
            if (Spawned) SetCombatFaction();
        }

        public void Anger(Thing instigator = null)
        {
            if (Dead || combat.DeathSettled) return;
            bool newlyAngered = !combat.Angry;
            if (newlyAngered)
            {
                encounterDifficulty = BossDifficultyRules.Current;
                difficultyAssigned = true;
                combat.Health = MaxBossHealth;
            }
            combat.Angry = true;
            lastAttacker = instigator ?? lastAttacker;
            if (!Spawned) return;
            SetCombatFaction();
            jobs?.StopAll();
            pather?.StopDead();
            combat.NextAction = Math.Min(combat.NextAction, Now + 60);
            if (IsGiant)
            {
                // Existing clams join the encounter, but are not converted into no-loot summons.
                foreach (Pawn pawn in new List<Pawn>(Map.mapPawns.AllPawnsSpawned))
                    if (pawn is SeaClam clam && !clam.IsAngry &&
                        clam.Position.DistanceToSquared(Position) <= 35f * 35f)
                        clam.Anger(instigator);
            }
        }

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (!IsAngry && dinfo.Amount > 0 && dinfo.Def.ExternalViolenceFor(this) &&
                dinfo.Instigator != null && dinfo.Instigator.Faction?.IsPlayer == true)
            {
                lastHitTick = Now;
                lastAttacker = dinfo.Instigator;
                if (combat.Provoke(IsGiant ? 5 : 3)) Anger(dinfo.Instigator);
            }
            // Closed shells visibly react to the provoking strikes, but do not lose HP.
            // Once open, the original armor worker runs and the core routes final injury severity.
            if (ClosedShell || Airborne || combat.DeathSettled)
            {
                absorbed = true;
                return;
            }
            base.PreApplyDamage(ref dinfo, out absorbed);
            if (!absorbed && dinfo.Amount > 0)
            {
                lastHitTick = Now;
                if (dinfo.Instigator != null) lastAttacker = dinfo.Instigator;
            }
        }

        public float ReceiveBossDamage(float amount) => combat.ApplyPostArmorDamage(amount,
            MaxBossHealth, Spawned && !Dead && !ClosedShell && !Airborne);

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Dead && Spawned && CurrentBossHealth <= 0) Kill(dinfo);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead || combat.DeathSettled) return;
            if (CurrentBossHealth <= 0) { Kill(null); return; }
            if (combat.Action != ClamAction.Idle) { TickAction(); return; }
            if (!IsAngry || Now < combat.NextAction) return;
            Pawn target = PickTarget();
            if (target == null) { combat.NextAction = Now + 90; return; }
            lastTargetId = target.thingIDNumber;
            if (IsGiant)
            {
                if (combat.CanSummon(Now) && Rand.Chance(0.25f)) BeginCall();
                else BeginSlam(target);
            }
            else BeginHop(target);
        }

        private Pawn PickTarget()
        {
            var candidates = new List<Pawn>();
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                if (!pawn.Dead && !pawn.Downed && this.HostileTo(pawn) &&
                    pawn.Position.DistanceToSquared(Position) <= (IsGiant ? 60f * 60f : 30f * 30f))
                    candidates.Add(pawn);
            if (candidates.Count > 1) candidates.RemoveAll(p => p.thingIDNumber == lastTargetId);
            if (candidates.Count > 0) return candidates.RandomElement();
            if (lastAttacker is Pawn attacker && attacker.Spawned && attacker.Map == Map &&
                !attacker.Dead && !attacker.Downed && this.HostileTo(attacker)) return attacker;
            return null;
        }

        private bool OpenCell(IntVec3 cell)
        {
            if (!cell.IsValid || !cell.InBounds(Map) || cell.CloseToEdge(Map, 3) || !cell.Walkable(Map)) return false;
            Building edifice = cell.GetEdifice(Map);
            if (edifice != null && (edifice.def.passability == Traversability.Impassable || edifice is Building_Door { Open: false })) return false;
            RoofDef roof = Map.roofGrid.RoofAt(cell);
            // The sea's natural cavern roof is a biome backdrop, not a laboratory ceiling.
            return ClamCombatState.PermitsLanding(cell.GetTerrain(Map)?.defName, roof != null && !roof.isNatural);
        }

        private bool OpenLanding(IntVec3 cell)
        {
            float radius = IsGiant ? ClamCombatState.GiantLandingClearance : 0f;
            foreach (IntVec3 occupied in GenRadial.RadialCellsAround(cell, radius, true))
                if (!OpenCell(occupied)) return false;
            return true;
        }

        private IntVec3 FindOpenNear(IntVec3 target, int radius)
        {
            if (OpenLanding(target)) return target;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(target, radius, true))
                if (OpenLanding(cell)) return cell;
            return IntVec3.Invalid;
        }

        private void BeginSlam(Pawn target)
        {
            IntVec3 landing = FindOpenNear(target.Position, 7);
            if (!landing.IsValid) { combat.NextAction = Now + 120; return; }
            actionOrigin = Position.ToVector3Shifted();
            actionTarget = landing;
            combat.Action = ClamAction.Slam;
            combat.ActionStarted = Now;
            warningCells = null;
            jobs?.StopAll();
            pather?.StopDead();
            ReleaseAttackers();
            FleckMaker.ThrowDustPuffThick(actionOrigin, Map, 1.4f, new Color(.45f, .73f, .78f));
        }

        private void BeginCall()
        {
            actionTarget = Position;
            combat.Action = ClamAction.CallClams;
            combat.ActionStarted = Now;
            jobs?.StopAll();
            pather?.StopDead();
        }

        private void BeginHop(Pawn target)
        {
            Vector3 from = Position.ToVector3Shifted();
            Vector3 delta = target.Position.ToVector3Shifted() - from;
            Vector3 destination = from + delta.normalized * Mathf.Min(ClamCombatState.HopDistance, delta.magnitude);
            IntVec3 landing = IntVec3.Invalid;
            // Cell rounding and obstacle fallback must not extend the shortened hop.
            foreach (IntVec3 candidate in GenRadial.RadialCellsAround(destination.ToIntVec3(), 1.5f, true))
                if (candidate != Position && candidate.DistanceToSquared(Position) <=
                    ClamCombatState.HopDistance * ClamCombatState.HopDistance &&
                    OpenCell(candidate) && GenSight.LineOfSight(Position, candidate, Map))
                { landing = candidate; break; }
            if (!landing.IsValid)
            { combat.NextAction = Now + 60; return; }
            actionOrigin = from;
            actionTarget = landing;
            combat.Action = ClamAction.Hop;
            combat.ActionStarted = Now;
            jobs?.StopAll();
            pather?.StopDead();
        }

        private void TickAction()
        {
            int age = Now - combat.ActionStarted;
            switch (combat.Action)
            {
                case ClamAction.Slam:
                    if (age >= ClamCombatState.SlamRiseTicks && age < ClamCombatState.SlamTicks && OpenLanding(actionTarget))
                        MoveTo(actionTarget); // Stay a spawned hostile threat throughout the leap.
                    if (age < ClamCombatState.SlamTicks) return;
                    if (OpenLanding(actionTarget))
                    {
                        MoveTo(actionTarget);
                        Impact(ClamCombatState.SlamRadius, 15f, true);
                    }
                    FinishAction(138); // 102 flight/warning + 138 recovery = four-second cadence.
                    break;
                case ClamAction.CallClams:
                    if (age < 90) return;
                    // Set the next state before spawning so saving/reentry cannot repeat this batch.
                    FinishAction(ClamCombatState.SummonRecoveryTicks);
                    combat.NextSummonTick = Now + ClamCombatState.SummonCooldownTicks;
                    SpawnReinforcements();
                    break;
                case ClamAction.Hop:
                    if (age < ClamCombatState.HopTicks)
                    {
                        IntVec3 current = Vector3.Lerp(actionOrigin, actionTarget.ToVector3Shifted(),
                            Mathf.Clamp01(age / (float)ClamCombatState.HopTicks)).ToIntVec3();
                        if (OpenCell(current)) MoveTo(current);
                        return;
                    }
                    if (OpenCell(actionTarget)) { MoveTo(actionTarget); Impact(1.15f, 6f, false); }
                    FinishAction(ClamCombatState.HopRecoveryTicks);
                    break;
                case ClamAction.Recover:
                    if (age >= 18) combat.Action = ClamAction.Idle;
                    break;
            }
        }

        private void MoveTo(IntVec3 cell)
        {
            if (Position == cell) return;
            Position = cell;
            Notify_Teleported(false, true);
        }

        private void FinishAction(int delay)
        {
            combat.Action = ClamAction.Recover;
            combat.ActionStarted = Now;
            combat.NextAction = Now + delay;
            warningCells = null;
        }

        private void SpawnReinforcements()
        {
            int count = combat.RemainingSummons;
            if (count == 0) return;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_SeaClam");
            var occupied = new HashSet<IntVec3>();
            for (int i = 0; i < count; i++)
            {
                IntVec3 point = IntVec3.Invalid;
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    // Place small clams outside the enlarged shell, rather than underneath it.
                    float angle = Rand.Range(0f, Mathf.PI * 2f);
                    float distance = Rand.Range(5.5f, 7.5f);
                    IntVec3 candidate = (Position.ToVector3Shifted() +
                        new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * distance).ToIntVec3();
                    if (OpenCell(candidate) && candidate.GetFirstPawn(Map) == null && occupied.Add(candidate))
                    { point = candidate; break; }
                }
                if (!point.IsValid) break;
                var clam = (SeaClam)PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
                clam.SetEncounterDifficulty(EncounterDifficulty);
                clam.MarkSummoned((GiantClam)this);
                GenSpawn.Spawn(clam, point, Map);
                combat.TotalSummoned++;
                FleckMaker.ThrowDustPuffThick(point.ToVector3Shifted(), Map, 1f, new Color(.45f, .73f, .78f));
            }
        }

        private void Impact(float radius, float damage, bool large)
        {
            Vector3 center = Position.ToVector3Shifted();
            FleckMaker.ThrowDustPuffThick(center, Map, large ? radius * 1.4f : .9f, new Color(.56f, .77f, .78f));
            if (large)
                DefDatabase<SoundDef>.GetNamedSilentFail("Pawn_Melee_Punch_HitBuilding")?.PlayOneShot(new TargetInfo(Position, Map));
            var victims = new List<Pawn>();
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
                if (pawn != this && !pawn.Dead && this.HostileTo(pawn) &&
                    pawn.Position.DistanceToSquared(Position) <= radius * radius &&
                    GenSight.LineOfSight(Position, pawn.Position, Map)) victims.Add(pawn);
            foreach (Pawn pawn in victims)
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, damage, 0f, -1f, this));
        }

        private void ReleaseAttackers()
        {
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (pawn == this) continue;
                if (pawn.stances?.curStance is Stance_Busy busy && busy.focusTarg.Thing == this)
                    pawn.stances.CancelBusyStanceSoft();
                Job job = pawn.CurJob;
                if (job != null && (job.def == JobDefOf.AttackStatic || job.def == JobDefOf.AttackMelee) &&
                    job.targetA.Thing == this)
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
        }

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            if (Dead || combat.DeathSettled) return;
            Map map = Map;
            IntVec3 cell = Position;
            combat.Health = 0;
            combat.Action = ClamAction.Idle;
            base.Kill(dinfo, exactCulprit);
            if (!Dead) return;
            combat.DeathSettled = true;
            Corpse?.Destroy(DestroyMode.Vanish);
            if (map == null || !cell.InBounds(map)) return;
            FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), map, IsGiant ? 3f : 1f, new Color(.64f, .74f, .81f));
            if (IsGiant) BossRewardQueue.RunWithDifficulty(EncounterDifficulty, () => SunkenSeaFaunaProgress.NotifyGiantClamDefeated(map, cell, thingIDNumber));
            else if (!IsSummoned) SunkenSeaFaunaProgress.NotifyNaturalClamDefeated(map, cell);
        }

        public override string GetInspectString() => base.GetInspectString() +
            "\n生命：" + CurrentBossHealth.ToString("0") + " / " + MaxBossHealth.ToString("0") +
            (!IsAngry ? "\n闭壳休眠：受到主动攻击 " + combat.Provocations + " / " + (IsGiant ? 5 : 3) + " 次" :
                combat.Action == ClamAction.Slam ? "\n腾空砸击" :
                combat.Action == ClamAction.CallClams ? "\n闭壳召集小蛤" : "\n已被激怒");

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref encounterDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
            Scribe_Values.Look(ref difficultyAssigned, "rcBossDifficultyAssigned", false);
            Scribe_Values.Look(ref combat.Angry, "clamAngry");
            Scribe_Values.Look(ref combat.Summoned, "clamSummoned");
            Scribe_Values.Look(ref combat.DeathSettled, "clamDeathSettled");
            Scribe_Values.Look(ref combat.Provocations, "clamProvocations");
            Scribe_Values.Look(ref combat.Health, "clamHealth", -1f);
            Scribe_Values.Look(ref combat.Action, "clamAction");
            Scribe_Values.Look(ref combat.ActionStarted, "clamActionStarted");
            Scribe_Values.Look(ref combat.NextAction, "clamNextAction");
            Scribe_Values.Look(ref combat.TotalSummoned, "clamTotalSummoned", -1);
            Scribe_Values.Look(ref combat.NextSummonTick, "clamNextSummonTick");
            Scribe_Values.Look(ref actionTarget, "clamTarget", IntVec3.Invalid);
            Scribe_Values.Look(ref actionOrigin, "clamOrigin");
            Scribe_Values.Look(ref lastTargetId, "clamLastTarget", -1);
            Scribe_References.Look(ref summoner, "clamSummoner");
            Scribe_References.Look(ref lastAttacker, "clamAttacker");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (!Enum.IsDefined(combat.Action)) combat.Action = ClamAction.Idle;
                combat.RestoreSummonHistory(IsGiant);
                warningCells = null;
            }
        }
    }

    public sealed class JobGiver_Clam : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(JobDefOf.Wait, 120);
    }
}
