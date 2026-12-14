using System;
using System.Globalization;
using System.Xml;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Retire the separate pylon project without leaving a hidden research node.
    // Merge old save entries before native Def resolution; a name alias alone
    // would create duplicate dictionary keys when both old projects are present.
    [StaticConstructorOnStartup]
    public static class AbyssResearchMigration
    {
        private const string Legacy = "RC_AbyssPylonResearch";
        private const string Combined = "RC_SlimeGodTaleResearch";

        static AbyssResearchMigration()
        {
            new Harmony("cross.rimcalamity.abyss.researchmigration").Patch(
                AccessTools.Method(typeof(ResearchManager), nameof(ResearchManager.ExposeData)),
                prefix: new HarmonyMethod(typeof(AbyssResearchMigration), nameof(BeforeLoad)));
        }

        private static void BeforeLoad()
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars || Scribe.loader?.curXmlParent is not XmlNode node) return;
            Merge(node["progress"]);
            Merge(node["techprints"]);
            Merge(node["knowledge"]);
            if (node["currentProj"] is XmlElement current && current.InnerText == Legacy)
                current.InnerText = Combined;
        }

        private static void Merge(XmlNode dictionary)
        {
            XmlNode keys = dictionary?["keys"], values = dictionary?["values"];
            if (keys == null || values == null || keys.ChildNodes.Count != values.ChildNodes.Count) return;
            int destination = -1;
            for (int i = 0; i < keys.ChildNodes.Count; i++)
                if (keys.ChildNodes[i].InnerText == Combined) { destination = i; break; }
            for (int i = keys.ChildNodes.Count - 1; i >= 0; i--)
            {
                if (keys.ChildNodes[i].InnerText != Legacy) continue;
                if (destination < 0)
                {
                    keys.ChildNodes[i].InnerText = Combined;
                    destination = i;
                    continue;
                }
                if (double.TryParse(values.ChildNodes[i].InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out double oldValue) &&
                    double.TryParse(values.ChildNodes[destination].InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out double newValue))
                    values.ChildNodes[destination].InnerText = Math.Max(oldValue, newValue).ToString("R", CultureInfo.InvariantCulture);
                keys.RemoveChild(keys.ChildNodes[i]);
                values.RemoveChild(values.ChildNodes[i]);
                if (i < destination) destination--;
            }
        }
    }
}
