using System;
using System.Reflection;
using Verse;
namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class AstralHealthDamageRouting
    {
        static AstralHealthDamageRouting()=>LongEventHandler.ExecuteWhenFinished(Install);
        private static void Install()
        {
            try
            {
                Type harmony=null;
                foreach(Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                    if((harmony=assembly.GetType("HarmonyLib.Harmony",false))!=null)break;
                if(harmony==null)throw new InvalidOperationException("Required Harmony mod is not loaded");
                object service=Activator.CreateInstance(harmony,new object[]{"RimCalamity.AstramiliraBossHealth"});
                void Patch(MethodInfo target,string prefix)
                {
                    if(target==null)throw new MissingMethodException(prefix);
                    object processor=harmony.GetMethod("CreateProcessor",new[]{typeof(MethodBase)}).Invoke(service,new object[]{target});
                    processor.GetType().GetMethod("AddPrefix",new[]{typeof(MethodInfo)}).Invoke(processor,new object[]{typeof(AstralHealthDamageRouting).GetMethod(prefix)});
                    processor.GetType().GetMethod("Patch",Type.EmptyTypes).Invoke(processor,null);
                }
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
                Patch(typeof(DamageWorker_AddInjury).GetMethod("FinalizeAndAddInjury",flags,null,
                    new[]{typeof(Pawn),typeof(float),typeof(DamageInfo),typeof(DamageWorker.DamageResult)},null),nameof(FinalDamage));
                Patch(typeof(DamageWorker_AddInjury).GetMethod("FinalizeAndAddInjury",flags,null,
                    new[]{typeof(Pawn),typeof(Hediff_Injury),typeof(DamageInfo),typeof(DamageWorker.DamageResult)},null),nameof(FinalInjury));
                Patch(typeof(Pawn_HealthTracker).GetMethod(nameof(Pawn_HealthTracker.AddHediff),flags,null,
                    new[]{typeof(Hediff),typeof(BodyPartRecord),typeof(DamageInfo?),typeof(DamageWorker.DamageResult)},null),nameof(DirectInjury));

                Log.Message("[RC] Boss health pools route post-armor damage before body injuries");
            }
            catch(Exception error){Log.ErrorOnce("[RC] Cannot install boss-health routing: "+error.GetBaseException(),1958237);}
        }

        private static bool TryRoute(Pawn pawn,float amount,out float spent)
        {
            if(pawn is IBossHealthPool shared)
            {spent=shared.ReceiveBossDamage(amount);return true;}
            var optional = RaceBossIntegration.ApplyDamage?.Invoke(pawn, amount);
            if (optional.HasValue) { spent = optional.Value; return true; }
            spent=0f;return false;
        }
        private static bool Apply(Pawn pawn,float amount,DamageInfo dinfo,DamageWorker.DamageResult result,ref float damageDealt)
        {
            if(!TryRoute(pawn,amount,out float spent))return true;
            if(result!=null&&spent>0)
            {result.totalDamageDealt+=spent;result.wounded=true;result.AddPart(pawn,dinfo.HitPart);}
            damageDealt=spent;return false;
        }
        public static bool FinalDamage(Pawn __0,float __1,DamageInfo __2,DamageWorker.DamageResult __3,ref float __result)
        {
            return Apply(__0,__1,__2,__3,ref __result);
        }
        public static bool FinalInjury(Pawn __0,Hediff_Injury __1,DamageInfo __2,DamageWorker.DamageResult __3,ref float __result)
        {
            return Apply(__0,__1?.Severity??0f,__2,__3,ref __result);
        }
        public static bool DirectInjury(Pawn ___pawn,Hediff __0)
        {
            // Direct injury writers already supply their final severity; never add a native wound
            return __0 is not Hediff_Injury injury||!TryRoute(___pawn,injury.Severity,out _);
        }
    }
}
