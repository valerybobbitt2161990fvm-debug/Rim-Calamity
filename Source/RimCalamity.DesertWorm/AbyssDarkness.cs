using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Darkness is lighting, not exploration fog. The native Anomaly darkness
    // section already follows GlowGrid and rebuilds only changed light sections.
    // Do not install the original event: its exposure damage is not part of the Abyss.
    public sealed class AbyssDarkness : CustomMapComponent
    {
        private const int LightingVersion = 1;
        internal const float NativeBrightness = .06f;
        private static readonly ConditionalWeakTable<Map, AbyssDarkness> components = new();
        private int darknessLightingVersion;
        private bool ready;

        public AbyssDarkness(Map map) : base(map)
        {
            components.Remove(map);
            components.Add(map, this);
        }

        public bool Ready => ready;
        public bool UsesNativeDarkness => ready && ModsConfig.AnomalyActive;
        public float EnvironmentBrightness => UsesNativeDarkness ? NativeBrightness : 1f;

        // Diagnostic compatibility only; neither the renderer nor a tick calls this scan.
        public int VisibleCellCount
        {
            get
            {
                if (!ready) return 0;
                int count = 0;
                for (int i = 0; i < map.cellIndices.NumGridCells; i++)
                    if (!map.fogGrid.IsFogged(i)) count++;
                return count;
            }
        }

        internal static AbyssDarkness For(Map map) =>
            map != null && components.TryGetValue(map, out AbyssDarkness darkness) ? darkness : null;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref darknessLightingVersion, "darknessLightingVersion", 0);
        }

        public override void FinalizeInit()
        {
            if (!AbyssUtility.AppliesTo(map)) return;
            if (darknessLightingVersion < LightingVersion)
            {
                // Previous builds saved the moving sight circle into FogGrid.
                // Remove it once, including on freshly generated maps. Geography
                // remains revealed afterwards, as during native unnatural darkness;
                // actual visibility now comes from lamps and glowing terrain/plants.
                map.fogGrid.ClearAllFog();
                darknessLightingVersion = LightingVersion;
            }
            ready = true;
            map.skyManager.ForceSetCurSkyGlow(0f);
            // Map.FinalizeLoading has not created MapDrawer.sections yet.
            // Its subsequent initial section generation builds darkness meshes
            // with our patched brightness; dirtying them here is unnecessary.
        }

        // Portals call this even while paused. No pawn/LOS/fog scan or whole-map
        // mesh rebuild is needed on entry, exit, or movement any more.
        public void RefreshNow()
        {
            if (!AbyssUtility.AppliesTo(map)) return;
            if (!ready) FinalizeInit();
            else map.skyManager.ForceSetCurSkyGlow(0f);
        }

        public bool IsVisible(IntVec3 cell) => ready && cell.InBounds(map) && !map.fogGrid.IsFogged(cell);
    }

    [StaticConstructorOnStartup]
    internal static class AbyssDarknessPatches
    {
        private static readonly SkyColorSet FallbackSkyColors = new(
            new Color(.12f, .16f, .22f), Color.white, new Color(.20f, .24f, .30f), 1f);

        static AbyssDarknessPatches()
        {
            var harmony = new Harmony("cross.rimcalamity.abyss.darkness");
            harmony.Patch(AccessTools.Method(typeof(SkyManager), "CurrentSkyTarget"),
                prefix: new HarmonyMethod(typeof(AbyssDarknessPatches), nameof(DeepSky)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(GameConditionManager), nameof(GameConditionManager.MapBrightness)),
                prefix: new HarmonyMethod(typeof(AbyssDarknessPatches), nameof(DeepBrightness)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(GameConditionManager), nameof(GameConditionManager.DarknessVisible)),
                prefix: new HarmonyMethod(typeof(AbyssDarknessPatches), nameof(ShowDeepDarkness)));
        }

        private static bool DeepSky(Map ___map, ref SkyTarget __result)
        {
            if (!AbyssUtility.AppliesTo(___map)) return true;
            // The normal lighting overlay remains in charge of lamp colours and
            // falloff. Without Anomaly we use its darker night palette directly,
            // and never instantiate or load DLC-only darkness materials.
            SkyColorSet colors = ModsConfig.AnomalyActive
                ? GameCondition_NoSunlight.EclipseSkyColors : FallbackSkyColors;
            __result = new SkyTarget(0f, colors, 1f, 0f);
            return false;
        }

        private static bool DeepBrightness(GameConditionManager __instance, ref float __result)
        {
            if (!ModsConfig.AnomalyActive || !AbyssUtility.AppliesTo(__instance.ownerMap)) return true;
            __result = AbyssDarkness.NativeBrightness;
            return false;
        }

        private static bool ShowDeepDarkness(GameConditionManager __instance, ref bool __result)
        {
            if (!ModsConfig.AnomalyActive || !AbyssUtility.AppliesTo(__instance.ownerMap)) return true;
            __result = DebugViewSettings.drawDarknessOverlay;
            return false;
        }
    }
}
