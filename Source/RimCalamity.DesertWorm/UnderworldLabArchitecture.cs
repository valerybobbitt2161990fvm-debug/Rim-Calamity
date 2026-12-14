using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Building_UnderworldLabBulkhead : Building
    {
        public override void Print(SectionLayer layer)
        {
            base.Print(layer);
            Vector3 p = DrawPos; p.y += 0.012f;
            LabPanelDrawing.Rect(layer,p,0,-0.32f,0.68f,0.09f,LabPanelDrawing.Dark);
            LabPanelDrawing.Rect(layer,p,0,-0.32f,0.28f,0.028f,new Color(0.88f,0.24f,0.16f),height:0.002f);
            LabPanelDrawing.Rect(layer,p,-0.32f,0.28f,0.06f,0.06f,new Color(0.50f,0.39f,0.34f));
            LabPanelDrawing.Rect(layer,p,0.32f,0.28f,0.06f,0.06f,new Color(0.50f,0.39f,0.34f));
        }
    }

    public sealed class Building_UnderworldLabLight : Building
    {
        public override void Print(SectionLayer layer)
        {
            Vector3 p = DrawPos; p.y += 0.012f;
            float angle = Rotation.AsAngle;
            LabPanelDrawing.Rect(layer,p,0,0,0.7f,0.29f,LabPanelDrawing.Dark,angle);
            LabPanelDrawing.Rect(layer,p,0,0,0.55f,0.13f,new Color(0.89f,0.18f,0.13f),angle,0.002f);
            LabPanelDrawing.Rect(layer,p,0,0,0.4f,0.045f,new Color(1f,0.64f,0.43f),angle,0.004f);
        }
    }
}
