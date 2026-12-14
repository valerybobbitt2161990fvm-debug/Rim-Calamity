using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Native 1.7 GLSL, one quad for the field and one masked glow pass per charged robot.
    [StaticConstructorOnStartup]
    public static class WulfrumChargeEffect
    {
        private static readonly Dictionary<Texture, Material> LightMaterials = new();
        private static readonly MaterialPropertyBlock Properties = new();
        private static readonly Shader Shader = DefDatabase<ShaderDef>.GetNamed("RC_WulfrumChargeEffect").Shader;
        private static readonly Material RangeMaterial = new(Shader) { mainTexture = BaseContent.WhiteTex };

        public static void DrawRange(Vector3 location, float radius, float width, float seconds)
        {
            location.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            Properties.SetVector("_WulfrumFx", new Vector4(seconds, 0f, radius, width));
            Properties.SetColor(ShaderPropertyIDs.Color, Color.white);
            float diameter = 2f * (radius + .3f);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(location, Quaternion.identity,
                new Vector3(diameter, 1f, diameter)), RangeMaterial, 0, null, 0, Properties);
        }

        public static void DrawLights(Texture texture, Vector3 location, Vector3 scale, float angle, bool flipped, float seconds, float strength)
        {
            if (!LightMaterials.TryGetValue(texture, out Material material))
                LightMaterials.Add(texture, material = new Material(Shader) { mainTexture = texture });
            location.y += .035f;
            Properties.SetVector("_WulfrumFx", new Vector4(seconds, 1f, strength, 0f));
            Properties.SetColor(ShaderPropertyIDs.Color, Color.white);
            Graphics.DrawMesh(flipped ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(location, Quaternion.AngleAxis(angle, Vector3.up), scale), material, 0, null, 0, Properties);
        }
    }
}
