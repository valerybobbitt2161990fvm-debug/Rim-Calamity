using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_EvilCavern : GenStep
    {
        public bool crimson;
        public override int SeedPart => crimson ? 202611071 : 202611072;
        public override void Generate(Map map,GenStepParams parms)
        {
            var layout=new EvilCavernLayout(map.Size.x,Rand.Int,crimson);
            TerrainDef floor=DefDatabase<TerrainDef>.GetNamed(crimson ? "RC_CrimsonFloor" : "RC_CorruptionFloor");
            ThingDef rock=DefDatabase<ThingDef>.GetNamed(crimson ? "RC_Crimstone" : "RC_Ebonstone");
            ThingDef ore=DefDatabase<ThingDef>.GetNamed(crimson ? "RC_MineableCrimtane" : "RC_MineableDemonite");
            var openCells=new List<IntVec3>();
            foreach(IntVec3 cell in map.AllCells)
            {
                map.terrainGrid.SetTerrain(cell,floor);
                if(!layout.Open[cell.x,cell.z])
                    GenSpawn.Spawn(layout.Ore[cell.x,cell.z]==1 ? ore : layout.Ore[cell.x,cell.z]==2 ? ThingDefOf.MineableSteel : rock,cell,map);
                else openCells.Add(cell);
            }
            IntVec3 entry=new(layout.EntryX,0,layout.EntryZ);
            MapGenerator.PlayerStartSpot=entry;
            Thing exit=GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("RC_EvilCavernExit"),entry,map);
            exit.SetFaction(Faction.OfPlayer);
            ThingDef seal=DefDatabase<ThingDef>.GetNamed(crimson ? "RC_CrimsonHeart" : "RC_ShadowOrb");
            foreach(var spot in layout.Seals) GenSpawn.Spawn(seal,new IntVec3(spot.x,0,spot.z),map);
            // Fauna receives only genuinely open cave cells; preserve the return landing apron.
            openCells.RemoveAll(cell=>cell.DistanceToSquared(entry)<144 || !cell.Standable(map) ||
                layout.Seals.Exists(p=>(p.x-cell.x)*(p.x-cell.x)+(p.z-cell.z)*(p.z-cell.z)<16));
            EvilCavernFauna.Populate(map,crimson,openCells);
        }

        public override void PostMapInitialized(Map map,GenStepParams parms) => map.fogGrid.ClearAllFog();
    }

    [StaticConstructorOnStartup]
    internal static class EvilCavernLighting
    {
        static EvilCavernLighting()
        {
            var h=new Harmony("cross.rimcalamity.evilcaverns.environment");
            h.Patch(AccessTools.Method(typeof(SkyManager),"CurrentSkyTarget"),prefix:new HarmonyMethod(typeof(EvilCavernLighting),nameof(CavernSky)));
            h.Patch(AccessTools.Method(typeof(GlowGrid),nameof(GlowGrid.GroundGlowAt)),postfix:new HarmonyMethod(typeof(EvilCavernLighting),nameof(CavernGlow)));
            h.Patch(AccessTools.Method(typeof(FogGrid),nameof(FogGrid.Refog)),prefix:new HarmonyMethod(typeof(EvilCavernLighting),nameof(PreventRefog)));
        }
        private static bool CavernSky(Map ___map,ref SkyTarget __result)
        {
            if(!EvilCavernUtility.AppliesTo(___map)) return true;
            bool red=EvilCavernUtility.IsCrimson(___map);
            Color ambient=red ? new Color(1f,.83f,.80f) : new Color(.88f,.83f,1f);
            __result=new SkyTarget(.65f,new SkyColorSet(ambient,Color.white,ambient,1f),1f,0f);
            return false;
        }
        private static void CavernGlow(Map ___map,bool ignoreSky,ref float __result)
        { if(!ignoreSky && EvilCavernUtility.AppliesTo(___map) && __result<.65f) __result=.65f; }
        private static bool PreventRefog(Map ___map) => !EvilCavernUtility.AppliesTo(___map);
    }

    public sealed class EvilCavernEnvironment : CustomMapComponent
    {
        public EvilCavernEnvironment(Map map):base(map) { }
        public override void FinalizeInit()
        {
            if(!EvilCavernUtility.AppliesTo(map)) return;
            map.fogGrid.ClearAllFog();
            map.skyManager.ForceSetCurSkyGlow(.65f);
        }
    }
}
