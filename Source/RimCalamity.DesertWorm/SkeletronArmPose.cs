using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class SkeletronHand
    {
        private const float RestArmSpan = 4.85f;
        private const float WindupArmSpan = 3.85f;
        private const float ImpactArmSpan = 6.78f;
        private const float RecoveryArmSpan = 4.10f;
        private const float MaxWristTilt = 11f;
        private float armSpan = RestArmSpan, spanVelocity;
        private float shoulderSway, swayVelocity, wristTilt, tiltVelocity;
        private Vector3 lastPosePalm;
        private bool poseInitialized;

        private void TickArmPose()
        {
            Vector3 palm = Flat(FlightPosition);
            Vector3 travel = poseInitialized ? palm - lastPosePalm : Vector3.zero;
            lastPosePalm = palm;
            poseInitialized = true;
            Vector3 radial = palm - Flat(head.SkullCenter);
            Vector3 outward = radial.sqrMagnitude > .001f ? radial.normalized : Vector3.right * side;
            float seed = (thingIDNumber % 31) * .47f;
            float rhythm = Mathf.Sin(age * (side < 0 ? .041f : .034f) + seed);
            Vector3 tangent = new Vector3(-outward.z, 0f, outward.x) * side;
            float sidewaysMotion = Mathf.Clamp(Vector3.Dot(travel, tangent) / SwipeSpeed, -1f, 1f);
            float progress = PhaseProgress;
            float targetSpan = RestArmSpan;
            float targetSway = .23f * rhythm;
            switch (behaviorPhase)
            {
                case HandPhase.Windup:
                    targetSpan = Mathf.Lerp(RestArmSpan, WindupArmSpan, progress);
                    targetSway += .58f * progress;
                    break;
                case HandPhase.Striking:
                    Vector3 flight = travel.sqrMagnitude > .00001f ? travel.normalized : HandRouteTangent.normalized;
                    float away = Mathf.InverseLerp(.08f, .65f, Vector3.Dot(flight, outward));
                    float far = Mathf.InverseLerp(5.5f, 8.0f, radial.magnitude);
                    float impact = 1f - Mathf.InverseLerp(1.25f, 4.8f, (Flat(swipe) - palm).magnitude);
                    targetSpan = Mathf.Lerp(RestArmSpan, ImpactArmSpan, away * far * impact);
                    targetSway = -.38f * away * impact;
                    break;
                case HandPhase.Recovering:
                    targetSpan = Mathf.Lerp(RecoveryArmSpan, RestArmSpan, progress);
                    targetSway += .42f * (1f - progress);
                    break;
            }
            float tiltTarget = MaxWristTilt * sidewaysMotion * (behaviorPhase == HandPhase.Waiting ? .35f : 1f);
            Follow(ref armSpan, ref spanVelocity, targetSpan, .13f, .60f);
            Follow(ref shoulderSway, ref swayVelocity, targetSway, .047f, .27f);
            Follow(ref wristTilt, ref tiltVelocity, tiltTarget, .085f, .41f);
        }

        private static void Follow(ref float value, ref float speed, float target, float spring, float damping)
        {
            speed += (target - value) * spring - speed * damping;
            value += speed;
        }

        private void ExposeArmPose()
        {
            Scribe_Values.Look(ref lastPosePalm, "rcSkeletronLastPosePalm");
            Scribe_Values.Look(ref poseInitialized, "rcSkeletronPoseInitialized");
            Scribe_Values.Look(ref armSpan, "rcHandAnchoredSpan", RestArmSpan);
            Scribe_Values.Look(ref spanVelocity, "rcHandAnchoredSpanVelocity");
            Scribe_Values.Look(ref shoulderSway, "rcHandSocketSway");
            Scribe_Values.Look(ref swayVelocity, "rcHandSocketVelocity");
            Scribe_Values.Look(ref wristTilt, "rcHandWristTilt");
            Scribe_Values.Look(ref tiltVelocity, "rcHandWristTiltVelocity");
        }

        private (Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 fingers) ArmPose(Vector3 palm, float wristOffset)
        {
            Vector3 center = head.SkullCenter;
            center.y = palm.y;
            Vector3 radial = palm - center;
            float distance = radial.magnitude;
            Vector3 outward = distance > .001f ? radial / distance : Vector3.right * side;
            if (distance < 3.30f)
            {
                // An old save can resume with a hand directly in the face. Keep its shoulder on its own cheek.
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.7f, 3.30f, distance));
                outward = Quaternion.AngleAxis(Mathf.LerpAngle(side * 90f, outward.AngleFlat(), blend), Vector3.up) * Vector3.forward;
            }
            Vector3 tangent = new Vector3(-outward.z, 0f, outward.x) * side;
            float clearance = head.SkullExtent(outward) + ShoulderClearance;
            float palmAlong = Vector3.Dot(radial, outward);
            float palmAcross = Vector3.Dot(radial, tangent);

            // Tilt at the wrist is small and independent of arm placement. The effective distal link
            // includes the carpal joint offset, so both true bone lengths and the actual palm centre are preserved.
            float tilt = Mathf.Clamp(wristTilt, -MaxWristTilt, MaxWristTilt) * Mathf.Deg2Rad;
            float lowerForward = ForearmLength + wristOffset * Mathf.Cos(tilt);
            float lowerAcross = wristOffset * Mathf.Sin(tilt);
            float lowerLength = Mathf.Sqrt(lowerForward * lowerForward + lowerAcross * lowerAcross);
            float cap = Mathf.Clamp(armSpan, WindupArmSpan - .25f, Mathf.Min(ImpactArmSpan, UpperArmLength + lowerLength - .095f));

            // The free shoulder slides along the head-to-palm ray, at the headward end of the chain.
            // Beside the face its socket shifts tangentially to make room for the outside elbow.
            float back = Mathf.Min(palmAlong - clearance, cap);
            float lateral = Mathf.Max(.06f, Mathf.Sqrt(Mathf.Max(0f, 1.85f * 1.85f - back * back)) + .24f + shoulderSway);
            float along = Mathf.Max(clearance, palmAlong - Mathf.Sqrt(Mathf.Max(0f, cap * cap - lateral * lateral)));
            float nearRadius = Mathf.Max(along, distance - .13f);
            float maxAcross = Mathf.Sqrt(Mathf.Max(0f, nearRadius * nearRadius - along * along));
            float across = Mathf.Clamp(palmAcross + lateral, -maxAcross, maxAcross);
            Vector3 shoulder = center + outward * along + tangent * across;

            Vector3 span = palm - shoulder;
            float length = span.magnitude;
            // This case is only reachable while recovering an overlapping hand from an older save.
            float minLength = Mathf.Abs(lowerLength - UpperArmLength) + .035f;
            if (length < minLength)
            {
                shoulder += tangent * (minLength + length);
                span = palm - shoulder;
                length = span.magnitude;
            }
            Vector3 axis = span / length;
            float projection = Mathf.Clamp((length * length + UpperArmLength * UpperArmLength - lowerLength * lowerLength) /
                (2f * length), -UpperArmLength, UpperArmLength);
            float bend = Mathf.Sqrt(Mathf.Max(0f, UpperArmLength * UpperArmLength - projection * projection));
            Vector3 elbow = shoulder + axis * projection + new Vector3(-axis.z, 0f, axis.x) * (side * bend);
            Vector3 chord = (palm - elbow).normalized;
            float chordTilt = Mathf.Atan2(lowerAcross, lowerForward);
            Vector3 fingers = Quaternion.AngleAxis((tilt - chordTilt) * Mathf.Rad2Deg, Vector3.up) * chord;
            Vector3 wrist = palm - fingers * wristOffset;
            return (shoulder, elbow, wrist, fingers);
        }
    }
}
