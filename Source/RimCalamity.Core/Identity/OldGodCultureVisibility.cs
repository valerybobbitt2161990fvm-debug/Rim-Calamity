using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class OldGodPrivateCulture : DefModExtension { }

    [StaticConstructorOnStartup]
    public static class OldGodCultureVisibility
    {
        static OldGodCultureVisibility() { LongEventHandler.ExecuteWhenFinished(Install); }
        public static bool IsPrivate(CultureDef culture)
            => culture?.GetModExtension<OldGodPrivateCulture>() != null;

        private static void Install()
        {
            try
            {
                Type harmony = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("HarmonyLib.Harmony", false)).FirstOrDefault(t => t != null);
                if (harmony == null) throw new InvalidOperationException("Harmony is required");
                object service = Activator.CreateInstance(harmony, new object[] { "RimCalamity.PrivateCultures" });
                void Patch(MethodBase target, string name, bool postfix)
                {
                    if (target == null) throw new MissingMethodException(name);
                    object processor = harmony.GetMethod("CreateProcessor", new[] { typeof(MethodBase) }).Invoke(service, new object[] { target });
                    processor.GetType().GetMethod(postfix ? "AddPostfix" : "AddPrefix", new[] { typeof(MethodInfo) })
                        .Invoke(processor, new object[] { typeof(OldGodCultureVisibility).GetMethod(name) });
                    processor.GetType().GetMethod("Patch", Type.EmptyTypes).Invoke(processor, null);
                }
                Patch(typeof(FloatMenu).GetConstructor(new[] { typeof(List<FloatMenuOption>), typeof(string), typeof(bool) }), nameof(FilterCultureMenu), false);
                Patch(typeof(IdeoManager).GetProperty("IdeosInViewOrder").GetMethod, nameof(FilterIdeoList), true);
                Patch(typeof(IdeoFoundation).GetMethod("RandomizeCulture", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), nameof(KeepRandomCulturePublic), true);
                Log.Message("[RC] Private boss cultures: developer-only selectors; excluded from ordinary random generation");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[RC] Cannot install private culture visibility: " + ex.GetBaseException(), 1958242);
            }
        }

        // The native ChooseCulture menu captures CultureDef in its action.
        // Only filter those options; keep the actual def database intact.
        public static void FilterCultureMenu(List<FloatMenuOption> __0)
        {
            if (Prefs.DevMode || __0 == null) return;
            __0.RemoveAll(option =>
            {
                object target = option.action?.Target;
                if (target == null) return false;
                return target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Any(field => field.FieldType == typeof(CultureDef) && IsPrivate(field.GetValue(target) as CultureDef));
            });
        }

        public static void FilterIdeoList(IdeoManager __instance, ref IEnumerable<Ideo> __result)
        {
            IEnumerable<Ideo> publicList = __result.Where(i => !(i is OldGodTemplateIdeo && i.hidden));
            __result = Prefs.DevMode
                ? publicList.Concat(__instance.IdeosListForReading.Where(i => i is OldGodTemplateIdeo && i.hidden)).Distinct()
                : publicList;
        }

        public static void KeepRandomCulturePublic(IdeoFoundation __instance, IdeoGenerationParms __0)
        {
            Ideo ideo = __instance.ideo;
            if (!IsPrivate(ideo?.culture)) return;
            if (__0.forFaction?.allowedCultures?.Contains(ideo.culture) == true) return;
            List<CultureDef> choices = DefDatabase<CultureDef>.AllDefsListForReading.Where(c => !IsPrivate(c)).ToList();
            if (choices.Count > 0) ideo.culture = choices.RandomElement();
        }
    }
}
