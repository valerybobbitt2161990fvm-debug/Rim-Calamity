using System.Collections.Generic;
using UnityEngine;

namespace RimCalamity
{
    // Positions are in the same x/z plane used to draw the pawn.
    // Sampling by distance lets each segment travel through exactly the head's path.
    public sealed class WormLeapPath
    {
        private readonly List<Vector3> points = new List<Vector3>();
        private readonly List<Vector3> groundPoints = new List<Vector3>();
        private readonly List<float> distances = new List<float>();
        public float AirLength { get; }
        public float Length => distances[distances.Count - 1];

        public WormLeapPath(Vector3 from, Vector3 landing, Vector2 mapSize)
        {
            Vector3 direction = (landing - from).normalized;
            float span = Vector3.Distance(from, landing);
            Vector3 rise = from + new Vector3(0, 0, 30f) + direction * (span * 0.12f);
            Vector3 fall = landing + new Vector3(0, 0, 30f) - direction * (span * 0.12f);
            AddCurve(from, rise, fall, landing, true);
            AirLength = Length;

            Vector3 exit = (landing - fall).normalized;
            Vector3 end = new Vector3(
                landing.x < mapSize.x * 0.5f ? mapSize.x - 7 : 7, 0,
                landing.z < mapSize.y * 0.5f ? mapSize.y - 7 : 7);
            Vector3 control = landing + exit * 9f;
            control.x = Mathf.Clamp(control.x, 4, mapSize.x - 5);
            control.z = Mathf.Clamp(control.z, 4, mapSize.y - 5);
            AddCurve(landing, control, Vector3.Lerp(landing, end, 0.55f), end, false);
        }

        private void AddCurve(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool airborne)
        {
            for (int i = points.Count == 0 ? 0 : 1; i <= 128; ++i)
            {
                float t = i / 128f;
                float u = 1f - t;
                Vector3 point = a * (u * u * u) + b * (3 * u * u * t) +
                    c * (3 * u * t * t) + d * (t * t * t);
                float distance = points.Count == 0 ? 0f : Length + Vector3.Distance(points[points.Count - 1], point);
                points.Add(point);
                groundPoints.Add(airborne ? new Vector3(point.x, 0, Mathf.Lerp(a.z, d.z, t)) : point);
                distances.Add(distance);
            }
        }

        public Vector3 Point(float distance) => Sample(points, distance);
        public Vector3 GroundPoint(float distance) => Sample(groundPoints, distance);

        private Vector3 Sample(List<Vector3> source, float distance)
        {
            distance = Mathf.Clamp(distance, 0, Length);
            int index = distances.BinarySearch(distance);
            if (index >= 0)
                return source[index];
            index = ~index;
            float fraction = (distance - distances[index - 1]) / (distances[index] - distances[index - 1]);
            return Vector3.Lerp(source[index - 1], source[index], fraction);
        }

        public Vector3 Direction(float distance) =>
            (Point(distance + 0.08f) - Point(distance - 0.08f)).normalized;
    }
}
