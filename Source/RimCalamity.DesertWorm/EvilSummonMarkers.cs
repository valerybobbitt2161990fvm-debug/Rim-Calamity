using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class EvilSummonMarkers : MapComponent
    {
        private const float MarkerSize = 34f;
        private const float ZoomThreshold = 22f;
        private static readonly Color BackingShadow = new Color32(10, 8, 13, 235);
        private static readonly Color HiveBorder = new Color32(215, 237, 110, 255);
        private static readonly Color HiveBacking = new Color32(51, 27, 76, 250);
        private static readonly Color CystBorder = new Color32(255, 145, 78, 255);
        private static readonly Color CystBacking = new Color32(76, 21, 27, 250);

        public EvilSummonMarkers(Map map) : base(map) { }

        public override void MapComponentOnGUI()
        {
            if (Find.CurrentMap != map || Current.ProgramState != ProgramState.Playing ||
                Event.current?.type != EventType.Repaint ||
                Find.World?.renderer is { wantedMode: not WorldRenderMode.None }) return;

            if (Find.CameraDriver.CurrentZoom != CameraZoomRange.Furthest)
            {
                Vector3 sample = map.Center.ToVector3Shifted();
                Vector2 cellWidth = UI.MapToUIPosition(sample + Vector3.right) -
                    UI.MapToUIPosition(sample);
                if (cellWidth.sqrMagnitude > ZoomThreshold * ZoomThreshold) return;
            }

            DrawObjects("RC_HiveTumor", HiveBorder, HiveBacking);
            DrawObjects("RC_PerforatorCyst", CystBorder, CystBacking);
        }

        private void DrawObjects(string defName, Color border, Color backing)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (def == null) return;
            foreach (Thing thing in map.listerThings.ThingsOfDef(def))
            {
                if (!thing.Spawned || thing.Position.Fogged(map)) continue;
                Vector2 position = UI.MapToUIPosition(thing.DrawPos);
                if (position.x < 0f || position.y < 0f ||
                    position.x >= UI.screenWidth || position.y >= UI.screenHeight) continue;

                var marker = new Rect(position.x - MarkerSize * .5f, position.y - MarkerSize * .5f,
                    MarkerSize, MarkerSize);
                Widgets.DrawBoxSolid(marker.ExpandedBy(2f), BackingShadow);
                Widgets.DrawBoxSolid(marker, border);
                Widgets.DrawBoxSolid(marker.ContractedBy(2f), backing);
                if (def.uiIcon == null || def.uiIcon == BaseContent.BadTex) continue;

                Color previous = GUI.color;
                try
                {
                    GUI.color = Color.white;
                    Widgets.DrawTextureFitted(marker.ContractedBy(4f), def.uiIcon, 1f);
                }
                finally { GUI.color = previous; }
            }
        }
    }
}
