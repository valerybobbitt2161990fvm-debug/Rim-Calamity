using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity.Presentation
{
    // UI-only styling. Metadata remains plain text for filtering, sorting and saved mod lists.
    [StaticConstructorOnStartup]
    public static class CalamityModTitleStyle
    {
        private const string PackageId = "cross.rimcalamity";
        private const int AnimationFrames = 120;
        private const float CycleSeconds = 3f;
        private const int MaximumCachedTitles = 8;
        // The gold crest is narrow; most of the wave stays crimson, scarlet and rose.
        private static readonly float[] ColorStops = { 0f, .18f, .40f, .48f, .56f, .78f, 1f };
        private static readonly Color[] Palette =
        {
            new Color(195f / 255f, 45f / 255f, 80f / 255f),
            new Color(241f / 255f, 61f / 255f, 75f / 255f),
            new Color(242f / 255f, 115f / 255f, 179f / 255f),
            new Color(1f, 213f / 255f, 139f / 255f),
            new Color(1f, 98f / 255f, 76f / 255f),
            new Color(231f / 255f, 52f / 255f, 88f / 255f),
            new Color(195f / 255f, 45f / 255f, 80f / 255f)
        };
        // Registered packages get this animation; each keeps its own palette and frame cache.
        private static readonly Dictionary<string, TitleStyle> styles = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, TitleFrames> cachedTitles = new(StringComparer.Ordinal);
        [ThreadStatic] private static ModMetaData summaryMod;
        private static readonly Dictionary<Type, FieldInfo> summaryModFields = new();
        private static readonly MethodInfo truncate = AccessTools.Method(typeof(GenText), nameof(GenText.Truncate),
            new[] { typeof(string), typeof(float), typeof(Dictionary<string, string>) });
        private static readonly MethodInfo colorize = AccessTools.Method(typeof(CalamityModTitleStyle), nameof(ColorizeTitle));

        static CalamityModTitleStyle()
        {
            RegisterStyle(PackageId, ColorStops, Palette);
            // The standalone music pack is a sibling content mod; share the base crimson wave.
            RegisterStyle("cross.RimCalamity.MusicPack", ColorStops, Palette);
            var harmony = new Harmony("cross.rimcalamity.presentation.titles");
            Install(harmony, "DoModRow", nameof(RowTitles));
            Install(harmony, "DoModInfo", nameof(DetailTitle));
            InstallLoadingTitles(harmony);
        }

        // Expansions loaded after Rim Calamity can register their own title palette.
        public static void RegisterStyle(string packageId, float[] stops, Color[] palette)
        {
            if (string.IsNullOrEmpty(packageId) || stops == null || palette == null ||
                stops.Length < 2 || palette.Length != stops.Length)
                return;
            styles[packageId] = new TitleStyle(stops, palette);
        }

        private static void InstallLoadingTitles(Harmony harmony)
        {
            // Wrap the parent-created delegate instead of patching the native
            // card closure. Repatching that closure can invalidate other mods'
            // stateful transpilers when Harmony rebuilds the method body.
            MethodInfo parent = AccessTools.Method(typeof(ModSummaryWindow), "DrawContents");
            MethodInfo label = AccessTools.Method(typeof(Widgets), nameof(Widgets.Label),
                new[] { typeof(Rect), typeof(string) });
            if (parent == null || label == null)
            {
                Log.Warning("[Rim Calamity] Loading-title styling unavailable; keeping native card text.");
                return;
            }
            try
            {
                harmony.Patch(label, prefix: new HarmonyMethod(typeof(CalamityModTitleStyle), nameof(SummaryLabel)));
                harmony.Patch(parent, transpiler: new HarmonyMethod(typeof(CalamityModTitleStyle), nameof(WrapLoadingDrawers)));
            }
            catch (Exception exception)
            {
                Log.Warning("[Rim Calamity] Could not install loading-title styling: " + exception.Message);
            }
        }

        private static IEnumerable<CodeInstruction> WrapLoadingDrawers(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var matches = new List<int>();
            FieldInfo drawer = AccessTools.Field(typeof(GenUI.AnonymousStackElement), nameof(GenUI.AnonymousStackElement.drawer));
            MethodInfo wrap = AccessTools.Method(typeof(CalamityModTitleStyle), nameof(WrapSummaryDrawer));
            for (int i = 0; i < code.Count; i++)
                if (code[i].opcode == OpCodes.Stfld && Equals(code[i].operand, drawer)) matches.Add(i);
            // One expansion-card list and one mod-card list in the native parent.
            if (drawer == null || wrap == null || matches.Count != 2)
            {
                Log.Warning("[Rim Calamity] Unexpected loading-title parent layout; keeping native card text.");
                return code;
            }
            for (int n = matches.Count - 1; n >= 0; n--)
            {
                int index = matches[n];
                var call = new CodeInstruction(OpCodes.Call, wrap);
                call.labels.AddRange(code[index].labels);
                code[index].labels.Clear();
                call.blocks.AddRange(code[index].blocks);
                code[index].blocks.Clear();
                code.Insert(index, call);
            }
            return code;
        }

        private static Action<Rect> WrapSummaryDrawer(Action<Rect> original)
        {
            if (original?.Target == null) return original;
            Type type = original.Target.GetType();
            if (type.DeclaringType != typeof(ModSummaryWindow)) return original;
            if (!summaryModFields.TryGetValue(type, out FieldInfo field))
            {
                foreach (FieldInfo candidate in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (candidate.FieldType != typeof(ModMetaData)) continue;
                    if (field != null) { field = null; break; }
                    field = candidate;
                }
                summaryModFields.Add(type, field);
            }
            ModMetaData mod = field?.GetValue(original.Target) as ModMetaData;
            if (mod == null || !styles.ContainsKey(mod.PackageIdNonUnique))
                return original;
            return rect =>
            {
                ModMetaData previous = summaryMod;
                summaryMod = mod;
                try { original(rect); }
                finally { summaryMod = previous; }
            };
        }

        private static void SummaryLabel(ref string label)
        {
            if (summaryMod == null) return;
            label = ColorizeTitle(label, summaryMod);
        }

        private static void Install(Harmony harmony, string methodName, string transpilerName)
        {
            MethodInfo target = AccessTools.Method(typeof(Page_ModsConfig), methodName);
            if (target == null || truncate == null || colorize == null)
            {
                Log.Warning("[Rim Calamity] Title styling unavailable for " + methodName + "; keeping native text.");
                return;
            }
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(CalamityModTitleStyle), transpilerName));
            }
            catch (Exception exception)
            {
                Log.Warning("[Rim Calamity] Could not install title styling for " + methodName + ": " + exception.Message);
            }
        }

        private static IEnumerable<CodeInstruction> RowTitles(IEnumerable<CodeInstruction> instructions) =>
            InsertColorAfterTruncation(instructions, nameof(ModMetaData.ShortName), 2);

        private static IEnumerable<CodeInstruction> DetailTitle(IEnumerable<CodeInstruction> instructions) =>
            InsertColorAfterTruncation(instructions, nameof(ModMetaData.Name), 1);

        private static IEnumerable<CodeInstruction> InsertColorAfterTruncation(
            IEnumerable<CodeInstruction> instructions, string nameProperty, int expectedMatches)
        {
            var code = new List<CodeInstruction>(instructions);
            var matches = new List<int>();
            MethodInfo nameGetter = AccessTools.PropertyGetter(typeof(ModMetaData), nameProperty);
            for (int i = 0; i < code.Count; i++)
            {
                if (!code[i].Calls(truncate)) continue;
                // Verify the input is this row's name, rather than author/version/dependency text.
                for (int j = i - 1; j >= Math.Max(0, i - 8); j--)
                {
                    if (code[j].Calls(truncate)) break;
                    if (!code[j].Calls(nameGetter)) continue;
                    matches.Add(i);
                    break;
                }
            }
            if (matches.Count != expectedMatches)
            {
                Log.Warning("[Rim Calamity] Unexpected mod-title layout (" + nameProperty + ": " +
                    matches.Count + "); keeping native text for this view.");
                return code;
            }
            // Keep the original labels intact so other mods can wrap them independently.
            // Both configuration methods receive their metadata as argument 2.
            for (int n = matches.Count - 1; n >= 0; n--)
            {
                int index = matches[n] + 1;
                code.Insert(index, new CodeInstruction(OpCodes.Ldarg_2));
                code.Insert(index + 1, new CodeInstruction(OpCodes.Call, colorize));
            }
            return code;
        }

        internal static string ColorizeTitle(string text, ModMetaData mod)
        {
            if (mod == null || string.IsNullOrEmpty(text) || text.IndexOf('<') >= 0 || text.IndexOf('>') >= 0)
                return text;
            if (!styles.TryGetValue(mod.PackageIdNonUnique, out TitleStyle style))
                return text;

            string key = mod.PackageIdNonUnique + '\n' + text;
            if (!cachedTitles.TryGetValue(key, out TitleFrames title))
            {
                // Different truncation widths may produce variants; retain a bounded set only.
                if (cachedTitles.Count >= MaximumCachedTitles) cachedTitles.Clear();
                cachedTitles.Add(key, title = new TitleFrames(text));
            }
            int frame = Mathf.FloorToInt(Mathf.Repeat(Time.realtimeSinceStartup, CycleSeconds) *
                (AnimationFrames / CycleSeconds));
            frame = Math.Min(frame, AnimationFrames - 1);
            return title.Frames[frame] ??= BuildFrame(title, style, frame);
        }

        private static string BuildFrame(TitleFrames title, TitleStyle style, int frame)
        {
            var builder = new StringBuilder(title.Text.Length * 25);
            for (int i = 0; i < title.Elements.Length; i++)
            {
                int start = title.Elements[i];
                int length = (i + 1 < title.Elements.Length ? title.Elements[i + 1] : title.Text.Length) - start;
                if (length == 1 && char.IsWhiteSpace(title.Text[start]))
                {
                    builder.Append(title.Text[start]);
                    continue;
                }
                float phase = Mathf.Repeat(i * 0.09f - frame / (float)AnimationFrames, 1f);
                builder.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(style.Sample(phase))).Append('>');
                builder.Append(title.Text, start, length).Append("</color>");
            }
            return builder.ToString();
        }

        private sealed class TitleStyle
        {
            internal readonly float[] Stops;
            internal readonly Color[] Palette;

            internal TitleStyle(float[] stops, Color[] palette)
            {
                Stops = (float[])stops.Clone();
                Palette = (Color[])palette.Clone();
            }

            internal Color Sample(float phase)
            {
                int section = 0;
                while (section < Stops.Length - 2 && phase >= Stops[section + 1]) section++;
                float span = Stops[section + 1] - Stops[section];
                float blend = span > 0f ? (phase - Stops[section]) / span : 0f;
                blend = blend * blend * (3f - 2f * blend);
                return Color.Lerp(Palette[section], Palette[section + 1], blend);
            }
        }

        private sealed class TitleFrames
        {
            internal readonly string Text;
            internal readonly int[] Elements;
            internal readonly string[] Frames = new string[AnimationFrames];

            internal TitleFrames(string text)
            {
                Text = text;
                Elements = StringInfo.ParseCombiningCharacters(text);
            }
        }
    }
}
