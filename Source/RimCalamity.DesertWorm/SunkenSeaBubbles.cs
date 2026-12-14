using System;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Ephemeral, viewport-local decoration. No Things, glowers, tick registration or save data.
    internal sealed class SunkenSeaBubbles
    {
        internal const int MaximumBubbles = 40;
        internal const int SpawnIntervalTicks = 12;
        internal const int MaximumSpawnAttemptsPerFrame = 8;
        private readonly Map map;
        private readonly System.Random random;
        private readonly SunkenSeaBubbleMotion[] active = new SunkenSeaBubbleMotion[MaximumBubbles];
        private int count;
        private int lastTick = -1;
        private int spawnBudget;

        internal SunkenSeaBubbles(Map map)
        {
            this.map = map;
            // Do not advance Verse.Rand: cosmetic camera movement must not alter simulation RNG.
            random = new System.Random(unchecked(map.uniqueID * 397 ^ 0x53B0A11));
        }

        internal void Suspend()
        {
            count = 0;
            lastTick = -1;
            spawnBudget = 0;
        }

        internal void UpdateAndDraw()
        {
            if (Find.CameraDriver == null || Find.TickManager == null) return;
            CellRect view = Find.CameraDriver.CurrentViewRect;
            view.ClipInsideMap(map);
            if (view.Area <= 0) return;

            int tick = Find.TickManager.TicksGame;
            bool paused = Find.TickManager.Paused;
            int elapsed = lastTick < 0 || paused ? 0 : Math.Max(0, tick - lastTick);
            // Never catch up hundreds of bubbles after switching maps or loading a save.
            if (elapsed > 120) { count = 0; elapsed = 0; spawnBudget = 0; }
            if (lastTick < 0 && !paused) spawnBudget = SpawnIntervalTicks * 4;
            lastTick = tick;

            for (int i = count - 1; i >= 0; i--)
            {
                SunkenSeaBubbleMotion bubble = active[i];
                bubble.AgeTicks += elapsed;
                bubble.Sample(out float x, out float z, out _, out _);
                // Recheck the visual cell too, so drifting bubbles never cross into lab rooms/walls.
                if (bubble.AgeTicks >= bubble.LifeTicks || !Inside(view, x, z) || !SeaCell(x, z))
                    active[i] = active[--count];
                else active[i] = bubble;
            }

            if (!paused)
            {
                spawnBudget = Math.Min(SpawnIntervalTicks * 4, spawnBudget + elapsed);
                int target = Math.Min(MaximumBubbles, Math.Max(8, view.Area / 160));
                int attempts = 0;
                while (spawnBudget >= SpawnIntervalTicks && count < target &&
                    attempts++ < MaximumSpawnAttemptsPerFrame)
                {
                    // Failed samples also spend budget; solid rock views remain constant-cost.
                    spawnBudget -= SpawnIntervalTicks;
                    float x = view.minX + (float)random.NextDouble() * view.Width;
                    float z = view.minZ + (float)random.NextDouble() * view.Height;
                    if (!SeaCell(x, z)) continue;
                    active[count++] = new SunkenSeaBubbleMotion
                    {
                        X = x, Z = z,
                        LifeTicks = random.Next(360, 601),
                        Diameter = Range(.24f, .62f),
                        Rise = Range(1.25f, 2.35f),
                        Drift = Range(-.22f, .22f),
                        Phase = Range(0, 6.2831853f),
                        Opacity = Range(.20f, .34f)
                    };
                }
            }

            for (int i = 0; i < count; i++)
            {
                active[i].Sample(out float x, out float z, out float diameter, out float alpha);
                if (alpha > .001f) SunkenSeaBubbleGraphics.Draw(x, z, diameter, alpha);
            }
        }

        private float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

        private static bool Inside(CellRect view, float x, float z) =>
            x >= view.minX && x < view.maxX + 1 && z >= view.minZ && z < view.maxZ + 1;

        private bool SeaCell(float x, float z)
        {
            IntVec3 cell = new IntVec3((int)Math.Floor(x), 0, (int)Math.Floor(z));
            if (!cell.InBounds(map) || map.fogGrid.IsFogged(cell)) return false;
            string terrain = map.terrainGrid.TerrainAt(cell)?.defName;
            if (!SunkenSeaBubbleMotion.IsSeaTerrain(terrain)) return false;
            RoofDef roof = map.roofGrid.RoofAt(cell);
            if (roof != null && !roof.isNatural) return false;
            return cell.GetEdifice(map) == null;
        }
    }

    // Pure motion math also used by the validation probe: pause is simply zero elapsed ticks.
    internal struct SunkenSeaBubbleMotion
    {
        internal float X, Z, Diameter, Rise, Drift, Phase, Opacity;
        internal int AgeTicks, LifeTicks;

        internal static bool IsSeaTerrain(string name) => name is
            "RC_SeaBed" or "RC_SeaSand" or "RC_SeaPool" or "RC_SeaShallows";

        internal void Sample(out float x, out float z, out float diameter, out float alpha)
        {
            float progress = Math.Clamp((float)AgeTicks / Math.Max(1, LifeTicks), 0f, 1f);
            x = X + Drift * progress + .055f *
                ((float)Math.Sin(Phase + progress * Math.PI * 2) - (float)Math.Sin(Phase));
            z = Z + Rise * progress;
            diameter = Diameter * (1f + .12f * progress);
            float fadeIn = Math.Clamp(progress / .12f, 0f, 1f);
            float fadeOut = Math.Clamp((1f - progress) / .45f, 0f, 1f);
            alpha = Opacity * fadeIn * fadeOut;
        }
    }

    [StaticConstructorOnStartup]
    internal static class SunkenSeaBubbleGraphics
    {
        private static readonly Mesh ring = MakeArc(0f, 360f, 32, .5f, .465f);
        private static readonly Mesh glint = MakeArc(45f, 125f, 10, .435f, .402f);
        private static readonly Material material = MaterialPool.MatFrom(
            BaseContent.WhiteTex, ShaderDatabase.Transparent, Color.white);
        private static readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();

        internal static void Draw(float x, float z, float diameter, float alpha)
        {
            Vector3 position = new Vector3(x, AltitudeLayer.MoteOverhead.AltitudeFor(), z);
            Matrix4x4 transform = Matrix4x4.TRS(position, Quaternion.identity,
                new Vector3(diameter, 1f, diameter));
            properties.SetColor("_Color", new Color(.69f, .91f, 1f, alpha));
            Graphics.DrawMesh(ring, transform, material, 0, null, 0, properties);
            properties.SetColor("_Color", new Color(.91f, .98f, 1f, alpha * 1.15f));
            Graphics.DrawMesh(glint, transform, material, 0, null, 0, properties);
        }

        private static Mesh MakeArc(float from, float to, int segments, float outer, float inner)
        {
            var vertices = new Vector3[(segments + 1) * 2];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float angle = (from + (to - from) * i / segments) * Mathf.Deg2Rad;
                float x = Mathf.Cos(angle), z = Mathf.Sin(angle);
                vertices[i * 2] = new Vector3(x * outer, 0, z * outer);
                vertices[i * 2 + 1] = new Vector3(x * inner, 0, z * inner);
                uv[i * 2] = uv[i * 2 + 1] = new Vector2(.5f, .5f);
                if (i == segments) continue;
                int j = i * 6, v = i * 2;
                triangles[j] = v; triangles[j + 1] = v + 1; triangles[j + 2] = v + 2;
                triangles[j + 3] = v + 2; triangles[j + 4] = v + 1; triangles[j + 5] = v + 3;
            }
            var mesh = new Mesh { name = "Sunken sea bubble arc", vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
