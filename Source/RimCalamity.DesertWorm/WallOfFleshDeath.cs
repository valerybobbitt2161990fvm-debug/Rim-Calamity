using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // One short-lived visual snapshot. Rewards, combat and progression never depend on drawing.
    [StaticConstructorOnStartup]
    public sealed class WallOfFleshDeath : Thing
    {
        public const int Duration = 330;
        private const int SoulsPerSide = 18, TrailSteps = 9;
        private Vector3 root, mouth, upperEye, lowerEye;
        private float width, span, mouthSize, eyeSize, upperCharge, lowerCharge;
        private int facing = 1, age, seed, poseTick;
        private List<Piece> pieces;
        private Mesh intactBody, intactJaw;
        private SoulTrace[] trails;
        public int Age => age;
        public int PieceCount { get { EnsurePieces(); return pieces.Count; } }
        // Keep the live body's cutout sampler. Transparent clamps _MainTex in native ShaderDefs.
        private static readonly Material Body = MaterialPool.MatFrom("RimCalamity/WallOfFlesh/Body", ShaderDatabase.Cutout);
        private static readonly Material Mouth = MaterialPool.MatFrom("RimCalamity/WallOfFlesh/Mouth", ShaderDatabase.Cutout);
        private static readonly Material Eye = MaterialPool.MatFrom("RimCalamity/WallOfFlesh/Eye", ShaderDatabase.Cutout);
        private static readonly Material Glow = MaterialPool.MatFrom("Developer/danmaku_trail_soft", ShaderDatabase.TransparentPostLight);
        private static readonly MaterialPropertyBlock Props = new();
        private static readonly Color LightBlue = new(.60f,.84f,1f), LightPink = new(1f,.65f,.83f);
        private static readonly Color DarkCore = new(.24f,.08f,.38f), DarkRim = new(.62f,.33f,.88f);
        private static readonly Mesh SoulHead = MakeSoulHead();
        private sealed class Piece
        {
            internal Mesh mesh;
            internal Mesh crackMesh;
            internal Vector3 center, velocity;
            internal Material material;
            internal float start, spin, altitude;
            internal Color crackColor;
        }
        private sealed class SoulTrace
        {
            internal Mesh mesh;
            internal Vector3[] vertices = new Vector3[(TrailSteps+1)*2];
            internal SoulTrace()
            {
                var uv = new Vector2[vertices.Length];var indices = new int[TrailSteps*6];
                for(int j=0;j<=TrailSteps;j++){uv[j*2]=new Vector2(0,j/(float)TrailSteps*.5f);uv[j*2+1]=new Vector2(1,j/(float)TrailSteps*.5f);}
                for(int j=0;j<TrailSteps;j++){int k=j*6,a=j*2;indices[k]=a;indices[k+1]=a+1;indices[k+2]=a+2;indices[k+3]=a+1;indices[k+4]=a+3;indices[k+5]=a+2;}
                mesh=new Mesh{name="RC curved soul trail",vertices=vertices,uv=uv,triangles=indices};
            }
        }
        internal static void Begin(WallOfFleshMouth boss)
        {
            if(boss?.Spawned!=true)return;
            var fx=(WallOfFleshDeath)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_WallOfFleshDeath"));
            fx.root=boss.Root;fx.mouth=boss.DrawPos+Vector3.up*.08f;
            fx.upperEye=boss.PartPosition(1);fx.lowerEye=boss.PartPosition(-1);
            foreach(Pawn p in boss.Map.mapPawns.AllPawnsSpawned)
                if(p is WallOfFleshEye eye && eye.Owner==boss)
                {
                    if(eye.Slot>0){fx.upperEye=eye.DrawPos+Vector3.up*.1f;fx.upperCharge=eye.VisualCharge;}
                    else{fx.lowerEye=eye.DrawPos+Vector3.up*.1f;fx.lowerCharge=eye.VisualCharge;}
                }
            fx.width=boss.Settings.bodyWidth;fx.span=boss.BodySpan;fx.mouthSize=boss.Settings.mouthSize;fx.eyeSize=boss.Settings.eyeSize;
            fx.facing=boss.Direction;fx.seed=boss.thingIDNumber;fx.poseTick=boss.Age;
            GenSpawn.Spawn(fx,boss.Position,boss.Map);
        }
        public override int UpdateRateTicks=>1;
        protected override int MaxTickIntervalRate=>1;
        protected override void Tick(){if(++age>=Duration)Destroy();}
        private float Noise(int i)
        {
            double n=Math.Sin((i+seed*.013)*12.9898)*43758.5453;
            return (float)(n-Math.Floor(n));
        }
        private float Opening=>.2f+.14f*Mathf.Sin(poseTick*.035f);
        private Vector3 Surface(Vector2 p,int part,float sx,float sz)
        {
            float u=p.x/sx,v=p.y/sz;
            if(part==0)return WallOfFleshDrawing.BodyPoint(u,v,width,span,facing,poseTick);
            if(part==1)return WallOfFleshDrawing.JawPoint(u,v,facing,mouthSize,Opening);
            int slot=part==2?1:-1;float charge=part==2?upperCharge:lowerCharge;
            float breathe=1f+Mathf.Sin((poseTick+slot*37)*.035f)*.018f;
            return new Vector3((u-.5f)*sx*facing*breathe,0,(v-.5f)*sz*(breathe+charge*.08f));
        }
        private void EnsurePieces()
        {
            if(pieces!=null)return;
            pieces=new List<Piece>(192);
            AddFlesh(root,width,span,3,Mathf.Clamp(Mathf.CeilToInt(span/5f),6,60),0,Body);
            AddFlesh(mouth,mouthSize,mouthSize,3,3,1,Mouth);
            AddFlesh(upperEye,eyeSize,eyeSize,2,3,2,Eye);
            AddFlesh(lowerEye,eyeSize,eyeSize,2,3,3,Eye);
        }
        // Half-plane clipping produces shared, irregular Voronoi boundaries rather than a rectangle grid.
        private static List<Vector2> Clip(List<Vector2> poly,Vector2 normal,float limit)
        {
            var result=new List<Vector2>(poly.Count+2);if(poly.Count==0)return result;
            Vector2 a=poly[poly.Count-1];float da=Vector2.Dot(a,normal)-limit;
            foreach(Vector2 b in poly)
            {
                float db=Vector2.Dot(b,normal)-limit;
                if((da<=0)!=(db<=0))result.Add(Vector2.Lerp(a,b,da/(da-db)));
                if(db<=0)result.Add(b);a=b;da=db;
            }
            return result;
        }
        private void AddFlesh(Vector3 origin,float sx,float sz,int columns,int rows,int part,Material mat)
        {
            var sites=new List<Vector2>(columns*rows);int first=pieces.Count;
            for(int y=0;y<rows;y++)for(int x=0;x<columns;x++)
            {int id=first+y*columns+x;sites.Add(new Vector2((x+.18f+Noise(id*7)*.64f)*sx/columns,(y+.18f+Noise(id*7+1)*.64f)*sz/rows));}
            for(int i=0;i<sites.Count;i++)
            {
                Vector2 site=sites[i];var poly=new List<Vector2>{new(0,0),new(0,sz),new(sx,sz),new(sx,0)};
                for(int j=0;j<sites.Count;j++)if(i!=j)
                {Vector2 other=sites[j];poly=Clip(poly,other-site,(other.sqrMagnitude-site.sqrMagnitude)*.5f);}
                if(poly.Count<3)continue;
                // Paired scallops follow a canonical edge direction, so neighbours still share the same tear.
                var torn=new List<Vector2>(poly.Count*3);
                for(int k=0;k<poly.Count;k++)
                {
                    Vector2 a=poly[k],b=poly[(k+1)%poly.Count];torn.Add(a);
                    bool border=(Math.Abs(a.x-b.x)<.001f&&(a.x<.001f||a.x>sx-.001f))||(Math.Abs(a.y-b.y)<.001f&&(a.y<.001f||a.y>sz-.001f));
                    if(border)continue;
                    Vector2 lo=a.x<b.x||(a.x==b.x&&a.y<b.y)?a:b,hi=lo==a?b:a;
                    Vector2 d=hi-lo,n=new(-d.y,d.x);n=n.normalized*Math.Min(.18f,d.magnitude*.10f);
                    float bend=Mathf.Sin((lo.x+hi.x)*4.1f+(lo.y+hi.y)*2.3f+seed);
                    Vector2 p=Vector2.Lerp(lo,hi,.34f)+n*bend,q=Vector2.Lerp(lo,hi,.67f)-n*bend*.7f;
                    if(lo==a){torn.Add(p);torn.Add(q);}else{torn.Add(q);torn.Add(p);}
                }
                Vector3 localCenter=Surface(site,part,sx,sz),center=origin+localCenter;
                var vertices=new List<Vector3>();var uv=new List<Vector2>();var triangles=new List<int>();
                float tiles=part==0?Math.Max(1f,span/14f):1f;
                // Triangulate the complete concave tear first. Clipping an entire
                // concave contour to a UV band can create disconnected regions
                // joined by zero-area bridges, which are not simple polygons.
                var contourTriangles=Triangulate(torn);
                // Each clipped input is convex, so every UV band stays simple;
                // all bands still belong to this single moving piece/mesh.
                int band0=part==0?Mathf.FloorToInt(MinY(torn)/sz*tiles):0;
                int band1=part==0?Mathf.FloorToInt(MaxY(torn)/sz*tiles):0;
                for(int band=band0;band<=band1;band++)
                for(int ear=0;ear<contourTriangles.Count;ear+=3)
                {
                    var triangle=new List<Vector2>{torn[contourTriangles[ear]],torn[contourTriangles[ear+1]],torn[contourTriangles[ear+2]]};
                    var section=Clip(Clip(triangle,new Vector2(0,-1),-band*sz/tiles),new Vector2(0,1),(band+1f)*sz/tiles);
                    if(section.Count<3)continue;
                    var sectionTriangles=Triangulate(section);
                    if(sectionTriangles.Count==0)continue;
                    int firstVertex=vertices.Count;
                    foreach(var p in section){vertices.Add(Surface(p,part,sx,sz)-localCenter);uv.Add(new Vector2(Mathf.Clamp01(p.x/sx),Mathf.Clamp01(p.y/sz*tiles-band)));}
                    for(int k=0;k<sectionTriangles.Count;k+=3)
                    {
                        int a=firstVertex+sectionTriangles[k],b=firstVertex+sectionTriangles[k+1],c=firstVertex+sectionTriangles[k+2];
                        triangles.Add(a);triangles.Add(facing>0?b:c);triangles.Add(facing>0?c:b);
                    }
                }
                int index=first+i;var mesh=new Mesh{name="RC torn flesh",vertices=vertices.ToArray(),uv=uv.ToArray(),triangles=triangles.ToArray()};mesh.RecalculateBounds();
                var edge=new List<Vector3>(torn.Count);foreach(var p in torn)edge.Add(origin+Surface(p,part,sx,sz));
                float distance=Math.Abs(center.z-mouth.z),side=(site.x/sx-.5f)*2f;
                pieces.Add(new Piece{mesh=mesh,crackMesh=MakeCracks(edge,center),center=center,material=mat,crackColor=index%3==0?LightPink:DarkRim,altitude=part==0?0:part==1?.08f:.1f,
                    start=48f+Math.Min(distance*.32f,32f)+Noise(index+900)*33f,
                    velocity=new Vector3((side*3.5f+(Noise(index+200)-.5f)*2f)*facing,0,(Noise(index+300)-.5f)*5f-1.3f),
                    spin=(Noise(index+400)-.5f)*155f});
            }
        }
        private static float MinY(List<Vector2> p){float v=float.MaxValue;foreach(var x in p)v=Math.Min(v,x.y);return v;}
        private static float MaxY(List<Vector2> p){float v=float.MinValue;foreach(var x in p)v=Math.Max(v,x.y);return v;}
        // Scalloped contours are concave, especially after clipping a thin UV band.
        // Ear clipping keeps the boundary's winding and never invents a fan center
        // outside the polygon. Double predicates avoid cancellation on large maps.
        private static double Turn(Vector2 a,Vector2 b,Vector2 c)
            => ((double)b.x-a.x)*((double)c.y-a.y)-((double)b.y-a.y)*((double)c.x-a.x);
        private static List<int> Triangulate(List<Vector2> contour)
        {
            const double epsilon=1e-10;
            var ring=new List<int>(contour.Count);var result=new List<int>(Math.Max(0,contour.Count-2)*3);
            for(int i=0;i<contour.Count;i++)
                if(ring.Count==0||(contour[i]-contour[ring[ring.Count-1]]).sqrMagnitude>1e-12f)ring.Add(i);
            if(ring.Count>1&&(contour[ring[0]]-contour[ring[ring.Count-1]]).sqrMagnitude<=1e-12f)ring.RemoveAt(ring.Count-1);
            if(ring.Count<3)return result;
            double area=0;Vector2 origin=contour[ring[0]];
            for(int i=1;i+1<ring.Count;i++)area+=Turn(origin,contour[ring[i]],contour[ring[i+1]]);
            if(Math.Abs(area)<=epsilon)return result;
            double winding=area<0?-1:1;
            while(ring.Count>3)
            {
                bool clipped=false;
                for(int j=0;j<ring.Count;j++)
                {
                    int ia=ring[(j+ring.Count-1)%ring.Count],ib=ring[j],ic=ring[(j+1)%ring.Count];
                    Vector2 a=contour[ia],b=contour[ib],c=contour[ic];
                    double turn=Turn(a,b,c)*winding;
                    if(Math.Abs(turn)<=epsilon)
                    {ring.RemoveAt(j);clipped=true;break;}
                    if(turn<0)continue;
                    bool occupied=false;
                    foreach(int ip in ring)
                    {
                        if(ip==ia||ip==ib||ip==ic)continue;Vector2 p=contour[ip];
                        // Boundary points may lie on an ear diagonal after band
                        // clipping; only strict interior points obstruct the ear.
                        if(Turn(a,b,p)*winding>epsilon&&Turn(b,c,p)*winding>epsilon&&Turn(c,a,p)*winding>epsilon)
                        {occupied=true;break;}
                    }
                    if(occupied)continue;
                    result.Add(ia);result.Add(ib);result.Add(ic);ring.RemoveAt(j);clipped=true;break;
                }
                // A malformed/degenerate contour must not produce reversed or
                // overlapping fallback triangles. Valid clipped contours finish.
                if(!clipped){result.Clear();return result;}
            }
            if(ring.Count==3&&Turn(contour[ring[0]],contour[ring[1]],contour[ring[2]])*winding>epsilon)
            {result.Add(ring[0]);result.Add(ring[1]);result.Add(ring[2]);}
            return result;
        }
        private static Mesh MakeCracks(List<Vector3> edge,Vector3 center)
        {
            var vertices=new List<Vector3>();var uv=new List<Vector2>();var triangles=new List<int>();
            for(int j=0;j<edge.Count;j++)
            {
                Vector3 a=(edge[j]-center).Yto0(),b=(edge[(j+1)%edge.Count]-center).Yto0(),d=b-a;
                if(d.sqrMagnitude<.12f)continue;Vector3 n=new Vector3(-d.z,0,d.x).normalized*.04f;int k=vertices.Count;
                vertices.AddRange(new[]{a-n,a+n,b-n,b+n});uv.AddRange(new[]{Vector2.zero,new Vector2(1,0),new Vector2(0,1),Vector2.one});
                triangles.AddRange(new[]{k,k+1,k+2,k+1,k+3,k+2});
            }
            var mesh=new Mesh{name="RC batched flesh cracks",vertices=vertices.ToArray(),uv=uv.ToArray(),triangles=triangles.ToArray()};mesh.RecalculateBounds();return mesh;
        }
        private bool Visible(Vector3 p)=>p.ToIntVec3().InBounds(Map)&&!p.ToIntVec3().Fogged(Map);
        protected override void DrawAt(Vector3 drawLoc,bool flip=false)
        {
            if(!Spawned)return;
            if(age<36)
            {
                WallOfFleshDrawing.DrawBodySnapshot(root,facing,width,span,poseTick,Map,ref intactBody);
                if(Visible(mouth))WallOfFleshDrawing.DrawJaw(mouth,facing,mouthSize,Opening,ref intactJaw);
                if(Visible(upperEye))WallOfFleshDrawing.DrawEye(upperEye,facing,eyeSize,upperCharge,poseTick+37);
                if(Visible(lowerEye))WallOfFleshDrawing.DrawEye(lowerEye,facing,eyeSize,lowerCharge,poseTick-37);
            }
            EnsurePieces();CellRect view=Find.CameraDriver.CurrentViewRect.ExpandedBy(28);
            foreach(var p in pieces)
            {
                if(!Visible(p.center)||!view.Contains(p.center.ToIntVec3()))continue;
                float t=Mathf.Clamp01((age-p.start)/185f);
                if(age>=36&&t<1f)
                {
                    float scale=1f-Mathf.SmoothStep(0,1,Mathf.Clamp01((t-.34f)/.66f));
                    Vector3 at=p.center+p.velocity*(t*t*2.5f);at.y=AltitudeLayer.Pawn.AltitudeFor()+p.altitude;
                    Quaternion rot=Quaternion.AngleAxis(p.spin*t*t,Vector3.up);
                    float squeeze=Mathf.Sin(t*9f+p.spin)*.09f*Mathf.Clamp01(t*4f);
                    Vector3 fleshScale=new(scale*(1f+squeeze),1,scale*(1f-squeeze));
                    if(t>.03f){Props.SetColor(ShaderPropertyIDs.Color,new Color(.30f,.10f,.13f));Graphics.DrawMesh(p.mesh,Matrix4x4.TRS(at-Vector3.up*.014f+Vector3.back*.1f*t,rot,fleshScale*1.025f),p.material,0,null,0,Props);}
                    Graphics.DrawMesh(p.mesh,Matrix4x4.TRS(at,rot,fleshScale),p.material,0);
                }
                // Crack glints follow actual tear edges; no decorative diagonal grid.
                float reveal=Mathf.Clamp01((age-12f)/28f)*(1f-Mathf.Clamp01((age-p.start+6f)/24f));
                if(reveal>0&&age>12)
                {
                    Vector3 at=p.center;at.y=AltitudeLayer.MoteOverhead.AltitudeFor();Color tint=p.crackColor;tint.a=reveal*.65f;
                    Props.SetColor(ShaderPropertyIDs.Color,tint);Graphics.DrawMesh(p.crackMesh,Matrix4x4.TRS(at,Quaternion.identity,Vector3.one),Glow,0,null,0,Props);
                }
            }
            DrawRelease();
            for(int i=0;i<SoulsPerSide;i++){DrawSoul(i,false);DrawSoul(i,true);}
        }
        private void DrawRelease()
        {
            float t=(age-38f)/65f;if(t<0||t>1)return;
            float pulse=Mathf.Sin(t*Mathf.PI);
            for(int j=-1;j<=1;j++)
            {
                Vector3 at=new(root.x,0,mouth.z+j*eyeSize*1.9f);if(!Visible(at))continue;
                Orb(at+Vector3.left*.8f,3f+pulse*4f,DarkRim,pulse*.48f);
                Orb(at+Vector3.right*.8f,2.5f+pulse*3.5f,LightPink,pulse*.46f);
                Orb(at,1f+pulse*2.8f,LightBlue,pulse*.75f);
            }
        }
        private Vector3 SoulPosition(int i,bool dark,float t)
        {
            float side=dark?-1f:1f;
            Vector3 from=new(root.x+side*.12f*width,0,mouth.z+(i%3-1)*eyeSize*1.9f+(Noise(i+800)-.5f)*2.8f);
            return from+new Vector3(side*(Mathf.Pow(Math.Max(0,t),.72f)*19f+Mathf.Sin(t*6f+i)*t*2f),0,
                t*10f+Mathf.Sin(t*4.4f+i*.8f)*t*4f+(i%5-2)*t*2.2f);
        }
        private void DrawSoul(int i,bool dark)
        {
            float start=44f+(i<6?i*3f:18f+(i-6)*5f),t=(age-start)/190f;
            if(t<=0||t>=1)return;
            Vector3 at=SoulPosition(i,dark,t);if(!Visible(at))return;
            float alpha=Mathf.Clamp01(t*9f)*(1f-Mathf.Clamp01((t-.66f)/.34f));
            float size=(i<6?1.55f:1.0f)+(i%3)*.22f;size*=1f-t*.3f;
            Color rim=dark?DarkRim:(i%3==0?LightBlue:LightPink),core=dark?DarkCore:(i%3==0?LightPink:LightBlue);
            trails??=new SoulTrace[SoulsPerSide*2];int index=i+(dark?SoulsPerSide:0);var trail=trails[index]??=new SoulTrace();
            for(int j=0;j<=TrailSteps;j++)
            {
                float q=j/(float)TrailSteps,back=Math.Max(0,t-(1-q)*.23f);
                Vector3 p=SoulPosition(i,dark,back),next=SoulPosition(i,dark,back+.005f),delta=(next-p).normalized;
                Vector3 normal=new(-delta.z,0,delta.x);float w=size*.45f*Mathf.Pow(q,.7f);
                p.y=AltitudeLayer.MoteOverhead.AltitudeFor();trail.vertices[j*2]=p-normal*w;trail.vertices[j*2+1]=p+normal*w;
            }
            trail.mesh.vertices=trail.vertices;trail.mesh.RecalculateBounds();
            Props.SetColor(ShaderPropertyIDs.Color,new Color(rim.r,rim.g,rim.b,alpha*.88f));Graphics.DrawMesh(trail.mesh,Matrix4x4.identity,Glow,0,null,0,Props);
            Orb(at,size*2.5f,rim,alpha*.34f);
            Vector3 heading=(at-SoulPosition(i,dark,Math.Max(0,t-.015f))).normalized;
            at.y=AltitudeLayer.MoteOverhead.AltitudeFor()+.015f;Quaternion rotation=Quaternion.LookRotation(heading);
            Props.SetColor(ShaderPropertyIDs.Color,new Color(rim.r,rim.g,rim.b,alpha));Graphics.DrawMesh(SoulHead,Matrix4x4.TRS(at,rotation,new Vector3(size*1.2f,1,size*1.7f)),Glow,0,null,0,Props);
            Props.SetColor(ShaderPropertyIDs.Color,new Color(core.r,core.g,core.b,alpha));Graphics.DrawMesh(SoulHead,Matrix4x4.TRS(at+Vector3.up*.01f,rotation,new Vector3(size*.72f,1,size*1.2f)),Glow,0,null,0,Props);
            if(!dark)Orb(at+heading*size*.15f,size*.42f,new Color(.85f,.95f,1f),alpha*.8f);
        }
        private static Mesh MakeSoulHead()
        {
            var v=new List<Vector3>();
            void Curve(Vector2 a,Vector2 b,Vector2 c,Vector2 d)
            {for(int i=0;i<12;i++){float t=i/12f,s=1f-t;Vector2 p=a*(s*s*s)+b*(3*s*s*t)+c*(3*s*t*t)+d*(t*t*t);v.Add(new Vector3(p.x,0,p.y));}}
            Curve(new(0,-.9f),new(-.1f,-.45f),new(-.52f,-.1f),new(-.36f,.33f));
            Curve(new(-.36f,.33f),new(-.24f,.76f),new(.32f,.76f),new(.38f,.30f));
            Curve(new(.38f,.30f),new(.45f,-.05f),new(.09f,-.4f),new(0,-.9f));
            var vertices=new Vector3[v.Count+1];v.CopyTo(vertices,1);var uv=new Vector2[vertices.Length];
            for(int i=0;i<vertices.Length;i++)uv[i]=new Vector2(vertices[i].x/.95f+.5f,(vertices[i].z+.9f)/1.65f);
            var indices=new List<int>();for(int i=0;i<v.Count;i++)indices.AddRange(new[]{0,i+1,(i+1)%v.Count+1});
            var mesh=new Mesh{name="RC soft soul flame",vertices=vertices,uv=uv,triangles=indices.ToArray()};mesh.RecalculateBounds();return mesh;
        }
        private static void Orb(Vector3 at,float size,Color color,float alpha)
        {
            at.y=AltitudeLayer.MoteOverhead.AltitudeFor()+at.y*.001f;color.a=alpha;Props.SetColor(ShaderPropertyIDs.Color,color);
            Graphics.DrawMesh(MeshPool.plane10,Matrix4x4.TRS(at,Quaternion.identity,new Vector3(size,1,size)),Glow,0,null,0,Props);
        }
        public override void Destroy(DestroyMode mode=DestroyMode.Vanish)
        {
            if(pieces!=null){foreach(var p in pieces){UnityEngine.Object.Destroy(p.mesh);UnityEngine.Object.Destroy(p.crackMesh);}pieces=null;}
            if(trails!=null){foreach(var t in trails)if(t!=null)UnityEngine.Object.Destroy(t.mesh);trails=null;}
            if(intactBody!=null)UnityEngine.Object.Destroy(intactBody);if(intactJaw!=null)UnityEngine.Object.Destroy(intactJaw);
            base.Destroy(mode);
        }
        public override void ExposeData()
        {
            base.ExposeData();Scribe_Values.Look(ref root,"root");Scribe_Values.Look(ref mouth,"mouth");Scribe_Values.Look(ref upperEye,"upperEye");Scribe_Values.Look(ref lowerEye,"lowerEye");
            Scribe_Values.Look(ref width,"width");Scribe_Values.Look(ref span,"span");Scribe_Values.Look(ref mouthSize,"mouthSize");Scribe_Values.Look(ref eyeSize,"eyeSize");
            Scribe_Values.Look(ref facing,"facing",1);Scribe_Values.Look(ref age,"age");Scribe_Values.Look(ref seed,"seed");Scribe_Values.Look(ref poseTick,"poseTick");
            Scribe_Values.Look(ref upperCharge,"upperCharge");Scribe_Values.Look(ref lowerCharge,"lowerCharge");
        }
    }
}
