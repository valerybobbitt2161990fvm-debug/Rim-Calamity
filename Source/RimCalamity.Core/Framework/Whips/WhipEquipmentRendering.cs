using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimCalamity.Framework.Whips
{
    [StaticConstructorOnStartup]
    internal static class WhipEquipmentRendering
    {
        static readonly Vector3[] Rest = new Vector3[17];
        static WhipEquipmentRendering()
        {
            new Harmony("cross.rimcalamity.framework.whips").Patch(
                AccessTools.Method(typeof(PawnRenderUtility), nameof(PawnRenderUtility.DrawEquipmentAiming)),
                prefix: new HarmonyMethod(typeof(WhipEquipmentRendering), nameof(DrawHeldWhip)));
        }
        static bool DrawHeldWhip(Thing eq, Vector3 drawLoc, float aimAngle)
        {
            var settings = eq?.def.GetModExtension<WhipSettings>();
            if (settings == null || eq.ParentHolder is not Pawn_EquipmentTracker tracker) return true;
            // The swing renders its own attached handle and rope; never draw the item sprite over it.
            if (WhipSwing.ActiveFor(tracker.pawn) != null) return false;
            if (settings.heldGraphic != null)
            {
                bool west = aimAngle > 200f && aimAngle < 340f;
                float angle = aimAngle-90f + (west ? -180f-eq.def.equippedAngleOffset : eq.def.equippedAngleOffset);
                var graphic = settings.heldGraphic.Graphic;
                Graphics.DrawMesh(west ? MeshPool.plane10Flip : MeshPool.plane10,
                    Matrix4x4.TRS(drawLoc,Quaternion.AngleAxis(angle,Vector3.up),new Vector3(graphic.drawSize.x,1f,graphic.drawSize.y)),graphic.MatSingleFor(eq),0);
                return false;
            }
            Vector3 direction = Vector3.forward.RotatedBy(aimAngle);
            Vector3 hand = WhipMotion.Build(tracker.pawn.DrawPos,direction,1.65f,0f,settings,Rest);
            WhipDrawing.Draw(Rest,hand,drawLoc.y,settings);
            return false;
        }
    }
}
