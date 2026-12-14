using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    public static class OxygenUI
    {
        static OxygenUI()
        {
            var harmony = new Harmony("cross.rimcalamity.oxygen.ui");
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DrawGUIOverlay)),
                postfix: new HarmonyMethod(typeof(OxygenUI), nameof(AfterOverlay)));
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.GetGizmos)),
                postfix: new HarmonyMethod(typeof(OxygenUI), nameof(AfterGizmos)));
        }
        public static bool ShouldDraw(Pawn pawn) => pawn != null && !pawn.Dead && pawn.IsColonist && pawn.Faction == Faction.OfPlayer &&
            OxygenUtility.NeedsAir(pawn) && OxygenUtility.IsOxygenMap(pawn.MapHeld);
        private static void AfterOverlay(Pawn __instance)
        {
            if (!__instance.Spawned || __instance.Position.Fogged(__instance.Map)) return;
            bool drawSelf = ShouldDraw(__instance);
            Pawn carried = __instance.carryTracker?.CarriedThing as Pawn;
            bool drawCarried = ShouldDraw(carried);
            if (!drawSelf && !drawCarried) return;
            if (drawSelf) DrawBar(__instance, BarRect(__instance, 0));
            if (drawCarried) DrawBar(carried, BarRect(__instance, drawSelf ? 1 : 0));
        }
        private static Rect BarRect(Pawn carrier, int column)
        {
            // Measure one projected map cell, so size AND offset follow the pawn
            // through camera zoom. Divide by UI scale only to obtain GUI units.
            Vector3 center = Find.Camera.WorldToScreenPoint(carrier.DrawPos);
            Vector3 beside = Find.Camera.WorldToScreenPoint(carrier.DrawPos + Vector3.right);
            float cell = Mathf.Abs(beside.x - center.x) / Prefs.UIScale;
            float height = .85f * cell;
            return new Rect(center.x / Prefs.UIScale + (.55f + column * .22f) * cell,
                UI.screenHeight - center.y / Prefs.UIScale - .15f * cell - height * .5f, .14f * cell, height);
        }
        private static void DrawBar(Pawn pawn, Rect outer)
        {
            float oxygen = OxygenUtility.Oxygen(pawn);
            Widgets.DrawBoxSolid(outer, new Color(.87f, .96f, 1f, .95f));
            float border = Mathf.Min(1f, outer.width * .2f);
            Rect inner = outer.ContractedBy(border);
            Widgets.DrawBoxSolid(inner, new Color(.07f, .16f, .24f, .95f));
            Rect fill = new Rect(inner.x, inner.yMax - inner.height * oxygen, inner.width, inner.height * oxygen);
            Widgets.DrawBoxSolid(fill, new Color(.22f, .7f, 1f, 1f));
            if (fill.height > border) Widgets.DrawBoxSolid(new Rect(fill.x, fill.y, fill.width, border), Color.white);
            if (Mouse.IsOver(outer.ExpandedBy(4f)))
                TooltipHandler.TipRegion(outer.ExpandedBy(4f), "RC_OxygenBarTip".Translate(pawn.LabelShort, oxygen.ToStringPercent(),
                    OxygenUtility.GraceTicks(pawn) > 0 ? "RC_OxygenGrace".Translate(Mathf.CeilToInt(OxygenUtility.GraceTicks(pawn) / 60f)).ToString() :
                    OxygenUtility.Supplied(pawn) || OxygenUtility.CurrentLayer(pawn) == 0 && OxygenUtility.RestingWithCrest(pawn) ? "RC_OxygenRestoring".Translate().ToString() :
                        "RC_OxygenRemaining".Translate(Mathf.CeilToInt(OxygenUtility.RemainingTicks(pawn) / 60f)).ToString()));
        }
        private static void AfterGizmos(Pawn __instance, ref IEnumerable<Gizmo> __result) => __result = Append(__instance, __result);
        private static IEnumerable<Gizmo> Append(Pawn pawn, IEnumerable<Gizmo> original)
        {
            foreach (Gizmo gizmo in original) yield return gizmo;
            if (!ShouldDraw(pawn) || !pawn.Spawned || !pawn.IsColonistPlayerControlled) yield break;
            var command = new Command_Action
            {
                defaultLabel = "RC_OxygenEvacuate".Translate(), defaultDesc = "RC_OxygenEvacuateDesc".Translate(),
                icon = DefDatabase<ThingDef>.GetNamed("RC_OxygenAirStation").uiIcon, groupable = false,
                action = () =>
                {
                    if (!OxygenUtility.RequestEvacuation(pawn, out string reason))
                        Messages.Message(reason, pawn, MessageTypeDefOf.RejectInput, false);
                }
            };
            if (pawn.Downed || pawn.InMentalState) command.Disable("RC_OxygenCannotEvacuate".Translate());
            yield return command;
        }
    }
}
