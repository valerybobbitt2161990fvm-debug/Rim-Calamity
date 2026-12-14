using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class KingSlime
    {
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            int age = Now - actionStarted;
            Vector3 ground = Airborne ? visualGround : Position.ToVector3Shifted();
            ground.y = AltitudeLayer.Shadows.AltitudeFor() + .01f;
            float size = CurrentBodySize;
            SlimeDrawing.Draw(ground, SlimeDrawing.Shadow, size * .75f, size * .34f);
            if (action == KingSlimeAction.Windup || Airborne) DrawLandingWarning();
            Vector3 drawn = ground;
            drawn.y = AltitudeLayer.Pawn.AltitudeFor() + .04f;
            if (Airborne) drawn.z += KingSlimeRules.LeapHeight(age);
            float squash = action == KingSlimeAction.Windup ? .16f * Mathf.Clamp01(age / 45f) :
                action == KingSlimeAction.Recover ? .22f * Mathf.Sin(Mathf.Clamp01(age / 20f) * Mathf.PI) : 0;
            float stretch = Airborne ? .12f * Mathf.Sin(Mathf.Clamp01(age / 66f) * Mathf.PI) : 0;
            float breath = 1 + Mathf.Sin(Now * .05f) * .018f;
            float width = size * breath * (1 + squash - stretch * .5f);
            float height = size * breath * (1 - squash + stretch);
            SlimeDrawing.Draw(drawn, SlimeDrawing.Body, width, height);
            Vector3 crown = drawn;
            crown.y += .015f;
            // Transparent canvas top is not the jelly's surface. The body art occupies ~62% height.
            // Anchor the lower band slightly inside the jelly's top; the crown has its own padding.
            crown.z += height * .39f;
            float crownSize = size * .37f;
            SlimeDrawing.Draw(crown, SlimeDrawing.Crown, crownSize, crownSize);
        }

        private void DrawLandingWarning()
        {
            if (!jumpTarget.IsValid || !jumpTarget.InBounds(Map)) return;
            if (warningCells == null)
            {
                warningCells = new List<IntVec3>();
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(jumpTarget, warnedRadius, true))
                    if (cell.InBounds(Map)) warningCells.Add(cell);
            }
            Vector3 center = jumpTarget.ToVector3Shifted();
            center.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            SlimeDrawing.DrawDisc(center, warnedRadius, SlimeDrawing.Warning);
            GenDraw.DrawFieldEdges(warningCells, new Color(.3f, .85f, 1f, 1f));
        }
    }

    public sealed partial class SlimeJewel
    {
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Vector3 ground = floatPosition;
            ground.y = AltitudeLayer.Shadows.AltitudeFor() + .015f;
            SlimeDrawing.Draw(ground, SlimeDrawing.Shadow, .85f, .38f);
            Vector3 drawn = ground;
            drawn.z += .55f + Mathf.Sin((Now + thingIDNumber * 7) * .06f) * .12f;
            drawn.y = AltitudeLayer.Pawn.AltitudeFor() + .065f;
            float pulse = action == SlimeJewelAction.Charge ? 1 + .10f * Mathf.Sin((Now - actionStarted) * .45f) : 1;
            SlimeDrawing.Draw(drawn, SlimeDrawing.Jewel, 1.3f * pulse, 1.3f * pulse);
            if (action == SlimeJewelAction.Charge)
            {
                Vector3 start = ramOrigin, end = ramEnd;
                start.y = end.y = AltitudeLayer.MetaOverlays.AltitudeFor() + .01f;
                SlimeDrawing.DrawStrip(start, end, 1.7f, SlimeDrawing.RamWarning);
                SlimeDrawing.DrawStrip(start, end, .09f, SlimeDrawing.RamLine);
            }
            if (action == SlimeJewelAction.Ram)
            {
                Vector3 direction = (ramEnd - ramOrigin).normalized;
                for (int i = 1; i <= 3; i++)
                {
                    Vector3 trail = drawn - direction * i * .42f;
                    trail.y -= .004f * i;
                    SlimeDrawing.Draw(trail, SlimeDrawing.JewelTrail, 1.1f - i * .15f, 1.1f - i * .15f);
                }
            }
        }
    }

    [StaticConstructorOnStartup]
    internal static class SlimeDrawing
    {
        internal static readonly Material Body = MaterialPool.MatFrom("RimCalamity/Slimes/BlueSlime", ShaderDatabase.Cutout);
        internal static readonly Material Crown = MaterialPool.MatFrom("RimCalamity/Slimes/KingCrown", ShaderDatabase.Cutout);
        internal static readonly Material Jewel = MaterialPool.MatFrom("RimCalamity/Slimes/SlimeJewel", ShaderDatabase.Cutout);
        internal static readonly Material JewelTrail = MaterialPool.MatFrom("RimCalamity/Slimes/SlimeJewel", ShaderDatabase.Transparent, new Color(.6f, .75f, 1f, .28f));
        internal static readonly Material Shadow = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.03f, .08f, .16f, .25f));
        internal static readonly Material Warning = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.15f, .7f, 1f, .24f));
        internal static readonly Material RamWarning = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .24f, .45f, .22f));
        internal static readonly Material RamLine = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .7f, .8f, .8f));
        private static readonly Mesh disc = MakeDisc();

        internal static void Draw(Vector3 center, Material material, float width, float height, float angle = 0)
        {
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(center, Quaternion.Euler(0, angle, 0),
                new Vector3(width, 1, height)), material, 0, null, 0);
        }

        internal static void DrawStrip(Vector3 start, Vector3 end, float width, Material mat)
        {
            Vector3 delta = end - start;
            Draw((start + end) * .5f, mat, width, delta.magnitude, Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg);
        }

        internal static void DrawDisc(Vector3 center, float radius, Material mat) =>
            Graphics.DrawMesh(disc, Matrix4x4.TRS(center, Quaternion.identity, new Vector3(radius, 1, radius)), mat, 0, null, 0);

        private static Mesh MakeDisc()
        {
            const int count = 48;
            var vertices = new Vector3[count + 1];
            var triangles = new int[count * 3];
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI * 2 / count;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                triangles[i * 3] = 0; triangles[i * 3 + 1] = (i + 1) % count + 1; triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = "KingSlimeLandingWarning", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
    }
}
