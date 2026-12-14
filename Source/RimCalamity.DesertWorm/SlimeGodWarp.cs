using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class SlimeGodWarpSettings : DefModExtension
    {
        public int coreRotationTicks = 150;
        public int guardFadeOutTicks = 12;
        public int guardReformTicks = 12;
        public int groupReformTicks = 16;
    }

    public sealed partial class Thing_SlimeGodCore
    {
        private static readonly SlimeGodWarpSettings defaultWarp = new();
        private SlimeGodWarpSettings Warp => def.GetModExtension<SlimeGodWarpSettings>() ?? defaultWarp;
        private int GuardFadeOut => Mathf.Clamp(Warp.guardFadeOutTicks, 1, RecallTicks - 2);
        private int GuardReform => Mathf.Clamp(Warp.guardReformTicks, 1, RecallTicks - GuardFadeOut - 1);
        private int GroupWindupStart => GuardFadeOut + GuardReform;
        private int GroupReform => Mathf.Clamp(Warp.groupReformTicks, 1, FlankTicks);
        private bool hasRecallOrigins;
        private float firstRecallLift, secondRecallLift;
        private int blinkStarted = -1;
        private Vector3 blinkFrom, blinkTo;

        internal float CoreAngle(int now)
        {
            int period = Mathf.Max(1, Warp.coreRotationTicks);
            return ((now % period) * (360f / period) + thingIDNumber % 360) % 360f;
        }

        private Vector3 GatherOffset(Thing_SlimeGodPaladin p)
        {
            // Leave a sliver of each guardian visible behind the core when the three share a cell.
            return Vector3.right * ((p == first ? -1f : 1f) * Mathf.Min(.65f, p.BodyWidth * .23f));
        }

        internal Vector3 WarpDrawOffset(Thing_SlimeGodPaladin p, int now)
        {
            if (comboPhase == ComboPhase.Recall && hasRecallOrigins && now - phaseStart >= GuardFadeOut)
                return GatherOffset(p);
            if (comboPhase == ComboPhase.Flank && blinkStarted >= 0 && chargesFinished == 0)
                return GatherOffset(p) * (1f - Mathf.Clamp01((now - blinkStarted) / (float)FlankTicks));
            return Vector3.zero;
        }

        // Bodies compress to a fine seam at their old position, then expand from it at their new one.
        internal Vector2 WarpScale(Thing_SlimeGodPaladin p, int now)
        {
            float size;
            if (comboPhase == ComboPhase.Recall)
            {
                int age = now - phaseStart;
                if (age >= GroupWindupStart)
                    size = 1f - Mathf.SmoothStep(0f, 1f, (age - GroupWindupStart) / (float)(RecallTicks - GroupWindupStart));
                else if (p == null || !hasRecallOrigins) return Vector2.one;
                else if (age < GuardFadeOut)
                    size = 1f - Mathf.SmoothStep(0f, 1f, age / (float)GuardFadeOut);
                else size = Mathf.SmoothStep(0f, 1f, (age - GuardFadeOut) / (float)GuardReform);
            }
            else if (comboPhase == ComboPhase.Flank && blinkStarted >= 0 && now - blinkStarted < GroupReform)
                size = Mathf.SmoothStep(0f, 1f, (now - blinkStarted) / (float)GroupReform);
            else return Vector2.one;
            return new Vector2(size * size, size * (1.65f - .65f * size));
        }

        internal void DrawWarpEndpoints()
        {
            if (!Ready(first) || !Ready(second)) return;
            int now = Find.TickManager.TicksGame;
            if (comboPhase == ComboPhase.Recall)
            {
                int age = now - phaseStart;
                if (age < GroupWindupStart)
                {
                    if (!hasRecallOrigins) return; // Older saves have already placed both guardians on the core.
                    float departure = age / (GuardFadeOut + GuardReform * .5f);
                    if (departure < 1f)
                    {
                        DrawGuardPortal(first, firstOrigin, departure, false);
                        DrawGuardPortal(second, secondOrigin, departure, false);
                    }
                    if (age >= GuardFadeOut)
                    {
                        float arrival = (age - GuardFadeOut) / (float)GuardReform;
                        DrawGuardPortal(first, ground + GatherOffset(first), arrival, true);
                        DrawGuardPortal(second, ground + GatherOffset(second), arrival, true);
                    }
                }
                else
                {
                    float progress = (age - GroupWindupStart) / (float)(RecallTicks - GroupWindupStart);
                    DrawGroupPortal(ground, .80f * progress, false);
                }
            }
            else if (comboPhase == ComboPhase.Flank && blinkStarted >= 0)
            {
                float progress = (now - blinkStarted) / (float)GroupReform;
                if (progress >= 1f) return;
                DrawGroupPortal(blinkTo, progress, true);
                // Let the final curl at the empty origin dissipate while the bodies reappear.
                float wake = .80f + .20f * progress;
                if ((blinkFrom - blinkTo).sqrMagnitude > 1f)
                    DrawGroupPortal(blinkFrom, wake, false);
            }
        }

        private void DrawGroupPortal(Vector3 at, float progress, bool arriving)
        {
            // One shared rift for the travelling group. The individual colours already mark the recalls.
            float width = Mathf.Max(first.BodyWidth, second.BodyWidth);
            DrawPortal(at, width, SlimeWarpBody.Core, progress, arriving, thingIDNumber);
        }

        private void DrawGuardPortal(Thing_SlimeGodPaladin p, Vector3 at, float progress, bool arriving)
        {
            DrawPortal(at, p.BodyWidth, p.IsRed ? SlimeWarpBody.Crimson : SlimeWarpBody.Ebonian,
                progress, arriving, p.thingIDNumber);
        }

        private void DrawPortal(Vector3 at, float size, SlimeWarpBody body, float progress, bool arriving, int seed)
        {
            var cell = at.ToIntVec3();
            if (cell.InBounds(Map) && !cell.Fogged(Map))
                SlimeGodWarpDrawing.Draw(at, size, body, progress, arriving, seed);
        }
    }

    // A departure and arrival can be on different screens. Draw each endpoint independently of the core's sprite culling.
    public sealed class SlimeGodWarpOnMap : MapComponent
    {
        public SlimeGodWarpOnMap(Map map) : base(map) { }

        public override void MapComponentDraw()
        {
            var cores = map.listerThings.ThingsOfDef(SlimeGodEncounter.CoreDef);
            for (int i = 0; i < cores.Count; i++)
            {
                if (cores[i] is not Thing_SlimeGodCore core) continue;
                core.DrawWarpEndpoints();
                core.DrawComboWarnings();
            }
        }
    }
}
