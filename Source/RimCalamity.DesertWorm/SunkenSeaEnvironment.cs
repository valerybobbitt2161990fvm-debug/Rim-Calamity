using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // A sea-lit cavern, rather than the vanilla pitch-dark underground weather.
    // SkyManager's target drives both the actual lighting material and game sky glow.
    [StaticConstructorOnStartup]
    internal static class SunkenSeaEnvironment
    {
        internal const float AmbientGlow = 1f;

        static SunkenSeaEnvironment()
        {
            var harmony = new Harmony("cross.rimcalamity.sunkenSea.environment");
            harmony.Patch(AccessTools.Method(typeof(SkyManager), "CurrentSkyTarget"),
                prefix: new HarmonyMethod(typeof(SunkenSeaEnvironment), nameof(SeaSky)));
            harmony.Patch(AccessTools.Method(typeof(GlowGrid), nameof(GlowGrid.GroundGlowAt)),
                postfix: new HarmonyMethod(typeof(SunkenSeaEnvironment), nameof(SeaGroundGlow)));
            harmony.Patch(AccessTools.Method(typeof(FogGrid), nameof(FogGrid.Refog)),
                prefix: new HarmonyMethod(typeof(SunkenSeaEnvironment), nameof(PreventRefog)));
        }

        internal static bool AppliesTo(Map map) => map?.Parent?.MapGeneratorDef?.defName == "RC_SunkenSeaMap";

        private static bool SeaSky(Map ___map, ref SkyTarget __result)
        {
            if (!AppliesTo(___map)) return true;
            __result = new SkyTarget(AmbientGlow, new SkyColorSet(
                new Color(0.94f, 1f, 1f, 1f),
                new Color(0.92f, 0.97f, 1f, 1f),
                new Color(0.96f, 1f, 1f, 1f), 1.05f), 1f, 0f);
            return false;
        }

        private static void SeaGroundGlow(Map ___map, bool ignoreSky, ref float __result)
        {
            // Keep pawn light perception consistent with the bright scenery, including roofs.
            if (!ignoreSky && AppliesTo(___map) && __result < AmbientGlow) __result = AmbientGlow;
        }

        private static bool PreventRefog(Map ___map) => !AppliesTo(___map);
    }

    // Listed in RC_SunkenSeaMap.customMapComponents. FillComponents also adds it to
    // already-saved maps when they load. No per-tick cell scan or global fog switch.
    public sealed class SunkenSeaEnvironmentComponent : CustomMapComponent
    {
        private bool seaFloraSeeded;
        private int seaFloraGenerationVersion;
        private int floraSeedAttempts;
        private int nextFloraSeedTick = -1;
        private SunkenSeaBubbles bubbles;
        private bool bubblesDisabled;

        public SunkenSeaEnvironmentComponent(Map map) : base(map) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref seaFloraSeeded, "seaFloraSeeded");
            Scribe_Values.Look(ref seaFloraGenerationVersion, "seaFloraGenerationVersion");
            // Bubbles are camera-local decoration, never saved as map things or state.
        }

        public override void FinalizeInit()
        {
            if (!SunkenSeaEnvironment.AppliesTo(map)) return;
            map.fogGrid.ClearAllFog();
            map.skyManager.ForceSetCurSkyGlow(SunkenSeaEnvironment.AmbientGlow);
            EnsureSeaFlora();
        }

        private void EnsureSeaFlora()
        {
            if (seaFloraGenerationVersion >= SunkenSeaFlora.GenerationVersion) return;
            nextFloraSeedTick = -1;
            floraSeedAttempts++;
            try
            {
                // Version 2 fills sparsely planted v29 maps too. Generate counts and
                // respects existing plants, so partially completed upgrades never duplicate.
                int planted = SunkenSeaFlora.Generate(map);
                int total = SunkenSeaFlora.CountExisting(map);
                if (total >= SunkenSeaFlora.MinimumDesiredCount(map))
                {
                    seaFloraSeeded = true;
                    seaFloraGenerationVersion = SunkenSeaFlora.GenerationVersion;
                    Log.Message("[Rim Calamity] Sunken Sea vegetation v" + seaFloraGenerationVersion +
                        " ready on map " + map.uniqueID + ": " + total + " plants (" + planted + " added).");
                    return;
                }
            }
            catch (System.Exception exception)
            {
                Log.ErrorOnce("[Rim Calamity] Sunken Sea vegetation placement deferred: " + exception,
                    unchecked(183622071 ^ map.uniqueID));
            }
            // An empty/unfinished map must not be marked complete. At most three
            // bounded attempts per load, then wait for a later map load to retry.
            if (floraSeedAttempts < 3)
                nextFloraSeedTick = Find.TickManager.TicksGame + (floraSeedAttempts == 1 ? 120 : 600);
        }

        public override void MapComponentTick()
        {
            if (nextFloraSeedTick >= 0 && Find.TickManager.TicksGame >= nextFloraSeedTick &&
                SunkenSeaEnvironment.AppliesTo(map)) EnsureSeaFlora();
        }

        public override void MapComponentUpdate()
        {
            if (bubblesDisabled || !SunkenSeaEnvironment.AppliesTo(map)) return;
            if (Find.CurrentMap != map || !RimWorld.Planet.WorldRendererUtility.DrawingMap)
            {
                bubbles?.Suspend();
                return;
            }
            try
            {
                (bubbles ??= new SunkenSeaBubbles(map)).UpdateAndDraw();
            }
            catch (System.Exception exception)
            {
                // A decorative effect must never turn a renderer problem into a red-log loop.
                bubblesDisabled = true;
                bubbles = null;
                Log.ErrorOnce("[Rim Calamity] Sunken Sea bubbles disabled: " + exception,
                    unchecked(183622051 ^ map.uniqueID));
            }
        }

        public override void MapRemoved()
        {
            bubbles = null;
            base.MapRemoved();
        }
    }
}
