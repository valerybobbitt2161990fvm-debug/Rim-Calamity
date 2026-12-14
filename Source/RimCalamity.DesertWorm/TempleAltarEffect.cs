using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_TempleAltarEffect : CompProperties
    {
        public Vector2 emblemSize = new(1.6f, 1.6f);
        public Vector3 drawOffset = new(.08f, .018f, 1.25f);
        public float bobHeight = .06f;

        public CompProperties_TempleAltarEffect() => compClass = typeof(CompTempleAltarEffect);
    }

    // Uses the same native ShaderDef/GLSL path as Astramilira, on one local quad.
    public sealed class CompTempleAltarEffect : ThingComp
    {
        private static Material emblemMaterial;
        private static bool materialTried;
        private static readonly MaterialPropertyBlock EmblemProperties = new();
        private CompProperties_TempleAltarEffect Props => (CompProperties_TempleAltarEffect)props;

        private static Material EmblemMaterial
        {
            get
            {
                if (materialTried) return emblemMaterial;
                materialTried = true;
                Shader shader = DefDatabase<ShaderDef>.GetNamedSilentFail("RC_TempleAltarGlow")?.Shader;
                if (shader == null)
                {
                    Log.Warning("[RimCalamity] Temple altar glow shader unavailable; altar visual effect skipped.");
                    return null;
                }
                emblemMaterial = new Material(shader) { name = "RC_TempleAltarGlow", color = Color.white };
                return emblemMaterial;
            }
        }

        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!parent.Spawned || parent.Position.Fogged(parent.Map)) return;
            Material material = EmblemMaterial;
            if (material == null) return;

            int tick = Find.TickManager.TicksGame + parent.thingIDNumber % 300;
            float seconds = tick / 60f;
            // Positive angle means clockwise in the shader's screen-oriented UVs.
            float clockwiseAngle = (tick % 300) * (Mathf.PI * 2f / 300f);
            EmblemProperties.SetColor(ShaderPropertyIDs.Color, Color.white);
            EmblemProperties.SetVector("_AltarFx", new Vector4(seconds, clockwiseAngle, 1f, 0f));

            CompProperties_TempleAltarEffect settings = Props;
            Vector3 position = drawLoc + settings.drawOffset;
            position.z += Mathf.Sin((tick % 210) * (Mathf.PI * 2f / 210f)) * settings.bobHeight;
            // Fixed facing and fixed dimensions: all rotation happens in the shader plane.
            Matrix4x4 matrix = Matrix4x4.TRS(position, Quaternion.identity,
                new Vector3(settings.emblemSize.x, 1f, settings.emblemSize.y));
            Graphics.DrawMesh(MeshPool.plane10, matrix, material, 0, null, 0, EmblemProperties);
        }
    }
}
