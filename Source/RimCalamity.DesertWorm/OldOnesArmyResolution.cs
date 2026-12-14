using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class OldOnesArmyEvent
    {
        internal const float ExpansionSeconds = 1.8f, WhiteHoldSeconds = .15f, FadeSeconds = .75f;
        private float resolutionElapsed = -1f;
        private IntVec3 resolutionOrigin = IntVec3.Invalid;
        private OoaEventState pendingResult;
        private string pendingMessage;
        public bool Resolving => state == OoaEventState.Resolving;
        public bool ResolutionVisible => resolutionElapsed >= 0f;

        private void Finish(OoaEventState result, string message, bool announce)
        {
            if (finishing || Resolving) return;
            // Only actual victory/defeat uses the finale. Manual abandonment and
            // initialization errors still clean up directly without a misleading flash.
            if (announce && Active && result is OoaEventState.Victory or OoaEventState.Failed &&
                crystal?.Spawned == true && Find.CurrentMap == map)
            {
                pendingResult = result; pendingMessage = message;
                resolutionOrigin = crystal.Position; resolutionElapsed = 0f;
                state = OoaEventState.Resolving;
                return;
            }
            FinishImmediately(result, message, announce);
        }
        private void CompleteResolution()
        {
            if (!Resolving) return;
            FinishImmediately(pendingResult, pendingMessage, true);
            pendingMessage = null;
        }
        public override void MapComponentUpdate()
        {
            if (!ResolutionVisible) return;
            if (Find.CurrentMap != map)
            { CompleteResolution(); resolutionElapsed = -1f; return; }
            // Presentation time: readable at every game speed, and cannot get stuck
            // if the player's pause-on-threat preference pauses the game.
            resolutionElapsed += Mathf.Min(Time.unscaledDeltaTime, .1f);
            if (Resolving && resolutionElapsed >= ExpansionSeconds + WhiteHoldSeconds) CompleteResolution();
            if (resolutionElapsed >= ExpansionSeconds + WhiteHoldSeconds + FadeSeconds) resolutionElapsed = -1f;
        }
        private void ExposeResolution()
        {
            Scribe_Values.Look(ref resolutionElapsed, "ooaResolutionElapsed", -1f);
            Scribe_Values.Look(ref resolutionOrigin, "ooaResolutionOrigin", IntVec3.Invalid);
            Scribe_Values.Look(ref pendingResult, "ooaResolutionResult");
            Scribe_Values.Look(ref pendingMessage, "ooaResolutionMessage");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && Resolving)
            {
                if (!float.IsFinite(resolutionElapsed) || resolutionElapsed < 0f) resolutionElapsed = 0f;
                if (pendingResult is not (OoaEventState.Victory or OoaEventState.Failed)) pendingResult = OoaEventState.Failed;
            }
        }
        internal void DrawResolutionOverlay(Texture2D radialWhite)
        {
            if (!ResolutionVisible || !resolutionOrigin.IsValid || Find.Camera == null) return;
            float width = UI.screenWidth, height = UI.screenHeight;
            float fade = Mathf.Clamp01((resolutionElapsed - ExpansionSeconds - WhiteHoldSeconds) / FadeSeconds);
            Color previous = GUI.color;
            int previousDepth = GUI.depth;
            try
            {
                GUI.depth = -1000;
                GUI.color = new Color(1f, 1f, 1f, 1f - fade);
                if (resolutionElapsed >= ExpansionSeconds)
                {
                    GUI.DrawTexture(new Rect(0f, 0f, width, height), BaseContent.WhiteTex);
                    return;
                }
                Vector3 projected = Find.Camera.WorldToScreenPoint(resolutionOrigin.ToVector3Shifted());
                float x = projected.x / Prefs.UIScale, y = height - projected.y / Prefs.UIScale;
                float farX = Mathf.Max(Mathf.Abs(x), Mathf.Abs(width - x));
                float farY = Mathf.Max(Mathf.Abs(y), Mathf.Abs(height - y));
                float farthestCorner = Mathf.Sqrt(farX * farX + farY * farY);
                float progress = Mathf.Clamp01(resolutionElapsed / ExpansionSeconds);
                float radius = farthestCorner / .82f * Mathf.SmoothStep(0f, 1f, progress);
                if (radius > .1f) GUI.DrawTexture(new Rect(x - radius, y - radius, radius * 2f, radius * 2f), radialWhite);
            }
            finally { GUI.color = previous; GUI.depth = previousDepth; }
        }
    }

    [StaticConstructorOnStartup]
    public static class OldOnesArmyResolutionVisuals
    {
        private const int OverlayId = 827143691;
        private static readonly Texture2D radialWhite;
        private static readonly System.Action drawOverlay = DrawCurrentOverlay;
        static OldOnesArmyResolutionVisuals()
        {
            // One cached soft circular mask; no per-frame texture, mesh or particle allocation.
            const int size = 256;
            radialWhite = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + .5f) * 2f / size - 1f, dy = (y + .5f) * 2f / size - 1f;
                    float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.82f, 1f, Mathf.Sqrt(dx * dx + dy * dy)));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            radialWhite.SetPixels32(pixels); radialWhite.Apply(false, true);
            var harmony = new Harmony("cross.rimcalamity.ooa.resolution");
            harmony.Patch(AccessTools.Method(typeof(WindowStack), nameof(WindowStack.WindowStackOnGUI)),
                prefix: new HarmonyMethod(typeof(OldOnesArmyResolutionVisuals), nameof(QueueOverlay)));
            harmony.Patch(AccessTools.Method(typeof(Root), nameof(Root.OnGUI)),
                postfix: new HarmonyMethod(typeof(OldOnesArmyResolutionVisuals), nameof(AfterPlayUI)));
        }
        private static bool Visible => Current.ProgramState == ProgramState.Playing && !LongEventHandler.ShouldWaitForEvent &&
            Find.CurrentMap?.GetComponent<OldOnesArmyEvent>()?.ResolutionVisible == true;
        private static void QueueOverlay(WindowStack __instance)
        {
            if (Visible && UnityEngine.Event.current.type == EventType.Repaint)
                __instance.ImmediateWindow(OverlayId, new Rect(0f, 0f, UI.screenWidth, UI.screenHeight), WindowLayer.Super,
                    drawOverlay, doBackground: false, shadowAlpha: 0f);
        }
        private static void DrawCurrentOverlay() => Find.CurrentMap?.GetComponent<OldOnesArmyEvent>()?.DrawResolutionOverlay(radialWhite);
        private static void AfterPlayUI()
        {
            // Native GUI windows render above ordinary GUI textures, regardless of depth.
            // Use a short-lived immediate window and keep it above tooltips/dialogs too.
            if (Visible && UnityEngine.Event.current.type == EventType.Repaint) GUI.BringWindowToFront(-OverlayId);
        }
    }
}
