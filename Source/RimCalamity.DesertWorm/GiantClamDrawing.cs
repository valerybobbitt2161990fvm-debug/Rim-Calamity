using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public abstract partial class ClamPawn
    {
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            int now = Now;
            int age = now - combat.ActionStarted;
            Vector3 ground = Position.ToVector3Shifted();
            Vector3 drawn = ground;
            float height = 0;
            if (combat.Action == ClamAction.Slam)
            {
                ground = age < ClamCombatState.SlamRiseTicks ? actionOrigin : actionTarget.ToVector3Shifted();
                drawn = ground;
                height = ClamCombatState.SlamHeight(age);
                DrawLandingWarning();
            }
            else if (combat.Action == ClamAction.Hop)
            {
                float t = Mathf.Clamp01(age / (float)ClamCombatState.HopTicks);
                ground = Vector3.Lerp(actionOrigin, actionTarget.ToVector3Shifted(), t);
                drawn = ground;
                height = ClamCombatState.HopHeight(age);
            }
            drawn.z += height;
            drawn.y = AltitudeLayer.Pawn.AltitudeFor() + .035f;
            ground.y = AltitudeLayer.Shadows.AltitudeFor() + .01f;
            float size = IsGiant ? ClamCombatState.GiantDrawSize : 1.18f;
            float breath = 1f + Mathf.Sin((now + thingIDNumber * 7) * .038f) * .017f;
            float squash = combat.Action == ClamAction.Recover ? Mathf.Sin(Mathf.Clamp01(age / 18f) * Mathf.PI) * .16f : 0;
            if (now - lastHitTick < 10) drawn.x += Mathf.Sin((now - lastHitTick) * 2.4f) * .045f;
            ClamDrawing.Draw(ground, ClamDrawing.Shadow, size * .72f, size * .38f, 0);
            bool open = IsAngry && combat.Action != ClamAction.CallClams && combat.Action != ClamAction.Slam;
            // A brief shell movement between attacks, plus a settling squash, makes the two frames read as animation.
            if (combat.Action == ClamAction.Idle && IsAngry && (now + thingIDNumber * 13) % 180 < 16) open = false;
            ClamDrawing.Draw(drawn, open ? ClamDrawing.Open : ClamDrawing.Closed,
                size * breath * (1 + squash), size * breath * (1 - squash), 0);
        }

        private void DrawLandingWarning()
        {
            if (!actionTarget.IsValid || !actionTarget.InBounds(Map)) return;
            if (warningCells == null)
            {
                warningCells = new List<IntVec3>();
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(actionTarget, ClamCombatState.SlamRadius, true))
                    if (cell.InBounds(Map)) warningCells.Add(cell);
            }
            Vector3 center = actionTarget.ToVector3Shifted();
            center.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            float pulse = .96f + .04f * Mathf.Sin((Now - combat.ActionStarted) * .2f);
            ClamDrawing.DrawDisc(center, ClamCombatState.SlamRadius * pulse, ClamDrawing.Warning);
            GenDraw.DrawFieldEdges(warningCells, new Color(.85f, .66f, .27f, 1));
        }
    }

    [StaticConstructorOnStartup]
    internal static class ClamDrawing
    {
        internal static readonly Material Closed = MaterialPool.MatFrom("Things/SunkenSea/Fauna/ClamClosed", ShaderDatabase.Cutout);
        internal static readonly Material Open = MaterialPool.MatFrom("Things/SunkenSea/Fauna/ClamOpen", ShaderDatabase.Cutout);
        internal static readonly Material Shadow = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.04f, .12f, .16f, .24f));
        internal static readonly Material Warning = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.75f, .56f, .21f, .22f));
        private static readonly Mesh disc = MakeDisc();

        internal static void Draw(Vector3 point, Material material, float width, float height, float angle)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(point, Quaternion.Euler(0, angle, 0), new Vector3(width, 1, height));
            Graphics.DrawMesh(MeshPool.plane10, matrix, material, 0, null, 0);
        }

        internal static void DrawDisc(Vector3 point, float radius, Material material)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(point, Quaternion.identity, new Vector3(radius, 1, radius));
            Graphics.DrawMesh(disc, matrix, material, 0, null, 0);
        }

        private static Mesh MakeDisc()
        {
            const int count = 48;
            var vertices = new Vector3[count + 1];
            var triangles = new int[count * 3];
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI * 2 / count;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = (i + 1) % count + 1;
                triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = "SunkenSeaClamWarning", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
