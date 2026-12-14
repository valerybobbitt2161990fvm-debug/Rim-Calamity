using UnityEngine;
using Verse;

namespace RimCalamity
{
    internal static class HiveMindRainVisual
    {
        private static readonly Material Smoke = MaterialPool.MatFrom("Things/Mote/Smoke", ShaderDatabase.Transparent);
        private static readonly Material Dust = MaterialPool.MatFrom("Things/Mote/DustPuff", ShaderDatabase.Transparent);
        private static readonly Material White = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, Color.white);
        private static readonly MaterialPropertyBlock Properties = new();
        private static readonly Mesh Border = MakeBorder();

        private static readonly (float Side, float Rise, float Size)[] Puffs =
        {
            (-.70f, -.05f, .74f), (-.43f, .15f, .90f), (-.12f, .26f, .96f),
            (.21f, .21f, 1.00f), (.58f, .09f, .83f), (.77f, -.10f, .64f),
            (-.41f, -.24f, .66f), (.10f, -.22f, .79f), (.45f, -.25f, .66f)
        };

        internal static void Draw(Vector3 center, float radius, int elapsed, int duration, bool warning)
        {
            if (radius <= 0f || duration <= 0 || elapsed < 0 || elapsed >= duration) return;
            center.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            float progress = elapsed / (float)duration;
            float fade = warning
                ? Mathf.Lerp(.50f, .95f, progress)
                : 1f - Mathf.InverseLerp(duration - Mathf.Min(35, duration / 2), duration, elapsed);
            float pulse = .5f + .5f * Mathf.Sin(elapsed * .18f);
            DrawMesh(Border, White, center, radius, radius, 0f,
                warning ? new Color(.91f, .72f, 1f, Mathf.Lerp(.56f, .95f, progress))
                        : new Color(.67f, .37f, .83f, .42f * fade));
            if (warning)
                DrawMesh(MeshPool.plane10, Dust, center - Vector3.up * .004f, radius * 2f, radius * 2f, 0f,
                    new Color(.63f, .26f, .74f, .16f + pulse * .12f));

            float height = .55f + radius * .24f;
            if (!warning) DrawRain(center, radius, height, elapsed, fade);
            DrawCloud(center, radius, height, warning ? elapsed - duration : elapsed, fade);
        }

        private static void DrawCloud(Vector3 center, float radius, float height, int animationTick, float fade)
        {
            Vector3 cloud = center + new Vector3(0f, .037f, height);
            DrawMesh(MeshPool.plane10, Dust, cloud, radius * 1.94f, radius * .93f, 3f,
                new Color(.27f, .08f, .37f, .84f * fade));
            for (int i = 0; i < Puffs.Length; i++)
            {
                var puff = Puffs[i];
                float motion = animationTick * .019f + i * 1.71f;
                Vector3 point = cloud + new Vector3(
                    (puff.Side + Mathf.Sin(motion) * .10f) * radius * .86f,
                    .002f + i * .001f,
                    (puff.Rise + Mathf.Cos(motion * .71f) * .08f) * radius * .70f);
                float width = radius * puff.Size * (1.02f + Mathf.Sin(motion * .66f) * .11f);
                Color tint = i < 6 ? new Color(.68f, .35f, .89f, .75f * fade)
                                   : new Color(.37f, .12f, .55f, .68f * fade);
                DrawMesh(MeshPool.plane10, Smoke, point, width, width * .79f,
                    i * 57f + animationTick * (i % 2 == 0 ? .27f : -.29f), tint);
            }
        }

        private static void DrawRain(Vector3 center, float radius, float height, int elapsed, float fade)
        {
            int count = Mathf.Clamp(Mathf.RoundToInt(8f + radius * 4f), 12, 24);
            for (int i = 0; i < count; i++)
            {
                int interval = 18 + i % 9;
                int age = elapsed + i * 11;
                float travel = (age % interval) / (float)interval;
                int cycle = age / interval;
                float angle = i * 2.399963f + cycle * 1.214f;
                float landingDistance = Mathf.Sqrt(Mathf.Repeat((i + 1) * .618034f + cycle * .37f, 1f))
                    * radius * .84f;
                Vector3 ground = center + new Vector3(Mathf.Cos(angle) * landingDistance, .015f,
                    Mathf.Sin(angle) * landingDistance);
                float remainingHeight = height * (1f - travel);
                Vector3 point = ground + new Vector3(remainingHeight * .20f, .002f, remainingHeight);
                float opacity = fade * Mathf.SmoothStep(.35f, 1f, travel * 5f) *
                    (1f - Mathf.InverseLerp(.82f, 1f, travel));
                float length = (.30f + (i % 4) * .075f) * (1f + .34f * travel);
                DrawMesh(MeshPool.plane10, White, point, .065f + (i % 3) * .019f, length, 11f,
                    new Color(.68f, .96f, .32f, opacity * .90f));
                if (travel > .80f && i % 3 == 0)
                    DrawMesh(MeshPool.plane10, Dust, ground, .36f, .24f, 0f,
                        new Color(.72f, 1f, .26f, fade * (1f - travel) * 2f));
            }
        }

        private static void DrawMesh(Mesh mesh, Material material, Vector3 position,
            float width, float depth, float angle, Color tint)
        {
            Properties.SetColor(ShaderPropertyIDs.Color, tint);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(position, Quaternion.Euler(0f, angle, 0f),
                new Vector3(width, 1f, depth)), material, 0, null, 0, Properties);
        }

        private static Mesh MakeBorder()
        {
            const int sides = 48;
            var vertices = new Vector3[sides * 2];
            var triangles = new int[sides * 6];
            for (int i = 0; i < sides; i++)
            {
                float angle = i * 2f * Mathf.PI / sides;
                int outer = i * 2;
                int inner = outer + 1;
                int next = (i + 1) % sides * 2;
                vertices[outer] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                vertices[inner] = vertices[outer] * .953f;
                int triangle = i * 6;
                triangles[triangle] = outer;
                triangles[triangle + 1] = inner;
                triangles[triangle + 2] = next;
                triangles[triangle + 3] = inner;
                triangles[triangle + 4] = next + 1;
                triangles[triangle + 5] = next;
            }
            var mesh = new Mesh { name = "Hive Mind rain border", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
