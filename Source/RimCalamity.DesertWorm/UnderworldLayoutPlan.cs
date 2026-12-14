using System;
using System.Collections.Generic;
namespace RimCalamity
{
    public enum UnderworldFloor { Ash, Basalt, Lava, Slag, Remains, BrimstoneLava, Obsidian, Hellstone, BrimstoneSlab, Lab, Service, Hazard, Havocplate }
    public sealed class UnderworldFixture
    {
        public string DefName;
        public int X, Z, Width, Depth, Rotation;
        public bool Detail;
        public UnderworldFixture(string name,int x,int z,int w=1,int h=1,int rot=0,bool detail=false)
        { DefName=name;X=x;Z=z;Width=w;Depth=h;Rotation=rot;Detail=detail; }
    }
    // Pure geometry, validated without initializing the game.
    public sealed class UnderworldLayoutPlan
    {
        public const int Width=350, Height=120, EntryX=Width/2, EntryZ=18;
        public readonly UnderworldFloor[,] Floors=new UnderworldFloor[Width,Height];
        public readonly string[,] Walls=new string[Width,Height];
        public readonly bool[,] Ruined=new bool[Width,Height];
        public readonly List<UnderworldFixture> Fixtures=new();
        private readonly bool[,] reserved=new bool[Width,Height],occupied=new bool[Width,Height];
        private readonly Random random;
        private readonly double phase;
        private UnderworldLayoutPlan(int seed){random=new Random(seed);phase=random.NextDouble()*20;}
        public static UnderworldLayoutPlan Create(int seed)
        {var p=new UnderworldLayoutPlan(seed);p.Landscape();p.TravelRoutes();p.Crag();p.Cities();p.Laboratory();p.Entry();p.Scatter();p.Validate();return p;}
        public static bool IsLiquid(UnderworldFloor f)=>f is UnderworldFloor.Lava or UnderworldFloor.BrimstoneLava;
        public static bool Inside(int x,int z)=>x>=0&&z>=0&&x<Width&&z<Height;
        public bool IsDry(int x,int z)=>Inside(x,z)&&!IsLiquid(Floors[x,z]);
        private static double Sq(double v)=>v*v;
        private double Wave(int x,int z)=>Math.Sin(x*.083+phase)*2.3+Math.Sin(z*.137+phase*2)*1.7+Math.Sin(x*.191+z*.109)*1.1;
        private bool CragCell(int x,int z)=>x<84+Wave(x,z)*1.5;
        private UnderworldFloor Ground(int x,int z)=>CragCell(x,z)?UnderworldFloor.Slag:UnderworldFloor.Ash;
        private void Landscape()
        {
            for(int x=0;x<Width;x++)for(int z=0;z<Height;z++)
            {
                bool crag=CragCell(x,z);double n=Wave(x,z);
                double low=22+Math.Sin(x*.048+phase)*10+Math.Sin(x*.14)*3,high=Height-23+Math.Sin(x*.055+1)*8+Math.Sin(x*.15)*3;
                bool lava=z<low+n||z>high+n;
                if(lava&&Math.Sin(x*.074+z*.107+phase)+Math.Cos(x*.095-z*.13)>1.32&&z>5&&z<Height-6)lava=false;
                Floors[x,z]=lava?(crag?UnderworldFloor.BrimstoneLava:UnderworldFloor.Lava):crag?(n>1.1?UnderworldFloor.Remains:UnderworldFloor.Slag):n<-1.7?UnderworldFloor.Basalt:UnderworldFloor.Ash;
                if((x<4||x>Width-5||z<3||z>Height-4)&&!lava)Walls[x,z]="RC_UnderworldRock";
            }
            Lake(42,68,35,17,true);Lake(98,39,15,11,false);Lake(137,73,13,11,false);Lake(167,101,20,14,false);
            Lake(192,33,18,9,false);Lake(228,91,12,13,false);Lake(251,64,10,15,false);Lake(301,108,35,12,false);
            for(int i=0;i<14;i++)
            {
                int x=9+random.Next(218),z=random.Next(2)==0?8+random.Next(16):Height-21+random.Next(15);
                for(int dx=-4;dx<=4;dx++)for(int dz=-5;dz<=5;dz++)if(Inside(x+dx,z+dz)&&Sq(dx/4.0)+Sq(dz/5.0)<1&&!IsLiquid(Floors[x+dx,z+dz]))Walls[x+dx,z+dz]="RC_UnderworldRock";
            }
        }
        private void Lake(int cx,int cz,int rx,int rz,bool crag)
        {for(int x=cx-rx-3;x<=cx+rx+3;x++)for(int z=cz-rz-3;z<=cz+rz+3;z++)if(Inside(x,z)&&Sq((x-cx)/(double)rx)+Sq((z-cz)/(double)rz)<1+Wave(x,z)*.045){Floors[x,z]=crag?UnderworldFloor.BrimstoneLava:UnderworldFloor.Lava;Walls[x,z]=null;}}
        private void TravelRoutes()
        {
            // Two broad paths cross the map. The lower passes beneath the lab.
            for(int x=5;x<Width-5;x++)
            {
                int mid=(int)(55+Math.Sin(x*.029)*6+Math.Sin(x*.076+phase)*2),low=(int)(34+Math.Sin(x*.035+phase)*5);
                for(int z=mid-7;z<=mid+7;z++)ClearRoute(x,z,true);
                for(int z=low-4;z<=low+4;z++)ClearRoute(x,z,true);
            }
            for(int x=8;x<260;x++){int z=(int)(88+Math.Sin(x*.038+phase)*6);for(int d=-4;d<=4;d++)ClearRoute(x,z+d,false);}
            foreach(int x in new[]{11,79,128,EntryX,204,255})for(int z=33;z<=101;z++)for(int dx=-3;dx<=3;dx++)ClearRoute(x+dx+(int)(Math.Sin(z*.08+x)*2),z,false);
        }
        private void ClearRoute(int x,int z,bool protect)
        {if(!Inside(x,z))return;if(IsLiquid(Floors[x,z]))Floors[x,z]=Ground(x,z);Walls[x,z]=null;if(protect)reserved[x,z]=true;}
        private void Crag()
        {
            Ruin(13,33,17,16,UnderworldFloor.BrimstoneSlab,"RC_BrimstoneSlabWall",false);
            Ruin(62,81,17,21,UnderworldFloor.BrimstoneSlab,"RC_BrimstoneSlabWall",false);
            Ruin(19,96,21,16,UnderworldFloor.BrimstoneSlab,"RC_BrimstoneSlabWall",false);
            Ruin(59,18,18,14,UnderworldFloor.BrimstoneSlab,"RC_BrimstoneSlabWall",false);
            // The bridge itself is broken; the lower bank provides a detour.
            for(int x=14;x<=74;x++)for(int z=74;z<=79;z++)if(x<42||x>49){Floors[x,z]=UnderworldFloor.BrimstoneSlab;Walls[x,z]=null;reserved[x,z]=true;}
            foreach(int x in new[]{17,28,38,53,64,72})foreach(int z in new[]{73,80})
            {if(IsLiquid(Floors[x,z]))Floors[x,z]=UnderworldFloor.BrimstoneSlab;Add("RC_UnderworldAshenPillar",x,z,1,1,0,true,true);}
            foreach(int x in new[]{31,61})
            {
                for(int xx=x-5;xx<=x+5;xx++)for(int z=65;z<=73;z++)if(Sq((xx-x)/5.5)+Sq((z-69)/5.0)<1){Floors[xx,z]=UnderworldFloor.BrimstoneSlab;Walls[xx,z]=null;}
                for(int z=59;z<=70;z++)for(int xx=x-2;xx<=x+2;xx++)ClearRoute(xx,z,false);
                Add("RC_AshenChest",x,69,1,1,0,false,true);Add("RC_UnderworldDemonBrazier",x-3,68);
            }
        }
        private void Cities()
        {
            Ruin(102,71,21,24,UnderworldFloor.Obsidian,"RC_ObsidianBrickWall",true);
            Ruin(114,11,20,18,UnderworldFloor.Hellstone,"RC_HellstoneBrickWall",true);
            Ruin(176,77,23,28,UnderworldFloor.Obsidian,"RC_ObsidianBrickWall",true);
            Ruin(190,11,19,17,UnderworldFloor.Obsidian,"RC_ObsidianBrickWall",true);
            Ruin(140,96,17,17,UnderworldFloor.Hellstone,"RC_HellstoneBrickWall",true);
            Ruin(218,62,16,16,UnderworldFloor.Hellstone,"RC_HellstoneBrickWall",true);
            foreach(int x in new[]{124,199})for(int z=28;z<=45;z++)for(int dx=-2;dx<=2;dx++)ClearRoute(x+dx,z,false);
        }
        private void Ruin(int x,int z,int w,int h,UnderworldFloor floor,string wall,bool chest)
        {
            int door=x+w/2;
            for(int xx=x;xx<x+w;xx++)for(int zz=z;zz<z+h;zz++)
            {
                if(!Inside(xx,zz)||reserved[xx,zz])continue;
                if(xx>x+w-5&&zz>z+h-5&&random.NextDouble()<.68)continue;
                Floors[xx,zz]=floor;Walls[xx,zz]=null;
                bool edge=xx==x||xx==x+w-1||zz==z||zz==z+h-1;
                bool opening=Math.Abs(xx-door)<=2&&(zz==z||zz==z+h-1)||Math.Abs(zz-(z+h/2))<=2&&(xx==x||xx==x+w-1);
                if(edge&&!opening&&random.NextDouble()>.23){Walls[xx,zz]=wall;Ruined[xx,zz]=true;}
                if(zz==z+h/2&&xx<x+w-3&&xx>x+2&&Math.Abs(xx-door)>2&&random.NextDouble()>.28){Walls[xx,zz]=wall;Ruined[xx,zz]=true;}
            }
            foreach(int xx in new[]{door-1,door,door+1})for(int zz=z-4;zz<z+h+3;zz++)if(Inside(xx,zz)){if(IsLiquid(Floors[xx,zz]))Floors[xx,zz]=Ground(xx,zz);Walls[xx,zz]=null;}
            if(chest)Add("RC_UnderworldShadowChest",x+4,z+h-4,1,1);
            Add("RC_UnderworldHellforge",x+w-5,z+4,2,1);Add("RC_UnderworldObsidianTable",x+4,z+4,2,1);Add("RC_UnderworldObsidianChair",x+4,z+2);
            Add("RC_UnderworldDemonBrazier",x+2,z+h-3);Add("RC_UnderworldDemonBrazier",x+w-3,z+2);if(!chest)Add("RC_UnderworldAshenPillar",x+2,z+2);
        }
        private void Laboratory()
        {
            // Compact cut-corner hull, dominated by its tall molten reactor.
            // The horizontal reservoirs sit outside either side of the shell.
            const int cx=302,cz=72;
            const string wall="RC_UnderworldLabWall";
            bool Hull(int x,int z,int inset=0)
            {int dx=Math.Abs(x-cx),dz=Math.Abs(z-cz);return dx<=16-inset&&dz<=19-inset&&dx+dz<=29-inset*2;}
            void Floor(int x,int z,UnderworldFloor floor)
            {reserved[x,z]=false;Walls[x,z]=null;Floors[x,z]=floor;}
            void Patch(int x0,int z0,int x1,int z1,UnderworldFloor floor)
            {for(int x=x0;x<=x1;x++)for(int z=z0;z<=z1;z++)Floor(x,z,floor);}
            void Partition(int x0,int z0,int x1,int z1,Func<int,int,bool> door)
            {for(int x=x0;x<=x1;x++)for(int z=z0;z<=z1;z++)if(Hull(x,z,2)&&!door(x,z))Walls[x,z]=wall;}
            void Pipe(int x0,int z0,int x1,int z1)
            {
                int dx=Math.Sign(x1-x0),dz=Math.Sign(z1-z0),length=Math.Max(Math.Abs(x1-x0),Math.Abs(z1-z0));
                for(int i=0;i<=length;i++)
                {int x=x0+dx*i,z=z0+dz*i;Floor(x,z,UnderworldFloor.Service);Add("RC_LabPipe",x,z,1,1,dx!=0?1:0,true);}
            }
            for(int x=286;x<=318;x++)for(int z=53;z<=91;z++)
            {
                if(!Hull(x,z))continue;
                Floor(x,z,Hull(x,z,3)?UnderworldFloor.Lab:UnderworldFloor.Service);
                if(!Hull(x,z,2))Walls[x,z]=wall;
            }
            Patch(298,89,306,96,UnderworldFloor.Service);
            for(int z=89;z<=96;z++){Walls[298,z]=wall;Walls[306,z]=wall;}
            for(int x=298;x<=306;x++)if(x<301||x>303)Walls[x,96]=wall;
            Patch(300,48,304,58,UnderworldFloor.Service);
            // Core-side galleries x295..297 and x307..309 stay three cells wide.
            Patch(295,59,309,86,UnderworldFloor.Service);
            Patch(285,69,288,74,UnderworldFloor.Service);
            Patch(316,69,319,74,UnderworldFloor.Service);
            Partition(294,59,294,86,(x,z)=>z>=61&&z<=63||z>=72&&z<=74||z>=81&&z<=83);
            Partition(310,59,310,86,(x,z)=>z>=60&&z<=62||z>=72&&z<=74||z>=82&&z<=84);
            Partition(288,67,294,67,(x,z)=>x>=290&&x<=291);
            Partition(288,78,294,78,(x,z)=>x>=290&&x<=291);
            Partition(310,68,316,68,(x,z)=>x>=312&&x<=313);
            Partition(310,82,316,82,(x,z)=>x>=312&&x<=313);
            for(int x=298;x<=306;x++)for(int z=63;z<=81;z++)
                if(x==298||x==306||z==63||z==81)Floors[x,z]=UnderworldFloor.Hazard;
            Add("RC_UnderworldHavocReactor",cx,cz,7,15);
            Add("RC_UnderworldLabBufferTank",313,74,3,9);
            foreach(int tankX in new[]{279,325})
            {
                Patch(tankX-4,70,tankX+4,74,UnderworldFloor.Hazard);
                Add("RC_UnderworldLavaReservoir",tankX,72,9,5);
                int inner=tankX<cx?284:320,outer=tankX<cx?288:316;
                Pipe(Math.Min(inner,outer),72,Math.Max(inner,outer),72);
                Pipe(tankX,75,tankX,91);
                Pipe(tankX-4,91,tankX+4,91);
                Pipe(tankX-4,91,tankX-4,101);
                Pipe(tankX+4,91,tankX+4,97);
                for(int x=tankX-6;x<=tankX-2;x++)for(int z=101;z<=105;z++)
                    if(Sq((x-(tankX-4))/3.0)+Sq((z-103)/3.0)<1&&!(x==tankX-4&&z==101))
                    {Walls[x,z]=null;Floors[x,z]=UnderworldFloor.Lava;reserved[x,z]=false;}
            }
            // Left upper observation room, instrument bay and lower forge room.
            Add("RC_DraedonHologram",289,83);Add("RC_UnderworldLabArchive",292,84);
            Add("RC_LabServer",289,80,2,1);Add("RC_DraedonMonitor",292,80,2,1);
            Add("RC_DraedonPowerCellFactory",289,75,2,2);Add("RC_DraedonMonitor",292,76,2,1);
            Add("RC_DraedonMonitor",289,69,2,1);Add("RC_DraedonCharger",292,69,2,1);
            Add("RC_UnderworldHellforge",289,65,2,1);Add("RC_UnderworldObsidianTable",289,60,2,1);
            Add("RC_UnderworldLabArchive",292,61);Add("RC_DraedonMonitor",292,65,2,1);
            // Narrow right-side rooms pack storage and power equipment around
            // the internal vertical buffer vessel, leaving the galleries clear.
            Add("RC_LabServer",311,85,2,1);Add("RC_LabServer",314,84,2,1);
            Add("RC_LabServer",315,80,2,1);Add("RC_DraedonMonitor",311,80,2,1);
            Add("RC_DraedonMonitor",315,69,2,1);
            Add("RC_DraedonPowerCellFactory",311,64,2,2);Add("RC_DraedonPowerCellFactory",315,64,2,2);
            Add("RC_DraedonCharger",314,60,2,1);Add("RC_LabServer",311,61,2,1);
            Add("RC_DraedonMonitor",314,66,2,1);
            foreach(int x in new[]{292,311})foreach(int z in new[]{58,86})Add("RC_UnderworldLabTurret",x,z,2,2);
            foreach(int x in new[]{295,309})foreach(int z in new[]{60,67,77,85})Add("RC_UnderworldLabLight",x,z,1,1,0,true);
            foreach(int x in new[]{288,316})foreach(int z in new[]{62,79})Add("RC_UnderworldLabLight",x,z,1,1,0,true);
            Pipe(302,82,302,89);Pipe(302,56,302,62);
            foreach(int z in new[]{55,90,93})Add("RC_LabVent",302,z,1,1,0,true);
        }
        private void Entry()
        {
            for(int x=EntryX-10;x<=EntryX+10;x++)for(int z=EntryZ-8;z<=EntryZ+9;z++)if(Sq((x-EntryX)/11.0)+Sq((z-EntryZ)/10.0)<=1){Floors[x,z]=UnderworldFloor.Basalt;Walls[x,z]=null;reserved[x,z]=true;}
            for(int z=EntryZ;z<=60;z++)for(int x=EntryX-4;x<=EntryX+4;x++)ClearRoute(x,z,true);
            foreach(int x in new[]{EntryX-7,EntryX+7})Add("RC_UnderworldDemonBrazier",x,EntryZ+4,1,1,0,true,true);
        }
        private void Scatter()
        {
            for(int x=6;x<Width-6;x++)for(int z=6;z<Height-6;z++)
            {
                if(reserved[x,z]||occupied[x,z]||Walls[x,z]!=null||IsLiquid(Floors[x,z]))continue;
                UnderworldFloor f=Floors[x,z];if(f is not(UnderworldFloor.Ash or UnderworldFloor.Basalt or UnderworldFloor.Slag or UnderworldFloor.Remains))continue;
                double roll=random.NextDouble();
                if(f is UnderworldFloor.Slag or UnderworldFloor.Remains)
                {if(roll<.012&&Space(x,z,3,3))Add("RC_SpineTree",x,z);else if(roll<.038)Add("RC_CinderBlossom",x,z);}
                else if(roll<.006&&Space(x,z,3,3))for(int dx=0;dx<3;dx++)for(int dz=0;dz<3;dz++)if(random.NextDouble()<.6&&!reserved[x+dx,z+dz]&&!occupied[x+dx,z+dz])Add("RC_HellstoneDeposit",x+dx,z+dz);
            }
        }
        private bool Space(int x,int z,int w,int h)
        {int x0=x-(w-1)/2,z0=z-(h-1)/2;for(int xx=x0-1;xx<x0+w+1;xx++)for(int zz=z0-1;zz<z0+h+1;zz++)if(!Inside(xx,zz)||Walls[xx,zz]!=null||occupied[xx,zz]||reserved[xx,zz]||IsLiquid(Floors[xx,zz]))return false;return true;}
        private bool Add(string name,int x,int z,int w=1,int h=1,int rot=0,bool detail=false,bool permitReserved=false)
        {
            int rw=rot%2==0?w:h,rh=rot%2==0?h:w,x0=x-(rw-1)/2,z0=z-(rh-1)/2;
            for(int xx=x0;xx<x0+rw;xx++)for(int zz=z0;zz<z0+rh;zz++)if(!Inside(xx,zz)||Walls[xx,zz]!=null||occupied[xx,zz]||IsLiquid(Floors[xx,zz])||(!permitReserved&&reserved[xx,zz]))return false;
            Fixtures.Add(new UnderworldFixture(name,x,z,w,h,rot,detail));for(int xx=x0;xx<x0+rw;xx++)for(int zz=z0;zz<z0+rh;zz++)occupied[xx,zz]=true;return true;
        }
        public void Validate()
        {
            var solid=(bool[,])occupied.Clone();foreach(var f in Fixtures)if(f.Detail)
            {int w=f.Rotation%2==0?f.Width:f.Depth,h=f.Rotation%2==0?f.Depth:f.Width;for(int x=f.X-(w-1)/2;x<f.X-(w-1)/2+w;x++)for(int z=f.Z-(h-1)/2;z<f.Z-(h-1)/2+h;z++)solid[x,z]=false;}
            bool Walk(int x,int z)=>Inside(x,z)&&IsDry(x,z)&&Walls[x,z]==null&&!solid[x,z];
            var reached=new bool[Width,Height];var queue=new Queue<(int X,int Z)>();queue.Enqueue((EntryX,EntryZ));reached[EntryX,EntryZ]=true;
            while(queue.Count>0){var c=queue.Dequeue();foreach(var d in new[]{(X:1,Z:0),(X:-1,Z:0),(X:0,Z:1),(X:0,Z:-1)}){int x=c.X+d.X,z=c.Z+d.Z;if(Walk(x,z)&&!reached[x,z]){reached[x,z]=true;queue.Enqueue((x,z));}}}
            foreach(int x in new[]{9,78,250,Width-13}){bool any=false;for(int z=28;z<=65;z++)any|=reached[x,z];if(!any)throw new InvalidOperationException("Underworld route disconnected at x="+x);}
            if(!reached[302,61])throw new InvalidOperationException("Underworld laboratory disconnected.");
            for(int x=286;x<=318;x++)for(int z=53;z<=91;z++)
                if(Walk(x,z)&&Floors[x,z] is (UnderworldFloor.Lab or UnderworldFloor.Service or UnderworldFloor.Hazard)&&!reached[x,z])
                    throw new InvalidOperationException("Isolated Underworld laboratory floor at "+x+","+z);
            foreach(var f in Fixtures)
            {
                bool interactive=f.DefName.Contains("Chest")||f.DefName.Contains("Archive")||f.DefName.Contains("Hellforge")||f.DefName.Contains("Draedon")||f.DefName=="RC_LabServer";
                if(!interactive)continue;
                bool access=false;int w=f.Rotation%2==0?f.Width:f.Depth,h=f.Rotation%2==0?f.Depth:f.Width;
                for(int x=f.X-(w-1)/2-1;x<=f.X-(w-1)/2+w;x++)for(int z=f.Z-(h-1)/2-1;z<=f.Z-(h-1)/2+h;z++)access|=Inside(x,z)&&reached[x,z];
                if(!access)throw new InvalidOperationException("Unreachable Underworld fixture: "+f.DefName+" at "+f.X+","+f.Z);
            }
            if(Fixtures.FindAll(f=>f.DefName=="RC_AshenChest").Count!=2||Fixtures.FindAll(f=>f.DefName=="RC_UnderworldLavaReservoir").Count!=2||Fixtures.FindAll(f=>f.DefName=="RC_UnderworldLabTurret").Count!=4||Fixtures.FindAll(f=>f.DefName=="RC_UnderworldHavocReactor").Count!=1||Fixtures.FindAll(f=>f.DefName=="RC_UnderworldLabBufferTank").Count!=1)throw new InvalidOperationException("Underworld landmark content missing.");
        }
    }
}
