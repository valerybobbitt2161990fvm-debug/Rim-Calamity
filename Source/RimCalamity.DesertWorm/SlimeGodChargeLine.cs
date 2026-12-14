using UnityEngine;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class SlimeGodChargeLine
    {
        private const float RibbonWidth = .56f;
        private static readonly Color Crimson = new(1f, .16f, .26f);
        private static readonly Color Ebonian = new(.67f, .30f, 1f);
        private static readonly MaterialPropertyBlock properties = new();
        private static readonly Mesh ribbon = MakeRibbon();
        private static readonly Material material = LoadMaterial();

        private static Material LoadMaterial()
        {
            Shader shader = DefDatabase<ShaderDef>.GetNamedSilentFail("RC_SlimeGodChargeLine")?.Shader;
            if (shader != null) return new Material(shader) { name = "RC_SlimeGodChargeLine" };
            Log.Warning("[RimCalamity] Slime God charge shader unavailable. Drawing simple growing lines.");
            return null;
        }

        internal static void DrawPair(Vector3 from, Vector3 to, float radius, bool red, float progress)
        {
            Vector3 path = to - from;
            float length = path.magnitude;
            if (progress <= 0f || length < .01f) return;
            from.y = AltitudeLayer.MetaOverlays.AltitudeFor() + .02f;
            Vector3 right = new Vector3(path.z, 0f, -path.x) / length;
            Quaternion heading = Quaternion.Euler(0f, Mathf.Atan2(path.x, path.z) * Mathf.Rad2Deg, 0f);
            Vector3 side = right * radius;
            DrawEdge(from + side, path, heading, length, red, progress);
            DrawEdge(from - side, path, heading, length, red, progress);
        }

        private static void DrawEdge(Vector3 start, Vector3 path, Quaternion heading, float length, bool red, float progress)
        {
            if (material == null)
            {
                Vector3 head = start + path * Mathf.SmoothStep(0f, 1f, progress / .65f);
                SlimeDrawing.DrawStrip(start, head, .18f, red ? SlimeGodInk.RedWarning : SlimeGodInk.PurpleWarning);
                return;
            }
            properties.SetColor(ShaderPropertyIDs.Color, red ? Crimson : Ebonian);
            properties.SetVector("_ChargeFx", new Vector4(progress, length, 0f, 0f));
            var matrix = Matrix4x4.TRS(start, heading, new Vector3(RibbonWidth, 1f, length));
            Graphics.DrawMesh(ribbon, matrix, material, 0, null, 0, properties);
        }

        private static Mesh MakeRibbon()
        {
            // U increases from the casting guardian, even when the second guardian faces the opposite way.
            var mesh = new Mesh
            {
                name = "Slime God charge line",
                vertices = new[] { new Vector3(-.5f, 0f, 0f), new Vector3(.5f, 0f, 0f),
                                   new Vector3(-.5f, 0f, 1f), new Vector3(.5f, 0f, 1f) },
                uv = new[] { Vector2.zero, new Vector2(0f, 1f), new Vector2(1f, 0f), Vector2.one },
                triangles = new[] { 0, 2, 1, 1, 2, 3 }
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
