using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class EyeOfCthulhu
    {
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            int age = Now - actionStarted;
            Vector3 point = DrawPos;
            Vector3 shadow = flightPosition;
            shadow.y = AltitudeLayer.Shadows.AltitudeFor() + .02f;
            EyeDrawing.Disc(shadow, 2.05f, .72f, EyeDrawing.Shadow);
            point.y += .06f;
            point.z += .35f + Mathf.Sin((Now + thingIDNumber) * .04f) * .10f;
            float angle = EyeRules.SpriteAngle(heading);
            bool secondGraphic = phaseTwo || Transforming && age >= EyeRules.TransformTicks / 2;
            // 两张原画底图朝左且略带仰角（一阶段约 7°、二阶段血口约 24°），扣回偏角使冲刺与拖影正对方向
            angle -= secondGraphic ? 114f : 97f;
            Material body = secondGraphic ? EyeDrawing.PhaseTwo : EyeDrawing.PhaseOne;
            if (Transforming)
                angle += age * Mathf.Lerp(2f, 11f, Mathf.Clamp01(age / (float)EyeRules.TransformTicks));
            float size = 5.5f;
            if (action == EyeAction.Windup) size *= 1f + Mathf.Sin(age * .32f) * .025f;
            if (action == EyeAction.BloodWindup) size *= 1f + .045f * Mathf.Clamp01(age / (float)BloodWindupTicks);
            if (Transforming) size *= 1f + Mathf.Sin(age * .3f) * .035f;
            if (action == EyeAction.Charge)
            {
                for (int i = 3; i >= 1; i--)
                {
                    Vector3 trail = point - heading * i * .55f;
                    trail.y -= i * .003f;
                    EyeDrawing.Draw(trail, secondGraphic ? EyeDrawing.TrailTwo : EyeDrawing.TrailOne, size, size, angle);
                }
            }
            EyeDrawing.Draw(point, body, size, size, angle);
            if (action == EyeAction.Windup) DrawChargeWarning();
            if (action == EyeAction.BloodWindup)
            {
                Vector3 mouth = BloodMuzzle;
                mouth.y = point.y + .015f;
                float pulse = .28f + .18f * Mathf.Clamp01(age / (float)BloodWindupTicks);
                EyeDrawing.Disc(mouth, pulse, pulse, EyeDrawing.BloodFlash);
            }
        }

        private void DrawChargeWarning()
        {
            Vector3 start = chargeOrigin, end = chargeEnd;
            start.y = end.y = AltitudeLayer.MetaOverlays.AltitudeFor() + .015f;
            EyeDrawing.Strip(start, end, CollisionRadius * 2, EyeDrawing.Warning);
            EyeDrawing.Strip(start, end, .12f, EyeDrawing.WarningLine);
            Vector3 sideways = Vector3.Cross((end - start).normalized, Vector3.up) * CollisionRadius;
            EyeDrawing.Strip(start + sideways, end + sideways, .065f, EyeDrawing.WarningLine);
            EyeDrawing.Strip(start - sideways, end - sideways, .065f, EyeDrawing.WarningLine);
            EyeDrawing.Disc(end, CollisionRadius, CollisionRadius, EyeDrawing.Warning);
        }
    }

    public sealed partial class EyeServant
    {
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Vector3 shadow = flightPosition;
            shadow.y = AltitudeLayer.Shadows.AltitudeFor() + .01f;
            EyeDrawing.Disc(shadow, .4f, .2f, EyeDrawing.Shadow);
            Vector3 point = DrawPos;
            point.y += .07f;
            point.z += .25f + Mathf.Sin((Now + thingIDNumber * 13) * .06f) * .08f;
            EyeDrawing.Draw(point, EyeDrawing.Servant, 1.25f, 1.25f, EyeRules.SpriteAngle(heading));
        }
    }

    [StaticConstructorOnStartup]
    internal static class EyeDrawing
    {
        internal static readonly Material PhaseOne = MaterialPool.MatFrom("RimCalamity/EyeOfCthulhu/EyePhase1", ShaderDatabase.Cutout);
        internal static readonly Material PhaseTwo = MaterialPool.MatFrom("RimCalamity/EyeOfCthulhu/EyePhase2", ShaderDatabase.Cutout);
        internal static readonly Material Servant = MaterialPool.MatFrom("RimCalamity/EyeOfCthulhu/Servant", ShaderDatabase.Cutout);
        internal static readonly Material TrailOne = MaterialPool.MatFrom("RimCalamity/EyeOfCthulhu/EyePhase1", ShaderDatabase.Transparent, new Color(1f, .35f, .3f, .14f));
        internal static readonly Material TrailTwo = MaterialPool.MatFrom("RimCalamity/EyeOfCthulhu/EyePhase2", ShaderDatabase.Transparent, new Color(1f, .25f, .2f, .16f));
        internal static readonly Material Shadow = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.05f, .025f, .025f, .22f));
        internal static readonly Material Warning = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .2f, .08f, .19f));
        internal static readonly Material WarningLine = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .66f, .32f, .78f));
        internal static readonly Material BloodFlash = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .08f, .16f, .72f));
        private static readonly Mesh disc = MakeDisc();

        internal static void Draw(Vector3 point, Material material, float width, float height, float angle = 0) =>
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, Quaternion.Euler(0, angle, 0), new Vector3(width, 1, height)), material, 0, null, 0);

        internal static void Strip(Vector3 start, Vector3 end, float width, Material material)
        {
            Vector3 delta = end - start;
            Draw((start + end) * .5f, material, width, delta.magnitude, Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg);
        }

        internal static void Disc(Vector3 center, float radiusX, float radiusZ, Material material) =>
            Graphics.DrawMesh(disc, Matrix4x4.TRS(center, Quaternion.identity, new Vector3(radiusX, 1, radiusZ)), material, 0, null, 0);

        private static Mesh MakeDisc()
        {
            const int count = 40;
            var vertices = new Vector3[count + 1];
            var triangles = new int[count * 3];
            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.PI * 2 / count;
                vertices[i + 1] = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = (i + 1) % count + 1;
                triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = "EyeChargeWarning", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
    }
}
