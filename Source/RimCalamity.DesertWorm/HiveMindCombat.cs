using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class HiveMind : EvilBossPawn
    {
        private enum Move { Circle, Emergence, AimVolley, AimDash, Dash, HoverApproach, AimSweep, Sweep, Recover }

        private const float PhaseTwoFraction = 0.80f;
        private const int VolleyTell = 32;
        private const int NormalDashTell = 36;
        private const int RevengeanceDashTell = 48;
        private const int DeathDashTell = 42;
        private const float DashSpeed = .62f;
        private const float DashRadius = 1.10f;
        private const float HoverApproachSpeed = .25f;
        private const float SweepSpeed = .26f;
        private const float SweepRadius = 1.15f;
        private const int SweepFirstTell = 32;
        private const int SweepTurnTell = 16;
        private const int SweepCloudInterval = 12;
        internal const float VolleyRange = 19f;
        internal const float VolleyHalfAngle = 32f;

        private bool secondPhase;
        private Move move;
        private int startedAt, endsAt, attackAt, attackIndex;
        private int sweepPassesRemaining, nextSweepCloudAt;
        private float sweepDir = 1f;
        private Vector3 attackStart, attackEnd, volleyDirection, hoverTarget;
        private Pawn focus;
        private List<int> dashHits = new();
        private readonly List<Pawn> contacts = new();

        protected override float BaseBossHealth => 650f;
        public override bool ShowBossBar => true;
        public bool SecondPhase => secondPhase;
        private int DashTellTicks => EncounterDifficulty switch
        {
            RCBossDifficulty.Normal => NormalDashTell,
            RCBossDifficulty.Death => DeathDashTell,
            _ => RevengeanceDashTell
        };

        public override string BattleStatus => PhaseOneTelegraphingVolley
            ? "腐孢喷射"
            : move switch
            {
                Move.Emergence => "腐巢蜕变",
                Move.AimVolley => "腐孢喷射",
                Move.AimDash or Move.Dash => "腐巢冲撞",
                Move.HoverApproach or Move.AimSweep or Move.Sweep => "毒云横掠",
                _ => ""
            };

        protected override void TickEncounter()
        {
            TickRain();
            if (!Spawned || Dead || CurrentBossHealth <= 0f) return;

            if (!secondPhase)
            {
                if (CurrentBossHealth <= MaxBossHealth * PhaseTwoFraction)
                {
                    secondPhase = true;
                    CancelPhaseOneSporeVolley();
                    ClearBrood();
                    ClearClouds();
                    HiveMindPresentation.Burst(Map, FlightPosition, 2.6f);
                    Enter(Move.Emergence, 52);
                }
                else
                    TickPhaseOne();
                return;
            }

            switch (move)
            {
                case Move.Circle:
                    TickCircle();
                    break;
                case Move.Emergence when Now >= endsAt:
                    attackAt = Now + 45;
                    Enter(Move.Circle, 0);
                    break;
                case Move.AimVolley when Now >= endsAt:
                    FireSporeVolley(volleyDirection);
                    Recover(52);
                    break;
                case Move.AimDash when Now >= endsAt:
                    dashHits.Clear();
                    Enter(Move.Dash, Mathf.Max(6, Mathf.CeilToInt((attackEnd - attackStart).magnitude / DashSpeed)));
                    break;
                case Move.Dash:
                    TickDash();
                    break;
                case Move.HoverApproach:
                    TickHoverApproach();
                    break;
                case Move.AimSweep when Now >= endsAt:
                    dashHits.Clear();
                    nextSweepCloudAt = Now + 5;
                    Enter(Move.Sweep, Mathf.Clamp(Mathf.CeilToInt((attackEnd - attackStart).magnitude / SweepSpeed), 12, 55));
                    break;
                case Move.Sweep:
                    TickSweep();
                    break;
                case Move.Recover when Now >= endsAt:
                    Enter(Move.Circle, 0);
                    break;
            }
        }

        private void TickCircle()
        {
            if (!ValidThreat(focus) || this.IsHashIntervalTick(30)) focus = FindThreat(150f);
            if (focus == null) return;
            Vector3 toTarget = Flat(focus.DrawPos) - FlightPosition;
            float distance = toTarget.magnitude;
            if (distance < .05f) return;
            Vector3 direct = toTarget / distance;

            if (Now >= attackAt && distance <= 21f && GenSight.LineOfSight(Position, focus.Position, Map, true))
            {
                attackStart = FlightPosition;
                heading = direct;
                Rotation = Rot4.FromAngleFlat(heading.AngleFlat());
                int turn = ++attackIndex;

                // 普通难度：二阶段仅在短前摇后冲撞（不喷孢、不横冲毒云）
                if (EncounterDifficulty == RCBossDifficulty.Normal)
                {
                    if (distance <= 17.5f && TryStartDash(direct, distance)) return;
                    attackIndex--;
                }
                // 复仇难度：二阶段冲撞 + 间歇悬浮到殖民者正上方左右横冲并释放毒云
                else if (EncounterDifficulty == RCBossDifficulty.Revengeance)
                {
                    if (turn % 3 == 0 && TryStartHoverSweep(turn)) return;
                    if (distance <= 17.5f && TryStartDash(direct, distance)) return;
                    attackIndex--;
                }
                // 死亡难度：二阶段冲撞 + 毒孢喷射（诅咒焰）+ 悬浮横冲释毒云
                else
                {
                    int pattern = turn % 3;
                    if (pattern == 0 && TryStartHoverSweep(turn)) return;
                    if (pattern == 2)
                    {
                        volleyDirection = direct;
                        Enter(Move.AimVolley, VolleyTell);
                        return;
                    }
                    if (distance <= 17.5f && TryStartDash(direct, distance)) return;
                    volleyDirection = direct;
                    Enter(Move.AimVolley, VolleyTell);
                    return;
                }
            }

            float bias = Mathf.Clamp((distance - 8f) / 5f, -1f, 1f);
            float side = ((attackIndex + thingIDNumber) & 1) == 0 ? 1f : -1f;
            Vector3 tangent = new Vector3(direct.z, 0f, -direct.x) * side;
            Vector3 steering = distance > 15f ? direct : (tangent + direct * bias).normalized;
            Advance(FlightPosition + steering, .09f);
        }

        private bool TryStartDash(Vector3 direct, float distance)
        {
            attackStart = FlightPosition;
            attackEnd = TraceOpenFrom(attackStart, direct, Mathf.Min(17.5f, distance + 2.2f));
            if ((attackEnd - attackStart).sqrMagnitude < 5.5f) return false;
            Enter(Move.AimDash, DashTellTicks);
            return true;
        }

        // 悬浮到殖民者正上方（+Z 方向）的一侧，准备左右横冲并沿途撒下毒云
        private bool TryStartHoverSweep(int turn)
        {
            if (!ValidThreat(focus)) return false;
            Vector3 targetPos = Flat(focus.DrawPos);
            float preferredDir = ((turn / 3) & 1) == 0 ? 1f : -1f;
            float[] zOffsets = { 4.4f, 3.5f, 5.2f, 2.8f };
            float[] xSpans = { 4.6f, 3.6f, 2.6f };
            float[] dirs = { preferredDir, -preferredDir };

            foreach (float dirSign in dirs)
            {
                Vector3 sweepVec = new Vector3(dirSign, 0f, 0f);
                foreach (float zOff in zOffsets)
                {
                    foreach (float xSpan in xSpans)
                    {
                        Vector3 candidate = targetPos + new Vector3(-dirSign * xSpan, 0f, zOff);
                        IntVec3 cell = candidate.ToIntVec3();
                        if (!Open(cell, Map)) continue;
                        Vector3 sweepEnd = TraceOpenFrom(candidate, sweepVec, xSpan * 2f + .6f);
                        if ((sweepEnd - candidate).sqrMagnitude < 18f) continue;
                        sweepDir = dirSign;
                        hoverTarget = candidate;
                        sweepPassesRemaining = 2;
                        Enter(Move.HoverApproach, 85);
                        return true;
                    }
                }
            }
            return false;
        }

        private void TickHoverApproach()
        {
            if (ValidThreat(focus) && Now - startedAt < 32 && this.IsHashIntervalTick(6))
            {
                Vector3 updated = Flat(focus.DrawPos) + new Vector3(-sweepDir * 4.4f, 0f, 4.2f);
                if (Open(updated.ToIntVec3(), Map) &&
                    (TraceOpenFrom(updated, new Vector3(sweepDir, 0f, 0f), 9.4f) - updated).sqrMagnitude >= 16f)
                    hoverTarget = updated;
            }
            Vector3 delta = hoverTarget - FlightPosition;
            if (delta.sqrMagnitude > .72f && Now < endsAt)
            {
                Advance(hoverTarget, HoverApproachSpeed);
                return;
            }
            BeginSweepPass();
        }

        private void BeginSweepPass()
        {
            attackStart = FlightPosition;
            Vector3 dir = new Vector3(sweepDir, 0f, 0f);
            attackEnd = TraceOpenFrom(attackStart, dir, 9.4f);
            if ((attackEnd - attackStart).sqrMagnitude < 9f)
            {
                sweepDir = -sweepDir;
                dir = new Vector3(sweepDir, 0f, 0f);
                attackEnd = TraceOpenFrom(attackStart, dir, 9.4f);
                if ((attackEnd - attackStart).sqrMagnitude < 9f)
                {
                    Recover(45);
                    return;
                }
            }
            heading = dir;
            Rotation = Rot4.FromAngleFlat(heading.AngleFlat());
            Enter(Move.AimSweep, sweepPassesRemaining >= 2 ? SweepFirstTell : SweepTurnTell);
        }

        private void TickSweep()
        {
            Vector3 previous = FlightPosition;
            Vector3 next = Vector3.MoveTowards(previous, attackEnd, SweepSpeed);
            if (!Open(next.ToIntVec3(), Map) || !GenSight.LineOfSight(Position, next.ToIntVec3(), Map, true))
            {
                FinishSweepPass();
                return;
            }
            MoveTo(next);
            HitDash(previous, next);
            if (!Spawned || Dead || CurrentBossHealth <= 0f) return;

            if (Now >= nextSweepCloudAt)
            {
                nextSweepCloudAt = Now + SweepCloudInterval;
                DropSweepCloud();
                HiveMindPresentation.Burst(Map, FlightPosition, .95f);
            }
            if (Now >= endsAt || (next - attackEnd).sqrMagnitude < .04f)
                FinishSweepPass();
        }

        private void DropSweepCloud()
        {
            // 毒云落在悬浮本体正下方偏向殖民者所在纵带的位置，确保能覆盖玩家走位区
            float[] dropOffsets = { -2.4f, -1.4f, 0f };
            foreach (float dz in dropOffsets)
            {
                IntVec3 cell = (FlightPosition + new Vector3(0f, 0f, dz)).ToIntVec3();
                if (!cell.InBounds(Map) || !Open(cell, Map)) continue;
                SpawnToxicCloud(cell, 2.35f, 26, 150, 50, 4f);
                return;
            }
            SpawnToxicCloud(Position, 2.35f, 26, 150, 50, 4f);
        }

        private void FinishSweepPass()
        {
            sweepPassesRemaining--;
            if (sweepPassesRemaining > 0)
            {
                sweepDir = -sweepDir;
                BeginSweepPass();
            }
            else
                Recover(62);
        }

        internal Pawn FindThreat(float range)
        {
            Pawn colonist = Target(range);
            if (colonist != null) return colonist;
            Pawn closest = null;
            float best = range * range;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (!ValidThreat(pawn)) continue;
                float distance = pawn.Position.DistanceToSquared(Position);
                if (distance >= best) continue;
                best = distance;
                closest = pawn;
            }
            return closest;
        }

        private bool ValidThreat(Pawn pawn) => pawn != null && pawn != this && pawn.Spawned &&
            pawn.Map == Map && !pawn.Dead && !pawn.Downed && this.HostileTo(pawn);

        private Vector3 TraceOpenFrom(Vector3 origin, Vector3 direction, float distance)
        {
            IntVec3 originCell = origin.ToIntVec3();
            Vector3 end = origin;
            for (float step = .30f; step <= distance; step += .30f)
            {
                Vector3 next = origin + direction * step;
                IntVec3 cell = next.ToIntVec3();
                if (!Open(cell, Map) || !GenSight.LineOfSight(originCell, cell, Map, true)) break;
                end = next;
            }
            return end;
        }

        internal void FireSporeVolley(Vector3 aimDirection)
        {
            if (aimDirection.sqrMagnitude < .001f) return;
            ThingDef projectile = DefDatabase<ThingDef>.GetNamedSilentFail("RC_HiveMindClot");
            if (projectile == null) return;
            HiveMindPresentation.Burst(Map, FlightPosition, 1.1f);
            for (int shot = 0; shot < 5; shot++)
            {
                float angle = (shot - 2) * VolleyHalfAngle * .5f;
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * aimDirection.normalized;
                Vector3 mouth = FlightPosition + direction * .55f;
                IntVec3 cell = mouth.ToIntVec3();
                if (!HiveMindClot.Open(cell, Map) || !GenSight.LineOfSight(Position, cell, Map, true)) continue;
                var clot = (HiveMindClot)GenSpawn.Spawn(projectile, cell, Map);
                clot.LaunchClot(this, mouth, direction, VolleyRange);
            }
        }

        private void TickDash()
        {
            Vector3 previous = FlightPosition;
            Vector3 next = Vector3.MoveTowards(previous, attackEnd, DashSpeed);
            if (!Open(next.ToIntVec3(), Map) || !GenSight.LineOfSight(Position, next.ToIntVec3(), Map, true))
            {
                Recover(EncounterDifficulty == RCBossDifficulty.Normal ? 56 : 66);
                return;
            }
            MoveTo(next);
            HitDash(previous, next);
            if (!Spawned || Dead || CurrentBossHealth <= 0f) return;
            if (this.IsHashIntervalTick(5))
                HiveMindPresentation.Burst(Map, previous, .65f);
            if (Now >= endsAt || (next - attackEnd).sqrMagnitude < .01f)
                Recover(EncounterDifficulty == RCBossDifficulty.Normal ? 56 : 66);
        }

        private void HitDash(Vector3 from, Vector3 to)
        {
            Vector3 step = to - from;
            float length = step.sqrMagnitude;
            if (length < .00001f) return;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.Position.DistanceToSquared(Position) > 9 || !ValidThreat(pawn) || dashHits.Contains(pawn.thingIDNumber)) continue;
                Vector3 relative = Flat(pawn.DrawPos) - from;
                float fraction = Mathf.Clamp01(Vector3.Dot(relative, step) / length);
                if ((relative - step * fraction).sqrMagnitude <= DashRadius * DashRadius &&
                    GenSight.LineOfSight(Position, pawn.Position, Map, true))
                    contacts.Add(pawn);
            }
            foreach (Pawn pawn in contacts)
            {
                if (!Spawned || Dead || !ValidThreat(pawn)) continue;
                dashHits.Add(pawn.thingIDNumber);
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 15f, 0f, heading.AngleFlat(), this));
            }
            contacts.Clear();
        }

        private void Recover(int ticks)
        {
            Enter(Move.Recover, ticks);
            attackAt = endsAt + (EncounterDifficulty == RCBossDifficulty.Normal ? 46 : 52);
        }

        private void Enter(Move next, int ticks)
        {
            move = next;
            startedAt = Now;
            endsAt = Now + ticks;
        }

        protected override void CleanupEncounter()
        {
            CancelPhaseOneSporeVolley();
            ClearBrood();
            ClearClouds();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            CleanupEncounter();
            base.DeSpawn(mode);
        }

        protected override void SettleDefeatReward(Map map, IntVec3 cell) =>
            map.GetComponent<EvilBossRewards>()?.QueueHiveMind(thingIDNumber, cell);

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || PhaseOneHidden || Position.Fogged(Map)) return;
            if (PhaseOneTelegraphingVolley)
            {
                float p1Progress = Mathf.Clamp01((Now - p1SporeStartedAt) / (float)Mathf.Max(1, p1SporeEndsAt - p1SporeStartedAt));
                HiveMindPresentation.DrawVolleyWarning(FlightPosition, p1SporeDirection, p1Progress);
            }
            float progress = Mathf.Clamp01((Now - startedAt) / (float)Mathf.Max(1, endsAt - startedAt));
            if (move == Move.AimDash)
                CrabulonPresentation.DrawChargeWarning(attackStart, attackEnd, DashRadius, progress);
            if (move == Move.AimSweep)
                HiveMindPresentation.DrawSweepWarning(attackStart, attackEnd, SweepRadius, progress);
            if (move == Move.AimVolley)
                HiveMindPresentation.DrawVolleyWarning(attackStart, volleyDirection, progress);
            HiveMindPresentation.DrawBody(this, move == Move.Emergence ? progress : 1f, Now);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref secondPhase, "hiveMindSecondPhase");
            Scribe_Values.Look(ref move, "hiveMindMove");
            Scribe_Values.Look(ref startedAt, "hiveMindStartedAt");
            Scribe_Values.Look(ref endsAt, "hiveMindEndsAt");
            Scribe_Values.Look(ref attackAt, "hiveMindAttackAt");
            Scribe_Values.Look(ref attackIndex, "hiveMindAttackIndex");
            Scribe_Values.Look(ref sweepPassesRemaining, "hiveMindSweepPasses");
            Scribe_Values.Look(ref nextSweepCloudAt, "hiveMindNextSweepCloudAt");
            Scribe_Values.Look(ref sweepDir, "hiveMindSweepDir", 1f);
            Scribe_Values.Look(ref attackStart, "hiveMindAttackStart");
            Scribe_Values.Look(ref attackEnd, "hiveMindAttackEnd");
            Scribe_Values.Look(ref volleyDirection, "hiveMindVolleyDirection");
            Scribe_Values.Look(ref hoverTarget, "hiveMindHoverTarget");
            Scribe_References.Look(ref focus, "hiveMindFocus");
            Scribe_Collections.Look(ref dashHits, "hiveMindDashHits", LookMode.Value);
            dashHits ??= new List<int>();
            ExposePhaseOne();
        }
    }

    public sealed class HiveMindBrood : EvilBossPawn
    {
        private HiveMind owner;
        internal int OrbitSlot { get; private set; } = -1;

        protected override float BaseBossHealth => 18f;

        internal void Bind(HiveMind hiveMind, int slot)
        {
            owner = hiveMind;
            OrbitSlot = slot;
        }

        protected override void TickEncounter()
        {
            if (owner == null || !owner.KeepsBrood || owner.Map != Map || OrbitSlot < 0)
            {
                Destroy();
                return;
            }
            OrbitNow();
        }

        internal void OrbitNow()
        {
            heading = owner.OrbitDirection(OrbitSlot);
            if (owner.TryOrbitPosition(OrbitSlot, out Vector3 point)) MoveTo(point);
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Vector3 point = DrawPos;
            point.z += .14f + Mathf.Sin((Find.TickManager.TicksGame + thingIDNumber * 7) * .07f) * .06f;
            EvilBossDrawing.Sprite(point, "RimCalamity/HiveMind/HiveMindEye", 1.17f, heading.AngleFlat());
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "hiveMindBroodOwner");
            int slot = OrbitSlot;
            Scribe_Values.Look(ref slot, "hiveMindBroodSlot", -1);
            OrbitSlot = slot;
        }
    }
}
