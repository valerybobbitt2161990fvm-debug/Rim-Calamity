using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Crabulon : EvilBossPawn
    {
        private enum Move { Ready, AimLeap, Leap, AimSpores, AimCharge, Charge, Recover, Dizzy }

        private const int LeapTell = 40;
        private const int LeapTravel = 44;
        private const int SporeTell = 32;
        private const int ChargeTell = 70;
        private const int DizzyTicks = 5 * 60;
        private const float LeapRadius = 1.95f;
        private const float LeapRange = 12f;
        private const float ChargeRange = 15f;
        private const float ChargeHalfWidth = 1.25f;
        private const float ChargeSpeed = .68f;
        private const float KnockbackRange = 3.5f;

        private Move move;
        private int startedAt;
        private int endsAt;
        private int nextSporesAt = -1;
        private int nextChargeAt = -1;
        private bool leapedSinceSpecial;
        private Vector3 attackStart;
        private Vector3 attackEnd;
        private readonly List<Pawn> landingTargets = new();

        protected override float BaseBossHealth => 350f;
        public override bool ShowBossBar => true;
        private bool CanSpraySpores => EncounterDifficulty != RCBossDifficulty.Normal;
        private float CurrentChargeSpeed => EncounterDifficulty == RCBossDifficulty.Normal ? ChargeSpeed : .82f;
        private int CurrentDizzyTicks => EncounterDifficulty == RCBossDifficulty.Death ? 3 * 60 : DizzyTicks;
        private float CurrentLeapRadius => EncounterDifficulty == RCBossDifficulty.Death ? 2.75f : LeapRadius;
        public override string BattleStatus => move switch
        {
            Move.AimLeap or Move.Leap => "跃击",
            Move.AimSpores => "喷发菌丝",
            Move.AimCharge or Move.Charge => "冲撞",
            Move.Dizzy => "翻倒眩晕",
            _ => ""
        };

        protected override void TickEncounter()
        {
            if (nextSporesAt < 0) nextSporesAt = Now + 310;
            if (nextChargeAt < 0) nextChargeAt = Now + 480;
            switch (move)
            {
                case Move.Ready:
                    ChooseAttack();
                    break;
                case Move.AimLeap when Now >= endsAt:
                    CrabulonPresentation.Burst(Map, attackStart, .55f);
                    Enter(Move.Leap, LeapTravel);
                    break;
                case Move.Leap:
                    TickLeap();
                    break;
                case Move.AimSpores when Now >= endsAt:
                    Map.GetComponent<CrabulonMycelium>()?.Spray(this, FlightPosition, attackEnd);
                    CrabulonPresentation.Burst(Map, FlightPosition, .85f);
                    Enter(Move.Recover, 40);
                    break;
                case Move.AimCharge when Now >= endsAt:
                    CrabulonPresentation.Burst(Map, attackStart, .8f);
                    Enter(Move.Charge, Mathf.CeilToInt((attackEnd - attackStart).magnitude / CurrentChargeSpeed));
                    break;
                case Move.Charge:
                    TickCharge();
                    break;
                case Move.Recover or Move.Dizzy when Now >= endsAt:
                    Enter(Move.Ready, 0);
                    break;
            }
        }

        private void ChooseAttack()
        {
            Pawn target = PickTarget();
            if (target == null)
            {
                Enter(Move.Recover, 45);
                return;
            }

            attackStart = FlightPosition;
            Vector3 targetPoint = Flat(target.Position.ToVector3Shifted());
            Vector3 delta = targetPoint - attackStart;
            float distance = delta.magnitude;
            Vector3 direction = distance > .01f ? delta / distance : heading;

            if (leapedSinceSpecial && distance <= 22f)
            {
                bool canSpray = CanSpraySpores && Now >= nextSporesAt;
                bool canCharge = Now >= nextChargeAt && distance <= ChargeRange;
                if (canCharge && (!canSpray || nextChargeAt <= nextSporesAt) && BeginCharge(direction))
                    return;
                if (canSpray)
                {
                    attackEnd = targetPoint;
                    Face(direction);
                    nextSporesAt = Now + 650;
                    leapedSinceSpecial = false;
                    Enter(Move.AimSpores, SporeTell);
                    return;
                }
            }

            attackEnd = FindLeapEnd(direction, Mathf.Min(distance, LeapRange));
            if ((attackEnd - attackStart).sqrMagnitude < .05f && distance > CurrentLeapRadius)
            {
                Enter(Move.Recover, 35);
                return;
            }
            Face((attackEnd - attackStart).sqrMagnitude > .05f ? attackEnd - attackStart : direction);
            Enter(Move.AimLeap, LeapTell);
        }

        private Pawn PickTarget()
        {
            Pawn colonist = Target(240f);
            if (colonist != null) return colonist;
            Pawn best = null;
            int bestDistance = int.MaxValue;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (!IsValidVictim(pawn)) continue;
                int distance = pawn.Position.DistanceToSquared(Position);
                if (distance < bestDistance) { best = pawn; bestDistance = distance; }
            }
            return best;
        }

        private bool IsValidVictim(Pawn pawn) =>
            pawn != this && pawn.Spawned && !pawn.Dead && !pawn.Downed && pawn.Map == Map &&
            pawn.Faction != null && this.HostileTo(pawn);

        private Vector3 FindLeapEnd(Vector3 direction, float distance)
        {
            Vector3 direct = TraceEnd(Map, attackStart, attackStart + direction * distance);
            if (distance < 1f || (direct - attackStart).magnitude >= Mathf.Min(4f, distance * .85f)) return direct;

            // Give an interrupted approach room to go around a lake or boulder.
            Vector3 best = direct;
            float bestScore = (direct - attackStart).magnitude;
            foreach (float angle in LeapAngles)
            {
                Vector3 alternate = Quaternion.AngleAxis(angle, Vector3.up) * direction;
                Vector3 end = TraceEnd(Map, attackStart, attackStart + alternate * distance);
                float score = (end - attackStart).magnitude * (1f - Mathf.Abs(angle) / 200f);
                if (score > bestScore) { best = end; bestScore = score; }
            }
            return best;
        }

        private static readonly float[] LeapAngles = { 35f, -35f, 70f, -70f, 105f, -105f };

        private void TickLeap()
        {
            Vector3 intended = Vector3.Lerp(attackStart, attackEnd, Progress);
            Vector3 next = TraceEnd(Map, FlightPosition, intended);
            MoveTo(next);
            if (Now < endsAt && (intended - next).sqrMagnitude < .0025f) return;

            // No contact damage while passing overhead; the landing is the attack.
            leapedSinceSpecial = true;
            CrabulonPresentation.Burst(Map, FlightPosition, 1.75f);
            landingTargets.Clear();
            float leapRadius = CurrentLeapRadius;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
                if (IsValidVictim(pawn) &&
                    (Flat(pawn.Position.ToVector3Shifted()) - FlightPosition).sqrMagnitude <= leapRadius * leapRadius &&
                    GenSight.LineOfSight(Position, pawn.Position, Map, true))
                    landingTargets.Add(pawn);
            foreach (Pawn pawn in landingTargets)
                if (IsValidVictim(pawn)) pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 10f, 0f, -1f, this));
            landingTargets.Clear();
            Enter(Move.Recover, 48);
        }

        private bool BeginCharge(Vector3 direction)
        {
            Vector3 end = TraceEnd(Map, attackStart, attackStart + direction * ChargeRange);
            if ((end - attackStart).sqrMagnitude < 4f * 4f) return false;
            attackEnd = end;
            Face(direction);
            nextChargeAt = Now + 760;
            leapedSinceSpecial = false;
            Enter(Move.AimCharge, ChargeTell);
            return true;
        }

        private void TickCharge()
        {
            Vector3 from = FlightPosition;
            Vector3 intended = Vector3.Lerp(attackStart, attackEnd, Progress);
            Vector3 to = TraceEnd(Map, from, intended);
            Pawn first = null;
            float earliest = 1f;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (!IsValidVictim(pawn) ||
                    !CthulhuShieldCollision.SweepEntry(from, to, Flat(pawn.Position.ToVector3Shifted()), ChargeHalfWidth, out float entry) ||
                    entry > earliest ||
                    !GenSight.LineOfSight(Vector3.Lerp(from, to, entry).ToIntVec3(), pawn.Position, Map, true))
                    continue;
                earliest = entry;
                first = pawn;
            }

            if (first != null)
            {
                MoveTo(Vector3.Lerp(from, to, earliest));
                Enter(Move.Recover, 60);
                CrabulonPresentation.Burst(Map, FlightPosition, 1.55f);
                first.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 16f, 0f, -1f, this));
                if (first.Spawned && !first.Dead && first.Map == Map) KnockAway(first);
                return;
            }

            MoveTo(to);
            if ((Now - startedAt) % 5 == 0) CrabulonPresentation.ChargeTrail(Map, to, heading);
            if (Now >= endsAt || (intended - to).sqrMagnitude >= .0025f)
            {
                Enter(Move.Dizzy, CurrentDizzyTicks);
                CrabulonPresentation.Burst(Map, FlightPosition, 1.25f);
            }
        }

        private void KnockAway(Pawn pawn)
        {
            Map map = pawn.Map;
            Vector3 start = Flat(pawn.Position.ToVector3Shifted());
            Vector3 end = TraceEnd(map, start, start + heading * KnockbackRange);
            IntVec3 landing = IntVec3.Invalid;
            for (float distance = (end - start).magnitude; distance >= .5f; distance -= .25f)
            {
                IntVec3 cell = (start + heading * distance).ToIntVec3();
                if (cell != pawn.Position && Open(cell, map) && cell.GetFirstPawn(map) == null)
                {
                    landing = cell;
                    break;
                }
            }
            if (!landing.IsValid) return;
            ThingDef def = DefDatabase<ThingDef>.GetNamed("RC_CrabulonKnockback");
            PawnFlyer flyer = PawnFlyer.MakeFlyer(def, pawn, landing, null, null);
            if (flyer != null) GenSpawn.Spawn(flyer, landing, map);
        }

        private static Vector3 TraceEnd(Map map, Vector3 start, Vector3 end)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt((end - start).magnitude / .24f));
            Vector3 clear = start;
            for (int i = 1; i <= steps; i++)
            {
                Vector3 point = Vector3.Lerp(start, end, i / (float)steps);
                IntVec3 from = clear.ToIntVec3(), to = point.ToIntVec3();
                if (!Open(to, map) || from.x != to.x && from.z != to.z &&
                    (!Open(new IntVec3(from.x, 0, to.z), map) || !Open(new IntVec3(to.x, 0, from.z), map)))
                    break;
                clear = point;
            }
            return clear;
        }

        private void Face(Vector3 direction)
        {
            if (direction.sqrMagnitude <= .001f) return;
            heading = direction.normalized;
            Rotation = Rot4.FromAngleFlat(heading.AngleFlat());
        }

        private void Enter(Move next, int duration)
        {
            move = next;
            startedAt = Now;
            endsAt = Now + duration;
        }

        private float Progress => Mathf.Clamp01((Now - startedAt) / (float)Mathf.Max(1, endsAt - startedAt));

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead)
            {
                base.DynamicDrawPhaseAt(phase, drawLoc, flip);
                return;
            }
            if (move == Move.Dizzy)
            {
                if (phase == DrawPhase.Draw && !Position.Fogged(Map))
                {
                    // Rotate the front sprite in the screen plane; the ground pawn and its hitbox stay put.
                    Graphic graphic = kindDef.lifeStages[0].bodyGraphicData.Graphic;
                    Vector3 body = drawLoc;
                    body.y += .02f;
                    float angle = Mathf.Lerp(0f, 180f, Mathf.Clamp01((Now - startedAt) / 9f));
                    Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(body, Quaternion.Euler(0, angle, 0),
                        new Vector3(graphic.drawSize.x, 1, graphic.drawSize.y)), graphic.MatAt(Rot4.South), 0, null, 0);
                    CrabulonPresentation.DrawDizzy(body, Now - startedAt);
                }
                return;
            }

            float height = move == Move.Leap ? 2.35f * Mathf.Sin(Progress * Mathf.PI) : 0f;
            drawLoc.z += height;
            base.DynamicDrawPhaseAt(phase, drawLoc, flip);
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            if (height > 0) CrabulonPresentation.DrawAirShadow(FlightPosition, height);
            if (move is Move.AimLeap or Move.Leap)
                CrabulonPresentation.DrawLeapWarning(attackEnd, CurrentLeapRadius,
                    move == Move.AimLeap ? Progress * .48f : .48f + Progress * .52f);
            if (move == Move.AimCharge)
                CrabulonPresentation.DrawChargeWarning(attackStart, attackEnd, ChargeHalfWidth, Progress);
        }

        protected override void SettleDefeatReward(Map map, IntVec3 cell)
            => map.GetComponent<EvilBossRewards>()?.QueueCrabulon(thingIDNumber, cell);
        protected override void CleanupEncounter() => Map?.GetComponent<CrabulonMycelium>()?.Clear(this);

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            CleanupEncounter();
            base.DeSpawn(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref move, "crabulonAction", Move.Ready);
            Scribe_Values.Look(ref startedAt, "crabulonActionStart");
            Scribe_Values.Look(ref endsAt, "crabulonActionEnd");
            Scribe_Values.Look(ref nextSporesAt, "crabulonNextSpores", -1);
            Scribe_Values.Look(ref nextChargeAt, "crabulonNextCharge", -1);
            Scribe_Values.Look(ref leapedSinceSpecial, "crabulonLeapedSinceSpecial");
            Scribe_Values.Look(ref attackStart, "crabulonAttackStart");
            Scribe_Values.Look(ref attackEnd, "crabulonAttackEnd");
        }
    }
}
