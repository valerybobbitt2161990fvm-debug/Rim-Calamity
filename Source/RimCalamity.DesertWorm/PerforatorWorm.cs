using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class PerforatorWorm : EvilBossPawn
    {
        private enum Motion { Guard, Windup, Lunge, Return, HuntApproach, HuntWindup, HuntCharge }

        private const int EmergenceTicks = 90;
        private const int AccelerationTicks = 150;
        private const int WindupTicks = 48;
        private const int HuntWindupTicks = 40;
        private const int HuntApproachTimeout = 110;
        private const int InterceptCooldownTicks = 330;
        private const float DefendRange = 7.5f;
        private const float HuntDetectRange = 24f;
        private const float HuntStrikeRange = 7.5f;
        private const float HuntLeashRange = 28f;
        private const float HuntChargeDistance = 11.5f;
        private const float InterceptTriggerRange = 4f;
        private const float InterceptDistance = 4.6f;
        private const float EmergenceSpeed = .036f;
        private const float DeathSpeedMultiplier = 1.18f;
        private static readonly int[] Lengths = { 4, 6, 8 };
        private static readonly float[] Health = { 90f, 125f, 165f };
        private List<PerforatorWormPart> parts = new();
        private List<Vector3> trail = new();
        private PerforatorHive owner;
        private int sizeIndex;
        private int nextPartAt;
        private int emergedAt = -1;
        private Motion motion;
        private int windupEndsAt;
        private int nextInterceptAt;
        private int nextProactiveAt;
        private int huntStartedAt;
        private Pawn huntTarget;
        private List<int> huntHits = new();
        private Vector3 interceptEnd;

        protected override float BaseBossHealth => Health[sizeIndex];
        internal int SizeIndex => sizeIndex;
        internal float Scale => 1.50f + sizeIndex * .27f;
        private float GuardRadius => 4.1f + sizeIndex * .7f;
        private float BiteRadius => .62f + sizeIndex * .10f;
        private bool IsDeathLargeHunter => EncounterDifficulty == RCBossDifficulty.Death && sizeIndex == 2;
        internal void Bind(PerforatorHive hive, int size) { owner = hive; sizeIndex = size; }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (respawningAfterLoad || emergedAt >= 0) return;
            emergedAt = Now;
            if (IsDeathLargeHunter) nextProactiveAt = Now + EmergenceTicks + AccelerationTicks + 90;
            if (owner?.Map != map) return;
            Vector3 outward = FlightPosition - owner.FlightPosition;
            if (outward.sqrMagnitude > .001f) heading = outward.normalized;
        }

        protected override void TickEncounter()
        {
            if (owner is not { Spawned: true, Dead: false } || owner.Map != Map) { Destroy(); return; }
            int age = emergedAt < 0 ? EmergenceTicks + AccelerationTicks : Now - emergedAt;
            float acceleration = Mathf.Clamp01((age - EmergenceTicks) / (float)AccelerationTicks);
            float baseCruise = .116f + sizeIndex * .012f;
            float speedMult = EncounterDifficulty == RCBossDifficulty.Death ? DeathSpeedMultiplier : 1f;
            float speed = Mathf.SmoothStep(EmergenceSpeed, baseCruise * speedMult, acceleration);
            if (age < EmergenceTicks)
                Advance(FlightPosition + heading, speed);
            else
                TickDefense(speed, age >= EmergenceTicks + AccelerationTicks);
            if (trail.Count == 0 || (FlightPosition - trail[0]).sqrMagnitude >= .0064f)
            {
                trail.Insert(0, FlightPosition);
                if (trail.Count > 210) trail.RemoveAt(trail.Count - 1);
            }
            if (parts.Count < Lengths[sizeIndex] && Now >= nextPartAt)
            {
                float distance = (parts.Count + 1) * Spacing;
                if (TrySample(distance, out Vector3 point) && Open(point.ToIntVec3(), Map))
                {
                    PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_PerforatorWormPartKind");
                    var part = (PerforatorWormPart)PawnGenerator.GeneratePawn(kind, Faction);
                    part.Bind(this, parts.Count + 1 == Lengths[sizeIndex]);
                    part.SetEncounterDifficulty(EncounterDifficulty);
                    GenSpawn.Spawn(part, point.ToIntVec3(), Map);
                    part.Follow(point, heading);
                    parts.Add(part);
                    nextPartAt = Now + 8;
                }
            }
            for (int i = 0; i < parts.Count; i++)
            {
                PerforatorWormPart part = parts[i];
                if (part is not { Spawned: true, Dead: false }) continue;
                float distance = (i + 1) * Spacing;
                if (!TrySample(distance, out Vector3 point) || !Open(point.ToIntVec3(), Map)) continue;
                Vector3 direction = TrySample(distance - .3f, out Vector3 forward) ? (forward - point).normalized : heading;
                part.Follow(point, direction);
            }
        }

        private void TickDefense(float speed, bool mature)
        {
            if (motion == Motion.Windup)
            {
                if (Now < windupEndsAt) return;
                motion = Motion.Lunge;
            }
            if (motion == Motion.Lunge)
            {
                TickLunge(speed);
                return;
            }
            if (motion == Motion.HuntApproach)
            {
                TickHuntApproach(speed);
                return;
            }
            if (motion == Motion.HuntWindup)
            {
                if (Now < windupEndsAt) return;
                huntHits.Clear();
                motion = Motion.HuntCharge;
            }
            if (motion == Motion.HuntCharge)
            {
                TickHuntCharge(speed);
                return;
            }

            Vector3 radial = FlightPosition - owner.FlightPosition;
            float distance = radial.magnitude;
            if ((motion == Motion.Return && distance > GuardRadius + .6f) || distance > GuardRadius + 2.5f)
            {
                Advance(owner.FlightPosition, speed);
                return;
            }

            motion = Motion.Guard;
            if (mature && IsDeathLargeHunter && Now >= nextProactiveAt &&
                this.IsHashIntervalTick(10) && TryStartProactiveHunt()) return;
            if (mature && Now >= nextInterceptAt && distance <= GuardRadius + 1f &&
                this.IsHashIntervalTick(10) && TryStartIntercept()) return;

            Vector3 outward = distance > .05f ? radial / distance : heading;
            Vector3 tangent = new Vector3(-outward.z, 0f, outward.x) * (sizeIndex == 1 ? -1f : 1f);
            float correction = Mathf.Clamp((GuardRadius - distance) / 2f, -1.25f, 1.25f);
            Advance(FlightPosition + (tangent + outward * correction).normalized, speed * .86f);
        }

        // 死亡难度大型护卫：间歇性脱离护卫轨道，主动逼近并发起蓄力突袭
        private bool TryStartProactiveHunt()
        {
            Pawn target = ClosestHostileWithin(HuntDetectRange);
            if (target == null) return false;
            huntTarget = target;
            huntStartedAt = Now;
            motion = Motion.HuntApproach;
            return true;
        }

        private void TickHuntApproach(float speed)
        {
            if (!ValidHuntTarget(huntTarget) ||
                Now - huntStartedAt >= HuntApproachTimeout ||
                (FlightPosition - owner.FlightPosition).sqrMagnitude > HuntLeashRange * HuntLeashRange)
            {
                FinishProactiveHunt();
                return;
            }

            Vector3 toTarget = Flat(huntTarget.DrawPos) - FlightPosition;
            float distance = toTarget.magnitude;
            if (distance <= HuntStrikeRange && GenSight.LineOfSight(Position, huntTarget.Position, Map, true))
            {
                Vector3 origin = FlightPosition;
                Vector3 direction = distance > .05f ? toTarget / distance : heading;
                float travel = Mathf.Min(HuntChargeDistance, distance + 3.2f);
                Vector3 end = origin;
                for (float step = .25f; ; step += .25f)
                {
                    Vector3 point = origin + direction * Mathf.Min(step, travel);
                    if (!Open(point.ToIntVec3(), Map)) break;
                    end = point;
                    if (step >= travel) break;
                }
                if ((end - origin).sqrMagnitude >= 2.25f)
                {
                    heading = direction;
                    interceptEnd = end;
                    windupEndsAt = Now + HuntWindupTicks;
                    motion = Motion.HuntWindup;
                    return;
                }
            }

            Advance(Flat(huntTarget.DrawPos), speed * 1.15f);
        }

        private void TickHuntCharge(float speed)
        {
            float chargeSpeed = speed * 1.65f;
            Vector3 delta = interceptEnd - FlightPosition;
            float distance = delta.magnitude;
            if (distance <= .01f)
            {
                FinishProactiveHunt();
                return;
            }

            Vector3 next = FlightPosition + delta * (Mathf.Min(chargeSpeed, distance) / distance);
            if (!Open(next.ToIntVec3(), Map) ||
                (next - owner.FlightPosition).sqrMagnitude > (HuntLeashRange + 2f) * (HuntLeashRange + 2f))
            {
                FinishProactiveHunt();
                return;
            }

            MoveTo(next);
            if (this.IsHashIntervalTick(4) && Map?.flecks != null && Find.CurrentMap == Map)
                FleckMaker.ThrowDustPuffThick(FlightPosition, Map, .95f, new Color(.82f, .14f, .22f, .86f));

            float hitRadius = BiteRadius * 1.18f;
            foreach (Pawn pawn in new List<Pawn>(Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)))
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn) || huntHits.Contains(pawn.thingIDNumber)) continue;
                if ((Flat(pawn.DrawPos) - FlightPosition).sqrMagnitude > hitRadius * hitRadius ||
                    !GenSight.LineOfSight(Position, pawn.Position, Map, true)) continue;
                huntHits.Add(pawn.thingIDNumber);
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 8f, 0f, heading.AngleFlat(), this));
            }
            if (distance <= chargeSpeed) FinishProactiveHunt();
        }

        private void FinishProactiveHunt()
        {
            huntTarget = null;
            huntHits.Clear();
            motion = Motion.Return;
            nextProactiveAt = Now + Rand.RangeInclusive(300, 390);
        }

        private bool ValidHuntTarget(Pawn pawn) => pawn != null && pawn.Spawned && !pawn.Dead && !pawn.Downed &&
            pawn.Map == Map && this.HostileTo(pawn);

        private Pawn ClosestHostileWithin(float range)
        {
            Pawn closest = null;
            float best = range * range;
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (!ValidHuntTarget(pawn)) continue;
                float dist = (Flat(pawn.DrawPos) - FlightPosition).sqrMagnitude;
                if (dist >= best) continue;
                best = dist;
                closest = pawn;
            }
            return closest;
        }

        private bool TryStartIntercept()
        {
            Pawn enemy = ClosestDefendedEnemy(InterceptTriggerRange);
            if (enemy == null) return false;
            // Let other worms keep guarding while one sibling commits to a lunge.
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (pawn is PerforatorWorm worm && worm != this && worm.owner == owner && !worm.Dead &&
                    worm.motion is Motion.Windup or Motion.Lunge) return false;
            }

            Vector3 origin = FlightPosition;
            Vector3 delta = Flat(enemy.DrawPos) - origin;
            float distance = delta.magnitude;
            Vector3 direction = distance > .05f ? delta / distance : heading;
            float travel = Mathf.Min(InterceptDistance, distance + .6f);
            Vector3 end = origin;
            // Truncate the displayed lane at the same obstacles the worm will respect.
            for (float step = .25f; ; step += .25f)
            {
                Vector3 point = origin + direction * Mathf.Min(step, travel);
                if (!Open(point.ToIntVec3(), Map)) break;
                end = point;
                if (step >= travel) break;
            }
            if ((end - origin).sqrMagnitude < .04f) return false;

            heading = direction;
            interceptEnd = end;
            windupEndsAt = Now + WindupTicks;
            motion = Motion.Windup;
            return true;
        }

        private void TickLunge(float speed)
        {
            Vector3 delta = interceptEnd - FlightPosition;
            float distance = delta.magnitude;
            if (distance <= .01f)
            {
                FinishIntercept();
                return;
            }

            Vector3 next = FlightPosition + delta * (Mathf.Min(speed, distance) / distance);
            if (!Open(next.ToIntVec3(), Map) || (next - owner.FlightPosition).sqrMagnitude > (DefendRange + 1f) * (DefendRange + 1f))
            {
                FinishIntercept();
                return;
            }

            MoveTo(next);
            Pawn victim = ClosestDefendedEnemy(BiteRadius);
            if (victim != null)
            {
                victim.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 4f + sizeIndex, 0f, heading.AngleFlat(), this));
                FinishIntercept();
            }
            else if (distance <= speed) FinishIntercept();
        }

        private Pawn ClosestDefendedEnemy(float range)
        {
            Pawn closest = null;
            float closestDistance = range * range;
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn)) continue;
                Vector3 point = Flat(pawn.DrawPos);
                float distance = (point - FlightPosition).sqrMagnitude;
                if (distance > closestDistance || (point - owner.FlightPosition).sqrMagnitude > DefendRange * DefendRange ||
                    !GenSight.LineOfSight(Position, pawn.Position, Map, true)) continue;
                closest = pawn;
                closestDistance = distance;
            }
            return closest;
        }

        private void FinishIntercept()
        {
            motion = Motion.Return;
            nextInterceptAt = Now + InterceptCooldownTicks;
        }

        private float Spacing => Scale * .63f;

        private bool TrySample(float distance, out Vector3 point)
        {
            point = FlightPosition;
            for (int i = 1; i < trail.Count; i++)
            {
                float length = Vector3.Distance(trail[i - 1], trail[i]);
                if (length >= distance && length > .0001f)
                {
                    point = Vector3.Lerp(trail[i - 1], trail[i], distance / length);
                    return true;
                }
                distance -= length;
            }
            return false;
        }

        protected override void CleanupEncounter()
        {
            foreach (PerforatorWormPart part in parts)
                if (part is { Spawned: true, Destroyed: false }) part.Destroy();
            parts.Clear();
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            PerforatorWormArt.Draw(DrawPos, sizeIndex, PerforatorSegmentGraphic.Head, Scale, heading.AngleFlat());
            if (motion == Motion.Windup)
                CrabulonPresentation.DrawChargeWarning(FlightPosition, interceptEnd, BiteRadius,
                    1f - (windupEndsAt - Now) / (float)WindupTicks);
            else if (motion == Motion.HuntWindup)
                CrabulonPresentation.DrawChargeWarning(FlightPosition, interceptEnd, BiteRadius * 1.18f,
                    1f - (windupEndsAt - Now) / (float)HuntWindupTicks);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcPerforatorHive");
            Scribe_Values.Look(ref sizeIndex, "rcPerforatorSize");
            Scribe_Values.Look(ref nextPartAt, "rcPerforatorNextPart");
            Scribe_Values.Look(ref emergedAt, "rcPerforatorEmergedAt", -1);
            Scribe_Values.Look(ref motion, "rcPerforatorGuardMotion", Motion.Guard);
            Scribe_Values.Look(ref windupEndsAt, "rcPerforatorWindupEndsAt");
            Scribe_Values.Look(ref nextInterceptAt, "rcPerforatorNextInterceptAt");
            Scribe_Values.Look(ref nextProactiveAt, "rcPerforatorNextProactiveAt");
            Scribe_Values.Look(ref huntStartedAt, "rcPerforatorHuntStartedAt");
            Scribe_References.Look(ref huntTarget, "rcPerforatorHuntTarget");
            Scribe_Collections.Look(ref huntHits, "rcPerforatorHuntHits", LookMode.Value);
            Scribe_Values.Look(ref interceptEnd, "rcPerforatorInterceptEnd");
            Scribe_Collections.Look(ref parts, "rcPerforatorParts", LookMode.Reference);
            Scribe_Collections.Look(ref trail, "rcPerforatorTrail", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                sizeIndex = Mathf.Clamp(sizeIndex, 0, Lengths.Length - 1);
                parts ??= new();
                trail ??= new();
                huntHits ??= new();
            }
        }
    }

    public sealed class PerforatorWormPart : EvilBossPawn
    {
        private PerforatorWorm owner;
        private bool isTail;

        internal void Bind(PerforatorWorm worm, bool tail) { owner = worm; isTail = tail; }
        internal void Follow(Vector3 point, Vector3 forward) { heading = forward; MoveTo(point); }
        public override RCBossDifficulty EncounterDifficulty => owner?.EncounterDifficulty ?? base.EncounterDifficulty;
        public override float MaxBossHealth => owner?.MaxBossHealth ?? 1f;
        public override float CurrentBossHealth => owner?.CurrentBossHealth ?? 0f;
        public override float ReceiveBossDamage(float amount) => owner?.ReceiveBossDamage(amount) ?? 0f;

        protected override void TickEncounter()
        {
            if (owner is not { Spawned: true, Dead: false } || owner.Map != Map) Destroy();
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase == DrawPhase.Draw && !Position.Fogged(Map))
                PerforatorWormArt.Draw(DrawPos, owner?.SizeIndex ?? 0,
                    isTail ? PerforatorSegmentGraphic.Tail : PerforatorSegmentGraphic.Body,
                    owner?.Scale ?? 1.5f, heading.AngleFlat());
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcPerforatorHead");
            Scribe_Values.Look(ref isTail, "rcPerforatorTail");
        }
    }

    internal enum PerforatorSegmentGraphic { Head, Body, Tail }

    internal static class PerforatorWormArt
    {
        private static readonly Material[,] Materials = new Material[3, 3];

        internal static void Draw(Vector3 point, int sizeIndex, PerforatorSegmentGraphic part, float scale, float angle)
        {
            int index = (int)part;
            Material material = Materials[sizeIndex, index] ??= LoadMaterial(sizeIndex, part);
            point.y += .018f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, Quaternion.Euler(0f, angle, 0f),
                new Vector3(scale, 1f, scale)), material, 0);
        }

        private static Material LoadMaterial(int sizeIndex, PerforatorSegmentGraphic part)
        {
            if (sizeIndex == 0)
                return MaterialPool.MatFrom("RimCalamity/EvilCaverns/Eater" + part, ShaderDatabase.Cutout,
                    new Color(1f, .29f, .41f));

            string size = sizeIndex == 1 ? "Medium" : "Large";
            return MaterialPool.MatFrom("RimCalamity/EvilWorld/Perforators/" + size + part, ShaderDatabase.Cutout);
        }
    }
}
