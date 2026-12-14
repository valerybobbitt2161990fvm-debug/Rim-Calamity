using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class WallOfFleshDrawing
    {
        private static readonly Material Body=MaterialPool.MatFrom("RimCalamity/WallOfFlesh/Body",ShaderDatabase.Cutout);
        private static readonly Material Eye=MaterialPool.MatFrom("RimCalamity/WallOfFlesh/Eye",ShaderDatabase.Cutout);
        private static readonly Material Mouth=MaterialPool.MatFrom("RimCalamity/WallOfFlesh/Mouth",ShaderDatabase.Cutout);
        private static readonly Material Dark=SolidColorMaterials.SimpleSolidColorMaterial(new Color(.17f,.035f,.06f));
        private static readonly Material Flesh=SolidColorMaterials.SimpleSolidColorMaterial(new Color(.50f,.12f,.19f));
        private static readonly Material Light=SolidColorMaterials.SimpleSolidColorMaterial(new Color(.76f,.29f,.33f));
        private static readonly Material LaserRim=MaterialPool.MatFrom("Developer/danmaku_trail_soft",ShaderDatabase.Transparent,new Color(1f,.12f,.3f,.82f));
        private static readonly Material LaserCore=MaterialPool.MatFrom("Developer/danmaku_trail_soft",ShaderDatabase.Transparent,new Color(1f,.83f,.63f,1f));
        private static readonly Material MegaWarnFill=SolidColorMaterials.SimpleSolidColorMaterial(new Color(.95f,.10f,.20f,.18f));
        private static readonly Material MegaWarnLockFill=SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.16f,.24f,.28f));
        private static readonly Material MegaWarnEdge=SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.38f,.32f,.88f));
        private static readonly Material MegaWarnLockEdge=SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.90f,.74f,.95f));
        private static readonly Material MegaAura=SolidColorMaterials.SimpleSolidColorMaterial(new Color(.96f,.08f,.24f,.38f));
        private static readonly Material MegaOuter=SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.16f,.30f,.78f));
        private static readonly Material MegaMid=SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.54f,.44f,.92f));
        private static readonly Material MegaCore=SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.96f,.90f,1f));
        private static readonly Material DetachedArmorFill=SolidColorMaterials.SimpleSolidColorMaterial(new Color(.88f,.14f,.34f,.15f));
        private static readonly Material DetachedArmorEdge=SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.52f,.62f,.68f));
        private static readonly Material Glow=MaterialPool.MatFrom("Developer/danmaku_orb_red",ShaderDatabase.Transparent);
        private static readonly Material Charge=LoadCharge();
        private static readonly Mesh ChargeMesh=MakeChargeMesh();
        private static readonly MaterialPropertyBlock properties=new();
        private sealed class MeshState
        {
            internal Vector3[] Vertices;
            internal int[] Forward,Reverse;
            internal int Facing;
            internal uint Visible;
        }
        private static readonly ConditionalWeakTable<Mesh,MeshState> states=new();
        private static Material LoadCharge()
        {
            Shader shader=DefDatabase<ShaderDef>.GetNamed("RC_SlimeGodChargeLine").Shader;
            return new Material(shader){name="Wall of Flesh aiming light"};
        }
        internal static void DrawBody(WallOfFleshMouth owner,ref Mesh mesh)
            => DrawBodySnapshot(owner.Root,owner.Direction,owner.Settings.bodyWidth,owner.BodySpan,owner.Age,owner.Map,ref mesh);

        // The death snapshot uses the identical grid, UVs, visibility and material
        // as the living wall. Only its input pose tick is frozen.
        internal static void DrawBodySnapshot(Vector3 root,int facing,float width,float span,int poseTick,Map map,ref Mesh mesh)
        {
            const int rows=32,columns=4;
            if(mesh==null)mesh=Grid("Wall of Flesh living wall",columns,rows);
            MeshState state=states.GetValue(mesh,_=>new MeshState{Vertices=new Vector3[(rows+1)*(columns+1)]});
            var vertices=state.Vertices;
            float tiles=Mathf.Max(1f,span/14f);
            var uv=new Vector2[(rows+1)*(columns+1)];
            for(int y=0;y<=rows;y++)for(int x=0;x<=columns;x++)
            {
                float u=x/(float)columns,v=y/(float)rows;
                vertices[y*(columns+1)+x]=BodyVertex(u,v,tiles,facing,poseTick);
                uv[y*(columns+1)+x]=new Vector2(u,v*tiles);
            }
            mesh.vertices=vertices;
            mesh.uv=uv;
            uint visible=0;
            for(int row=0;row<rows;row++)
            {
                Vector3 p=root+Vector3.forward*((row+.5f)/rows-.5f)*span;
                if(!p.ToIntVec3().InBounds(map)||p.ToIntVec3().Fogged(map))continue;
                visible|=1u<<row;
            }
            if(state.Visible!=visible||state.Facing!=facing)
            {
                var triangles=new List<int>();
                for(int row=0;row<rows;row++)if((visible&(1u<<row))!=0)
                    for(int x=0;x<columns;x++)AddQuad(triangles,row*(columns+1)+x,columns+1,facing<0);
                mesh.triangles=triangles.ToArray();state.Visible=visible;state.Facing=facing;
            }
            mesh.RecalculateBounds();
            Graphics.DrawMesh(mesh,Matrix4x4.TRS(root,Quaternion.identity,new Vector3(width,1f,span)),Body,0,null,0);
        }

        private static Vector3 BodyVertex(float u,float v,float tiles,int facing,int poseTick)
        {
            float wave=Mathf.Sin(v*tiles*6.2f-poseTick*.028f)*.024f+Mathf.Sin(v*tiles*11f+poseTick*.015f)*.009f;
            float swell=1f+Mathf.Sin(v*tiles*8f-poseTick*.032f)*.045f;
            return new Vector3(((u-.5f)*swell+wave)*facing,0f,v-.5f);
        }

        // Interpolate the actual 4 x 32 rendered triangles, rather than evaluating
        // the sine at a new UV and creating a different surface between vertices.
        // Coordinates are local world units relative to the body's root.
        internal static Vector3 BodyPoint(float u,float v,float width,float span,int facing,int poseTick)
        {
            GridCell(u,v,4,32,out int x,out int y,out float s,out float t);
            float u0=x/4f,u1=(x+1)/4f,v0=y/32f,v1=(y+1)/32f;
            float tiles=Mathf.Max(1f,span/14f);
            Vector3 b=BodyVertex(u1,v0,tiles,facing,poseTick),c=BodyVertex(u0,v1,tiles,facing,poseTick);
            Vector3 point=s+t<=1f
                ? BodyVertex(u0,v0,tiles,facing,poseTick)*(1f-s-t)+b*s+c*t
                : b*(1f-t)+c*(1f-s)+BodyVertex(u1,v1,tiles,facing,poseTick)*(s+t-1f);
            return new Vector3(point.x*width,0f,point.z*span);
        }

        private static void GridCell(float u,float v,int columns,int rows,out int x,out int y,out float s,out float t)
        {
            float gx=Mathf.Clamp01(u)*columns,gy=Mathf.Clamp01(v)*rows;
            x=Mathf.Min(columns-1,Mathf.FloorToInt(gx));y=Mathf.Min(rows-1,Mathf.FloorToInt(gy));
            s=gx-x;t=gy-y;
        }

        private static Vector3 JawVertex(float u,float v,int facing,float opening)
        {
            // The root stays attached; displacement grows towards the lips.
            float openingOffset=(v-.5f)*u*u*(Mathf.Clamp01(opening)*.32f-.08f);
            return new Vector3((u-.5f)*facing,0f,v-.5f+openingOffset);
        }

        // Matches the original 8 x 8 jaw triangles, in units relative to center.
        internal static Vector3 JawPoint(float u,float v,int facing,float size,float opening)
        {
            GridCell(u,v,8,8,out int x,out int y,out float s,out float t);
            float u0=x/8f,u1=(x+1)/8f,v0=y/8f,v1=(y+1)/8f;
            Vector3 b=JawVertex(u1,v0,facing,opening),c=JawVertex(u0,v1,facing,opening);
            Vector3 point=s+t<=1f
                ? JawVertex(u0,v0,facing,opening)*(1f-s-t)+b*s+c*t
                : b*(1f-t)+c*(1f-s)+JawVertex(u1,v1,facing,opening)*(s+t-1f);
            return new Vector3(point.x*size,0f,point.z*size);
        }
        internal static void DrawJaw(Vector3 center,int facing,float size,float opening,ref Mesh mesh)
        {
            const int columns=8,rows=8;
            if(mesh==null)mesh=Grid("Wall of Flesh jaw",columns,rows);
            MeshState state=states.GetValue(mesh,_=>new MeshState{Vertices=new Vector3[(rows+1)*(columns+1)],Forward=GridTriangles(columns,rows,false),Reverse=GridTriangles(columns,rows,true)});
            var vertices=state.Vertices;
            for(int y=0;y<=rows;y++)for(int x=0;x<=columns;x++)
            {
                float u=x/(float)columns,v=y/(float)rows;
                vertices[y*(columns+1)+x]=JawVertex(u,v,facing,opening);
            }
            mesh.vertices=vertices;
            if(state.Facing!=facing){mesh.triangles=facing<0?state.Reverse:state.Forward;state.Facing=facing;}
            mesh.RecalculateBounds();
            Graphics.DrawMesh(mesh,Matrix4x4.TRS(center,Quaternion.identity,new Vector3(size,1,size)),Mouth,0,null,0);
        }
        internal static void DrawEye(Vector3 center,int facing,float size,float charge,int tick)
        {
            float breathing=1f+Mathf.Sin(tick*.035f)*.018f;
            Graphics.DrawMesh(facing<0?MeshPool.plane10Flip:MeshPool.plane10,
                Matrix4x4.TRS(center,Quaternion.identity,new Vector3(size*breathing,1,size*(breathing+charge*.08f))),Eye,0,null,0);
            if(charge>0f)
            {
                center+=new Vector3(facing*size*.43f,.025f,0f);
                EyeDrawing.Draw(center,Glow,.2f+charge*.6f,.4f+charge*.8f);
            }
        }
        internal static void DrawDetachedEye(Vector3 center,Vector3 aimDir,float size,float charge,int tick)
        {
            // 死亡25%血脱体双眼自带50%减伤血色光环，并随瞄准方向偏转凝视目标
            float ringRadius=size*.60f+Mathf.Sin(tick*.12f)*.12f;
            Vector3 ringCenter=new Vector3(center.x,AltitudeLayer.MetaOverlays.AltitudeFor()-.01f,center.z);
            SlimeDrawing.DrawDisc(ringCenter,ringRadius,DetachedArmorFill);
            ringCenter.y+=.004f;
            const int segs=24;
            float spin=tick*.035f;
            Vector3 prev=Vector3.zero;
            for(int i=0;i<=segs;i++)
            {
                float a=spin+i*(2f*Mathf.PI/segs);
                Vector3 next=ringCenter+new Vector3(Mathf.Cos(a)*ringRadius,0f,Mathf.Sin(a)*ringRadius);
                if(i>0)SlimeDrawing.DrawStrip(prev,next,.095f,DetachedArmorEdge);
                prev=next;
            }
            int facing=aimDir.x<0f?-1:1;
            float tilt=Mathf.Clamp(Mathf.Atan2(-aimDir.z,Mathf.Max(.05f,Mathf.Abs(aimDir.x)))*Mathf.Rad2Deg,-52f,52f)*facing;
            float breathing=1f+Mathf.Sin(tick*.05f)*.024f;
            Quaternion rot=Quaternion.AngleAxis(tilt,Vector3.up);
            Graphics.DrawMesh(facing<0?MeshPool.plane10Flip:MeshPool.plane10,
                Matrix4x4.TRS(center,rot,new Vector3(size*breathing,1,size*(breathing+charge*.08f))),Eye,0,null,0);
            if(charge>0f)
            {
                Vector3 dir=aimDir.sqrMagnitude>.001f?aimDir.normalized:Vector3.right*facing;
                Vector3 muzzle=center+dir*(size*.43f)+Vector3.up*.025f;
                EyeDrawing.Draw(muzzle,Glow,.25f+charge*.65f,.45f+charge*.85f);
            }
        }
        internal static void DrawMegaWarning(Vector3 from,Vector3 to,float halfWidth,float progress,bool locked,int tick)
        {
            Vector3 delta=(to-from).Yto0();
            float length=delta.magnitude;
            if(length<.2f)return;
            Vector3 dir=delta/length;
            Vector3 side=new Vector3(dir.z,0f,-dir.x);
            float y=AltitudeLayer.MetaOverlays.AltitudeFor();
            Vector3 a=new Vector3(from.x,y,from.z);
            Vector3 b=new Vector3(to.x,y,to.z);

            float flash=locked ? (.65f+.35f*Mathf.Sin(tick*.42f)) : 1f;
            SlimeDrawing.DrawStrip(a,b,halfWidth*2f,locked?MegaWarnLockFill:MegaWarnFill);
            a.y+=.006f;b.y+=.006f;
            Material edge=locked?MegaWarnLockEdge:MegaWarnEdge;
            float edgeW=locked?.14f:.095f;
            SlimeDrawing.DrawStrip(a+side*halfWidth,b+side*halfWidth,edgeW,edge);
            SlimeDrawing.DrawStrip(a-side*halfWidth,b-side*halfWidth,edgeW,edge);

            // 内收扫描线随蓄力进度向光束中轴聚拢，清晰提示即将发射
            float inset=halfWidth*(1f-Mathf.Clamp01(progress));
            if(inset>.08f)
            {
                SlimeDrawing.DrawStrip(a+side*inset,b+side*inset,.07f,MegaWarnEdge);
                SlimeDrawing.DrawStrip(a-side*inset,b-side*inset,.07f,MegaWarnEdge);
            }
            if(locked)
                SlimeDrawing.DrawStrip(a,b,.12f*flash,MegaWarnLockEdge);

            float orbSize=(.85f+progress*1.65f)*(locked?(1f+.12f*Mathf.Sin(tick*.55f)):1f);
            EyeDrawing.Draw(new Vector3(from.x,y+.02f,from.z),Glow,orbSize,orbSize);
        }
        internal static void DrawMegaBeam(Vector3 from,Vector3 to,float halfWidth,int age,int duration)
        {
            Vector3 delta=(to-from).Yto0();
            float length=delta.magnitude;
            if(length<.2f)return;
            float env=Mathf.Clamp01(age/8f)*Mathf.Clamp01((duration-age)/14f);
            if(env<=.01f)return;
            float pulse=1f+.06f*Mathf.Sin(age*.48f);
            float corePulse=1f+.12f*Mathf.Sin(age*.85f);
            float y=AltitudeLayer.Projectile.AltitudeFor()+.03f;
            Vector3 a=new Vector3(from.x,y,from.z);
            Vector3 b=new Vector3(to.x,y,to.z);

            float fullW=halfWidth*2f*env;
            SlimeDrawing.DrawStrip(a,b,fullW*1.16f*pulse,MegaAura);
            a.y+=.006f;b.y+=.006f;
            SlimeDrawing.DrawStrip(a,b,fullW*.92f*pulse,MegaOuter);
            a.y+=.006f;b.y+=.006f;
            SlimeDrawing.DrawStrip(a,b,fullW*.56f*corePulse,MegaMid);
            a.y+=.006f;b.y+=.006f;
            SlimeDrawing.DrawStrip(a,b,fullW*.26f*corePulse,MegaCore);

            float muzzleSize=(2.6f+.35f*Mathf.Sin(age*.52f))*env;
            EyeDrawing.Draw(new Vector3(from.x,a.y+.012f,from.z),Glow,muzzleSize,muzzleSize);
            SlimeDrawing.DrawDisc(new Vector3(from.x,a.y+.016f,from.z),.72f*env*corePulse,MegaCore);
        }
        internal static void DrawCharge(Vector3 from,Vector3 target,float progress)
        {
            Vector3 delta=(target-from).Yto0();
            if(delta.sqrMagnitude<.01f)return;
            from.y=AltitudeLayer.MetaOverlays.AltitudeFor();
            properties.SetColor(ShaderPropertyIDs.Color,new Color(1f,.36f,.36f,.60f));
            properties.SetVector("_ChargeFx",new Vector4(progress,delta.magnitude,0f,0f));
            Graphics.DrawMesh(ChargeMesh,Matrix4x4.TRS(from,Quaternion.LookRotation(delta),new Vector3(.27f,1,delta.magnitude)),Charge,0,null,0,properties);
        }
        internal static void DrawLaser(Vector3 from,Vector3 to)
        {
            from.y=to.y=AltitudeLayer.Projectile.AltitudeFor()+.02f;
            EyeDrawing.Strip(from,to,.30f,LaserRim);
            from.y+=.01f;to.y+=.01f;
            EyeDrawing.Strip(from,to,.10f,LaserCore);
        }
        internal static void DrawTendon(Vector3 from,Vector3 to,int age,Map map,float altitudeOffset=.02f)
        {
            const int count=16;
            from.y=to.y=AltitudeLayer.Pawn.AltitudeFor()+altitudeOffset;
            Vector3 normal=new Vector3(-(to-from).z,0,(to-from).x).normalized;
            Vector3 prior=from;
            for(int i=1;i<=count;i++)
            {
                float t=i/(float)count;
                Vector3 point=Vector3.Lerp(from,to,t)+normal*(Mathf.Sin(t*Mathf.PI)*(.7f+Mathf.Sin(age*.04f+t*5f)*.22f));
                if(point.ToIntVec3().InBounds(map)&&!point.ToIntVec3().Fogged(map))
                {
                    EyeDrawing.Strip(prior,point,.25f,Dark);
                    EyeDrawing.Strip(prior+Vector3.up*.005f,point+Vector3.up*.005f,.16f,Flesh);
                    EyeDrawing.Strip(prior+Vector3.up*.01f,point+Vector3.up*.01f,.045f,Light);
                }
                prior=point;
            }
        }
        private static Mesh Grid(string name,int columns,int rows)
        {
            var uv=new Vector2[(columns+1)*(rows+1)];
            for(int y=0;y<=rows;y++)for(int x=0;x<=columns;x++)uv[y*(columns+1)+x]=new Vector2(x/(float)columns,y/(float)rows);
            return new Mesh{name=name,vertices=new Vector3[uv.Length],uv=uv,triangles=GridTriangles(columns,rows,false)};
        }
        private static int[] GridTriangles(int columns,int rows,bool flip)
        {
            var indices=new List<int>();for(int y=0;y<rows;y++)for(int x=0;x<columns;x++)AddQuad(indices,y*(columns+1)+x,columns+1,flip);return indices.ToArray();
        }
        private static void AddQuad(List<int> indices,int a,int stride,bool flip)
        {
            int b=a+1,c=a+stride,d=c+1;
            if(flip)indices.AddRange(new[]{a,b,c,b,d,c});else indices.AddRange(new[]{a,c,b,b,c,d});
        }
        private static Mesh MakeChargeMesh()
        {
            var mesh=new Mesh{name="Wall eye telegraph",vertices=new[]{new Vector3(-.5f,0,0),new Vector3(.5f,0,0),new Vector3(-.5f,0,1),new Vector3(.5f,0,1)},
                uv=new[]{Vector2.zero,new Vector2(0,1),new Vector2(1,0),Vector2.one},triangles=new[]{0,2,1,1,2,3}};
            mesh.RecalculateBounds();return mesh;
        }
    }
}
