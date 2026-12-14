using System;
using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public enum KingSlimeAction { Idle, Windup, Leap, Recover }

    public static class KingSlimeRules
    {
        public const float Health = 250f;
        public const int WindupTicks = 45;
        public const int LeapTicks = 66;
        public const float LeapRange = 20f;
        public static float BodySize(float health, float maxHealth = Health) =>
            Mathf.Lerp(2.5f, 5.8f, Mathf.Clamp01(maxHealth > 0f ? health / maxHealth : 0f));
        public static float ImpactRadius(float health, float maxHealth = Health) =>
            BodySize(health, maxHealth) * .48f;
        public static float LeapHeight(int age)
        {
            float t = Mathf.Clamp01(age / (float)LeapTicks);
            return 4.2f * Mathf.Sin(Mathf.PI * t);
        }
        public static float LeapProgress(int age) => Mathf.Clamp01((age - 9f) / (LeapTicks - 18f));
    }

    // The core's IBossHealthPool damage router invokes this only after native armor resolution.
    public abstract class RoyalSlimePawn : Pawn, IBossHealthPool, IBossDifficultyEncounter
    {
        private float royalHealth = -1;
        private bool deathSettled;
        private RCBossDifficulty encounterDifficulty;
        private bool difficultyAssigned;
        public RCBossDifficulty EncounterDifficulty => difficultyAssigned ? encounterDifficulty : BossDifficultyRules.Current;
        public bool AppliesBossDifficultyScaling => true;
        protected abstract float BaseBossHealth { get; }
        public float MaxBossHealth => BossDifficultyRules.ScaleHealth(BaseBossHealth, EncounterDifficulty);
        public float CurrentBossHealth => royalHealth < 0 ? MaxBossHealth : royalHealth;
        public virtual bool Airborne => false;
        protected int Now => Find.TickManager.TicksGame;
        internal void SetEncounterDifficulty(RCBossDifficulty mode) { encounterDifficulty = mode; difficultyAssigned = true; }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!difficultyAssigned)
            {
                encounterDifficulty = respawningAfterLoad ? RCBossDifficulty.Normal : BossDifficultyRules.Current;
                difficultyAssigned = true;
            }
            if (!float.IsFinite(royalHealth) || royalHealth < 0) royalHealth = MaxBossHealth;
            royalHealth = Mathf.Clamp(royalHealth, 0, MaxBossHealth);
            if (Faction != Faction.OfInsects) SetFaction(Faction.OfInsects);
            pather?.StopDead();
        }

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (Airborne || deathSettled) { absorbed = true; return; }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        public float ReceiveBossDamage(float amount)
        {
            if (!Spawned || Dead || Airborne || deathSettled || !float.IsFinite(amount) || amount <= 0) return 0;
            float dealt = Math.Min(CurrentBossHealth, amount);
            royalHealth = Math.Max(0, CurrentBossHealth - dealt);
            return dealt;
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Dead && Spawned && CurrentBossHealth <= 0) Kill(dinfo);
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Dead || deathSettled) return;
            royalHealth = 0;
            Map oldMap = Map;
            Vector3 oldPos = Position.ToVector3Shifted();
            base.Kill(dinfo, exactCulprit);
            if (!Dead) return;
            deathSettled = true;
            if (this is KingSlime && oldMap != null)
                BossRewardQueue.RunWithDifficulty(EncounterDifficulty, () => oldMap.GetComponent<KingSlimeRewards>().QueueVictory(thingIDNumber, oldPos.ToIntVec3()));
            CleanupEncounter();
            Corpse?.Destroy(DestroyMode.Vanish);
            if (oldMap != null) FleckMaker.ThrowDustPuff(oldPos, oldMap, this is KingSlime ? 2.5f : .8f);
        }

        protected virtual void CleanupEncounter() { }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            CleanupEncounter();
            base.Destroy(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref royalHealth, "royalSlimeHealth", -1f);
            Scribe_Values.Look(ref deathSettled, "royalSlimeDeathSettled");
            Scribe_Values.Look(ref encounterDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
            Scribe_Values.Look(ref difficultyAssigned, "rcBossDifficultyAssigned", false);
        }

        protected Pawn SelectColonist(float range, int previousId = -1, bool allowDistant = false)
        {
            if (!Spawned) return null;
            var choices = new List<Pawn>();
            Pawn nearestDistant = null;
            float nearestDistance = float.MaxValue;
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn)) continue;
                float distance = pawn.Position.DistanceToSquared(Position);
                if (distance <= range * range) choices.Add(pawn);
                else if (allowDistant && distance < nearestDistance)
                {
                    nearestDistant = pawn;
                    nearestDistance = distance;
                }
            }
            if (choices.Count > 1) choices.RemoveAll(p => p.thingIDNumber == previousId);
            return choices.Count == 0 ? nearestDistant : choices[Rand.Range(0, choices.Count)];
        }

        internal static bool ClearCell(IntVec3 cell, Map map, float clearance, bool rejectRoof = true)
        {
            if (map == null || !cell.IsValid || !cell.InBounds(map)) return false;
            foreach (IntVec3 part in GenRadial.RadialCellsAround(cell, clearance, true))
            {
                if (!part.InBounds(map) || part.CloseToEdge(map, 1) || !part.Walkable(map) || (rejectRoof && part.Roofed(map)))
                    return false;
                Building edifice = part.GetEdifice(map);
                if (edifice != null && (edifice.def.passability == Traversability.Impassable || edifice is Building_Door { Open: false }))
                    return false;
            }
            return true;
        }

        internal static bool ClearRoute(Vector3 start, Vector3 finish, Map map, float clearance)
        {
            int steps = Math.Max(1, Mathf.CeilToInt((finish - start).magnitude * 1.5f));
            for (int i = 0; i <= steps; i++)
                if (!ClearCell(Vector3.Lerp(start, finish, i / (float)steps).ToIntVec3(), map, clearance)) return false;
            return true;
        }

        protected void MoveGround(Vector3 ground)
        {
            IntVec3 cell = ground.ToIntVec3();
            if (cell == Position) return;
            Position = cell;
            Notify_Teleported(false, true);
        }

        protected void ReleaseAttackers()
        {
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.stances?.curStance is Stance_Busy stance && stance.focusTarg.Thing == this)
                    pawn.stances.CancelBusyStanceSoft();
                if (pawn.CurJob?.targetA.Thing == this &&
                    (pawn.CurJob.def == JobDefOf.AttackStatic || pawn.CurJob.def == JobDefOf.AttackMelee))
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
        }

        protected void ImpactPawns(Vector3 point, float radius, float damage, HashSet<int> alreadyHit = null)
        {
            foreach (Pawn pawn in new List<Pawn>(Map.mapPawns.AllPawnsSpawned))
            {
                if (pawn == this || pawn.Dead || !this.HostileTo(pawn) ||
                    (pawn.Position.ToVector3Shifted() - point).MagnitudeHorizontalSquared() > radius * radius ||
                    !GenSight.LineOfSight(point.ToIntVec3(), pawn.Position, Map, true) ||
                    (alreadyHit != null && !alreadyHit.Add(pawn.thingIDNumber))) continue;
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, damage, 0f, -1f, this));
            }
        }
    }

    public sealed partial class KingSlime : RoyalSlimePawn
    {
        private KingSlimeAction action;
        private int actionStarted;
        private int nextAction;
        private Vector3 jumpOrigin;
        private IntVec3 jumpTarget = IntVec3.Invalid;
        private Vector3 visualGround;
        private float warnedRadius;
        private int previousTargetId = -1;
        private bool jewelSummoned;
        private int nextJewelAttempt;
        private int stuckAttempts;
        private int deathSplitStepsTriggered;
        private SlimeJewel jewel;
        private List<IntVec3> warningCells;
        protected override float BaseBossHealth => KingSlimeRules.Health;
        public override bool Airborne => action == KingSlimeAction.Leap;
        public float CurrentBodySize => KingSlimeRules.BodySize(CurrentBossHealth, MaxBossHealth);
        public KingSlimeAction CurrentAction => action;
        public SlimeJewel Jewel => jewel;

        // 难度分化：普通不召唤王冠宝石，复仇 60% 召唤，死亡 75% 召唤
        private float JewelSummonThreshold => EncounterDifficulty switch
        {
            RCBossDifficulty.Revengeance => 0.60f,
            RCBossDifficulty.Death => 0.75f,
            _ => -1f
        };

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad) { nextAction = Now + 120; visualGround = Position.ToVector3Shifted(); }
            if (!Enum.IsDefined(action) || (action != KingSlimeAction.Idle &&
                (!jumpTarget.IsValid || !jumpTarget.InBounds(map)))) FinishJump(60);
        }

        protected override void Tick()
        {
            base.Tick();
            TickCombat();
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Dead && Spawned) CheckDeathSplits();
        }

        private void TickCombat()
        {
            if (!Spawned || Dead) return;
            pather?.StopDead();
            if (CurrentBossHealth <= 0) { Kill(null); return; }
            CheckDeathSplits();
            float jewelThreshold = JewelSummonThreshold;
            if (!jewelSummoned && jewelThreshold > 0f && CurrentBossHealth <= MaxBossHealth * jewelThreshold && Now >= nextJewelAttempt)
                TrySummonJewel();
            if (action == KingSlimeAction.Idle || action == KingSlimeAction.Recover)
            {
                if (Now < nextAction) return;
                action = KingSlimeAction.Idle;
                TryBeginJump();
                return;
            }
            if (action == KingSlimeAction.Windup)
            {
                if (Now - actionStarted < KingSlimeRules.WindupTicks) return;
                // 史莱姆王高跳可越过中间山脊与障碍，起跳前只校验落点是否依然开阔
                if (!ClearCell(jumpTarget, Map, CurrentBodySize * .28f))
                { FinishJump(45); return; }
                action = KingSlimeAction.Leap;
                actionStarted = Now;
                ReleaseAttackers();
                return;
            }
            int age = Now - actionStarted;
            Vector3 next = Vector3.Lerp(jumpOrigin, jumpTarget.ToVector3Shifted(), KingSlimeRules.LeapProgress(age));
            visualGround = next;
            IntVec3 stepCell = next.ToIntVec3();
            // 空中越过山体时不把实体格位强塞进不可通行岩壁，落地瞬间精准归位至已校验的开阔落点
            if (stepCell.InBounds(Map) && stepCell.Walkable(Map) &&
                (stepCell.GetEdifice(Map) is not Building b || (b.def.passability != Traversability.Impassable && b is not Building_Door { Open: false })))
                MoveGround(next);
            if (age < KingSlimeRules.LeapTicks) return;
            visualGround = jumpTarget.ToVector3Shifted();
            MoveGround(visualGround);
            ImpactPawns(visualGround, Math.Min(warnedRadius, KingSlimeRules.ImpactRadius(CurrentBossHealth, MaxBossHealth)), 10f);
            FleckMaker.ThrowDustPuff(visualGround, Map, CurrentBodySize * .55f);
            FinishJump(95);
        }

        private void TryBeginJump()
        {
            Pawn target = SelectColonist(55f, previousTargetId, allowDistant: true);
            nextAction = Now + 50;
            if (target == null) return;
            Vector3 origin = Position.ToVector3Shifted();
            Vector3 direction = target.Position.ToVector3Shifted() - origin;
            float distToTarget = direction.magnitude;
            float distance = Math.Min(KingSlimeRules.LeapRange, distToTarget);
            Vector3 desired = distToTarget > .01f ? origin + (direction / distToTarget) * distance : origin;
            float clearance = CurrentBodySize * .28f;
            IntVec3 chosen = FindLandingCell(desired.ToIntVec3(), origin, target.Position, clearance, 7f, KingSlimeRules.LeapRange + 1.5f);

            // 若目标方向被宽山体挡住，尝试寻找能绕开山脊且更接近目标的开阔落点
            if (!chosen.IsValid)
                chosen = FindLandingCell(Position, origin, target.Position, clearance, KingSlimeRules.LeapRange, KingSlimeRules.LeapRange + 1.5f, requireCloserToTarget: true);

            // 还原泰拉瑞亚史莱姆王经典防卡机制：若卡在山凹或无法跳近目标，直接缩体瞬移至目标附近开阔地
            if (!chosen.IsValid || (chosen.DistanceToSquared(Position) <= 4 && distToTarget > 6f))
            {
                if (++stuckAttempts >= 2 && TryTeleportNear(target, clearance))
                {
                    stuckAttempts = 0;
                    return;
                }
                if (!chosen.IsValid) return;
            }
            else
            {
                stuckAttempts = 0;
            }

            jobs?.StopAll();
            pather?.StopDead();
            previousTargetId = target.thingIDNumber;
            jumpOrigin = origin;
            visualGround = origin;
            jumpTarget = chosen;
            warnedRadius = KingSlimeRules.ImpactRadius(CurrentBossHealth, MaxBossHealth);
            warningCells = null;
            action = KingSlimeAction.Windup;
            actionStarted = Now;
        }

        private IntVec3 FindLandingCell(IntVec3 searchCenter, Vector3 origin, IntVec3 targetCell,
            float clearance, float searchRadius, float maxLeapDist, bool requireCloserToTarget = false)
        {
            IntVec3 best = IntVec3.Invalid;
            float bestScore = float.MaxValue;
            float currentTargetSq = Position.DistanceToSquared(targetCell);
            float maxLeapSq = maxLeapDist * maxLeapDist;
            foreach (IntVec3 candidate in GenRadial.RadialCellsAround(searchCenter, searchRadius, true))
            {
                if (candidate == Position) continue;
                if ((candidate.ToVector3Shifted() - origin).sqrMagnitude > maxLeapSq) continue;
                if (!ClearCell(candidate, Map, clearance)) continue;
                float toTargetSq = candidate.DistanceToSquared(targetCell);
                if (requireCloserToTarget && toTargetSq >= currentTargetSq - 4f) continue;
                if (toTargetSq < bestScore)
                {
                    bestScore = toTargetSq;
                    best = candidate;
                }
            }
            return best;
        }

        private bool TryTeleportNear(Pawn target, float clearance)
        {
            if (target == null || !target.Spawned || Map == null) return false;
            IntVec3 dest = IntVec3.Invalid;
            foreach (float strictClearance in new[] { clearance, .7f, 0f })
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(target.Position, 10f, true))
                {
                    int dSq = c.DistanceToSquared(target.Position);
                    if (dSq < 12 || dSq > 100) continue;
                    if (!ClearCell(c, Map, strictClearance)) continue;
                    dest = c;
                    break;
                }
                if (dest.IsValid) break;
            }
            if (!dest.IsValid) return false;
            FleckMaker.ThrowDustPuffThick(DrawPos, Map, CurrentBodySize * .6f, new Color(.22f, .68f, 1f));
            visualGround = dest.ToVector3Shifted();
            MoveGround(visualGround);
            FleckMaker.ThrowDustPuffThick(visualGround, Map, CurrentBodySize * .65f, new Color(.22f, .68f, 1f));
            FinishJump(55);
            return true;
        }

        private void FinishJump(int recovery)
        {
            action = KingSlimeAction.Recover;
            actionStarted = Now;
            nextAction = Now + recovery;
            visualGround = Position.ToVector3Shifted();
            warningCells = null;
        }

        private void CheckDeathSplits()
        {
            if (EncounterDifficulty != RCBossDifficulty.Death || !Spawned || Dead || CurrentBossHealth <= 0f || MaxBossHealth <= 0f)
                return;
            float lostFraction = 1f - Mathf.Clamp01(CurrentBossHealth / MaxBossHealth);
            int targetSteps = Math.Min(9, Mathf.FloorToInt(lostFraction * 10f + 0.0001f));
            while (deathSplitStepsTriggered < targetSteps)
            {
                deathSplitStepsTriggered++;
                SpawnDeathSplitSlimes(2);
            }
        }

        private void SpawnDeathSplitSlimes(int count)
        {
            if (Map == null) return;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("RC_BlueSlimeKind");
            if (kind == null) return;
            for (int i = 0; i < count; i++)
            {
                IntVec3 cell = FindSplitSlimeCell();
                if (!cell.IsValid) continue;
                Pawn slime = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
                if (slime == null) continue;
                GenSpawn.Spawn(slime, cell, Map);
                slime.mindState?.mentalStateHandler?.TryStartMentalState(MentalStateDefOf.ManhunterPermanent, forceWake: true);
                FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), Map, 1.05f, new Color(.22f, .68f, 1f));
            }
        }

        private IntVec3 FindSplitSlimeCell()
        {
            IntVec3 fallback = IntVec3.Invalid;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(Position, 5f, true))
            {
                if (!c.InBounds(Map) || !c.Walkable(Map)) continue;
                Building b = c.GetEdifice(Map);
                if (b != null && (b.def.passability == Traversability.Impassable || b is Building_Door { Open: false })) continue;
                if (!fallback.IsValid) fallback = c;
                if (c != Position && c.GetFirstPawn(Map) == null) return c;
            }
            return fallback.IsValid ? fallback : Position;
        }

        private void TrySummonJewel()
        {
            if (jewelSummoned) return;
            nextJewelAttempt = Now + 120;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("RC_SlimeJewelKind");
            if (kind == null) return;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Position, 7f, true))
            {
                if (cell.DistanceToSquared(Position) < 9 || !ClearCell(cell, Map, .5f)) continue;
                var created = PawnGenerator.GeneratePawn(kind, Faction.OfInsects) as SlimeJewel;
                if (created == null) return;
                created.SetOwner(this);
                GenSpawn.Spawn(created, cell, Map);
                jewel = created;
                jewelSummoned = true;
                FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), Map, 1.5f);
                return;
            }
        }

        protected override void CleanupEncounter()
        {
            if (jewel != null && !jewel.Destroyed) jewel.Destroy(DestroyMode.Vanish);
            jewel = null;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref action, "kingSlimeAction");
            Scribe_Values.Look(ref actionStarted, "kingSlimeActionStarted");
            Scribe_Values.Look(ref nextAction, "kingSlimeNextAction");
            Scribe_Values.Look(ref jumpOrigin, "kingSlimeJumpOrigin");
            Scribe_Values.Look(ref jumpTarget, "kingSlimeJumpTarget", IntVec3.Invalid);
            Scribe_Values.Look(ref visualGround, "kingSlimeVisualGround");
            Scribe_Values.Look(ref warnedRadius, "kingSlimeWarnedRadius");
            Scribe_Values.Look(ref previousTargetId, "kingSlimePreviousTarget", -1);
            Scribe_Values.Look(ref jewelSummoned, "kingSlimeJewelSummoned");
            Scribe_Values.Look(ref nextJewelAttempt, "kingSlimeNextJewelAttempt");
            Scribe_Values.Look(ref stuckAttempts, "kingSlimeStuckAttempts");
            Scribe_Values.Look(ref deathSplitStepsTriggered, "kingSlimeDeathSplitSteps");
            Scribe_References.Look(ref jewel, "kingSlimeJewel");
        }
    }

    public sealed class JobGiver_KingSlime : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(JobDefOf.Wait, 120);
    }
}
