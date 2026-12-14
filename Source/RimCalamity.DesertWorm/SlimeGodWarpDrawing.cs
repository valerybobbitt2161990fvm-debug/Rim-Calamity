using UnityEngine;
using Verse;

namespace RimCalamity
{
    internal enum SlimeWarpBody { Core, Crimson, Ebonian }

    [StaticConstructorOnStartup]
    internal static class SlimeGodWarpDrawing
    {
        private static readonly Color Ruby = new(.92f, .07f, .22f);
        private static readonly Color Violet = new(.51f, .17f, .86f);
        private static readonly Color RoseLight = new(1f, .64f, .68f);
        private static readonly Color LilacLight = new(.86f, .73f, 1f);
        private static readonly Mesh ribbon = MakeRibbon();
        private static readonly Mesh drop = MakeDrop();
        private static readonly Material ink = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, Color.white);
        private static readonly MaterialPropertyBlock tint = new();

        // Progress is supplied by the encounter's saved phase clock. Drawing never advances the effect.
        internal static void Draw(Vector3 ground, float bodyWidth, SlimeWarpBody body, float progress, bool arriving, int seed)
        {
            if (progress <= 0f || progress >= 1f) return;
            bool core = body == SlimeWarpBody.Core;
            float size = core ? Mathf.Max(2.3f, bodyWidth) : bodyWidth;
            float envelope = Mathf.SmoothStep(0f, 1f, Mathf.Min(progress * 5f, (1f - progress) * 5f));
            float open = Mathf.SmoothStep(0f, 1f, arriving ? progress : 1f - progress);
            float radius = size * (.16f + .48f * open);
            float angle = (seed % 83) * 4.34f + progress * (arriving ? -112f : 122f);
            ground.y = AltitudeLayer.MoteOverhead.AltitudeFor() + (core ? .05f : .015f);
            if (core) ground.z += .6f;

            // A pair of wet, tapering curls pinches to a slit at departure and opens at arrival.
            for (int arm = 0; arm < 2; arm++)
            {
                bool red = core ? arm == 0 : body == SlimeWarpBody.Crimson;
                Color gel = red ? Ruby : Violet;
                Color light = red ? RoseLight : LilacLight;
                float rotation = angle + arm * 180f;
                Paint(ribbon, ground, rotation, radius, radius, gel, .77f * envelope);
                Vector3 rim = ground + new Vector3(-.016f * radius, .003f, .02f * radius);
                Paint(ribbon, rim, rotation + 7f, radius * .91f, radius * .91f, light, .43f * envelope);
            }

            // Droplets spiral into the origin. At the destination they condense from a wider halo.
            int count = core ? 6 : 5;
            for (int i = 0; i < count; i++)
            {
                bool red = core ? i % 2 == 0 : body == SlimeWarpBody.Crimson;
                float orbit = (angle + i * 360f / count + Mathf.Sin(seed % 47 + i * 2.3f) * 14f) * Mathf.Deg2Rad;
                float offset = .38f + Mathf.Sin(i * 2.17f + seed % 23) * .10f;
                float distance = size * (.04f + offset * (1f - progress));
                Vector3 outward = new(Mathf.Sin(orbit), 0, Mathf.Cos(orbit));
                Vector3 bead = ground + outward * distance;
                bead.y += .012f;
                float width = size * (.032f + .019f * (1f + Mathf.Sin(i * 2.6f)));
                float length = width * (2.1f + progress * 1.2f);
                // The brighter, rounded end faces into the motion.
                float heading = orbit * Mathf.Rad2Deg + 150f;
                Paint(drop, bead, heading, width, length, red ? RoseLight : LilacLight, envelope * .87f);
            }

            float squeeze = (1f - open) * envelope;
            if (squeeze > .08f)
            {
                ground.y += .02f;
                Color flash = body == SlimeWarpBody.Crimson ? RoseLight : LilacLight;
                Paint(drop, ground, -19f, size * .14f * squeeze, size * .58f * squeeze, flash, .83f * squeeze);
            }
        }

        internal static void DrawCoreWake(Vector3 center, float size, float clockwiseAngle)
        {
            // Two tiny satellites follow the same heading as the core's facets.
            for (int i = 0; i < 2; i++)
            {
                float heading = clockwiseAngle + i * 180f;
                float rad = heading * Mathf.Deg2Rad;
                Vector3 pearl = center + new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)) * (.59f * size);
                pearl.y -= .01f;
                Paint(drop, pearl, heading + 81f, .115f * size, .25f * size, i == 0 ? Ruby : Violet, .74f);
                pearl.y += .002f;
                Paint(drop, pearl, heading + 81f, .043f * size, .12f * size, i == 0 ? RoseLight : LilacLight, .84f);
            }
        }

        private static void Paint(Mesh shape, Vector3 center, float angle, float width, float length, Color color, float alpha)
        {
            color.a = alpha;
            tint.SetColor(ShaderPropertyIDs.Color, color);
            var transform = Matrix4x4.TRS(center, Quaternion.Euler(0f, angle, 0f), new Vector3(width, 1f, length));
            Graphics.DrawMesh(shape, transform, ink, 0, null, 0, tint);
        }

        // Both shapes share the same strip topology and a white UV for uniform tint.
        private static Mesh MakeRibbon()
        {
            const int steps = 28;
            var vertices = new Vector3[2 * (steps + 1)];
            for (int i = 0; i <= steps; i++)
            {
                float u = i / (float)steps;
                float a = (u * 157f - 32f) * Mathf.Deg2Rad;
                float r = Mathf.Lerp(.53f, 1f, u);
                float w = .14f * Mathf.Sin(Mathf.PI * u) * (.25f + u);
                Vector3 direction = new(Mathf.Cos(a), 0, Mathf.Sin(a));
                vertices[i * 2] = direction * (r + w);
                vertices[i * 2 + 1] = direction * (r - w);
            }
            return Strip("Slime God liquid curl", vertices);
        }

        private static Mesh MakeDrop()
        {
            const int steps = 16;
            var vertices = new Vector3[2 * (steps + 1)];
            for (int i = 0; i <= steps; i++)
            {
                float u = i / (float)steps;
                float w = Mathf.Sqrt(Mathf.Max(0f, 1f - (2f * u - 1f) * (2f * u - 1f))) * (.1f + u * .67f);
                vertices[i * 2] = new Vector3(w, 0f, u - .5f);
                vertices[i * 2 + 1] = new Vector3(-w, 0f, u - .5f);
            }
            return Strip("Slime God gel droplet", vertices);
        }

        private static Mesh Strip(string name, Vector3[] vertices)
        {
            int steps = vertices.Length / 2 - 1;
            var indices = new int[steps * 6];
            for (int i = 0; i < steps; i++)
            {
                int v = i * 2, n = i * 6;
                indices[n] = v; indices[n + 1] = v + 1; indices[n + 2] = v + 2;
                indices[n + 3] = v + 2; indices[n + 4] = v + 1; indices[n + 5] = v + 3;
            }
            var mesh = new Mesh { name = name, vertices = vertices, uv = new Vector2[vertices.Length], triangles = indices };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
