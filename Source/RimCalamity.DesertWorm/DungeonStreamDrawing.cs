using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class DungeonWeaponStream
    {
        // The ribbon takes one draw call. Its repeating cross section supplies the colours
        // and the water streaks; the vertices give both weapons their changing silhouette.
        internal const int Slices = 40;
        private Mesh ribbon;
        private Vector3[] vertices;
        private Vector2[] uv;
        private int lastDrawAge = -1;

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            float tail = Mathf.Min(Tail, clearFraction), front = Mathf.Min(Front, clearFraction);
            if (front - tail < .001f) return;
            if (ribbon == null)
            {
                ribbon = new Mesh { name = "Dungeon weapon ribbon" };
                ribbon.MarkDynamic();
                vertices = new Vector3[2 * (Slices + 1)];
                uv = new Vector2[vertices.Length];
                ribbon.vertices = vertices;
                ribbon.triangles = DungeonStreamMaterials.Triangles;
            }
            // The fully formed rainbow is stationary until it begins tapering away.
            int geometryAge = Rainbow && age > 10 && age < 218 ? 10 : age;
            if (lastDrawAge != geometryAge || cachedFront != front)
            {
                UpdateRibbon(tail, front);
                lastDrawAge = geometryAge;
                cachedFront = front;
            }
            Vector3 origin = start;
            origin.y = def.Altitude;
            Graphics.DrawMesh(ribbon, Matrix4x4.Translate(origin), Rainbow ? DungeonStreamMaterials.Rainbow :
                DungeonStreamMaterials.Water, 0, null, 0);
            if (!Rainbow) DrawSpray(tail, front);
        }

        private float cachedFront;

        private void UpdateRibbon(float tail, float front)
        {
            float length = (end-start).magnitude;
            for (int i = 0; i <= Slices; i++)
            {
                float u = i / (float)Slices, t = Mathf.Lerp(tail, front, u);
                Vector3 pos = Point(t) - start;
                Vector3 tangent = end - start + bend * (4f - 8f*t);
                Vector3 side = new Vector3(tangent.z, 0f, -tangent.x).normalized;
                float halfWidth;
                if (Rainbow)
                {
                    float cap = Mathf.Clamp01(Mathf.Min(u, 1f-u) * length * 1.8f);
                    halfWidth = .32f * Mathf.SmoothStep(.025f, 1f, cap) * Mathf.Clamp01((241f-age)/23f);
                }
                else
                {
                    float phase = t * length * 4.4f - age * .68f;
                    float cap = Mathf.Pow(Mathf.Max(0f, 4f*u*(1f-u)), .52f);
                    float wave = Mathf.Sin(phase) + .45f * Mathf.Sin(phase*1.83f + .7f);
                    pos += side * (.085f * cap * wave);
                    halfWidth = (.19f + .14f*u + .042f*wave) * cap;
                }
                int v = i*2;
                vertices[v] = pos - side*halfWidth;
                vertices[v+1] = pos + side*halfWidth;
                float flow = Rainbow ? .5f : (t*length*.39f - age*.12f);
                uv[v] = new Vector2(0f, flow);
                uv[v+1] = new Vector2(1f, flow);
            }
            ribbon.vertices = vertices;
            ribbon.uv = uv;
            ribbon.RecalculateBounds();
        }

        private void DrawSpray(float tail, float front)
        {
            Vector3 delta = end - start;
            Vector3 side = new Vector3(delta.z, 0f, -delta.x).normalized;
            for (int i = 0; i < 8; i++)
            {
                float phase = Mathf.Repeat(age*.065f + i*.382f + (thingIDNumber % 31)*.031f, 1f);
                float t = Mathf.Lerp(front, tail, .12f + .86f*phase);
                float lift = Mathf.Sin(phase * Mathf.PI);
                Vector3 drop = Point(t) + side * ((i%2 == 0 ? 1f : -1f)*(.15f+lift*(.13f+.07f*(i%3))));
                drop.y = def.Altitude + .005f;
                if (!FungalSpores.Open(drop.ToIntVec3(), Map)) continue;
                float radius = (.035f + .023f*(i%3)) * lift;
                EyeDrawing.Disc(drop, radius, radius, i%3 == 0 ? DungeonStreamMaterials.Foam : DungeonStreamMaterials.Spray);
            }
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            if (ribbon != null) Object.Destroy(ribbon);
            ribbon = null;
            lastDrawAge = -1;
            base.DeSpawn(mode);
        }
    }

    [StaticConstructorOnStartup]
    internal static class DungeonStreamMaterials
    {
        internal static readonly int[] Triangles = MakeTriangles();
        internal static readonly Material Rainbow = MakeSurface(true);
        internal static readonly Material Water = MakeSurface(false);
        internal static readonly Material Foam = MaterialPool.MatFrom(BaseContent.WhiteTex,
            ShaderDatabase.TransparentPostLight, new Color(.83f, .99f, 1f, .9f));
        internal static readonly Material Spray = MaterialPool.MatFrom(BaseContent.WhiteTex,
            ShaderDatabase.TransparentPostLight, new Color(.35f, .82f, 1f, .78f));

        private static int[] MakeTriangles()
        {
            const int count = DungeonWeaponStream.Slices;
            var indices = new int[count*6];
            for (int i = 0; i < count; i++)
            {
                int v = 2*i, k = 6*i;
                indices[k] = v; indices[k+1] = v+2; indices[k+2] = v+1;
                indices[k+3] = v+1; indices[k+4] = v+2; indices[k+5] = v+3;
            }
            return indices;
        }

        private static Material MakeSurface(bool rainbow)
        {
            const int width = 96;
            int rows = rainbow ? 1 : 96;
            var texture = new Texture2D(width, rows, TextureFormat.RGBA32, false)
            {
                name = rainbow ? "Dungeon spectral ribbon" : "Dungeon moving water",
                wrapModeU = TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[width*rows];
            for (int y = 0; y < rows; y++)
            {
                float phase = y * (2f*Mathf.PI/rows);
                for (int x = 0; x < width; x++)
                {
                    float u = x/(float)(width-1);
                    Color c;
                    if (rainbow)
                    {
                        c = Color.HSVToRGB(.83f*u, .76f, 1f);
                        c.a = .82f;
                    }
                    else
                    {
                        float wave = .40f + .19f*Mathf.Sin(phase) + .055f*Mathf.Cos(2f*phase);
                        float foam = Mathf.Clamp01(1f - Mathf.Abs(u-wave)/.115f);
                        float glint = Mathf.Clamp01(1f - Mathf.Abs(u-.76f-.10f*Mathf.Cos(phase))/.065f);
                        c = Color.Lerp(new Color(.05f,.38f,.83f,.70f), new Color(.16f,.80f,.99f,.91f),
                            .5f+.48f*Mathf.Sin(phase-4.8f*u));
                        c = Color.Lerp(c, new Color(.83f,.99f,1f,.96f), Mathf.Max(foam*.94f, glint*.72f));
                    }
                    c.a *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f-u)*8f));
                    pixels[y*width+x] = c;
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return MaterialPool.MatFrom(texture, ShaderDatabase.TransparentPostLight, Color.white);
        }
    }
}
