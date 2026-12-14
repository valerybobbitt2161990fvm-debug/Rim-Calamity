using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // One hint per save: once a summoner plate exists, point the player at it
    // until they open the management window. The flag is scribed with the game,
    // so new saves see it again but repeated equips do not.
    public sealed class SummonerTutorial : GameComponent
    {
        private bool consumed;
        private static Texture2D arrow;

        public SummonerTutorial(Game game) { }

        public static SummonerTutorial Instance => Current.Game?.GetComponent<SummonerTutorial>();

        public static void ConsumeHint()
        {
            SummonerTutorial tutorial = Instance;
            if (tutorial != null) tutorial.consumed = true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref consumed, "rcSummonTutorialConsumed", false);
        }

        public override void GameComponentOnGUI()
        {
            if (consumed || Current.ProgramState != ProgramState.Playing ||
                Event.current == null || Event.current.type != EventType.Repaint) return;
            if (Find.Selector.SelectedPawns.Count != 1) return;
            Pawn pawn = Find.Selector.SelectedPawns[0];
            if (pawn == null || !pawn.IsColonist || !SummonerStatusUtility.Relevant(pawn)) return;
            if (!SummonerStatusGizmo.TryGetScreenRect(pawn, out Rect target)) return;
            DrawHint(target);
        }

        private static void DrawHint(Rect target)
        {
            var oldFont = Text.Font; var oldAnchor = Text.Anchor; var oldColor = GUI.color;
            try
            {
                float pulse = .55f + .45f * Mathf.PingPong(Time.realtimeSinceStartup * 1.5f, 1f);
                Color gold = new Color(1f, .82f, .32f, pulse);
                float width = Mathf.Min(360f, UI.screenWidth - 32f);
                const float boxHeight = 44f, arrowHeight = 44f;
                float center = Mathf.Clamp(target.center.x, width / 2f + 8f, UI.screenWidth - width / 2f - 8f);
                Rect box = new Rect(center - width / 2f, target.y - arrowHeight - boxHeight - 8f, width, boxHeight);
                Rect arrowRect = new Rect(center - 18f, box.yMax + 2f, 36f, arrowHeight);

                Widgets.DrawBoxSolid(box, new Color(.06f, .07f, .09f, .92f));
                Widgets.DrawBoxSolid(new Rect(box.x, box.y, box.width, 2f), gold);
                Widgets.DrawBoxSolid(new Rect(box.x, box.yMax - 2f, box.width, 2f), gold);
                Widgets.DrawBoxSolid(new Rect(box.x, box.y, 2f, box.height), gold);
                Widgets.DrawBoxSolid(new Rect(box.xMax - 2f, box.y, 2f, box.height), gold);

                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = Color.white;
                Widgets.Label(box, "RC_SummonerTutorialHint".Translate());

                GUI.color = new Color(1f, .82f, .32f, pulse);
                GUI.DrawTexture(arrowRect, ArrowTexture());
            }
            finally { Text.Font = oldFont; Text.Anchor = oldAnchor; GUI.color = oldColor; }
        }

        private static Texture2D ArrowTexture()
        {
            if (arrow != null) return arrow;
            const int w = 48, h = 80;
            arrow = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                // Texture rows run bottom-up: tip at the bottom, stem above.
                int half = y < 30 ? Mathf.RoundToInt(24f * (y / 29f)) : 7;
                for (int x = w / 2 - half; x <= w / 2 + half; x++)
                    if (x >= 0 && x < w) pixels[y * w + x] = new Color32(255, 255, 255, 255);
            }
            arrow.SetPixels32(pixels);
            arrow.Apply();
            return arrow;
        }
    }
}
