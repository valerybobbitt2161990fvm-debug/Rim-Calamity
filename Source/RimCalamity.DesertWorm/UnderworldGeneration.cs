using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
namespace RimCalamity
{
    public sealed class GenStep_UnderworldLayout : GenStep
    {
        public override int SeedPart => 86239714;
        public override void Generate(Map map, GenStepParams parms)
        {
            if(map.Size.x!=UnderworldLayoutPlan.Width||map.Size.z!=UnderworldLayoutPlan.Height)
                throw new InvalidOperationException($"The Underworld requires a {UnderworldLayoutPlan.Width} x {UnderworldLayoutPlan.Height} map.");
            UnderworldLayoutPlan plan=UnderworldLayoutPlan.Create(Rand.Int);
            var terrain=new Dictionary<UnderworldFloor,TerrainDef>();
            foreach(UnderworldFloor f in Enum.GetValues(typeof(UnderworldFloor)))terrain[f]=DefDatabase<TerrainDef>.GetNamed(TerrainName(f));
            var fixtureSpace=new HashSet<IntVec3>();
            var fixtureDefs=new Dictionary<string,ThingDef>();
            // Check footprints before a fixture can wipe an adjacent wall.
            foreach(var fixture in plan.Fixtures)
            {
                ThingDef def=DefDatabase<ThingDef>.GetNamed(fixture.DefName);
                if(def.size.x!=fixture.Width||def.size.z!=fixture.Depth)
                    throw new InvalidOperationException("Underworld fixture size changed: "+def.defName+" expected "+fixture.Width+"x"+fixture.Depth+", actual "+def.size);
                fixtureDefs[def.defName]=def;
                foreach(IntVec3 c in GenAdj.OccupiedRect(new IntVec3(fixture.X,0,fixture.Z),new Rot4(fixture.Rotation),def.size))
                    if(!c.InBounds(map)||!fixtureSpace.Add(c)||plan.Walls[c.x,c.z]!=null||UnderworldLayoutPlan.IsLiquid(plan.Floors[c.x,c.z]))
                        throw new InvalidOperationException("Underworld fixture collision: "+def.defName+" at "+c);
            }
            var wallDefs=new Dictionary<string,ThingDef>();
            foreach(IntVec3 c in map.AllCells)
            {
                map.terrainGrid.SetTerrain(c,terrain[plan.Floors[c.x,c.z]]);
                string name=plan.Walls[c.x,c.z];if(name==null)continue;
                if(!wallDefs.TryGetValue(name,out ThingDef def)){def=DefDatabase<ThingDef>.GetNamed(name);wallDefs.Add(name,def);}
                Thing wall=Make(def);GenSpawn.Spawn(wall,c,map);
                if(plan.Ruined[c.x,c.z])wall.HitPoints=Math.Max(1,(int)(wall.MaxHitPoints*Rand.Range(.32f,.72f)));
                // Rock roofs stay over solid rock, never unsupported cave spans.
                if(name=="RC_UnderworldRock")map.roofGrid.SetRoof(c,RoofDefOf.RoofRockThick);
            }
            foreach(var fixture in plan.Fixtures)
            {
                var cell=new IntVec3(fixture.X,0,fixture.Z);
                Thing thing=Make(fixtureDefs[fixture.DefName]);GenSpawn.Spawn(thing,cell,map,new Rot4(fixture.Rotation));
                if(thing is Plant plant)plant.Growth=Rand.Range(.72f,1f);
            }
            foreach(IntVec3 c in map.AllCells)if(plan.Ruined[c.x,c.z]&&Rand.Chance(.28f))
                foreach(IntVec3 adjacent in GenAdjFast.AdjacentCells8Way(c))
                    if(adjacent.InBounds(map)&&adjacent.Standable(map)&&!fixtureSpace.Contains(adjacent)&&!UnderworldLayoutPlan.IsLiquid(plan.Floors[adjacent.x,adjacent.z])&&Rand.Chance(.22f))
                        FilthMaker.TryMakeFilth(adjacent,map,ThingDefOf.Filth_RubbleRock);
            MapGenerator.PlayerStartSpot=new IntVec3(UnderworldLayoutPlan.EntryX,0,UnderworldLayoutPlan.EntryZ);
            new GenStep_Fog().Generate(map,parms);
        }
        private static Thing Make(ThingDef def)=>ThingMaker.MakeThing(def,def.MadeFromStuff?GenStuff.DefaultStuffFor(def):null);
        private static string TerrainName(UnderworldFloor f)=>f switch
        {
            UnderworldFloor.Ash=>"RC_UnderworldAsh",UnderworldFloor.Basalt=>"RC_UnderworldBasalt",UnderworldFloor.Lava=>"RC_UnderworldLava",
            UnderworldFloor.Slag=>"RC_BrimstoneSlag",UnderworldFloor.Remains=>"RC_ScorchedRemains",UnderworldFloor.BrimstoneLava=>"RC_BrimstoneLava",
            UnderworldFloor.Obsidian=>"RC_ObsidianBrickFloor",UnderworldFloor.Hellstone=>"RC_HellstoneBrickFloor",UnderworldFloor.BrimstoneSlab=>"RC_BrimstoneSlabFloor",
            UnderworldFloor.Lab=>"RC_UnderworldLabFloor",UnderworldFloor.Service=>"RC_UnderworldLabServiceFloor",UnderworldFloor.Hazard=>"RC_LabHazardFloor",UnderworldFloor.Havocplate=>"RC_UnderworldHavocplate",
            _=>throw new ArgumentOutOfRangeException(nameof(f))
        };
    }
}
