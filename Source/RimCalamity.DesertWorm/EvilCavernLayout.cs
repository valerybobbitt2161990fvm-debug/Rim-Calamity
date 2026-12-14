using System;
using System.Collections.Generic;

namespace RimCalamity
{
    // A deterministic floor plan, independent of map/global game initialization.
    public sealed class EvilCavernLayout
    {
        public readonly int Size;
        public readonly bool Crimson;
        public readonly bool[,] Open;
        public readonly byte[,] Ore; // 0 ordinary rock, 1 dedicated ore, 2 compacted steel
        public readonly List<(int x, int z)> Seals = new();
        public int EntryX => Size / 2;
        public int EntryZ => 16;
        public int CenterX => Size / 2;
        public int CenterZ => Size / 2 + 4;

        public EvilCavernLayout(int size, int seed, bool crimson)
        {
            if (size < 120) throw new ArgumentOutOfRangeException(nameof(size));
            Size = size;
            Crimson = crimson;
            Open = new bool[size, size];
            Ore = new byte[size, size];
            var random = new Random(seed);
            if (crimson) MakeFingers(random); else MakeFissures(random);
            Disk(EntryX, EntryZ, 10, 9);
            Disk(CenterX, CenterZ, 26, 23);
            foreach (var seal in Seals) Disk(seal.x, seal.z, 9, 8);
            AddVeins(random);
        }

        private void MakeFingers(Random random)
        {
            Path(EntryX, EntryZ, CenterX, CenterZ, 9, 8);
            // Branches spread from a broad central cavity, like the fingers of a hand.
            var tips = new (int x, int z)[] {
                (30, Size-50), (50, Size-22), (CenterX, Size-18),
                (Size-42, Size-24), (Size-22, CenterZ+28),
                (Size-28, 58), (32, 57)
            };
            for(int i=0;i<tips.Length;i++)
            {
                var tip=tips[i];
                int x = tip.x + random.Next(-4, 5), z = tip.z + random.Next(-4, 5);
                int bend=random.Next(-18,19);
                Path(CenterX, CenterZ, x, z, random.Next(5, 8), bend);
                Disk(x, z, random.Next(10, 14), random.Next(9, 13));
                // Small lateral pockets preserve a ragged, excavated outline.
                double dx=x-CenterX,dz=z-CenterZ,length=Math.Sqrt(dx*dx+dz*dz);
                int midX=(int)Math.Round((CenterX+x)*.5-dz/length*bend);
                int midZ=(int)Math.Round((CenterZ+z)*.5+dx/length*bend);
                Disk(midX+random.Next(-4,5), midZ+random.Next(-4,5), 9, 7);
                if(i==0 || i==2 || i==5) Seals.Add((x,z));
            }
        }

        private void MakeFissures(Random random)
        {
            int[] columns = { 31, 65, CenterX, Size-65, Size-31 };
            for (int i = 0; i < columns.Length; i++)
            {
                int x = columns[i];
                double sway = random.Next(4, 9);
                for (int z = 17; z < Size-16; z++)
                {
                    int px = x + (int)Math.Round(Math.Sin(z*0.052+i*0.7)*sway);
                    Disk(px, z, i==2 ? 7 : 5, 4);
                }
            }
            foreach (int z in new[] { 38, 78, CenterZ, 143, Size-28 })
                Path(columns[0]-4, z, columns[columns.Length-1]+4, z+random.Next(-4,5), 5, random.Next(-5,6));
            Path(EntryX, EntryZ, CenterX, CenterZ, 7, 0);
            Seals.Add((31, Size-28)); Seals.Add((Size-31, 78)); Seals.Add((CenterX, Size-22));
            foreach (var p in Seals) Path(p.x, p.z, p.x, 143, 5, 0);
        }

        private void Path(int ax, int az, int bx, int bz, int radius, double bend)
        {
            double dx = bx-ax, dz = bz-az, length = Math.Sqrt(dx*dx+dz*dz);
            int steps = Math.Max(1, (int)Math.Ceiling(length*2));
            for (int s = 0; s <= steps; s++)
            {
                double t = s/(double)steps, offset = Math.Sin(t*Math.PI)*bend;
                int x = (int)Math.Round(ax+dx*t-(length>0 ? dz/length*offset : 0));
                int z = (int)Math.Round(az+dz*t+(length>0 ? dx/length*offset : 0));
                Disk(x,z,radius,radius);
            }
        }

        private void Disk(int cx, int cz, int rx, int rz)
        {
            for (int x = Math.Max(5,cx-rx); x <= Math.Min(Size-6,cx+rx); x++)
                for (int z = Math.Max(5,cz-rz); z <= Math.Min(Size-6,cz+rz); z++)
                    if ((x-cx)*(x-cx)/(double)(rx*rx)+(z-cz)*(z-cz)/(double)(rz*rz)<=1)
                        Open[x,z]=true;
        }

        private void AddVeins(Random random)
        {
            const int originalDedicatedVeins = 12;
            const int steelVeins = 3;
            const int extraDedicatedVeins = 12;
            var exposed = new List<(int x,int z)>();
            for (int x=8;x<Size-8;x++) for(int z=8;z<Size-8;z++)
                if (!Open[x,z] && (Open[x-1,z] || Open[x+1,z] || Open[x,z-1] || Open[x,z+1]))
                    exposed.Add((x,z));
            for(int i=exposed.Count-1;i>0;i--)
            { int j=random.Next(i+1); (exposed[i],exposed[j])=(exposed[j],exposed[i]); }
            var centers = new List<(int x,int z)>();
            foreach(var candidate in exposed)
            {
                if(centers.Exists(p=>(p.x-candidate.x)*(p.x-candidate.x)+(p.z-candidate.z)*(p.z-candidate.z)<225)) continue;
                centers.Add(candidate);
                // Keep the original deposits and RNG order, then add dedicated ore along more cave walls.
                bool steel = centers.Count > originalDedicatedVeins && centers.Count <= originalDedicatedVeins + steelVeins;
                byte oreType=(byte)(steel ? 2 : 1);
                int wanted=random.Next(6,11);
                // Grow only through solid cells. At least the first deposit face is mineable from the cave.
                var frontier=new List<(int x,int z)>{candidate};
                var seen=new HashSet<(int x,int z)>{candidate};
                for(int n=0;n<frontier.Count && wanted>0;n++)
                {
                    var p=frontier[n];
                    if(Open[p.x,p.z]) continue;
                    Ore[p.x,p.z]=oreType; wanted--;
                    int rotate=random.Next(4);
                    for(int d=0;d<4;d++)
                    {
                        int dir=(d+rotate)%4;
                        var next=(x:p.x+(dir==0?1:dir==1?-1:0),z:p.z+(dir==2?1:dir==3?-1:0));
                        if(next.x<6||next.z<6||next.x>=Size-6||next.z>=Size-6||Open[next.x,next.z]||!seen.Add(next)) continue;
                        frontier.Add(next);
                    }
                }
                if(centers.Count>=originalDedicatedVeins+steelVeins+extraDedicatedVeins) break;
            }
        }
    }
}
