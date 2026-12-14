using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class SkeletronHand
    {
        private enum HandPhase { Waiting, Windup, Striking, Recovering }

        private const float HandHitRadius = 1.05f;
        private const float HandHitDamage = 10f;
        private const int HandHitCooldown = 43;
        private const int ThrustTicks = 28;
        private const int SweepTicks = 38;
        private const float SweepDegrees = 92f;
        private const float HookDegrees = 78f;
        // Includes the skull's widest rotation, the visible palm and clearance for the socket.
        private const float PalmKeepout = 3.3f;

        private HandPhase behaviorPhase;
        private int phaseTicks, phaseDuration, behaviorCycle;
        private bool wideSweep, risingHook;
        private int handRouteVersion;
        private float flankWidth, driftRate, recoveryBend;
        private float orbitStart, orbitRadius, restBearing, prepBearing, sweepAngle;
        private Vector3 aimDirection, arcCenter, arcStartRadius, routeTangent;
        private Vector3 HandRouteTangent => routeTangent;

        private float PhaseProgress => Mathf.Clamp01(phaseTicks / (float)Mathf.Max(1, phaseDuration));
        private float ElbowAction => behaviorPhase switch
        {
            HandPhase.Windup => -Mathf.SmoothStep(0f, 1f, PhaseProgress),
            HandPhase.Striking => Mathf.Lerp(-1f, 1f, Mathf.SmoothStep(0f, 1f, PhaseProgress * 3.5f)),
            HandPhase.Recovering => Mathf.Lerp(recoveryBend, 0f, Mathf.SmoothStep(0f, 1f, PhaseProgress)),
            _ => 0f
        };

        private void TickHandBehavior()
        {
            if (head is not { Spawned: true, Dead: false } || head.Map != Map)
            {
                Destroy(DestroyMode.Vanish);
                return;
            }
            age++;
            if (handRouteVersion != 2 || phaseDuration <= 0) NextPattern();
            if (head.Spinning && (behaviorPhase == HandPhase.Striking || behaviorPhase == HandPhase.Windup))
                BeginRecovery();
            if (phaseTicks >= phaseDuration) AdvanceHandPhase();

            bool striking = behaviorPhase == HandPhase.Striking;
            Vector3 goal = striking ? StrikePosition() : FlankPosition();
            goal.x = Mathf.Clamp(goal.x, .5f, Map.Size.x - .5f);
            goal.z = Mathf.Clamp(goal.z, .5f, Map.Size.z - .5f);
            Vector3 next = StepAroundSkull(goal, striking ? SwipeSpeed : ReturnSpeed);
            Vector3 travel = Flat(next - flightPosition);
            if (travel.sqrMagnitude > .00001f)
            {
                routeTangent = travel.normalized;
                float yaw = Mathf.MoveTowardsAngle(heading.AngleFlat(), travel.AngleFlat(), 12f);
                heading = Quaternion.AngleAxis(yaw, Vector3.up) * Vector3.forward;
            }
            MoveTo(next);
            if (striking) Contact(HandHitRadius, HandHitDamage, hits, HandHitCooldown);
            phaseTicks++;
        }

        private Vector3 StepAroundSkull(Vector3 goal, float speed)
        {
            Vector3 center = Flat(head.SkullCenter);
            Vector3 offset = flightPosition - center;
            float distance = offset.magnitude;
            Vector3 outward = distance > .001f ? offset / distance : new Vector3(side, 0f, 0f);
            Vector3 direct = Vector3.MoveTowards(flightPosition, goal, speed);
            if ((direct - center).sqrMagnitude >= PalmKeepout * PalmKeepout) return direct;

            // When the moving skull catches the palm (including legacy positions), use the same movement
            // budget to clear it. Otherwise slide along the rim only until the direct route is open.
            Vector3 rim = center + outward * PalmKeepout;
            if (distance < PalmKeepout - speed)
            {
                Vector3 escape = Vector3.MoveTowards(flightPosition, rim, speed);
                if (escape.ToIntVec3().InBounds(Map)) return escape;
            }
            Vector3 tangent = new Vector3(-outward.z, 0f, outward.x);
            float along = Vector3.Dot(goal - flightPosition, tangent);
            if (Mathf.Abs(along) < .1f)
                along = Vector3.Dot(tangent, new Vector3(side, 0f, -.6f));
            float sign = along < 0f ? -1f : 1f;
            float cosine = (distance * distance + PalmKeepout * PalmKeepout - speed * speed) /
                           (2f * Mathf.Max(.001f, distance) * PalmKeepout);
            float arc = Mathf.Acos(Mathf.Clamp(cosine, -1f, 1f));
            Vector3 radial = center + outward * (PalmKeepout * Mathf.Cos(arc));
            Vector3 slide = tangent * (sign * PalmKeepout * Mathf.Sin(arc));
            Vector3 next = radial + slide;
            if (!next.ToIntVec3().InBounds(Map)) next = radial - slide;
            if (!next.ToIntVec3().InBounds(Map)) return flightPosition;
            return Vector3.MoveTowards(flightPosition, next, speed);
        }

        private Vector3 FlankPosition()
        {
            float sway = Mathf.Sin(age * driftRate + thingIDNumber % 17);
            float destination = restBearing + sway * 9f;
            float radius = flankWidth + .4f * sway;
            if (behaviorPhase == HandPhase.Windup)
            {
                destination = prepBearing;
                radius = wideSweep ? 5.15f : 3.7f;
            }
            else if (behaviorPhase == HandPhase.Recovering)
            {
                destination = risingHook ? 39f : wideSweep ? -23f : 12f;
                radius = risingHook ? 5.0f : 4.3f;
            }
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((phaseTicks + 1f) / phaseDuration * 1.35f));
            float bearing = Mathf.Lerp(orbitStart, Mathf.Clamp(destination, -60f, 60f), t) * Mathf.Deg2Rad;
            float distance = Mathf.Lerp(orbitRadius, radius, t);
            Vector3 offset = new Vector3(side * Mathf.Cos(bearing) * distance, 0f, Mathf.Sin(bearing) * distance);
            if (head.Spinning && head.Prey is { Spawned: true } prey)
            {
                Vector3 trailing = Flat(head.FlightPosition - prey.DrawPos).normalized;
                offset += trailing * (wideSweep ? 1.45f : .85f);
                offset.x = side * Mathf.Max(1.9f, offset.x * side);
            }
            return Flat(head.FlightPosition) + offset;
        }

        private void AdvanceHandPhase()
        {
            switch (behaviorPhase)
            {
                case HandPhase.Waiting:
                    Pawn target = head.Spinning ? null : Target(300f);
                    if (target == null)
                    {
                        CaptureOrbitStart();
                        EnterPhase(HandPhase.Waiting, 26 + (thingIDNumber % 23));
                        return;
                    }
                    swipe = Flat(target.DrawPos);
                    aimDirection = Flat(swipe - flightPosition).normalized;
                    if (aimDirection.sqrMagnitude < .01f) aimDirection = Vector3.back;
                    CaptureOrbitStart();
                    EnterPhase(HandPhase.Windup, wideSweep ? 33 : 23);
                    break;
                case HandPhase.Windup:
                    hits.Clear();
                    if (wideSweep) BuildSweep();
                    EnterPhase(HandPhase.Striking, wideSweep ? SweepTicks : ThrustTicks);
                    break;
                case HandPhase.Striking:
                    BeginRecovery();
                    break;
                case HandPhase.Recovering:
                    NextPattern();
                    break;
            }
        }

        private void BuildSweep()
        {
            // A reachable aim point lies on the circle itself. The remaining arc continues past it.
            // A distant aim point selects the direction only: the hand still has one fixed travel budget.
            float radians = (risingHook ? HookDegrees : SweepDegrees) * Mathf.Deg2Rad;
            float radius = SwipeSpeed * SweepTicks / radians;
            Vector3 toward = Flat(swipe - flightPosition);
            float distance = toward.magnitude;
            Vector3 axis = distance > .001f ? toward / distance : aimDirection;
            Vector3 normal = new Vector3(-axis.z, 0f, axis.x);
            Vector3 outside = risingHook ? Vector3.back : new Vector3(side, 0f, .25f);
            float alignment = Vector3.Dot(outside, normal);
            float turn = Mathf.Abs(alignment) < .05f ? side : -Mathf.Sign(alignment);
            float halfChord = Mathf.Min(distance * .5f, radius * Mathf.Sin(radians * .42f));
            float inset = Mathf.Sqrt(Mathf.Max(0f, radius * radius - halfChord * halfChord));
            arcCenter = flightPosition + axis * halfChord + normal * (turn * inset);
            arcStartRadius = flightPosition - arcCenter;
            sweepAngle = radians * turn;
        }

        private Vector3 StrikePosition()
        {
            if (!wideSweep) return swipe;
            float angle = sweepAngle * ((phaseTicks + 1f) / phaseDuration);
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            return arcCenter + new Vector3(arcStartRadius.x * cos - arcStartRadius.z * sin, 0f,
                                           arcStartRadius.x * sin + arcStartRadius.z * cos);
        }

        private void CaptureOrbitStart()
        {
            Vector3 offset = Flat(flightPosition - head.FlightPosition);
            orbitStart = Mathf.Clamp(Mathf.Atan2(offset.z, Mathf.Max(.01f, offset.x * side)) * Mathf.Rad2Deg, -60f, 60f);
            orbitRadius = Mathf.Clamp(offset.magnitude, 3.6f, 5.4f);
        }

        private void NextPattern()
        {
            // A hand's own ID and saved cycle reproduce its future choices after loading.
            behaviorCycle++;
            var random = new System.Random(Gen.HashCombineInt(thingIDNumber, behaviorCycle));
            bool first = behaviorCycle == 1;
            wideSweep = first ? (side < 0) == ((head.thingIDNumber & 1) == 0) : random.Next(2) == 0;
            risingHook = wideSweep && random.Next(2) == 0;
            // Each hand prepares on its own flank; only a strike at a real target can carry it across.
            restBearing = risingHook ? -32f : wideSweep ? 35f : (float)random.NextDouble() * 48f - 27f;
            prepBearing = restBearing + (risingHook ? -21f : wideSweep ? 21f : -13f);
            flankWidth = 3.8f + (float)random.NextDouble() * 1.5f;
            driftRate = .024f + (float)random.NextDouble() * .022f;
            int wait = first ? (side < 0 ? 43 : 90) + random.Next(25) : 100 + random.Next(45);
            CaptureOrbitStart();
            handRouteVersion = 2;
            EnterPhase(HandPhase.Waiting, wait);
        }

        private void BeginRecovery()
        {
            recoveryBend = ElbowAction;
            CaptureOrbitStart();
            EnterPhase(HandPhase.Recovering, wideSweep ? 69 : 55);
        }

        private void EnterPhase(HandPhase phase, int duration)
        {
            behaviorPhase = phase;
            phaseDuration = duration;
            phaseTicks = 0;
        }

        private void ExposeHandBehavior()
        {
            Scribe_Values.Look(ref behaviorPhase, "rcHandPhase");
            Scribe_Values.Look(ref phaseTicks, "rcHandPhaseTicks");
            Scribe_Values.Look(ref phaseDuration, "rcHandPhaseDuration");
            Scribe_Values.Look(ref behaviorCycle, "rcHandCycle");
            Scribe_Values.Look(ref wideSweep, "rcHandWideSweep");
            Scribe_Values.Look(ref risingHook, "rcHandRisingHook");
            Scribe_Values.Look(ref handRouteVersion, "rcHandRouteVersion");
            Scribe_Values.Look(ref flankWidth, "rcHandFlankWidth");
            Scribe_Values.Look(ref driftRate, "rcHandDriftRate");
            Scribe_Values.Look(ref orbitStart, "rcHandOrbitStart");
            Scribe_Values.Look(ref orbitRadius, "rcHandOrbitRadius");
            Scribe_Values.Look(ref restBearing, "rcHandRestBearing");
            Scribe_Values.Look(ref prepBearing, "rcHandPrepBearing");
            Scribe_Values.Look(ref arcCenter, "rcHandArcCenter");
            Scribe_Values.Look(ref arcStartRadius, "rcHandArcStartRadius");
            Scribe_Values.Look(ref sweepAngle, "rcHandSweepAngle");
            Scribe_Values.Look(ref routeTangent, "rcHandRouteTangent");
            Scribe_Values.Look(ref aimDirection, "rcHandAimDirection");
            Scribe_Values.Look(ref recoveryBend, "rcHandRecoveryBend");
            Scribe_Collections.Look(ref hits, "rcHandHitCooldowns", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hits ??= new();
        }
    }
}
