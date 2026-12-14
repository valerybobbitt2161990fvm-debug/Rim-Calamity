using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // RC框架·盗贼潜伏UI：殖民者脚下潜伏值条 + 选中时一键切换「潜伏蓄力模式」命令按钮
    [StaticConstructorOnStartup]
    public static class RogueStealthUI
    {
        private static readonly Color FrameColor = new Color(.08f, .06f, .12f, .94f);
        private static readonly Color TrimChargingColor = new Color(.44f, .36f, .68f, .95f);
        private static readonly Color TrimReadyColor = new Color(.96f, .80f, .28f, 1f);
        private static readonly Color TrackColor = new Color(.14f, .11f, .22f, .92f);
        private static readonly Color FillLowColor = new Color(.40f, .34f, .86f, 1f);
        private static readonly Color FillHighColor = new Color(.62f, .52f, .98f, 1f);
        private static readonly Color ReadyGoldColor = new Color(.98f, .82f, .30f, 1f);
        private static readonly Color ReadyVioletColor = new Color(.84f, .54f, 1f, 1f);

        static RogueStealthUI()
        {
            var harmony = new Harmony("cross.rimcalamity.roguestealth.ui");
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DrawGUIOverlay)),
                postfix: new HarmonyMethod(typeof(RogueStealthUI), nameof(AfterOverlay)));
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.GetGizmos)),
                postfix: new HarmonyMethod(typeof(RogueStealthUI), nameof(AfterGizmos)));
        }

        private static bool ShouldDraw(Pawn pawn, out Hediff_RogueStealth stealth)
        {
            stealth = null;
            if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Faction != Faction.OfPlayer) return false;
            if (pawn.Position.Fogged(pawn.Map)) return false;
            stealth = RogueStealthUtility.GetStealthHediff(pawn);
            return stealth != null && stealth.MaxStealth > 0f;
        }

        private static void AfterOverlay(Pawn __instance)
        {
            if (!ShouldDraw(__instance, out Hediff_RogueStealth stealth)) return;
            DrawStealthBar(__instance, stealth, BarRect(__instance));
        }

        // 固定像素尺寸并锚定在殖民者名字标签正下方，不随镜头缩放变形或遮挡腰带与姓名
        private static Rect BarRect(Pawn pawn)
        {
            const float width = 46f;
            const float height = 6.5f;
            Vector2 labelPos = GenMapUI.LabelDrawPosFor(pawn, -.6f);
            float y = labelPos.y + 19f;
            return new Rect(labelPos.x - width * .5f, y, width, height);
        }

        private static void DrawStealthBar(Pawn pawn, Hediff_RogueStealth stealth, Rect outer)
        {
            bool ready = stealth.IsFull;
            float fill = stealth.FillPercent;
            float pulse = ready ? .5f + .5f * Mathf.Sin(Time.realtimeSinceStartup * 6.5f) : 0f;

            Widgets.DrawBoxSolid(outer, ready ? Color.Lerp(TrimReadyColor, Color.white, pulse * .35f) : TrimChargingColor);
            float border = Mathf.Clamp(outer.height * .16f, 1f, 1.5f);
            Rect frame = outer.ContractedBy(border);
            Widgets.DrawBoxSolid(frame, FrameColor);
            Rect inner = frame.ContractedBy(Mathf.Min(1f, border * .65f));
            Widgets.DrawBoxSolid(inner, TrackColor);

            if (fill > .005f)
            {
                Rect bar = new Rect(inner.x, inner.y, inner.width * fill, inner.height);
                Color barCol = ready
                    ? Color.Lerp(ReadyGoldColor, ReadyVioletColor, pulse * .45f)
                    : Color.Lerp(FillLowColor, FillHighColor, fill);
                Widgets.DrawBoxSolid(bar, barCol);
                if (bar.height >= 3f)
                    Widgets.DrawBoxSolid(new Rect(bar.x, bar.y, bar.width, 1f), new Color(1f, 1f, 1f, ready ? .65f : .35f));
            }

            Rect tipRect = outer.ExpandedBy(4f);
            if (Mouse.IsOver(tipRect))
            {
                string state = ready
                    ? "RC_RogueStealthReady".Translate().ToString()
                    : "RC_RogueStealthCharging".Translate(Mathf.RoundToInt(fill * 100f)).ToString();
                TooltipHandler.TipRegion(tipRect, "RC_RogueStealthBarTip".Translate(
                    pawn.LabelShort,
                    Mathf.FloorToInt(stealth.CurrentStealth),
                    Mathf.RoundToInt(stealth.MaxStealth),
                    state,
                    stealth.DamageMultiplier.ToString("F2"),
                    stealth.ArmorPenBonus.ToStringPercent("F0"),
                    stealth.StandRegenPerSec.ToString("F1"),
                    stealth.MoveRegenPerSec.ToString("F1")));
            }
        }

        private static void AfterGizmos(Pawn __instance, ref IEnumerable<Gizmo> __result) =>
            __result = Append(__instance, __result);

        private static IEnumerable<Gizmo> Append(Pawn pawn, IEnumerable<Gizmo> original)
        {
            foreach (Gizmo g in original) yield return g;
            if (pawn == null || !pawn.Spawned || !pawn.IsColonistPlayerControlled) yield break;
            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(pawn);
            if (stealth == null) yield break;

            ThingDef iconDef = stealth.ActiveSet?.pieces?.Count > 0 ? stealth.ActiveSet.pieces[0] : null;
            Texture2D icon = iconDef?.uiIcon ?? BaseContent.BadTex;
            yield return new Command_Toggle
            {
                defaultLabel = "RC_RogueHoldStealthLabel".Translate(),
                defaultDesc = "RC_RogueHoldStealthDesc".Translate(
                    stealth.DamageMultiplier.ToString("F2"),
                    stealth.ArmorPenBonus.ToStringPercent("F0")),
                icon = icon,
                isActive = () => stealth.HoldForFullStealth,
                toggleAction = () => stealth.HoldForFullStealth = !stealth.HoldForFullStealth
            };
        }
    }
}
