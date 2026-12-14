using System;
using System.Collections.Generic;
using System.Xml;
using HarmonyLib;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class LegacyIdentity
    {
        private const string OldCoreNamespace = "HuntOfRimGods.";
        private const string NewCoreNamespace = "RimCalamity.";
        private const string OldPackageId = "cross.HuntOfRimGods.Core";
        private const string NewPackageId = "cross.RimCalamity";

        static LegacyIdentity()
        {
            var gameAssembly = typeof(Scribe).Assembly;
            var typeResolver = AccessTools.DeclaredMethod(gameAssembly.GetType("Verse.BackCompatibility"),
                "GetBackCompatibleType", new[] { typeof(Type), typeof(string), typeof(XmlNode) });
            var modListsMatch = AccessTools.DeclaredMethod(gameAssembly.GetType("Verse.ScribeMetaHeaderUtility"),
                "ModListsMatch", new[] { typeof(List<string>), typeof(List<string>) });
            if (typeResolver == null || modListsMatch == null)
            {
                Log.Error("[Rim Calamity] Could not locate the save compatibility hooks for the former mod identity.");
                return;
            }

            var harmony = new Harmony("cross.rimcalamity.legacyIdentity");
            harmony.Patch(typeResolver, prefix: new HarmonyMethod(typeof(LegacyIdentity), nameof(ResolveLegacyType)));
            harmony.Patch(modListsMatch, prefix: new HarmonyMethod(typeof(LegacyIdentity), nameof(AliasLegacyPackageId)));
            if (!ModsConfig.IsActive("cross.OldGodsOfCalamity"))
            {
                var skipEmptyComponents = new HarmonyMethod(typeof(LegacyIdentity), nameof(SkipEmptyRaceComponents));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Game), "ExposeSmallComponents"), prefix: skipEmptyComponents);
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Map), "ExposeComponents"), prefix: skipEmptyComponents);
            }
        }

        // Before the split these components were written to every map and game, even when
        // no crossover had ever run. Discard only their known empty representation.
        private static void SkipEmptyRaceComponents()
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars ||
                Scribe.loader.curXmlParent?["components"] is not XmlElement components) return;
            for (XmlNode entry = components.LastChild; entry != null;)
            {
                XmlNode previous = entry.PreviousSibling;
                string type = entry.Attributes?["Class"]?.Value;
                string name = type?.StartsWith(OldCoreNamespace, StringComparison.Ordinal) == true
                    ? type.Substring(OldCoreNamespace.Length)
                    : type?.StartsWith(NewCoreNamespace, StringComparison.Ordinal) == true
                        ? type.Substring(NewCoreNamespace.Length) : null;
                if (entry.Name == "li" && name != null)
                {
                    bool empty = name switch
                    {
                        "OldGodRiftMouseControls" or "AstralConstellationShieldMap" => !entry.HasChildNodes,
                        "OldGodAstralArrivalMap" => IsEmptyList(entry, "astralArrivalPresentations"),
                        "OldGodAstralDeathNebulaMap" => IsEmptyList(entry, "astralDeathNebulas"),
                        _ => false
                    };
                    if (empty) components.RemoveChild(entry);
                }
                entry = previous;
            }
        }

        private static bool IsEmptyList(XmlNode component, string field) =>
            !component.HasChildNodes || (component.ChildNodes.Count == 1 &&
                component.FirstChild.Name == field && !component.FirstChild.HasChildNodes);

        private static bool ResolveLegacyType(Type __0, string __1, XmlNode __2, ref Type __result)
        {
            // Existing rainforests saved their landmark as a plain Building.
            if (__1 is "Building" or "Verse.Building" &&
                __2?["def"]?.InnerText == "RC_LivingMahoganyTree" &&
                (__0 == null || __0.IsAssignableFrom(typeof(LivingMahoganyPortal))))
            {
                __result = typeof(LivingMahoganyPortal);
                return false;
            }

            if (__1 == null || !__1.StartsWith(OldCoreNamespace, StringComparison.Ordinal)) return true;

            var renamed = AccessTools.TypeByName(NewCoreNamespace + __1.Substring(OldCoreNamespace.Length));
            if (renamed == null || (__0 != null && !__0.IsAssignableFrom(renamed))) return true;

            __result = renamed;
            return false;
        }

        private static void AliasLegacyPackageId(ref List<string> __0, List<string> __1)
        {
            if (__0 == null || __1 == null || __0.Count != __1.Count) return;

            List<string> aliased = null;
            for (int i = 0; i < __0.Count; i++)
            {
                if (!string.Equals(__0[i], OldPackageId, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(__1[i], NewPackageId, StringComparison.OrdinalIgnoreCase)) continue;

                aliased ??= new List<string>(__0);
                aliased[i] = __1[i];
            }

            if (aliased != null) __0 = aliased;
        }
    }
}
