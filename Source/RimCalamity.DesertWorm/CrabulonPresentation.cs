using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class CrabulonPresentation
    {
        private static readonly Material LandingFill = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.63f, .30f, .94f, .24f));
        private static readonly Material LandingEdge = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.88f, .75f, 1f, .92f));
        private static readonly Material LandingPulse = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.69f, .90f, 1f, .65f));
        private static readonly Material ChargeFill = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.92f, .45f, .20f, .25f));
        private static readonly Material ChargeEdge = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .75f, .34f, .94f));
        private static readonly Material ChargeDirection = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .92f, .62f, .74f));
        private static readonly Material Shadow = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.02f, .04f, .10f, .42f));
        private static readonly Material DizzyRing = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.44f, .85f, 1f, .54f));
        private static readonly Material DizzyStar = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .93f, .58f, .96f));
        private static readonly Mesh Disc = MakeSector("Crabulon warning disc", Mathf.PI * 2f, 0f, 48);
        private static readonly Mesh Ring = MakeSector("Crabulon warning ring", Mathf.PI * 2f, .93f, 48);
        private static readonly Mesh EndFill = MakeSector("Crabulon charge cap", Mathf.PI, 0f, 24);
        private static readonly Mesh EndEdge = MakeSector("Crabulon charge cap rim", Mathf.PI, .93f, 24);

        internal static void DrawLeapWarning(Vector3 target, float radius, float progress)
        {
            target.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            Draw(Disc, target, LandingFill, radius, radius);
            target.y += .004f;
            Draw(Ring, target, LandingEdge, radius, radius);
            float pulseRadius = radius * Mathf.Lerp(.27f, .91f, Mathf.Clamp01(progress));
            Draw(Ring, target, LandingPulse, pulseRadius, pulseRadius);
            Draw(MeshPool.plane10, target, LandingEdge, .36f, .36f, 45f);
        }

        internal static void DrawChargeWarning(Vector3 start, Vector3 end, float halfWidth, float progress)
        {
            start.y = end.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            Vector3 delta = end - start;
            float length = delta.magnitude;
            if (length < .1f) return;

            Vector3 direction = delta / length;
            float angle = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            Draw(MeshPool.plane10, (start + end) * .5f, ChargeFill, halfWidth * 2f, length, angle);
            Draw(EndFill, start, ChargeFill, halfWidth, halfWidth, angle + 180f);
            Draw(EndFill, end, ChargeFill, halfWidth, halfWidth, angle);

            start.y += .004f;
            end.y += .004f;
            float edgeWidth = halfWidth * .07f;
            Vector3 side = new Vector3(direction.z, 0f, -direction.x);
            Vector3 inset = side * (halfWidth - edgeWidth * .5f);
            DrawLine(start + inset, end + inset, ChargeEdge, edgeWidth);
            DrawLine(start - inset, end - inset, ChargeEdge, edgeWidth);
            Draw(EndEdge, start, ChargeEdge, halfWidth, halfWidth, angle + 180f);
            Draw(EndEdge, end, ChargeEdge, halfWidth, halfWidth, angle);

            int arrowCount = Mathf.Clamp(Mathf.FloorToInt(length / 3.5f), 1, 5);
            float wingLength = Mathf.Min(Mathf.Min(.5f, halfWidth * .46f), length * .2f);
            progress = Mathf.Clamp01(progress);
            for (int i = 1; i <= arrowCount; i++)
            {
                float fraction = i / (float)(arrowCount + 1);
                Material arrow = fraction <= progress ? ChargeEdge : ChargeDirection;
                Vector3 tip = start + delta * fraction + Vector3.up * .004f;
                Vector3 back = tip - direction * wingLength;
                DrawLine(back + side * wingLength, tip, arrow, .10f);
                DrawLine(back - side * wingLength, tip, arrow, .10f);
            }
        }

        internal static void DrawAirShadow(Vector3 ground, float height)
        {
            ground.y = AltitudeLayer.Shadows.AltitudeFor() + .01f;
            float size = Mathf.Lerp(1f, .73f, Mathf.Clamp01(height / 5f));
            Draw(Disc, ground, Shadow, 1.42f * size, .62f * size);
        }

        internal static void DrawDizzy(Vector3 body, int age)
        {
            body.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            body.z += 2.04f;
            Draw(Ring, body, DizzyRing, .95f, .32f);
            for (int i = 0; i < 5; i++)
            {
                float angle = age * .11f + i * Mathf.PI * .4f;
                Vector3 point = body + new Vector3(Mathf.Cos(angle) * .95f, .006f, Mathf.Sin(angle) * .32f);
                float size = .17f + .07f * (Mathf.Sin(angle) + 1f) * .5f;
                Draw(MeshPool.plane10, point, DizzyStar, size, size, 45f);
            }
        }

        internal static void Burst(Map map, Vector3 center, float strength)
        {
            if (map?.flecks == null || !center.ToIntVec3().InBounds(map)) return;

            using (new RandBlock(Gen.HashCombineInt(center.ToIntVec3().GetHashCode(), Find.TickManager.TicksGame)))
            {
                float size = Mathf.Clamp(strength, .65f, 4f);
                FleckMaker.ThrowDustPuffThick(center, map, size, new Color(.32f, .63f, .78f));
                int count = size > 2f ? 9 : 6;
                for (int i = 0; i < count; i++)
                {
                    float angle = (i + .18f) * Mathf.PI * 2f / count;
                    Vector3 direction = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                    Spark(map, center + direction * .22f * size, direction * (1.7f + size * .78f), .32f + size * .11f);
                }
            }
        }

        internal static void ChargeTrail(Map map, Vector3 position, Vector3 direction)
        {
            if (map?.flecks == null || !position.ToIntVec3().InBounds(map)) return;

            using (new RandBlock(Gen.HashCombineInt(position.ToIntVec3().GetHashCode(), Find.TickManager.TicksGame)))
            {
                Vector3 back = position - direction * .65f;
                if (!back.ToIntVec3().InBounds(map)) return;
                FleckMaker.ThrowDustPuffThick(back, map, .67f, new Color(.32f, .63f, .78f));
                Spark(map, back, -direction * 2.3f, .45f);
            }
        }

        private static void Spark(Map map, Vector3 point, Vector3 velocity, float size)
        {
            if (!point.ToIntVec3().InBounds(map)) return;
            FleckCreationData data = FleckMaker.GetDataStatic(point, map, FleckDefOf.MicroSparksFast, size);
            data.instanceColor = new Color(.52f, .82f, 1f);
            data.velocity = velocity;
            map.flecks.CreateFleck(data);
        }

        private static void DrawLine(Vector3 start, Vector3 end, Material material, float width)
        {
            Vector3 delta = end - start;
            Draw(MeshPool.plane10, (start + end) * .5f, material, width, delta.magnitude,
                Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg);
        }

        private static void Draw(Mesh mesh, Vector3 position, Material material, float width, float depth, float angle = 0f)
        {
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(position, Quaternion.Euler(0f, angle, 0f), new Vector3(width, 1f, depth)),
                material, 0, null, 0);
        }

        private static Mesh MakeSector(string name, float sweep, float innerRadius, int steps)
        {
            bool hollow = innerRadius > 0f;
            var vertices = new Vector3[(steps + 1) * 2];
            var triangles = new int[steps * (hollow ? 6 : 3)];
            int triangle = 0;
            for (int i = 0; i <= steps; i++)
            {
                float angle = sweep * (i / (float)steps - .5f);
                int outer = i * 2;
                int inner = outer + 1;
                vertices[outer] = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                vertices[inner] = vertices[outer] * innerRadius;
                if (i == steps) break;
                triangles[triangle++] = outer;
                triangles[triangle++] = outer + 2;
                triangles[triangle++] = inner;
                if (hollow)
                {
                    triangles[triangle++] = inner;
                    triangles[triangle++] = outer + 2;
                    triangles[triangle++] = inner + 2;
                }
            }
            var mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
