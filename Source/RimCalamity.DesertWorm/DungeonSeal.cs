using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class DungeonSeal
    {
        static DungeonSeal()
        {
            var h=new Harmony("cross.rimcalamity.dungeonMasonry");
            void Before(System.Type type,string name,string hook)=>h.Patch(AccessTools.DeclaredMethod(type,name),
                prefix:new HarmonyMethod(typeof(DungeonSeal),hook));
            void After(System.Type type,string name,string hook)=>h.Patch(AccessTools.DeclaredMethod(type,name),
                postfix:new HarmonyMethod(typeof(DungeonSeal),hook));
            Before(typeof(Thing),nameof(Thing.TakeDamage),nameof(Damage));
            After(typeof(Building),nameof(Building.DeconstructibleBy),nameof(Deconstruct));
            Before(typeof(JobDriver_Deconstruct),"FinishedRemoving",nameof(FinishRemoving));
            Before(typeof(JobDriver_Uninstall),"FinishedRemoving",nameof(FinishRemoving));
            Before(typeof(WorkGiver_Uninstall),nameof(WorkGiver_Uninstall.HasJobOnThing),nameof(UninstallJob));
            Before(typeof(WorkGiver_ConstructDeliverResources),"InstallJob",nameof(InstallJob));
            Before(typeof(Mineable),nameof(Mineable.DestroyMined),nameof(Mine));
            Before(typeof(JobDriver_Mine),"DoDamage",nameof(MiningStrike));
            After(typeof(Designator_Mine),nameof(Designator_Mine.CanDesignateCell),nameof(DesignateStone));
            After(typeof(Designator_Uninstall),nameof(Designator_Uninstall.CanDesignateThing),nameof(DesignateThing));
            After(typeof(Designator_Smooth),nameof(Designator_Smooth.CanDesignateCell),nameof(DesignateStone));
            After(typeof(TerrainGrid),nameof(TerrainGrid.CanRemoveTopLayerAt),nameof(CanRemove));
            Before(typeof(TerrainGrid),nameof(TerrainGrid.RemoveTopLayer),nameof(RemoveFloor));
            Before(typeof(RoofGrid),nameof(RoofGrid.SetRoof),nameof(ChangeRoof));
            After(typeof(GenConstruct),nameof(GenConstruct.CanPlaceBlueprintAt),nameof(CanPlace));
        }
        private static bool Cursed(Map map)=>map?.Parent is DungeonSite && !SkeletronProgression.Defeated;
        private static bool Sealed(Thing thing)=>thing is Building && Cursed(thing.Map) &&
            (thing.Faction!=Faction.OfPlayer || thing.def.defName.StartsWith("RC_Dungeon",System.StringComparison.Ordinal) ||
            (thing.def.defName is "Column" or "Bed" or "Stool" or "Sarcophagus") && Floor(thing.Map,thing.Position));
        private static bool Floor(Map map,IntVec3 c)=>Cursed(map) && c.InBounds(map) &&
            c.GetTerrain(map).defName.StartsWith("RC_Dungeon",System.StringComparison.Ordinal);
        private static bool Damage(Thing __instance,ref DamageWorker.DamageResult __result)
        {
            if(!Sealed(__instance) && !(__instance is Pawn pawn && DungeonOldMan.IsKeeper(pawn))) return true;
            __result=new DamageWorker.DamageResult();
            return false;
        }
        private static void Deconstruct(Building __instance,ref AcceptanceReport __result)
        { if(Sealed(__instance)) __result="RC_DungeonSealIntact".Translate().ToString(); }
        private static bool FinishRemoving(Verse.AI.JobDriver __instance)=>!Sealed(__instance.job.targetA.Thing);
        private static bool UninstallJob(Thing __1)=>!Sealed(__1);
        private static bool InstallJob(Blueprint_Install __1)=>!Sealed(__1.MiniToInstallOrBuildingToReinstall);
        private static bool Mine(Mineable __instance)=>!Sealed(__instance);
        private static bool MiningStrike(Thing __0)=>!Sealed(__0);
        private static void DesignateStone(Designator __instance,IntVec3 __0,ref AcceptanceReport __result)
        {
            var map=__instance.Map;
            if(Cursed(map) && __0.InBounds(map) && (Sealed(__0.GetEdifice(map)) || Floor(map,__0)))
                __result="RC_DungeonSealIntact".Translate().ToString();
        }
        private static void DesignateThing(Thing __0,ref AcceptanceReport __result)
        { if(Sealed(__0)) __result="RC_DungeonSealIntact".Translate().ToString(); }
        private static bool RemoveFloor(Map ___map,IntVec3 __0)=>!Floor(___map,__0);
        private static bool ChangeRoof(Map ___map,IntVec3 __0,RoofDef __1)=>
            __1!=null || !Floor(___map,__0) || !__0.Roofed(___map);
        private static void CanRemove(Map ___map,IntVec3 __0,ref bool __result)
        { if(__result && Floor(___map,__0)) __result=false; }
        private static void CanPlace(BuildableDef __0,IntVec3 __1,Map __3,Thing __5,Thing __6,ref AcceptanceReport __result)
        {
            if((__0 is TerrainDef && Floor(__3,__1)) || (__5==__6 && Sealed(__6)))
                __result="RC_DungeonSealIntact".Translate().ToString();
        }
    }
}
