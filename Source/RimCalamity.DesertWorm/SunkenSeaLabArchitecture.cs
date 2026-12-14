using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Small structural details are baked into the section mesh, not updated every frame.
    // The actual machines use the dedicated illustrated sprites.
    internal static class LabPanelDrawing
    {
        internal static readonly Color Dark = new(0.055f,0.09f,0.11f);
        internal static readonly Color Steel = new(0.23f,0.36f,0.38f);
        internal static readonly Color Light = new(0.37f,0.55f,0.56f);
        internal static readonly Color Cyan = new(0.28f,0.84f,0.88f);
        internal static readonly Color Yellow = new(0.69f,0.63f,0.24f);
        internal static void Rect(SectionLayer layer, Vector3 origin, float x, float z, float w, float h,
            Color color, float angle = 0f, float height = 0f)
        {
            Vector3 offset = Quaternion.AngleAxis(angle, Vector3.up) * new Vector3(x, 0f, z);
            origin += offset; origin.y += height;
            Printer_Plane.PrintPlane(layer, origin, new Vector2(w,h), SolidColorMaterials.SimpleSolidColorMaterial(color), angle);
        }
    }

    public sealed class Building_LabBulkhead : Building
    {
        public override void Print(SectionLayer layer)
        {
            base.Print(layer);
            Vector3 p=DrawPos; p.y+=0.012f;
            // Armored panel edge and recessed status indicator.
            LabPanelDrawing.Rect(layer,p,0,-0.32f,0.68f,0.09f,LabPanelDrawing.Dark);
            LabPanelDrawing.Rect(layer,p,0,-0.32f,0.28f,0.028f,LabPanelDrawing.Cyan,height:0.002f);
            LabPanelDrawing.Rect(layer,p,-0.32f,0.28f,0.06f,0.06f,LabPanelDrawing.Light);
            LabPanelDrawing.Rect(layer,p,0.32f,0.28f,0.06f,0.06f,LabPanelDrawing.Light);
        }
    }

    public sealed class Building_LabPanel : Building
    {
        public override void Print(SectionLayer layer)
        {
            Vector3 p=DrawPos; p.y+=0.012f;
            float angle=Rotation.AsAngle;
            void R(float x,float z,float w,float h,Color c,float lift=0f) => LabPanelDrawing.Rect(layer,p,x,z,w,h,c,angle,lift);
            if(def.defName=="RC_LabGlass")
            {
                R(0,0,0.99f,0.99f,LabPanelDrawing.Dark);
                R(0,0,0.79f,0.79f,new Color(0.17f,0.43f,0.52f),0.002f);
                R(-0.34f,0,0.045f,0.75f,LabPanelDrawing.Cyan,0.004f);
                R(0,0.34f,0.75f,0.045f,LabPanelDrawing.Light,0.004f);
                R(0,0,0.045f,0.64f,new Color(0.34f,0.62f,0.68f),0.004f);
            }
            else if(def.defName=="RC_LabPipe")
            {
                R(0,0,0.38f,1.03f,LabPanelDrawing.Dark);
                R(0,0,0.25f,1.02f,LabPanelDrawing.Steel,0.002f);
                R(-0.07f,0,0.045f,1.02f,LabPanelDrawing.Light,0.004f);
                R(0,-0.34f,0.36f,0.09f,LabPanelDrawing.Dark,0.006f);
                R(0,0.34f,0.36f,0.09f,LabPanelDrawing.Dark,0.006f);
            }
            else if(def.defName is "RC_LabLight" or "RC_JungleLabLight")
            {
                bool green = def.defName == "RC_JungleLabLight";
                Color lamp = green ? new Color(0.37f, 0.84f, 0.20f) : LabPanelDrawing.Cyan;
                Color highlight = green ? new Color(0.79f, 0.98f, 0.58f) : new Color(0.7f,0.95f,0.96f);
                R(0,0,0.7f,0.29f,LabPanelDrawing.Dark);
                R(0,0,0.55f,0.13f,lamp,0.002f);
                R(0,0,0.4f,0.045f,highlight,0.004f);
            }
            else if(def.defName=="RC_LabWarning")
            {
                R(0,0,0.98f,0.6f,LabPanelDrawing.Dark);
                for(int i=0;i<3;i++) LabPanelDrawing.Rect(layer,p,-0.28f+i*0.28f,0,0.12f,0.48f,LabPanelDrawing.Yellow,angle+25f,0.003f);
            }
            else
            {
                R(0,0,0.82f,0.82f,LabPanelDrawing.Dark);
                R(0,0,0.69f,0.69f,LabPanelDrawing.Steel,0.002f);
                for(int i=0;i<5;i++) R(0,-0.24f+i*0.12f,0.59f,0.055f,LabPanelDrawing.Dark,0.004f);
            }
        }
    }
}
