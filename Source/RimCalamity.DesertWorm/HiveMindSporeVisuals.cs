using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    internal static class HiveMindSporeVisuals
    {
        private static Material orb;
        private static Material trail;
        private static Material glow;

        internal static void Draw(Vector3 position, Vector3 forward, float travelled, int tick)
        {
            orb ??= MakeMaterial("Hive Mind spore shell", 48, 48, ShellPixel);
            trail ??= MakeMaterial("Hive Mind spore trail", 32, 96, TrailPixel);
            glow ??= MakeMaterial("Hive Mind spore glow", 32, 32, GlowPixel);

            position.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            Quaternion rotation = Quaternion.Euler(0f, forward.AngleFlat(), 0f);
            float length = Mathf.Min(1.74f, travelled);
            if (length > .09f)
            {
                Vector3 middle = position - forward * (length * .5f - .09f);
                DrawPlane(middle, rotation, .43f, length, trail);
                float drift = tick * .08f;
                Vector3 right = new Vector3(forward.z, 0f, -forward.x);
                for (int i = 0; i < 3; i++)
                {
                    float along = length * (.27f + i * .22f);
                    Vector3 spark = position - forward * along +
                        right * (Mathf.Sin(drift + i * 2.4f) * .08f);
                    spark.y += .004f;
                    float sparkSize = .19f - i * .035f;
                    DrawPlane(spark, rotation, sparkSize, sparkSize * 1.7f, glow);
                }
            }

            float pulse = 1f + .08f * Mathf.Sin(tick * .22f);
            position.y += .008f;
            DrawPlane(position, rotation, .85f * pulse, 1.04f * pulse, glow);
            position.y += .005f;
            DrawPlane(position, rotation, .49f, .67f, orb);
        }

        internal static void Flash(Map map, Vector3 position, float size)
        {
            if (map?.flecks == null || Find.CurrentMap != map ||
                !position.ToIntVec3().InBounds(map) || position.ToIntVec3().Fogged(map)) return;
            position.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            using (new RandBlock(Gen.HashCombineInt(position.ToIntVec3().GetHashCode(), Find.TickManager.TicksGame)))
            {
                FleckMaker.ThrowDustPuffThick(position, map, size, new Color(.45f, .96f, .16f, .94f));
                FleckMaker.Static(position, map, FleckDefOf.MicroSparks, size * .55f);
            }
        }

        private static void DrawPlane(Vector3 point, Quaternion rotation, float width, float length, Material material)
        {
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(point, rotation, new Vector3(width, 1f, length)), material, 0);
        }

        private static Material MakeMaterial(string name, int width, int height, System.Func<float, float, Color> pixel)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = pixel((x + .5f) / width, (y + .5f) / height);
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return MaterialPool.MatFrom(texture, ShaderDatabase.Transparent, Color.white);
        }

        private static Color ShellPixel(float u, float v)
        {
            float x = 2f * u - 1f;
            float z = 2f * v - 1f;
            float radius = Mathf.Sqrt(x * x + z * z);
            float edge = 1f - Mathf.SmoothStep(.0f, 1f, Mathf.InverseLerp(.85f, 1f, radius));
            float highlight = Mathf.Clamp01(1f - Mathf.Sqrt((x + .24f) * (x + .24f) + (z - .28f) * (z - .28f)));
            Color pigment = Color.Lerp(new Color(.14f, .40f, .045f), new Color(.72f, 1f, .24f),
                Mathf.SmoothStep(.02f, 1f, highlight));
            float shine = Mathf.Pow(highlight, 5f);
            Color result = Color.Lerp(pigment, new Color(.99f, 1f, .79f), shine);
            result.a = edge;
            return result;
        }

        private static Color TrailPixel(float u, float v)
        {
            float width = Mathf.Lerp(.08f, .77f, Mathf.Pow(v, .74f));
            float center = Mathf.Sin(v * 5.2f) * .065f * (1f - v);
            float distance = Mathf.Abs(2f * u - 1f - center) / width;
            float profile = 1f - Mathf.SmoothStep(0f, 1f, distance);
            float envelope = Mathf.SmoothStep(0f, 1f, v) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.96f, 1f, v)));
            Color result = Color.Lerp(new Color(.16f, .55f, .06f), new Color(.76f, 1f, .37f), profile);
            result.a = profile * envelope * .85f;
            return result;
        }

        private static Color GlowPixel(float u, float v)
        {
            float x = 2f * u - 1f;
            float z = 2f * v - 1f;
            float profile = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(x * x + z * z)), 1.7f);
            return new Color(.63f, .96f, .19f, profile * .7f);
        }
    }
}
