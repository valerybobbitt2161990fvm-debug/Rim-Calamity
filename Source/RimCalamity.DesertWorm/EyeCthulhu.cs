using System;
using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public enum EyeAction { Hover, Windup, Charge, Recover, Transform, BloodWindup }

    public static class EyeRules
    {
        public const float Health = 400f;
        public const int TransformTicks = 120;
        public const int ServantLimit = 4;
        public static int Charges(bool phaseTwo, float health, float maxHealth) => !phaseTwo ? 1 : health <= maxHealth * .25f ? 5 : 3;
        public static float ChargeSpeed(bool phaseTwo, float health, float maxHealth, RCBossDifficulty difficulty = RCBossDifficulty.Revengeance)
        {
            float baseSpeed = !phaseTwo ? .34f : health <= maxHealth * .25f ? .55f : .45f;
            return difficulty switch
            {
                RCBossDifficulty.Normal => baseSpeed * .78f,
                RCBossDifficulty.Death => baseSpeed * 1.16f,
                _ => baseSpeed
            };
        }
        public static int ChargeWindupTicks(bool phaseTwo, RCBossDifficulty difficulty) =>
            difficulty == RCBossDifficulty.Death ? (phaseTwo ? 24 : 36) : (phaseTwo ? 30 : 45);
        public static float DistanceToSegmentSquared(Vector3 point, Vector3 from, Vector3 to)
        {
            point.y = from.y = to.y = 0;
            Vector3 delta = to - from;
            float t = delta.sqrMagnitude < .0001f ? 0f : Mathf.Clamp01(Vector3.Dot(point - from, delta) / delta.sqrMagnitude);
            return (point - (from + delta * t)).sqrMagnitude;
        }
        // Source images face south (-z), not the usual north (+z).
        public static float SpriteAngle(Vector3 heading) => Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg + 180f;
    }

    public abstract class EyeBossPawn : Pawn, IBossHealthPool, IBossDifficultyEncounter
    {
        private float eyeHealth = -1f;
        private bool deathSettled;
        private RCBossDifficulty encounterDifficulty;
        private bool difficultyAssigned;
        protected Vector3 flightPosition;
        protected Vector3 heading = Vector3.back;
        private bool flightInitialized;
        private static readonly float[] SteeringAngles = { 0f, 35f, -35f, 70f, -70f, 110f, -110f, 150f, -150f };
        public RCBossDifficulty EncounterDifficulty => difficultyAssigned ? encounterDifficulty : BossDifficultyRules.Current;
        public bool AppliesBossDifficultyScaling => true;
        protected abstract float BaseBossHealth { get; }
        public float MaxBossHealth => BossDifficultyRules.ScaleHealth(BaseBossHealth, EncounterDifficulty);
        public float CurrentBossHealth => eyeHealth < 0 ? MaxBossHealth : eyeHealth;
        internal void SetEncounterDifficulty(RCBossDifficulty mode) { encounterDifficulty = mode; difficultyAssigned = true; }
        public Vector3 FlightPosition => flightInitialized ? flightPosition : Position.ToVector3Shifted();
        protected int Now => Find.TickManager.TicksGame;
        protected virtual float Clearance => .9f;
        public override Vector3 DrawPos => Spawned && !Dead && flightInitialized
            ? new Vector3(flightPosition.x, AltitudeLayer.Pawn.AltitudeFor(), flightPosition.z)
            : base.DrawPos;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!difficultyAssigned)
            {
                encounterDifficulty = respawningAfterLoad ? RCBossDifficulty.Normal : BossDifficultyRules.Current;
                difficultyAssigned = true;
            }
            if (!float.IsFinite(eyeHealth) || eyeHealth < 0) eyeHealth = MaxBossHealth;
            eyeHealth = Mathf.Clamp(eyeHealth, 0, MaxBossHealth);
            if (!flightInitialized || !Finite(flightPosition) || !flightPosition.ToIntVec3().InBounds(map) ||
                (flightPosition.ToIntVec3() - Position).LengthHorizontalSquared > 4)
                flightPosition = Flat(Position.ToVector3Shifted());
            flightInitialized = true;
            if (!Finite(heading) || heading.sqrMagnitude < .01f) heading = Vector3.back;
            if (Faction != Faction.OfInsects) SetFaction(Faction.OfInsects);
            pather?.StopDead();
        }

        public float ReceiveBossDamage(float amount)
        {
            if (!Spawned || Dead || deathSettled || !float.IsFinite(amount) || amount <= 0) return 0;
            float spent = Math.Min(CurrentBossHealth, amount);
            eyeHealth = Math.Max(0, CurrentBossHealth - spent);
            return spent;
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (Spawned && !Dead && CurrentBossHealth <= 0) Kill(dinfo);
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Dead || deathSettled) return;
            Map map = Map;
            IntVec3 cell = Position;
            eyeHealth = 0;
            base.Kill(dinfo, exactCulprit);
            if (!Dead) return;
            deathSettled = true;
            CleanupEncounter();
            OnDefeated(map, cell);
            Corpse?.Destroy(DestroyMode.Vanish);
            if (map?.flecks != null) FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), map, this is EyeOfCthulhu ? 3f : .7f);
        }

        protected virtual void OnDefeated(Map map, IntVec3 cell) { }
        protected virtual void CleanupEncounter() { }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            CleanupEncounter();
            base.Destroy(mode);
        }

        protected static bool Finite(Vector3 point) => float.IsFinite(point.x) && float.IsFinite(point.z);
        protected static Vector3 Flat(Vector3 point) => new Vector3(point.x, 0, point.z);
        internal static bool FlightCellClear(IntVec3 cell, Map map, float radius)
        {
            if (map == null || !cell.IsValid || !cell.InBounds(map)) return false;
            foreach (IntVec3 part in GenRadial.RadialCellsAround(cell, radius, true))
                if (!part.InBounds(map) || part.CloseToEdge(map, 1) || !part.Standable(map) ||
                    part.GetEdifice(map) != null || part.Roofed(map)) return false;
            return true;
        }

        internal static bool FlightRouteClear(Vector3 start, Vector3 end, Map map, float radius)
        {
            int steps = Math.Max(1, Mathf.CeilToInt((end - start).MagnitudeHorizontal() * 3));
            for (int i = 1; i <= steps; i++)
                if (!FlightCellClear(Vector3.Lerp(start, end, i / (float)steps).ToIntVec3(), map, radius)) return false;
            return true;
        }

        protected void MoveFlight(Vector3 position)
        {
            flightPosition = Flat(position);
            IntVec3 cell = flightPosition.ToIntVec3();
            if (cell != Position) Position = cell;
            if (heading.sqrMagnitude > .01f) Rotation = Rot4.FromAngleFlat(heading.AngleFlat());
        }

        protected Vector3 ClampFlight(Vector3 point, float margin = 2.2f) => new Vector3(
            Mathf.Clamp(point.x, margin, Map.Size.x - margin),
            0f,
            Mathf.Clamp(point.z, margin, Map.Size.z - margin));

        protected bool DriftToward(Vector3 goal, float speed)
        {
            Vector3 clampedGoal = ClampFlight(Flat(goal));
            Vector3 delta = clampedGoal - flightPosition;
            if (delta.sqrMagnitude < .002f) return true;
            float step = Math.Min(speed, delta.magnitude);
            Vector3 desired = delta.normalized;
            // 克苏鲁之眼与仆从为高空穿障浮空单位，直接飞越山脉与建筑，不再被边缘山凹卡死
            Vector3 next = ClampFlight(flightPosition + desired * step);
            heading = Vector3.Lerp(heading.sqrMagnitude > .001f ? heading.normalized : desired, desired, .18f).normalized;
            MoveFlight(next);
            return true;
        }

        protected Pawn ChooseColonist(int previous = -1)
        {
            if (!Spawned || Map == null) return null;
            Pawn best = null;
            Pawn fallbackPrev = null;
            float bestScore = float.MaxValue;
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (!ValidTarget(pawn)) continue;
                float rawSq = pawn.Position.DistanceToSquared(Position);
                float score = RogueStealthUtility.EffectiveDistSq(pawn, rawSq);
                if (pawn.thingIDNumber == previous)
                {
                    if (fallbackPrev == null) fallbackPrev = pawn;
                    score *= 1.35f;
                }
                if (score < bestScore) { bestScore = score; best = pawn; }
            }
            return best ?? fallbackPrev;
        }

        protected bool ValidTarget(Pawn pawn) => pawn != null && pawn.Spawned && pawn.Map == Map &&
            !pawn.Dead && !pawn.Downed && this.HostileTo(pawn);

        protected void SweepDamage(Vector3 from, Vector3 to, float radius, float damage, List<int> alreadyHit)
        {
            // Copy only the current map's pawn list: damage can kill/remove entries.
            foreach (Pawn pawn in new List<Pawn>(Map.mapPawns.AllPawnsSpawned))
            {
                if (pawn == this || !ValidTarget(pawn) || alreadyHit.Contains(pawn.thingIDNumber) ||
                    EyeRules.DistanceToSegmentSquared(pawn.DrawPos, from, to) > radius * radius) continue;
                Vector3 delta = to - from;
                float t = delta.sqrMagnitude < .001f ? 0f : Mathf.Clamp01(Vector3.Dot(Flat(pawn.DrawPos) - from, delta) / delta.sqrMagnitude);
                if (!GenSight.LineOfSight(Vector3.Lerp(from, to, t).ToIntVec3(), pawn.Position, Map, true)) continue;
                alreadyHit.Add(pawn.thingIDNumber);
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, damage, 0f, -1f, this));
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref eyeHealth, "eyeBossHealth", -1f);
            Scribe_Values.Look(ref deathSettled, "eyeDeathSettled");
            Scribe_Values.Look(ref encounterDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
            Scribe_Values.Look(ref difficultyAssigned, "rcBossDifficultyAssigned", false);
            Scribe_Values.Look(ref flightPosition, "eyeFlightPosition");
            Scribe_Values.Look(ref heading, "eyeHeading", Vector3.back);
            Scribe_Values.Look(ref flightInitialized, "eyeFlightInitialized");
        }
    }

    public sealed partial class EyeOfCthulhu : EyeBossPawn
    {
        private EyeAction action;
        private int actionStarted;
        private int nextAction;
        private bool phaseTwo;
        private int chargesRemaining;
        private float chargeSpeed;
        private Vector3 chargeOrigin;
        private Vector3 chargeEnd;
        private Vector3 home;
        private float hoverSide = 1f;
        private Pawn target;
        private int previousTargetId = -1;
        private int nextTargetCheck;
        private int nextServants;
        private List<EyeServant> servants = new List<EyeServant>();
        private List<int> hitPawnIds = new List<int>();
        protected override float BaseBossHealth => EyeRules.Health;
        public bool PhaseTwo => phaseTwo;
        public bool Transforming => action == EyeAction.Transform;
        public EyeAction CurrentAction => action;
        public int ActiveServants => servants.FindAll(p => p != null && p.Spawned && !p.Dead && p.Map == Map).Count;
        public float CollisionRadius => phaseTwo ? 1.65f : 1.8f;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad)
            {
                home = flightPosition;
                nextAction = Now + 150;
                nextServants = Now + 210;
                hoverSide = Rand.Bool ? 1f : -1f;
            }
            if (!Finite(home) || !home.ToIntVec3().InBounds(map)) home = flightPosition;
            if (nextBloodVolley < 0) nextBloodVolley = Now + 75;
            if (action == EyeAction.BloodWindup && (!phaseTwo || !Finite(bloodAim) || bloodAim.sqrMagnitude < .01f))
                FinishRound(60);
            if (!Enum.IsDefined(action) || ((action == EyeAction.Windup || action == EyeAction.Charge) &&
                (!Finite(chargeEnd) || !chargeEnd.ToIntVec3().InBounds(map)))) FinishRound(90);
        }

        protected override void Tick() { base.Tick(); TickCombat(); }

        private void TickCombat()
        {
            if (!Spawned || Dead) return;
            if (CurrentBossHealth <= 0) { Kill(null); return; }
            pather?.StopDead();
            if (!phaseTwo && !Transforming && CurrentBossHealth <= MaxBossHealth * .5f)
                StartTransformation();
            if (Transforming)
            {
                if (Now - actionStarted >= EyeRules.TransformTicks)
                {
                    phaseTwo = true;
                    nextBloodVolley = Now + 75;
                    FinishRound(75);
                    if (Map.flecks != null) FleckMaker.ThrowDustPuff(flightPosition, Map, 2.4f);
                }
                return;
            }
            if (action == EyeAction.BloodWindup) { TickBloodWindup(); return; }
            if (TryBeginBloodVolley()) return;
            if (action == EyeAction.Windup)
            {
                if (Now - actionStarted >= EyeRules.ChargeWindupTicks(phaseTwo, EncounterDifficulty))
                {
                    action = EyeAction.Charge;
                    actionStarted = Now;
                    hitPawnIds.Clear();
                }
                return;
            }
            if (action == EyeAction.Charge) { TickCharge(); return; }
            if (action == EyeAction.Recover)
            {
                if (Now < nextAction) return;
                if (chargesRemaining > 0 && BeginCharge()) return;
                action = EyeAction.Hover;
                nextAction = Now + (phaseTwo ? 75 : 150);
                hoverSide = -hoverSide;
            }
            if (Now >= nextTargetCheck || !ValidTarget(target))
            { target = ChooseColonist(previousTargetId); nextTargetCheck = Now + 45; }
            Hover();
            if (target == null) return;
            if (!phaseTwo && EncounterDifficulty != RCBossDifficulty.Normal && Now >= nextServants) TrySummonServants();
            if (Now >= nextAction)
            {
                chargesRemaining = EyeRules.Charges(phaseTwo, CurrentBossHealth, MaxBossHealth);
                if (!BeginCharge()) nextAction = Now + 35;
            }
        }

        private void Hover()
        {
            Vector3 goal;
            if (ValidTarget(target))
                goal = target.Position.ToVector3Shifted() + new Vector3(hoverSide * (phaseTwo ? 8f : 10f), 0, 7f);
            else
            {
                float angle = (Now + thingIDNumber * 19) * .005f;
                goal = home + new Vector3(Mathf.Cos(angle) * 7f, 0, Mathf.Sin(angle) * 7f);
            }
            float distSq = (Flat(goal) - flightPosition).sqrMagnitude;
            float baseSpeed = phaseTwo ? .115f : .095f;
            // 距殖民者很远时略微加速赶路入场，避免边缘刷出飞半天
            float speed = distSq > 400f ? baseSpeed * 1.45f : baseSpeed;
            DriftToward(goal, speed);
            if (ValidTarget(target))
            {
                Vector3 facing = (Flat(target.DrawPos) - flightPosition).normalized;
                if (facing.sqrMagnitude > .01f) heading = Vector3.Lerp(heading, facing, .15f).normalized;
            }
        }

        private bool BeginCharge()
        {
            target = ChooseColonist(previousTargetId);
            if (!ValidTarget(target)) { chargesRemaining = 0; return false; }
            Vector3 difference = Flat(target.DrawPos) - flightPosition;
            // 太远时先加速靠近至 26 格内再冲刺，避免在屏幕外白空冲
            if (difference.sqrMagnitude > 26f * 26f) return false;
            if (difference.sqrMagnitude < .1f) difference = heading;
            Vector3 direction = difference.normalized;
            chargeOrigin = flightPosition;
            float reach = Math.Min(phaseTwo ? 28f : 24f, difference.magnitude + 5.5f);
            chargeEnd = ClampFlight(chargeOrigin + direction * reach);
            if ((chargeEnd - chargeOrigin).sqrMagnitude < 4f) return false;
            previousTargetId = target.thingIDNumber;
            heading = direction;
            chargeSpeed = EyeRules.ChargeSpeed(phaseTwo, CurrentBossHealth, MaxBossHealth, EncounterDifficulty);
            chargesRemaining = Math.Max(0, chargesRemaining - 1);
            action = EyeAction.Windup;
            actionStarted = Now;
            jobs?.StopAll();
            return true;
        }

        private void TickCharge()
        {
            Vector3 delta = chargeEnd - flightPosition;
            Vector3 next = delta.sqrMagnitude <= chargeSpeed * chargeSpeed ? chargeEnd : flightPosition + delta.normalized * chargeSpeed;
            next = ClampFlight(next);
            SweepDamage(flightPosition, next, CollisionRadius, phaseTwo ? 16f : 12f, hitPawnIds);
            MoveFlight(next);
            if ((next - chargeEnd).sqrMagnitude > .04f) return;
            action = EyeAction.Recover;
            actionStarted = Now;
            nextAction = Now + (chargesRemaining > 0 ? 18 : phaseTwo ? 120 : 90);
        }

        private void FinishRound(int pause)
        {
            action = EyeAction.Recover;
            actionStarted = Now;
            nextAction = Now + pause;
            chargesRemaining = 0;
        }

        private void StartTransformation()
        {
            if (phaseTwo || Transforming || !Spawned || Dead) return;
            action = EyeAction.Transform;
            actionStarted = Now;
            chargesRemaining = 0;
            hitPawnIds.Clear();
            jobs?.StopAll();
            pather?.StopDead();
        }

        public void BeginSecondPhaseForDebug() => StartTransformation();

        private void TrySummonServants()
        {
            nextServants = Now + 360;
            servants.RemoveAll(p => p == null || p.Destroyed || p.Dead || !p.Spawned || p.Map != Map);
            int count = Math.Min(2, EyeRules.ServantLimit - servants.Count);
            if (count <= 0) return;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("RC_EyeServantKind");
            if (kind == null) return;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Position, 6f, true))
            {
                if (cell.DistanceToSquared(Position) < 9 || !FlightCellClear(cell, Map, .25f) || cell.GetFirstPawn(Map) != null) continue;
                if (PawnGenerator.GeneratePawn(kind, Faction.OfInsects) is not EyeServant servant) return;
                servant.SetOwner(this);
                servant.SetEncounterDifficulty(EncounterDifficulty);
                GenSpawn.Spawn(servant, cell, Map);
                servants.Add(servant);
                if (Map.flecks != null) FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), Map, .8f);
                if (--count <= 0) break;
            }
        }

        protected override void CleanupEncounter()
        {
            foreach (EyeServant servant in servants)
                if (servant != null && !servant.Destroyed) servant.Destroy(DestroyMode.Vanish);
            servants.Clear();
        }

        protected override void OnDefeated(Map map, IntVec3 cell)
        {
            if (map != null) BossRewardQueue.RunWithDifficulty(EncounterDifficulty, () => map.GetComponent<EyeCthulhuRewards>().QueueVictory(thingIDNumber, cell));
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
            if (!Prefs.DevMode || !Spawned || Dead) yield break;
            yield return new Command_Action
            {
                defaultLabel = "DEV：眼球二阶段",
                defaultDesc = "播放两秒变形，进入二阶段，不会扣血或使本体离开地图",
                action = BeginSecondPhaseForDebug
            };
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref action, "eyeAction");
            Scribe_Values.Look(ref actionStarted, "eyeActionStarted");
            Scribe_Values.Look(ref nextAction, "eyeNextAction");
            Scribe_Values.Look(ref phaseTwo, "eyePhaseTwo");
            Scribe_Values.Look(ref chargesRemaining, "eyeChargesRemaining");
            Scribe_Values.Look(ref chargeSpeed, "eyeChargeSpeed");
            Scribe_Values.Look(ref chargeOrigin, "eyeChargeOrigin");
            Scribe_Values.Look(ref chargeEnd, "eyeChargeEnd");
            Scribe_Values.Look(ref home, "eyeHome");
            Scribe_Values.Look(ref hoverSide, "eyeHoverSide", 1f);
            Scribe_References.Look(ref target, "eyeTarget");
            Scribe_Values.Look(ref previousTargetId, "eyePreviousTargetId", -1);
            Scribe_Values.Look(ref nextTargetCheck, "eyeNextTargetCheck");
            Scribe_Values.Look(ref nextServants, "eyeNextServants");
            Scribe_Values.Look(ref nextBloodVolley, "eyeNextBloodVolley", -1);
            Scribe_Values.Look(ref bloodAim, "eyeBloodAim");
            Scribe_Collections.Look(ref servants, "eyeServants", LookMode.Reference);
            Scribe_Collections.Look(ref hitPawnIds, "eyeHitPawnIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { servants ??= new List<EyeServant>(); hitPawnIds ??= new List<int>(); }
        }
    }

    public sealed partial class EyeServant : EyeBossPawn
    {
        private EyeOfCthulhu owner;
        private bool ownerAssigned;
        private Pawn target;
        private int nextTarget;
        private Dictionary<int, int> contactCooldowns = new Dictionary<int, int>();
        protected override float BaseBossHealth => 20f;
        protected override float Clearance => .25f;
        public EyeOfCthulhu Owner => owner;
        public void SetOwner(EyeOfCthulhu eye) { owner = eye; ownerAssigned = eye != null; }

        protected override void Tick()
        {
            base.Tick();
            TickServant();
        }

        private void TickServant()
        {
            if (!Spawned || Dead) return;
            if (ownerAssigned && (owner == null || owner.Dead || owner.Destroyed || !owner.Spawned || owner.Map != Map))
            { Destroy(DestroyMode.Vanish); return; }
            if (CurrentBossHealth <= 0) { Kill(null); return; }
            pather?.StopDead();
            if (Now >= nextTarget || !ValidTarget(target)) { target = ChooseColonist(); nextTarget = Now + 120; }
            if (ValidTarget(target)) DriftToward(target.DrawPos, .05f); // 3 cells/sec; slower than an ordinary colonist.
            else if (owner != null) DriftToward(owner.FlightPosition + new Vector3(Mathf.Sin(Now * .02f + thingIDNumber) * 4f, 0, Mathf.Cos(Now * .02f + thingIDNumber) * 4f), .04f);
            if (Now % 15 != thingIDNumber % 15) return;
            foreach (Pawn pawn in new List<Pawn>(Map.mapPawns.AllPawnsSpawned))
            {
                if (!ValidTarget(pawn) || (Flat(pawn.DrawPos) - flightPosition).sqrMagnitude > .9f * .9f ||
                    contactCooldowns.TryGetValue(pawn.thingIDNumber, out int next) && Now < next ||
                    !GenSight.LineOfSight(Position, pawn.Position, Map, true)) continue;
                contactCooldowns[pawn.thingIDNumber] = Now + 90;
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 5f, 0f, -1f, this));
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "eyeServantOwner");
            Scribe_Values.Look(ref ownerAssigned, "eyeServantOwnerAssigned");
            Scribe_References.Look(ref target, "eyeServantTarget");
            Scribe_Values.Look(ref nextTarget, "eyeServantNextTarget");
            Scribe_Collections.Look(ref contactCooldowns, "eyeServantContactCooldowns", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) contactCooldowns ??= new Dictionary<int, int>();
        }
    }

    public sealed class JobGiver_EyeOfCthulhu : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(JobDefOf.Wait, 120);
    }
}
