using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class UnderworldMonsterProperties : DefModExtension
    {
        public string role = "Bat";
        public float detectionRadius = 26f, territoryRadius = 44f, drawSize = 1.5f;
        public float flightSpeed = 4.0f, preferredRange = 10f;
        public float contactDamage = 10f, bodyContactDamage = 7f, igniteChance;
        public int contactCooldownTicks = 75;
        public int shotWarmupTicks = 48, shotIntervalTicks = 24, shotsPerCycle = 3, cycleCooldownTicks = 140;
        public int teleportWindupTicks = 45;
        public float teleportRadius = 13f, teleportTargetClearance = 5f;
        public int segmentCount = 9;
        public float segmentSpacing = .95f;
        public float deathSplashRadius, deathSplashDamage;
        public int hellstoneMin, hellstoneMax, gelMin, gelMax;
        public bool dropsVoodooDoll, inflictsBrimstoneFlames;
        public ThingDef projectile;
    }

    // 地狱肉前全敌对怪物：统一索敌玩家阵营（含殖民者、动物与机械体），免疫高温着火，兼容单图占位与后续三向贴图
    public sealed class UnderworldMonster : Pawn
    {
        private const int TrailLimit = 320;
        private static readonly Vector3[] DemonHoverSlots =
        {
            new Vector3(-1.15f, 0f, .85f),
            new Vector3(1.15f, 0f, .85f),
            new Vector3(0f, 0f, 1.35f)
        };

        private IntVec3 home = IntVec3.Invalid, teleportCell = IntVec3.Invalid;
        private Vector3 flightPosition, prevFlightPosition, heading = Vector3.forward, goalPos, recoilGoal, velocity, dashDir = Vector3.right;
        private float lastTickRealTime, smoothTickStep = 1f / 60f, rollAngle;
        private bool flightInitialized, rewardsGiven, facesWest;
        private Pawn prey;
        private int nextActionTick, shotsFired, teleportAt, nextContactTick, rememberUntil, nextGoalTick, recoilUntil, demonPhase, dashUntil, rageUntil;
        private List<UnderworldDemonScythe> chargedScythes = new();
        private readonly List<Vector3> serpentTrail = new();
        private readonly Dictionary<int, int> serpentHits = new();

        public UnderworldMonsterProperties Config => def.GetModExtension<UnderworldMonsterProperties>();
        public bool IsGround => Config.role == "LavaSlime";
        public bool IsBat => Config.role == "Bat";
        public bool IsImp => Config.role == "Imp";
        public bool IsSerpent => Config.role == "Serpent";
        public bool IsDespairStone => Config.role == "DespairStone";
        public bool IsScryllar => Config.role == "Scryllar";
        public bool IsHeatSpirit => Config.role == "HeatSpirit";
        public bool IsCalamityEye => Config.role == "CalamityEye";
        public bool IsFlying => Config.role is "Bat" or "Demon" or "SoulSlurper" or "DespairStone" or "Scryllar" or "HeatSpirit" or "CalamityEye";
        public bool UsesCustomControl => !IsGround;
        public IntVec3 Home => home.IsValid ? home : Position;
        public bool Teleporting => teleportAt > 0;
        internal Vector3 AimDirection => ValidTarget(prey)
            ? (prey.DrawPos.Yto0() - flightPosition).sqrMagnitude > .001f ? (prey.DrawPos.Yto0() - flightPosition).normalized : heading
            : (heading.sqrMagnitude > .001f ? heading.normalized : Vector3.forward);

        internal Vector3 VisualFlightPosition
        {
            get
            {
                if (!flightInitialized) return Position.ToVector3Shifted().Yto0();
                if (Find.TickManager.Paused || lastTickRealTime <= 0f) return flightPosition;
                if ((flightPosition - prevFlightPosition).sqrMagnitude > 4f) return flightPosition;
                float alpha = Mathf.Clamp01((Time.realtimeSinceStartup - lastTickRealTime) / Mathf.Max(.004f, smoothTickStep));
                return Vector3.Lerp(prevFlightPosition, flightPosition, alpha);
            }
        }

        public override Vector3 DrawPos => Spawned && !Dead && (IsFlying || IsSerpent) && flightInitialized
            ? new Vector3(VisualFlightPosition.x, AltitudeLayer.Pawn.AltitudeFor(), VisualFlightPosition.z)
            : base.DrawPos;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad && Faction == null && Faction.OfAncientsHostile != null)
                SetFactionDirect(Faction.OfAncientsHostile);
            if (!home.InBounds(map)) home = Position;
            if (!flightInitialized || !flightPosition.ToIntVec3().InBounds(map))
            {
                flightPosition = Position.ToVector3Shifted().Yto0();
                flightInitialized = true;
            }
            prevFlightPosition = flightPosition;
            lastTickRealTime = 0f;
            if (!respawningAfterLoad)
            {
                nextActionTick = Find.TickManager.TicksGame + Rand.RangeInclusive(20, Math.Max(25, Config.shotWarmupTicks));
                if (IsSerpent) SeedSerpentTrail();
            }
            else if (IsSerpent && serpentTrail.Count == 0)
            {
                SeedSerpentTrail();
            }
        }

        private void SeedSerpentTrail()
        {
            serpentTrail.Clear();
            Vector3 back = heading.sqrMagnitude > .001f ? -heading.normalized : -Vector3.forward;
            int total = Math.Max(32, Config.segmentCount * 8);
            for (int i = 0; i < total; i++)
                serpentTrail.Add(flightPosition + back * (i * .16f));
        }

        private bool ValidTarget(Pawn p) =>
            p is { Spawned: true, Dead: false, Downed: false } && p.Map == Map &&
            p.Faction == Faction.OfPlayer && this.HostileTo(p) &&
            p.Position.DistanceToSquared(Home) <= Config.territoryRadius * Config.territoryRadius;

        public Pawn FindPrey()
        {
            if (!Spawned || Dead || Map == null) return null;
            int now = Find.TickManager.TicksGame;
            bool needLos = IsGround;
            if (ValidTarget(prey) && prey.Position.InHorDistOf(Position, Config.detectionRadius) &&
                (!needLos || GenSight.LineOfSight(Position, prey.Position, Map, true)))
            {
                rememberUntil = now + 300;
                return prey;
            }
            if (IsImp && ValidTarget(prey) && now < rememberUntil && prey.Position.InHorDistOf(Position, Config.detectionRadius + 6f))
                return prey;

            Pawn best = null;
            float bestDist = float.MaxValue;
            float maxSq = Config.detectionRadius * Config.detectionRadius;
            foreach (Pawn candidate in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (!ValidTarget(candidate)) continue;
                float rawSq = (candidate.Position - Position).LengthHorizontalSquared;
                if (rawSq > maxSq) continue;
                float score = RogueStealthUtility.EffectiveDistSq(candidate, rawSq);
                if (score >= bestDist) continue;
                if (needLos && !GenSight.LineOfSight(Position, candidate.Position, Map, true)) continue;
                bestDist = score;
                best = candidate;
            }
            prey = best;
            if (prey != null) rememberUntil = now + 300;
            return prey;
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Spawned || Dead || totalDamageDealt <= 0f) return;
            // 火焰小鬼受击提前触发瞬移闪避
            if (IsImp && teleportAt <= 0)
            {
                IntVec3 dest = PickDryTeleportCell();
                if (dest.IsValid)
                {
                    teleportCell = dest;
                    teleportAt = Find.TickManager.TicksGame + Math.Max(18, Config.teleportWindupTicks / 2);
                }
            }
            // 斯克瑞拉受击短时进入暴走疾冲
            if (IsScryllar)
                rageUntil = Math.Max(rageUntil, Find.TickManager.TicksGame + 240);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead) return;
            if (Downed) { Kill(null); return; }
            if (Rotation == Rot4.West) facesWest = true;
            else if (Rotation == Rot4.East) facesWest = false;
            if (!UsesCustomControl) return;

            pather?.StopDead();
            if (IsFlying || IsSerpent)
            {
                float rt = Time.realtimeSinceStartup;
                if (lastTickRealTime > 0f)
                {
                    float dt = rt - lastTickRealTime;
                    if (dt > .0005f && dt < .25f) smoothTickStep = Mathf.Lerp(smoothTickStep, dt, .25f);
                }
                lastTickRealTime = rt;
                prevFlightPosition = flightPosition;
            }
            if (this.IsHashIntervalTick(15) || !ValidTarget(prey)) FindPrey();
            switch (Config.role)
            {
                case "Bat": TickBat(); break;
                case "Imp": TickImp(); break;
                case "Demon": TickRangedFlyer(true); break;
                case "SoulSlurper": TickRangedFlyer(false); break;
                case "Serpent": TickSerpent(); break;
                case "DespairStone": TickDespairStone(); break;
                case "Scryllar": TickScryllar(); break;
                case "HeatSpirit": TickHeatSpirit(); break;
                case "CalamityEye": TickCalamityEye(); break;
            }
        }

        private Vector3 ClampFlightPoint(Vector3 point, float margin = 1.5f) => new Vector3(
            Mathf.Clamp(point.x, margin, Map.Size.x - margin),
            0f,
            Mathf.Clamp(point.z, margin, Map.Size.z - margin));

        private bool CellOccupiedByOtherPawn(IntVec3 cell)
        {
            List<Thing> things = cell.GetThingList(Map);
            for (int i = 0; i < things.Count; i++)
                if (things[i] is Pawn other && other != this && !other.Dead) return true;
            return false;
        }

        // 同步逻辑格位时避开已有其他存活单位的格子，防止原版同格挤推把殖民者推着跑
        private void SyncGridCell(Vector3 pos)
        {
            IntVec3 cell = pos.ToIntVec3();
            if (!cell.InBounds(Map)) return;
            if (!CellOccupiedByOtherPawn(cell))
            {
                if (Position != cell) Position = cell;
                return;
            }
            if (Position.InBounds(Map) && Position.DistanceToSquared(cell) <= 2 && !CellOccupiedByOtherPawn(Position))
                return;
            IntVec3 best = IntVec3.Invalid;
            float bestDist = float.MaxValue;
            foreach (IntVec3 adj in GenAdjFast.AdjacentCells8Way(cell))
            {
                if (!adj.InBounds(Map) || CellOccupiedByOtherPawn(adj)) continue;
                float d = (adj.ToVector3Shifted().Yto0() - pos.Yto0()).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = adj; }
            }
            if (best.IsValid && Position != best) Position = best;
        }

        private void StepFlightToward(Vector3 target, float speedPerSec)
        {
            if ((flightPosition - Position.ToVector3Shifted().Yto0()).sqrMagnitude > 16f)
            {
                flightPosition = Position.ToVector3Shifted().Yto0();
                prevFlightPosition = flightPosition;
            }
            Vector3 delta = target.Yto0() - flightPosition;
            if (delta.sqrMagnitude < .0004f) return;
            heading = delta.normalized;
            Vector3 next = ClampFlightPoint(Vector3.MoveTowards(flightPosition, target.Yto0(), speedPerSec / 60f));
            FaceVector(delta);
            flightPosition = next;
            SyncGridCell(next);
        }

        private void TickBat()
        {
            int now = Find.TickManager.TicksGame;
            if (!ValidTarget(prey))
            {
                recoilUntil = 0;
                StepFlightToward(OrbitAroundHome(3.5f, .022f), Config.flightSpeed * .75f);
                return;
            }

            Vector3 preyPos = prey.DrawPos.Yto0();
            Vector3 toPrey = preyPos - flightPosition;
            float dist = toPrey.magnitude;
            Vector3 dir = dist > .01f ? toPrey / dist : Vector3.forward;

            if (now < recoilUntil)
            {
                StepFlightToward(recoilGoal, Config.flightSpeed * .92f);
                FaceVector(toPrey);
                if ((recoilGoal.Yto0() - flightPosition).sqrMagnitude < .64f) recoilUntil = 0;
                return;
            }

            // 扑击停在殖民者边缘外侧，咬中后立即向斜后方振翅拉扯，避免贴脸推人
            Vector3 approach = dist > 1.25f ? preyPos - dir * 1.15f : flightPosition;
            StepFlightToward(approach, Config.flightSpeed);
            FaceVector(toPrey);

            if (TryContactStrike(prey, Config.contactDamage, DamageDefOf.Bite, 1.45f) || (dist <= 1.35f && now < nextContactTick))
            {
                float side = ((thingIDNumber + now) & 1) == 0 ? 1f : -1f;
                Vector3 retreatDir = Quaternion.AngleAxis(side * Rand.Range(32f, 65f), Vector3.up) * (-dir);
                recoilGoal = ClampFlightPoint(preyPos + retreatDir * Rand.Range(3.2f, 4.4f), 2f);
                recoilUntil = now + 44;
            }
        }

        private float HealthFraction()
        {
            if (health?.summaryHealth == null) return 1f;
            return Mathf.Clamp01(health.summaryHealth.SummaryHealthPercent);
        }

        private bool CanRollCell(IntVec3 cell)
        {
            if (!cell.InBounds(Map) || cell.Filled(Map) || UnderworldPopulation.IsLavaCell(Map, cell)) return false;
            Building edifice = cell.GetEdifice(Map);
            return edifice == null || edifice.def.passability != Traversability.Impassable;
        }

        private bool StepRollMotion(Vector3 stepDelta, float spinScale = 1f)
        {
            Vector3 desired = ClampFlightPoint(flightPosition + stepDelta, 1.5f);
            bool curOpen = CanRollCell(flightPosition.ToIntVec3());
            Vector3 chosen = flightPosition;
            bool moved = false;

            if (!curOpen || CanRollCell(desired.ToIntVec3()))
            {
                chosen = desired;
                moved = true;
            }
            else
            {
                Vector3 slideX = ClampFlightPoint(flightPosition + new Vector3(stepDelta.x, 0f, 0f), 1.5f);
                Vector3 slideZ = ClampFlightPoint(flightPosition + new Vector3(0f, 0f, stepDelta.z), 1.5f);
                if (Mathf.Abs(stepDelta.x) > .001f && CanRollCell(slideX.ToIntVec3()))
                {
                    chosen = slideX;
                    moved = true;
                }
                else if (Mathf.Abs(stepDelta.z) > .001f && CanRollCell(slideZ.ToIntVec3()))
                {
                    chosen = slideZ;
                    moved = true;
                }
            }

            if (!moved) return false;
            Vector3 actual = chosen - flightPosition;
            float dist = actual.magnitude;
            if (dist > .0002f)
            {
                heading = actual / dist;
                FaceVector(actual);
                float spinDir = actual.x < -.001f ? -1f : 1f;
                rollAngle = (rollAngle + spinDir * dist * 165f * spinScale) % 360f;
            }
            flightPosition = chosen;
            SyncGridCell(chosen);
            return true;
        }

        // 绝望之石：沿硫火之崖地面翻滚弹跳，蓄力火花后高速滚撞并在命中或撞墙时弹开
        private void TickDespairStone()
        {
            int now = Find.TickManager.TicksGame;
            if (!ValidTarget(prey))
            {
                dashUntil = 0;
                recoilUntil = 0;
                Vector3 patrol = OrbitAroundHome(4.2f, .016f);
                Vector3 delta = patrol - flightPosition;
                if (delta.sqrMagnitude > .01f)
                    StepRollMotion(delta.normalized * (Config.flightSpeed * .48f / 60f), .8f);
                return;
            }

            Vector3 preyPos = prey.DrawPos.Yto0();
            Vector3 toPrey = preyPos - flightPosition;
            float dist = toPrey.magnitude;
            Vector3 dir = dist > .01f ? toPrey / dist : Vector3.right;

            if (now < recoilUntil)
            {
                Vector3 rDelta = recoilGoal - flightPosition;
                if (rDelta.sqrMagnitude < .36f || !StepRollMotion(rDelta.normalized * (Config.flightSpeed * .85f / 60f), .9f))
                    recoilUntil = 0;
                return;
            }

            if (now < dashUntil)
            {
                if (this.IsHashIntervalTick(7) && !Position.Fogged(Map))
                    FleckMaker.ThrowMicroSparks(DrawPos, Map);
                bool rolled = StepRollMotion(dashDir * (Config.flightSpeed * 1.55f / 60f), 1.45f);
                if (!rolled)
                {
                    if (!Position.Fogged(Map)) FleckMaker.ThrowMicroSparks(DrawPos, Map);
                    dashUntil = 0;
                    recoilGoal = ClampFlightPoint(flightPosition - dashDir * 2.4f, 2f);
                    recoilUntil = now + 24;
                    return;
                }
            }
            else
            {
                Vector3 chase = dist > 1.25f ? dir : Vector3.zero;
                if (chase.sqrMagnitude > .01f)
                    StepRollMotion(chase * (Config.flightSpeed * .88f / 60f), 1f);
                if (dist <= 12.5f && now >= nextActionTick)
                {
                    dashDir = dir;
                    dashUntil = now + 46;
                    nextActionTick = now + 135;
                    if (!Position.Fogged(Map)) FleckMaker.ThrowMicroSparks(DrawPos, Map);
                }
            }

            if (TryContactStrike(prey, Config.contactDamage, DamageDefOf.Blunt, 1.42f) || (dist <= 1.32f && now < nextContactTick))
            {
                if (!Position.Fogged(Map)) FleckMaker.ThrowMicroSparks(DrawPos, Map);
                dashUntil = 0;
                float side = ((thingIDNumber + now) & 1) == 0 ? 1f : -1f;
                Vector3 bounce = Quaternion.AngleAxis(side * Rand.Range(28f, 56f), Vector3.up) * (-dir);
                recoilGoal = ClampFlightPoint(preyPos + bounce * Rand.Range(2.8f, 3.8f), 2f);
                recoilUntil = now + 28;
            }
        }

        // 斯克瑞拉：无视地形与岩浆盘旋逼近并镰爪俯冲，血量低于60%或受击后进入暴走加速
        private void TickScryllar()
        {
            int now = Find.TickManager.TicksGame;
            bool enraged = HealthFraction() < .60f || now < rageUntil;
            if (!ValidTarget(prey))
            {
                dashUntil = 0;
                recoilUntil = 0;
                StepFlightToward(OrbitAroundHome(4.2f, .020f), Config.flightSpeed * .68f);
                return;
            }

            Vector3 preyPos = prey.DrawPos.Yto0();
            Vector3 toPrey = preyPos - flightPosition;
            float dist = toPrey.magnitude;
            Vector3 dir = dist > .01f ? toPrey / dist : Vector3.forward;

            if (enraged && this.IsHashIntervalTick(12) && !Position.Fogged(Map))
                FleckMaker.ThrowMicroSparks(DrawPos, Map);

            if (now < recoilUntil)
            {
                StepFlightToward(recoilGoal, Config.flightSpeed * (enraged ? 1.25f : .98f));
                FaceVector(toPrey);
                if ((recoilGoal.Yto0() - flightPosition).sqrMagnitude < .64f) recoilUntil = 0;
                return;
            }

            if (now < dashUntil)
            {
                float dashSpd = Config.flightSpeed * (enraged ? 1.78f : 1.46f);
                Vector3 next = ClampFlightPoint(flightPosition + dashDir * (dashSpd / 60f), 1.5f);
                heading = dashDir;
                FaceVector(dashDir);
                flightPosition = next;
                SyncGridCell(next);
            }
            else
            {
                Vector3 strafe = new Vector3(-dir.z, 0f, dir.x) * Mathf.Sin((now + thingIDNumber * 19) * (enraged ? .045f : .030f));
                Vector3 desired = dist > 5.5f
                    ? preyPos - dir * 3.8f + strafe * 2.2f
                    : preyPos - dir * 2.4f + strafe * 3.0f;
                StepFlightToward(desired, Config.flightSpeed * (enraged ? 1.22f : .95f));
                FaceVector(toPrey);

                if (dist <= 11.5f && now >= nextActionTick)
                {
                    dashDir = dir;
                    dashUntil = now + (enraged ? 34 : 38);
                    nextActionTick = now + (enraged ? 84 : 126);
                }
            }

            if (TryContactStrike(prey, Config.contactDamage, DamageDefOf.Cut, 1.46f) || (dist <= 1.32f && now < nextContactTick))
            {
                dashUntil = 0;
                float side = ((thingIDNumber + now) & 1) == 0 ? 1f : -1f;
                Vector3 retreat = Quaternion.AngleAxis(side * Rand.Range(35f, 70f), Vector3.up) * (-dir);
                recoilGoal = ClampFlightPoint(preyPos + retreat * Rand.Range(3.4f, 4.6f), 2f);
                recoilUntil = now + (enraged ? 28 : 40);
            }
        }

        // 热能之灵：彗星式高速惯性弧线扑击，拖曳硫火火星并避开推人
        private void TickHeatSpirit()
        {
            int now = Find.TickManager.TicksGame;
            if (!ValidTarget(prey))
            {
                recoilUntil = 0;
                Vector3 orbit = OrbitAroundHome(4.8f, .026f);
                SteerMomentumFlight(orbit, Config.flightSpeed * .65f, .24f);
                return;
            }

            Vector3 preyPos = prey.DrawPos.Yto0();
            Vector3 toPrey = preyPos - flightPosition;
            float dist = toPrey.magnitude;
            Vector3 dir = dist > .01f ? toPrey / dist : Vector3.right;

            if (this.IsHashIntervalTick(10) && !Position.Fogged(Map))
                FleckMaker.ThrowMicroSparks(DrawPos, Map);

            if (now < recoilUntil)
            {
                SteerMomentumFlight(recoilGoal, Config.flightSpeed * 1.05f, .32f);
                if ((recoilGoal.Yto0() - flightPosition).sqrMagnitude < 1.1f) recoilUntil = 0;
                return;
            }

            Vector3 aimPoint = dist > 1.35f ? preyPos - dir * .85f : preyPos;
            SteerMomentumFlight(aimPoint, Config.flightSpeed, .26f);

            if (TryContactStrike(prey, Config.contactDamage, DamageDefOf.Burn, 1.42f) || (dist <= 1.32f && now < nextContactTick))
            {
                float side = ((thingIDNumber + now) & 1) == 0 ? 1f : -1f;
                Vector3 sweep = Quaternion.AngleAxis(side * Rand.Range(28f, 52f), Vector3.up) * (heading.sqrMagnitude > .01f ? heading : dir);
                recoilGoal = ClampFlightPoint(preyPos + sweep * Rand.Range(4.4f, 5.8f), 2f);
                recoilUntil = now + 38;
            }
        }

        // 灾厄眼：类似恶魔眼的惯性俯冲魔眼，半血以下移速与机动显著强化
        private void TickCalamityEye()
        {
            int now = Find.TickManager.TicksGame;
            bool frenzy = HealthFraction() < .50f;
            float topSpeed = Config.flightSpeed * (frenzy ? 1.32f : 1.0f);

            if (!ValidTarget(prey))
            {
                recoilUntil = 0;
                SteerMomentumFlight(OrbitAroundHome(4.4f, .022f), Config.flightSpeed * .65f, .22f);
                return;
            }

            Vector3 preyPos = prey.DrawPos.Yto0();
            Vector3 toPrey = preyPos - flightPosition;
            float dist = toPrey.magnitude;
            Vector3 dir = dist > .01f ? toPrey / dist : Vector3.right;

            if (now < recoilUntil)
            {
                SteerMomentumFlight(recoilGoal, topSpeed * .95f, frenzy ? .36f : .26f);
                if ((recoilGoal.Yto0() - flightPosition).sqrMagnitude < 1.0f) recoilUntil = 0;
                return;
            }

            if (dist <= 13.5f && now >= nextActionTick)
            {
                velocity = dir * (topSpeed * 1.28f);
                nextActionTick = now + (frenzy ? 78 : 118);
                if (frenzy && !Position.Fogged(Map)) FleckMaker.ThrowMicroSparks(DrawPos, Map);
            }

            SteerMomentumFlight(preyPos - dir * .85f, topSpeed, frenzy ? .34f : .24f);

            if (TryContactStrike(prey, Config.contactDamage, DamageDefOf.Blunt, 1.44f) || (dist <= 1.32f && now < nextContactTick))
            {
                float side = ((thingIDNumber + now) & 1) == 0 ? 1f : -1f;
                Vector3 arcOut = Quaternion.AngleAxis(side * Rand.Range(38f, 68f), Vector3.up) * (-dir);
                recoilGoal = ClampFlightPoint(preyPos + arcOut * Rand.Range(3.6f, 5.0f), 2f);
                recoilUntil = now + (frenzy ? 28 : 40);
            }
        }

        private void SteerMomentumFlight(Vector3 target, float maxSpeed, float accelPerTick)
        {
            if ((flightPosition - Position.ToVector3Shifted().Yto0()).sqrMagnitude > 16f)
            {
                flightPosition = Position.ToVector3Shifted().Yto0();
                prevFlightPosition = flightPosition;
            }
            Vector3 toTarget = target.Yto0() - flightPosition;
            Vector3 desiredVel = toTarget.sqrMagnitude > .001f ? toTarget.normalized * maxSpeed : Vector3.zero;
            velocity = Vector3.MoveTowards(velocity, desiredVel, accelPerTick);
            if (velocity.sqrMagnitude > .001f)
            {
                heading = velocity.normalized;
                FaceVector(heading);
            }
            Vector3 next = ClampFlightPoint(flightPosition + velocity / 60f, 1.5f);
            flightPosition = next;
            SyncGridCell(next);
        }

        private void ClearChargedScythes()
        {
            if (chargedScythes == null || chargedScythes.Count == 0) return;
            for (int i = 0; i < chargedScythes.Count; i++)
            {
                UnderworldDemonScythe s = chargedScythes[i];
                if (s != null && s.Spawned && s.IsHovering) s.Destroy();
            }
            chargedScythes.Clear();
            demonPhase = 0;
        }

        private void TickRangedFlyer(bool isDemon)
        {
            int now = Find.TickManager.TicksGame;
            if (ValidTarget(prey))
            {
                Vector3 toPrey = prey.DrawPos.Yto0() - flightPosition;
                float dist = toPrey.magnitude;
                Vector3 dir = dist > .01f ? toPrey / dist : Vector3.forward;
                Vector3 strafe = new Vector3(-dir.z, 0f, dir.x) * Mathf.Sin((now + thingIDNumber * 17) * .025f);
                Vector3 desired = dist > Config.preferredRange + 2f
                    ? prey.DrawPos.Yto0() - dir * (Config.preferredRange * .7f) + strafe * 2.5f
                    : dist < Config.preferredRange * .55f
                        ? flightPosition - dir * 3f + strafe * 3.5f
                        : flightPosition + strafe * 4f;
                StepFlightToward(desired, Config.flightSpeed);
                FaceVector(toPrey);
                TryContactStrike(prey, Config.contactDamage, DamageDefOf.Blunt, 1.25f);

                if (Config.projectile == null || dist > Config.detectionRadius) return;
                if (isDemon)
                {
                    TickDemonScytheVolley(now);
                    return;
                }

                if (now >= nextActionTick)
                {
                    var dart = (Projectile)GenSpawn.Spawn(Config.projectile, Position, Map);
                    dart.Launch(this, DrawPos.Yto0(), prey, prey, ProjectileHitFlags.IntendedTarget, preventFriendlyFire: true);
                    shotsFired++;
                    if (shotsFired >= Config.shotsPerCycle)
                    {
                        shotsFired = 0;
                        nextActionTick = now + Config.cycleCooldownTicks;
                    }
                    else
                    {
                        nextActionTick = now + Config.shotIntervalTicks;
                    }
                }
            }
            else
            {
                shotsFired = 0;
                if (isDemon) ClearChargedScythes();
                StepFlightToward(OrbitAroundHome(4.5f, .016f), Config.flightSpeed * .65f);
            }
        }

        // 恶魔三枚镰刀前摇：先逐枚在身旁凝聚悬停，三枚全部显形短暂停顿后再依次发射
        private void TickDemonScytheVolley(int now)
        {
            chargedScythes ??= new List<UnderworldDemonScythe>();
            chargedScythes.RemoveAll(s => s == null || !s.Spawned || !s.IsHovering);
            int targetCount = Math.Max(1, Config.shotsPerCycle);

            if (demonPhase == 0)
            {
                if (now < nextActionTick) return;
                demonPhase = 1;
                SpawnHoverScythe(0);
                if (chargedScythes.Count >= targetCount)
                {
                    demonPhase = 2;
                    nextActionTick = now + 20;
                }
                else
                {
                    nextActionTick = now + Config.shotIntervalTicks;
                }
                return;
            }

            if (demonPhase == 1)
            {
                if (now < nextActionTick) return;
                SpawnHoverScythe(chargedScythes.Count);
                if (chargedScythes.Count >= targetCount)
                {
                    demonPhase = 2;
                    nextActionTick = now + 20;
                }
                else
                {
                    nextActionTick = now + Config.shotIntervalTicks;
                }
                return;
            }

            if (chargedScythes.Count == 0)
            {
                demonPhase = 0;
                nextActionTick = now + Config.cycleCooldownTicks;
                return;
            }

            if (now < nextActionTick) return;
            UnderworldDemonScythe nextScythe = chargedScythes[0];
            chargedScythes.RemoveAt(0);
            nextScythe.Release(prey, 0f);
            if (chargedScythes.Count == 0)
            {
                demonPhase = 0;
                nextActionTick = now + Config.cycleCooldownTicks;
            }
            else
            {
                nextActionTick = now + 16;
            }
        }

        private void SpawnHoverScythe(int slotIndex)
        {
            Vector3 slot = DemonHoverSlots[slotIndex % DemonHoverSlots.Length];
            var scythe = (UnderworldDemonScythe)GenSpawn.Spawn(Config.projectile, Position, Map);
            scythe.BeginHover(this, slot);
            chargedScythes.Add(scythe);
        }

        private void TickImp()
        {
            if (ValidTarget(prey)) FaceVector(prey.DrawPos.Yto0() - DrawPos.Yto0());
            int now = Find.TickManager.TicksGame;
            if (teleportAt > 0)
            {
                if (now < teleportAt) return;
                if (ValidDryTeleportCell(teleportCell))
                {
                    FleckMaker.ThrowMicroSparks(DrawPos, Map);
                    FleckMaker.ThrowSmoke(DrawPos, Map, .8f);
                    Position = teleportCell;
                    flightPosition = teleportCell.ToVector3Shifted().Yto0();
                    Notify_Teleported();
                    FleckMaker.ThrowMicroSparks(DrawPos, Map);
                }
                teleportAt = 0;
                teleportCell = IntVec3.Invalid;
                shotsFired = 0;
                nextActionTick = now + Config.shotWarmupTicks;
                return;
            }
            if (!ValidTarget(prey))
            {
                shotsFired = 0;
                nextActionTick = now + Config.shotWarmupTicks;
                return;
            }
            if (now < nextActionTick || Config.projectile == null) return;
            var orb = (UnderworldBurningSphere)GenSpawn.Spawn(Config.projectile, Position, Map);
            orb.Fire(this, prey);
            if (!Position.Fogged(Map)) FleckMaker.ThrowMicroSparks(DrawPos, Map);
            nextActionTick = now + Config.shotIntervalTicks;
            if (++shotsFired < Config.shotsPerCycle) return;
            teleportCell = PickDryTeleportCell();
            teleportAt = now + Config.teleportWindupTicks;
        }

        private IntVec3 PickDryTeleportCell()
        {
            if (Map == null) return IntVec3.Invalid;
            return GenRadial.RadialCellsAround(Position, Config.teleportRadius, false)
                .Where(ValidDryTeleportCell)
                .InRandomOrder()
                .FirstOrDefault(IntVec3.Invalid);
        }

        private bool ValidDryTeleportCell(IntVec3 c) =>
            c.InBounds(Map) && UnderworldPopulation.IsDrySpawnCell(Map, c) &&
            c.DistanceToSquared(Home) <= Config.territoryRadius * Config.territoryRadius &&
            Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).All(p => !ValidTarget(p) || !p.Position.InHorDistOf(c, Config.teleportTargetClearance));

        private void TickSerpent()
        {
            int now = Find.TickManager.TicksGame;
            if (now >= nextGoalTick || !goalPos.ToIntVec3().InBounds(Map) || (goalPos.Yto0() - flightPosition).sqrMagnitude < 10f)
            {
                if (ValidTarget(prey))
                {
                    Vector3 toPrey = prey.DrawPos.Yto0() - flightPosition;
                    Vector3 dir = toPrey.sqrMagnitude > .01f ? toPrey.normalized : heading;
                    goalPos = ClampFlightPoint(prey.DrawPos.Yto0() + dir * 9.5f, 3f);
                    nextGoalTick = now + 115;
                }
                else
                {
                    goalPos = ChooseSerpentCruiseGoal();
                    nextGoalTick = now + 175;
                }
            }

            Vector3 desiredDir = (goalPos.Yto0() - flightPosition).normalized;
            if (desiredDir.sqrMagnitude > .001f)
            {
                Vector3 curHeading = heading.sqrMagnitude > .001f ? heading.normalized : desiredDir;
                heading = Vector3.RotateTowards(curHeading, desiredDir, .042f, 0f).normalized;
            }
            if (serpentTrail.Count == 0 || (serpentTrail[0] - prevFlightPosition).sqrMagnitude >= .0001f)
            {
                serpentTrail.Insert(0, prevFlightPosition);
                if (serpentTrail.Count > TrailLimit) serpentTrail.RemoveAt(serpentTrail.Count - 1);
            }

            float speed = ValidTarget(prey) ? Config.flightSpeed : Config.flightSpeed * .65f;
            Vector3 next = ClampFlightPoint(flightPosition + heading * (speed / 60f), 2f);
            flightPosition = next;
            SyncGridCell(next);

            if (this.IsHashIntervalTick(6))
            {
                HitSerpentAt(flightPosition, 1.05f, Config.contactDamage);
                int segs = Math.Max(3, Config.segmentCount);
                for (int i = 1; i < segs; i += 2)
                {
                    Vector3 segPos = TrailPointAt(i * Config.segmentSpacing, flightPosition);
                    HitSerpentAt(segPos, .85f, Config.bodyContactDamage);
                }
            }
        }

        private Vector3 ChooseSerpentCruiseGoal()
        {
            Vector3 curHeading = heading.sqrMagnitude > .001f ? heading.normalized : Vector3.forward;
            Vector3 homePos = Home.ToVector3Shifted().Yto0();
            if ((homePos - flightPosition).sqrMagnitude > 484f)
            {
                Vector3 inward = (homePos - flightPosition).normalized;
                Vector3 turn = Quaternion.AngleAxis(Rand.Range(-35f, 35f), Vector3.up) * inward;
                return ClampFlightPoint(flightPosition + turn * Rand.Range(14f, 22f), 3f);
            }
            for (int i = 0; i < 5; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(Rand.Range(-65f, 65f), Vector3.up) * curHeading;
                Vector3 candidate = ClampFlightPoint(flightPosition + dir * Rand.Range(14f, 24f), 3f);
                if ((candidate - flightPosition).sqrMagnitude >= 81f) return candidate;
            }
            Vector3 backIn = (homePos - flightPosition).sqrMagnitude > 1f ? (homePos - flightPosition).normalized : -curHeading;
            return ClampFlightPoint(flightPosition + backIn * 16f, 3f);
        }

        private void HitSerpentAt(Vector3 point, float radius, float damage)
        {
            int now = Find.TickManager.TicksGame;
            float rSq = radius * radius;
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToArray())
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn)) continue;
                if ((pawn.DrawPos.Yto0() - point.Yto0()).sqrMagnitude > rSq) continue;
                if (serpentHits.TryGetValue(pawn.thingIDNumber, out int ready) && now < ready) continue;
                serpentHits[pawn.thingIDNumber] = now + Config.contactCooldownTicks;
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Bite, damage, .14f, -1f, this));
            }
        }

        // 从蛇头当前位置（支持帧间插值）沿轨迹连续量距，消除体节跳帧感
        private Vector3 TrailPointAt(float distance, Vector3 headPos)
        {
            if (distance <= 0f || serpentTrail.Count == 0) return headPos;
            float remain = distance;
            Vector3 cur = headPos;
            for (int i = 0; i < serpentTrail.Count; i++)
            {
                Vector3 next = serpentTrail[i];
                float step = Vector3.Distance(cur, next);
                if (step >= remain && step > .0001f)
                    return Vector3.Lerp(cur, next, remain / step);
                remain -= step;
                cur = next;
            }
            return cur;
        }

        private Vector3 OrbitAroundHome(float radius, float rate)
        {
            float angle = (Find.TickManager.TicksGame + thingIDNumber * 29) * rate;
            Vector3 c = Home.ToVector3Shifted().Yto0();
            return new Vector3(c.x + Mathf.Cos(angle) * radius, 0f, c.z + Mathf.Sin(angle) * radius);
        }

        private bool TryContactStrike(Pawn target, float damage, DamageDef dmgDef, float radius)
        {
            int now = Find.TickManager.TicksGame;
            if (!ValidTarget(target) || now < nextContactTick) return false;
            if ((target.DrawPos.Yto0() - flightPosition).sqrMagnitude > radius * radius) return false;
            nextContactTick = now + Config.contactCooldownTicks;
            var res = target.TakeDamage(new DamageInfo(dmgDef, damage, .10f, -1f, this));
            if (res.totalDamageDealt <= 0 || target.Dead || target.Destroyed) return true;
            if (Config.inflictsBrimstoneFlames) UnderworldDebuffs.ApplyBrimstoneFlames(target, 240);
            else if (Config.igniteChance > 0f && Rand.Chance(Config.igniteChance) && target.GetStatValue(StatDefOf.Flammability) > .01f)
                target.TryAttachFire(.22f, this);
            return true;
        }

        private void FaceVector(Vector3 direction)
        {
            if (direction.sqrMagnitude < .0001f) return;
            if (direction.x < -.05f) facesWest = true;
            else if (direction.x > .05f) facesWest = false;
            Rotation = Mathf.Abs(direction.z) > Mathf.Abs(direction.x)
                ? (direction.z > 0f ? Rot4.North : Rot4.South)
                : (direction.x > 0f ? Rot4.East : Rot4.West);
        }

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            if (Dead || Destroyed) return;
            ClearChargedScythes();
            Map map = Map;
            IntVec3 cell = Position;
            Vector3 deathPos = DrawPos.Yto0();
            base.Kill(dinfo, exactCulprit);
            if (!Dead || rewardsGiven || map == null) return;
            rewardsGiven = true;

            if (Config.dropsVoodooDoll) DropNearDry(map, cell, "RC_GuideVoodooDoll", 1);
            if (Config.hellstoneMax > 0)
            {
                int amt = Rand.RangeInclusive(Config.hellstoneMin, Config.hellstoneMax);
                if (amt > 0) DropNearDry(map, cell, "RC_HellstoneRaw", amt);
            }
            if (Config.gelMax > 0)
            {
                int amt = Rand.RangeInclusive(Config.gelMin, Config.gelMax);
                if (amt > 0) DropNearDry(map, cell, "RC_Gel", amt);
            }
            // 熔岩史莱姆死亡短时灼热溅射：只伤附近目标与火星特效，不改写地形破坏道路
            if (Config.deathSplashRadius > 0f && Config.deathSplashDamage > 0f)
            {
                float rSq = Config.deathSplashRadius * Config.deathSplashRadius;
                for (int i = 0; i < 6; i++) FleckMaker.ThrowMicroSparks(deathPos, map);
                FleckMaker.ThrowFireGlow(deathPos, map, 1.4f);
                foreach (Pawn victim in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToArray())
                {
                    if (victim.Dead || victim.Destroyed || (victim.DrawPos.Yto0() - deathPos).sqrMagnitude > rSq) continue;
                    victim.TakeDamage(new DamageInfo(DamageDefOf.Burn, Config.deathSplashDamage, .12f, -1f, this));
                }
            }
            Corpse?.Destroy(DestroyMode.Vanish);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            ClearChargedScythes();
            base.Destroy(mode);
        }

        private static void DropNearDry(Map map, IntVec3 cell, string defName, int count)
        {
            ThingDef thingDef = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (thingDef == null || count <= 0) return;
            IntVec3 dropCell = UnderworldPopulation.IsLavaCell(map, cell)
                ? GenRadial.RadialCellsAround(cell, 8f, true).FirstOrDefault(c => c.InBounds(map) && UnderworldPopulation.IsDrySpawnCell(map, c))
                : cell;
            if (!dropCell.IsValid || !dropCell.InBounds(map)) dropCell = cell;
            Thing item = ThingMaker.MakeThing(thingDef);
            item.stackCount = count;
            if (GenPlace.TryPlaceThing(item, dropCell, map, ThingPlaceMode.Near)) item.SetForbidden(false, false);
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            if (IsSerpent) { DrawSerpent(); return; }

            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            Vector3 point = IsFlying ? DrawPos : drawLoc;
            float now = Find.TickManager.TicksGame + thingIDNumber * 13;
            float smoothTick = now;
            if (IsBat && !Find.TickManager.Paused && lastTickRealTime > 0f)
                smoothTick += Mathf.Clamp01((Time.realtimeSinceStartup - lastTickRealTime) / Mathf.Max(.004f, smoothTickStep));

            float flapPhase = 0f;
            if (IsBat)
            {
                // 地狱蝙蝠高频扇翅：索敌扑击时频率略快，下扑时躯干微抬
                float speed = ValidTarget(prey) ? .42f : .31f;
                flapPhase = (smoothTick * speed) % (Mathf.PI * 2f);
                point.z += .16f - Mathf.Sin(flapPhase) * .065f;
            }
            else if (IsDespairStone)
            {
                // 绝望之石贴地翻滚弹跳
                float bounceAmp = Find.TickManager.TicksGame < dashUntil ? .20f : .10f;
                point.z += Mathf.Abs(Mathf.Sin(rollAngle * .035f)) * bounceAmp;
            }
            else if (IsFlying) point.z += .14f + Mathf.Sin(now * .08f) * .07f;
            else if (IsGround && pather?.Moving == true) point.z += Mathf.Abs(Mathf.Sin(now * .14f)) * .22f;
            point.y = AltitudeLayer.Pawn.AltitudeFor() + .02f;

            // 自动兼容单图占位水平翻转、专属旋转姿态与三向 Graphic_Multi 贴图
            bool directional = graphic is Graphic_Multi;
            bool mirrored = IsCalamityEye || IsDespairStone
                ? false
                : directional
                    ? (Rotation == Rot4.West && graphic.WestFlipped || Rotation == Rot4.East && graphic.EastFlipped)
                    : facesWest;
            Material material = directional ? graphic.MatAt(Rotation, this) : graphic.MatSingle;
            Mesh mesh = IsBat
                ? UnderworldMonsterAssets.GetBatFlapMesh(flapPhase, mirrored)
                : (mirrored ? MeshPool.plane10Flip : MeshPool.plane10);

            Quaternion rot = Quaternion.identity;
            if (IsDespairStone)
                rot = Quaternion.AngleAxis(rollAngle, Vector3.up);
            else if (IsCalamityEye)
                rot = Quaternion.AngleAxis((heading.sqrMagnitude > .001f ? heading : Vector3.right).AngleFlat() - 90f, Vector3.up);
            else if (IsHeatSpirit && heading.sqrMagnitude > .001f)
            {
                float pitch = Mathf.Clamp(Mathf.Atan2(heading.z, Mathf.Max(.2f, Mathf.Abs(heading.x))) * Mathf.Rad2Deg, -32f, 32f);
                rot = Quaternion.AngleAxis(mirrored ? pitch : -pitch, Vector3.up);
            }

            Graphics.DrawMesh(mesh,
                Matrix4x4.TRS(point, rot, new Vector3(Config.drawSize, 1f, Config.drawSize)), material, 0);

            if (Teleporting)
            {
                GenDraw.DrawRadiusRing(Position, .75f, Color.red);
                if (teleportCell.IsValid) GenDraw.DrawRadiusRing(teleportCell, .75f, new Color(1f, .45f, .12f));
            }
        }

        private void DrawSerpent()
        {
            int total = Math.Max(3, Config.segmentCount);
            float baseY = AltitudeLayer.Pawn.AltitudeFor() + .02f;
            Vector3 visualHead = VisualFlightPosition;
            for (int i = total - 1; i >= 0; i--)
            {
                Vector3 pos = i == 0 ? visualHead : TrailPointAt(i * Config.segmentSpacing, visualHead);
                IntVec3 segCell = pos.ToIntVec3();
                if (!segCell.InBounds(Map) || segCell.Fogged(Map)) continue;
                Vector3 ahead = i == 0 ? visualHead + heading : TrailPointAt(Mathf.Max(0f, i * Config.segmentSpacing - .45f), visualHead);
                Vector3 fwd = ahead - pos;
                float angle = (fwd.sqrMagnitude > .0001f ? fwd : heading).AngleFlat();
                Material mat = i == 0 ? UnderworldMonsterAssets.SerpentHead : i == total - 1 ? UnderworldMonsterAssets.SerpentTail : UnderworldMonsterAssets.SerpentBody;
                float size = i == 0 ? Config.drawSize * 1.12f : Config.drawSize;
                pos.y = baseY + (total - i) * .002f;
                Graphics.DrawMesh(MeshPool.plane10,
                    Matrix4x4.TRS(pos, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(size, 1f, size)), mat, 0);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref home, "rcUwHome", IntVec3.Invalid);
            Scribe_Values.Look(ref teleportCell, "rcUwTpCell", IntVec3.Invalid);
            Scribe_Values.Look(ref flightPosition, "rcUwFlight");
            Scribe_Values.Look(ref heading, "rcUwHeading", Vector3.forward);
            Scribe_Values.Look(ref goalPos, "rcUwGoal");
            Scribe_Values.Look(ref recoilGoal, "rcUwRecoilGoal");
            Scribe_Values.Look(ref velocity, "rcUwVel");
            Scribe_Values.Look(ref dashDir, "rcUwDashDir", Vector3.right);
            Scribe_Values.Look(ref rollAngle, "rcUwRollAngle");
            Scribe_Values.Look(ref flightInitialized, "rcUwFlightInit");
            Scribe_Values.Look(ref rewardsGiven, "rcUwRewards");
            Scribe_Values.Look(ref facesWest, "rcUwWest");
            Scribe_References.Look(ref prey, "rcUwPrey");
            Scribe_Values.Look(ref nextActionTick, "rcUwNextAction");
            Scribe_Values.Look(ref shotsFired, "rcUwShots");
            Scribe_Values.Look(ref teleportAt, "rcUwTpAt");
            Scribe_Values.Look(ref nextContactTick, "rcUwNextContact");
            Scribe_Values.Look(ref rememberUntil, "rcUwRemember");
            Scribe_Values.Look(ref nextGoalTick, "rcUwNextGoal");
            Scribe_Values.Look(ref recoilUntil, "rcUwRecoilUntil");
            Scribe_Values.Look(ref demonPhase, "rcUwDemonPhase");
            Scribe_Values.Look(ref dashUntil, "rcUwDashUntil");
            Scribe_Values.Look(ref rageUntil, "rcUwRageUntil");
            Scribe_Collections.Look(ref chargedScythes, "rcUwScythes", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                prevFlightPosition = flightPosition;
                chargedScythes ??= new List<UnderworldDemonScythe>();
                chargedScythes.RemoveAll(s => s == null);
            }
        }
    }

    public sealed class JobGiver_UnderworldMonster : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            if (pawn is not UnderworldMonster monster || !pawn.Spawned) return null;
            if (monster.UsesCustomControl) return JobMaker.MakeJob(JobDefOf.Wait, 60);
            Pawn target = monster.FindPrey();
            if (target != null && pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly))
            {
                Job attack = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
                attack.maxNumMeleeAttacks = 1;
                attack.expiryInterval = 120;
                attack.checkOverrideOnExpire = true;
                return attack;
            }
            IntVec3 goal = CellFinder.RandomClosewalkCellNear(monster.Home, pawn.Map, 5);
            if (goal.IsValid && goal != pawn.Position && !UnderworldPopulation.IsLavaCell(pawn.Map, goal) &&
                pawn.CanReach(goal, PathEndMode.OnCell, Danger.Deadly))
            {
                Job wander = JobMaker.MakeJob(JobDefOf.Goto, goal);
                wander.expiryInterval = 120;
                wander.checkOverrideOnExpire = true;
                return wander;
            }
            return JobMaker.MakeJob(JobDefOf.Wait, 90);
        }
    }

    [StaticConstructorOnStartup]
    internal static class UnderworldMonsterAssets
    {
        private const int BatFlapFrameCount = 16;
        internal static readonly Material SerpentHead = MaterialPool.MatFrom("RimCalamity/Underworld/Monsters/BoneSerpentHead", ShaderDatabase.Cutout);
        internal static readonly Material SerpentBody = MaterialPool.MatFrom("RimCalamity/Underworld/Monsters/BoneSerpentBody", ShaderDatabase.Cutout);
        internal static readonly Material SerpentTail = MaterialPool.MatFrom("RimCalamity/Underworld/Monsters/BoneSerpentTail", ShaderDatabase.Cutout);
        private static readonly Mesh[] BatFlapMeshes = BuildBatFlapFrames(false);
        private static readonly Mesh[] BatFlapMeshesFlip = BuildBatFlapFrames(true);

        internal static Mesh GetBatFlapMesh(float phaseRad, bool flipped)
        {
            float norm = (phaseRad / (Mathf.PI * 2f)) % 1f;
            if (norm < 0f) norm += 1f;
            int idx = Mathf.Clamp(Mathf.FloorToInt(norm * BatFlapFrameCount) % BatFlapFrameCount, 0, BatFlapFrameCount - 1);
            return flipped ? BatFlapMeshesFlip[idx] : BatFlapMeshes[idx];
        }

        // 预烘焙 16 帧 5 段铰接扇翅网格：中部躯干固定不变形，左右翼臂与翼尖错相上下扑动并自然透视收缩，零逐帧 GC
        private static Mesh[] BuildBatFlapFrames(bool flipped)
        {
            var frames = new Mesh[BatFlapFrameCount];
            float[] baseCols = { -.50f, -.31f, -.13f, .13f, .31f, .50f };
            for (int f = 0; f < BatFlapFrameCount; f++)
            {
                float p = f * (Mathf.PI * 2f / BatFlapFrameCount);
                float midSin = Mathf.Sin(p);
                float tipSin = Mathf.Sin(p - .48f);

                float midZ = midSin * .10f;
                float tipZ = tipSin * .24f;
                float midPull = (1f - Mathf.Cos(midSin * .70f)) * .18f;
                float tipPull = (1f - Mathf.Cos(tipSin * .86f)) * .37f;

                var verts = new Vector3[12];
                var uvs = new Vector2[12];
                for (int c = 0; c < 6; c++)
                {
                    float bx = baseCols[c];
                    float u = bx + .5f;
                    float x = bx;
                    float dz = 0f;
                    if (c == 0) { x = bx + tipPull; dz = tipZ; }
                    else if (c == 1) { x = bx + midPull; dz = midZ; }
                    else if (c == 4) { x = bx - midPull; dz = midZ; }
                    else if (c == 5) { x = bx - tipPull; dz = tipZ; }

                    float uvX = flipped ? 1f - u : u;
                    verts[c * 2] = new Vector3(x, 0f, -.5f + dz);
                    verts[c * 2 + 1] = new Vector3(x, 0f, .5f + dz);
                    uvs[c * 2] = new Vector2(uvX, 0f);
                    uvs[c * 2 + 1] = new Vector2(uvX, 1f);
                }

                var tris = new int[5 * 6];
                for (int s = 0; s < 5; s++)
                {
                    int v0 = s * 2;
                    int t = s * 6;
                    tris[t] = v0;
                    tris[t + 1] = v0 + 1;
                    tris[t + 2] = v0 + 3;
                    tris[t + 3] = v0;
                    tris[t + 4] = v0 + 3;
                    tris[t + 5] = v0 + 2;
                }

                var mesh = new Mesh { name = (flipped ? "RC_BatFlapFlip_" : "RC_BatFlap_") + f };
                mesh.vertices = verts;
                mesh.uv = uvs;
                mesh.triangles = tris;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                frames[f] = mesh;
            }
            return frames;
        }
    }

    [StaticConstructorOnStartup]
    internal static class UnderworldMonsterCombat
    {
        static UnderworldMonsterCombat() => new Harmony("cross.rimcalamity.underworldmonsters").Patch(
            AccessTools.Method(typeof(JobDriver_Wait), "CheckForAutoAttack"),
            prefix: new HarmonyMethod(typeof(UnderworldMonsterCombat), nameof(NoExtraAttack)));

        private static bool NoExtraAttack(JobDriver_Wait __instance) =>
            __instance.pawn is not UnderworldMonster m || !m.UsesCustomControl;
    }
}
