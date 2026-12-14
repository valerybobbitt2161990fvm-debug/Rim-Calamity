using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimCalamity.Framework.Whips
{
    [StaticConstructorOnStartup]
    public static class WhipDrawing
    {
        private static readonly Material Material = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, Color.white);
        private static readonly MaterialPropertyBlock Properties = new();
        private static readonly Mesh Thorn = new()
        {
            name = "Snapthorn barb",
            vertices = new[] { new Vector3(-.1f, 0f, -.14f), new Vector3(-.40f, 0f, -.24f), new Vector3(.08f, 0f, .18f) },
            triangles = new[] { 0, 1, 2 }
        };
        private static readonly Mesh Bone = new() { name="Whip bone segment", vertices=new[]{
            new Vector3(-.5f,0,-.5f),new Vector3(.5f,0,-.5f),new Vector3(.28f,0,-.15f),new Vector3(.28f,0,.15f),
            new Vector3(.5f,0,.5f),new Vector3(-.5f,0,.5f),new Vector3(-.28f,0,.15f),new Vector3(-.28f,0,-.15f)},
            triangles=new[]{0,1,2,0,2,7,7,2,3,7,3,6,6,3,4,6,4,5} };
        private static readonly Dictionary<WhipSettings, Material> HandleMaterials = new();
        private static readonly Dictionary<WhipSettings, Mesh> HandleMeshes = new();
        private static Material HandleMaterial(WhipSettings s)
        {
            if (!HandleMaterials.TryGetValue(s,out var material))
                HandleMaterials[s] = material = MaterialPool.MatFrom(s.handleTexPath,ShaderDatabase.Transparent);
            return material;
        }
        private static Mesh HandleMesh(WhipSettings s)
        {
            if (HandleMeshes.TryGetValue(s,out var mesh)) return mesh;
            var lo=s.handleUvMin;var hi=s.handleUvMax;
            mesh=new Mesh { name="RC whip textured handle",
                vertices=new[]{new Vector3(-.5f,0,-.5f),new Vector3(-.5f,0,.5f),new Vector3(.5f,0,.5f),new Vector3(.5f,0,-.5f)},
                uv=new[]{new Vector2(lo.x,lo.y),new Vector2(lo.x,hi.y),new Vector2(hi.x,hi.y),new Vector2(hi.x,lo.y)},
                triangles=new[]{0,1,2,0,2,3} };
            mesh.RecalculateNormals();HandleMeshes[s]=mesh;return mesh;
        }

        public static void Draw(Vector3[] points, Vector3 hand, float altitude, WhipSettings settings)
        {
            Vector3 handle = points[0] - hand;
            if (handle.sqrMagnitude > .0001f)
            {
                Vector3 center = (points[0]+hand)*.5f + Vector3.up*altitude;
                Quaternion facing = Quaternion.LookRotation(handle);
                if (!string.IsNullOrEmpty(settings.handleTexPath))
                    Graphics.DrawMesh(HandleMesh(settings),Matrix4x4.TRS(center,facing,new Vector3(settings.handleWidth,1f,handle.magnitude)),HandleMaterial(settings),0);
                else
                {
                    DrawMesh(MeshPool.plane10,center,facing,.16f,handle.magnitude+.06f,settings.outlineColor);
                    DrawMesh(MeshPool.plane10,center+Vector3.up*.002f,facing,.105f,handle.magnitude,new Color(.44f,.29f,.14f));
                }
            }
            float cordDistance=0f,nextThorn=.32f;int thornIndex=0;
            for (int i = 1; i < points.Length; ++i)
            {
                Vector3 a = points[i - 1], b = points[i];
                Vector3 delta = b - a;
                if (delta.sqrMagnitude < .0001f) continue;
                float taper = Mathf.Lerp(1f, .35f, i / (float)points.Length);
                Vector3 center = (a + b) * .5f + Vector3.up * altitude;
                Quaternion facing = Quaternion.LookRotation(delta);
                DrawMesh(MeshPool.plane10, center, facing, (settings.cordWidth + .035f) * taper, delta.magnitude + .02f, settings.outlineColor);
                DrawMesh(MeshPool.plane10, center + Vector3.up * .002f, facing, settings.cordWidth * taper, delta.magnitude + .02f, settings.cordColor);
                DrawMesh(MeshPool.plane10, center + Vector3.up*.003f, facing, settings.cordWidth*.28f*taper, delta.magnitude+.012f, settings.accentColor);
                cordDistance+=delta.magnitude;
                if (settings.segmentStyle > 0)
                {
                    if (cordDistance >= nextThorn)
                    {
                        nextThorn=cordDistance+settings.segmentSpacing;
                        var mesh=settings.segmentStyle==1 ? Bone : MeshPool.plane10;
                        DrawMesh(mesh,center+Vector3.up*.004f,facing,.22f*taper,.25f,settings.outlineColor);
                        DrawMesh(mesh,center+Vector3.up*.006f,facing,.16f*taper,.19f,settings.segmentStyle==1 ? settings.accentColor : new Color(.63f,.27f,.12f));
                    }
                    continue;
                }
                if (settings.thornEvery <= 0 || cordDistance < nextThorn) continue;
                nextThorn=cordDistance+.55f*(settings.thornEvery/4f);thornIndex++;
                taper *= .48f;
                bool left = thornIndex % 2 == 0;
                DrawMesh(Thorn, center + Vector3.up * .004f, facing, (left ? 1 : -1) * taper, taper, settings.outlineColor);
                DrawMesh(Thorn, center + Vector3.up * .006f, facing, (left ? .65f : -.65f) * taper, taper * .65f, settings.accentColor);
            }
        }

        public static void DrawMotion(Vector3[] before, Vector3[] now, float altitude, WhipSettings settings, float strength)
        {
            Color color=settings.accentColor;color.a=settings.trailOpacity*strength;
            // A faint previous tip arc, not parallel motion spokes resembling a fan.
            for(int i=now.Length*2/3;i<now.Length;i++)
            {
                if((now[i]-before[i]).sqrMagnitude<.01f)continue;
                Vector3 d=before[i]-before[i-1];if(d.sqrMagnitude<.0001f)continue;
                DrawMesh(MeshPool.plane10,(before[i]+before[i-1])*.5f+Vector3.up*altitude,
                    Quaternion.LookRotation(d),settings.cordWidth*.42f,d.magnitude+.015f,color);
            }
        }

        public static void DrawImpact(Vector3 point,float altitude,float progress,WhipSettings settings)
        {
            Color color=Color.Lerp(settings.accentColor,Color.white,.8f);color.a=1f-progress;
            float size=Mathf.Lerp(.10f,.28f,progress);
            for(int i=0;i<4;i++)
            {
                Vector3 ray=Vector3.forward.RotatedBy(25f+i*90f);
                DrawMesh(MeshPool.plane10,point+ray*size*.55f+Vector3.up*altitude,Quaternion.LookRotation(ray),.035f,size,color);
            }
        }

        private static void DrawMesh(Mesh mesh, Vector3 position, Quaternion rotation, float width, float length, Color color)
        {
            Properties.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(position, rotation, new Vector3(width, 1f, length)), Material, 0, null, 0, Properties);
        }
    }
}
