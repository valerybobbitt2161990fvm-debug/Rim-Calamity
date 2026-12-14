using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    internal static class SunkenSeaLabGeneration
    {
        internal static void Generate(Map map, SunkenSeaLabLayout lab)
        {
            TerrainDef floor=DefDatabase<TerrainDef>.GetNamed("RC_LabFloor");
            TerrainDef service=DefDatabase<TerrainDef>.GetNamed("RC_LabServiceFloor");
            TerrainDef hazard=DefDatabase<TerrainDef>.GetNamed("RC_LabHazardFloor");
            TerrainDef water=DefDatabase<TerrainDef>.GetNamed("RC_SeaPool");
            ThingDef wall=DefDatabase<ThingDef>.GetNamed("RC_LabWall");
            ThingDef door=DefDatabase<ThingDef>.GetNamed("RC_LabDoor");
            ThingDef glass=DefDatabase<ThingDef>.GetNamed("RC_LabGlass");
            ThingDef warning=DefDatabase<ThingDef>.GetNamed("RC_LabWarning");
            for(int x=lab.OriginX;x<lab.OriginX+lab.Width;x++)
                for(int z=lab.OriginZ;z<lab.OriginZ+lab.Height;z++)
                {
                    byte tile=lab.Tiles[x,z];
                    if(tile==0) continue;
                    IntVec3 cell=new(x,0,z);
                    // New map generation only. Clear the reserved footprint before constructing.
                    foreach(Thing old in new List<Thing>(cell.GetThingList(map)))
                        if(old is not Pawn) old.Destroy(DestroyMode.Vanish);
                    bool nearWall=false;
                    foreach(IntVec3 offset in GenAdj.CardinalDirections)
                    {
                        IntVec3 c=cell+offset;
                        if(c.InBounds(map) && lab.Tiles[c.x,c.z] is 2 or 5) nearWall=true;
                    }
                    map.terrainGrid.SetTerrain(cell, tile==4?water:tile==6?hazard:nearWall?service:floor);
                    if(tile==2) SpawnStructure(wall,cell,map);
                    else if(tile==3) SpawnStructure(door,cell,map);
                    else if(tile==5) GenSpawn.Spawn(glass,cell,map);
                    else if(tile==6) GenSpawn.Spawn(warning,cell,map,new Rot4(lab.Rotation));
                }

            int archive=0;
            foreach(SunkenSeaLabPlacement placement in lab.Placements)
            {
                ThingDef def=DefDatabase<ThingDef>.GetNamed(placement.DefName);
                Thing thing=ThingMaker.MakeThing(def,def.MadeFromStuff?ThingDefOf.Steel:null);
                if(thing is SunkenSeaLabCache cache)
                    cache.InitializeContents(placement.DefName=="RC_LabArchive" ? (archive++==0?"schematic":"log") : "supplies");
                if(thing is Building_Turret) thing.SetFaction(Faction.OfAncientsHostile);
                GenSpawn.Spawn(thing,new IntVec3(placement.X,0,placement.Z),map,new Rot4(placement.Rotation));
            }

            // Roof the completed rooms only after their supporting walls are present.
            // The two outdoor courts and the surrounding cave keep their original sky access.
            for(int x=lab.OriginX;x<lab.OriginX+lab.Width;x++)
                for(int z=lab.OriginZ;z<lab.OriginZ+lab.Height;z++)
                    if(lab.Tiles[x,z]!=0) map.roofGrid.SetRoof(new IntVec3(x,0,z),RoofDefOf.RoofConstructed);
            map.GetComponent<OxygenMap>()?.RegisterLaboratory(lab);

            // The large observation basin contains real, mineable specimens.
            // Keep every sample two cells away from glass so none intersects the walkway.
            int sample=0;
            for(int x=lab.OriginX+2;x<lab.OriginX+lab.Width-2;x++)
                for(int z=lab.OriginZ+2;z<lab.OriginZ+lab.Height-2;z++)
                {
                    if(lab.Tiles[x,z]!=4 || (x+2*z)%9!=0) continue;
                    bool interior=true;
                    for(int dx=-1;dx<=1;dx++) for(int dz=-1;dz<=1;dz++)
                        if(lab.Tiles[x+dx,z+dz]!=4) interior=false;
                    if(!interior) continue;
                    string name=(sample++%3) switch {0=>"RC_SeaCrystalCluster",1=>"RC_SeaCoralBranch",_=>"RC_SeaCoralFan"};
                    GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed(name),new IntVec3(x,0,z),map);
                }
        }

        private static void SpawnStructure(ThingDef def, IntVec3 cell, Map map)
        {
            Thing structure=ThingMaker.MakeThing(def,def.MadeFromStuff?ThingDefOf.Steel:null);
            // Neutral doors use the native manual-open behavior; defensive guns alone are hostile.
            GenSpawn.Spawn(structure,cell,map);
        }
    }
}
