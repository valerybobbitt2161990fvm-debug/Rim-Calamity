using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // These sprites contain a fixed top/front perspective, not a flat floor plan.
    // Separate the picture's orientation from the Thing's saved occupied rectangle.
    // A Graphic subclass also fixes already-saved plain Building instances, without
    // respawning furniture, touching inventories, or changing their collision grids.
    public sealed class Graphic_LabUpright : Graphic_Single
    {
        public override bool ShouldDrawRotated => false;

        internal static Vector2 FittedDrawSize(Vector2 source, IntVec2 footprint, Rot4 rotation)
        {
            if (!rotation.IsHorizontal || footprint.x == footprint.z) return source;
            // Legacy vertical 2x1 server: show the same upright artwork at its original
            // aspect ratio, entirely inside its narrow 1x2 footprint. Never stretch it
            // or silently widen the physical object into the neighboring aisle.
            float scale = Math.Min(1f, Math.Min(footprint.z / source.x, footprint.x / source.y));
            return source * scale;
        }

        public override void Print(SectionLayer layer, Thing thing, float extraRotation)
        {
            Vector2 size = FittedDrawSize(drawSize, thing.def.size, thing.Rotation);
            Vector3 center = thing.TrueCenter() + DrawOffset(Rot4.North);
            // Native Graphic.Print swaps width/height for E/W even when drawRotated is
            // false. Print a fixed North plane instead, retaining the native true center.
            Printer_Plane.PrintPlane(layer, center, size, MatAt(Rot4.North, thing), 0f);
            ShadowGraphic?.Print(layer, thing, 0f);
        }

        public override void DrawWorker(Vector3 loc, Rot4 rot, ThingDef thingDef, Thing thing = null, float extraRotation = 0f)
        {
            Vector2 size = thingDef == null ? drawSize : FittedDrawSize(drawSize, thingDef.size, rot);
            Matrix4x4 matrix = Matrix4x4.TRS(loc + DrawOffset(Rot4.North), Quaternion.identity,
                new Vector3(size.x, 1f, size.y));
            Graphics.DrawMesh(MeshPool.plane10, matrix, MatAt(Rot4.North, thing), 0, null, 0);
        }

        public override Graphic GetColoredVersion(Shader newShader, Color newColor, Color newColorTwo) =>
            GraphicDatabase.Get<Graphic_LabUpright>(path, newShader, drawSize, newColor, newColorTwo, data);
    }
}
