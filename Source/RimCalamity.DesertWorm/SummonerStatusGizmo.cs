using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using RimCalamity.Framework.Whips;
using RimCalamity.Framework.Summoning;

namespace RimCalamity
{
    public sealed class SummonerRulesDef : Def
    {
        public float damageWithoutWhip = .25f;
        public override IEnumerable<string> ConfigErrors()
        {
            foreach (var error in base.ConfigErrors()) yield return error;
            if (damageWithoutWhip < 0 || damageWithoutWhip > 1) yield return "damageWithoutWhip must be between zero and one";
        }
    }
    public static class SummonerStatusUtility
    {
        private static readonly string[] RelevantStats = { "RC_SummonCapacity", "RC_SentryCapacity", "RC_SummonDamageFactor",
            "RC_WhipDamageFactor", "RC_WhipSpeedFactor", "RC_WhipRangeFactor" };
        public static bool HoldingWhip(Pawn pawn) => pawn?.equipment?.Primary?.def.GetModExtension<WhipSettings>() != null;
        // Evaluated at impact/pulse, not launch, so swapping weapons cannot retain full damage.
        public static float WeaponDamageFactor(Pawn pawn) => HoldingWhip(pawn) ? 1f :
            Mathf.Clamp01(DefDatabase<SummonerRulesDef>.GetNamed("RC_SummonerRules").damageWithoutWhip);
        public static bool RelevantItem(Thing thing)
        {
            if (thing == null || thing.Destroyed) return false;
            var d = thing.def;
            if (d.GetModExtension<SummonStaffSettings>() != null || d.GetModExtension<SentryWeaponSettings>() != null ||
                d.GetModExtension<WhipSettings>() != null || d.GetModExtension<SummonerAccessorySettings>() != null) return true;
            return d.equippedStatOffsets?.Any(s => RelevantStats.Contains(s.stat.defName) && Math.Abs(s.value) > .00001f) == true;
        }
        public static bool Relevant(Pawn pawn)
        {
            if (pawn?.Faction != Faction.OfPlayer || pawn.RaceProps?.Humanlike != true || pawn.Dead) return false;
            if (SummonerUtility.Count(pawn) > 0 || (SentryWorld.Instance?.UsedSlots(pawn) ?? 0) > 0) return true;
            if (pawn.equipment?.AllEquipmentListForReading.Any(RelevantItem) == true ||
                pawn.apparel?.WornApparel.Any(RelevantItem) == true || pawn.inventory?.innerContainer.Any(RelevantItem) == true) return true;
            return pawn.health?.hediffSet.hediffs.Any(h => h.def.defName == "RC_Bewitched" || h.def.defName == "RC_WarTableStrategy" || h is Hediff_CompanionWard || h is Hediff_SpiritGlyph) == true;
        }
        public static string Tooltip(Pawn pawn)
        {
            int minions = SummonerUtility.Count(pawn), sentries = SentryWorld.Instance?.UsedSlots(pawn) ?? 0;
            string text = "RC_SummonerPanelTip".Translate(minions, SummonerUtility.Capacity(pawn), sentries, SentryWorld.Capacity(pawn));
            text += "\n\n" + (HoldingWhip(pawn) ? "RC_SummonerWhipReady".Translate() :
                "RC_SummonerWhipPenalty".Translate((WeaponDamageFactor(pawn) * 100f).ToString("0")));
            text += "\n" + "RC_SummonerEffectiveDamage".Translate((SummonerUtility.DamageFactor(pawn) * WeaponDamageFactor(pawn) * 100f).ToString("0.#"));
            var slots = SummonerUtility.World?.BondFor(pawn)?.slots;
            if (slots?.Count > 0)
                text += "\n\n" + string.Join("\n", slots.GroupBy(s => s.minionDef).Select(g => g.Key.LabelCap + " ×" + g.Count()));
            var records = SentryWorld.Instance?.Records.Where(r => r.owner == pawn).ToList();
            if (records?.Count > 0)
                text += "\n\n" + string.Join("\n", records.Select(r => (r.definition.thingDef?.LabelCap ?? r.definition.LabelCap) + " · " +
                    "RC_SentryRemainingShort".Translate(Math.Max(0, r.expiresTick - Find.TickManager.TicksGame) / 60)));
            return text + "\n\n" + "RC_SummonerOpenManagementTip".Translate();
        }
    }
    [StaticConstructorOnStartup]
    public sealed class SummonerStatusGizmo : Gizmo
    {
        public Pawn Owner { get; }
        private static readonly Color Empty = new Color(.3f, .3f, .3f);
        private static readonly Color MinionColor = new Color(.45f, .82f, .95f);
        private static readonly Color SentryColor = new Color(.96f, .69f, .26f);
        private static Rect lastScreenRect;
        private static int lastScreenOwner = -1;
        public SummonerStatusGizmo(Pawn owner) { Owner = owner; Order = -89f; }
        // Like native bandwidth, show one readout for the selected colonist, not a merged team total.
        public override bool Visible => Find.Selector.SelectedPawns.Count == 1;
        public override float GetWidth(float maxWidth) => 164f;
        public static bool TryGetScreenRect(Pawn owner, out Rect rect)
        {
            if (owner != null && lastScreenOwner == owner.thingIDNumber && lastScreenRect.height > 0f)
            {
                rect = lastScreenRect;
                return true;
            }
            rect = default(Rect);
            return false;
        }
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            var rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), 75f);
            lastScreenRect = rect;
            lastScreenOwner = Owner?.thingIDNumber ?? -1;
            Widgets.DrawWindowBackground(rect);
            var oldFont = Text.Font; var oldAnchor = Text.Anchor; var oldColor = GUI.color;
            try
            {
                Text.Font = GameFont.Small; GUI.color = Color.white;
                DrawRow(new Rect(rect.x + 7, rect.y + 4, rect.width - 14, 31), "RC_SummonerMinionSlots".Translate(),
                    SummonerUtility.Count(Owner), SummonerUtility.Capacity(Owner), MinionColor);
                DrawRow(new Rect(rect.x + 7, rect.y + 39, rect.width - 14, 31), "RC_SummonerSentrySlots".Translate(),
                    SentryWorld.Instance?.UsedSlots(Owner) ?? 0, SentryWorld.Capacity(Owner), SentryColor);
                TooltipHandler.TipRegion(rect, () => SummonerStatusUtility.Tooltip(Owner), Owner.thingIDNumber ^ 0x52F10);
            }
            finally { Text.Font = oldFont; Text.Anchor = oldAnchor; GUI.color = oldColor; }
            bool mouseover = Mouse.IsOver(rect);
            if (mouseover) Widgets.DrawHighlight(rect);
            if (Widgets.ButtonInvisible(rect)) return new GizmoResult(GizmoState.Interacted, Event.current);
            return new GizmoResult(mouseover ? GizmoState.Mouseover : GizmoState.Clear);
        }
        public override void ProcessInput(Event ev)
        {
            base.ProcessInput(ev);
            if (Owner != null && !Owner.Destroyed && !Owner.Dead && Owner.Faction == Faction.OfPlayer)
                Find.WindowStack.Add(new Dialog_RCSummonerManagement(Owner));
        }
        private static void DrawRow(Rect rect, string label, int used, int capacity, Color color)
        {
            Rect header = new Rect(rect.x, rect.y, rect.width, 20f);
            Text.Anchor = TextAnchor.UpperLeft; Widgets.Label(header, label);
            Text.Anchor = TextAnchor.UpperRight; Widgets.Label(header, used + " / " + capacity);
            Text.Anchor = TextAnchor.UpperLeft;
            int count = Math.Max(used, capacity);
            if (count <= 0) return;
            // Keep high-capacity modded equipment legible without extending outside the gizmo.
            float gap = count > 20 ? 1f : 2f;
            float width = Math.Min(12f, (rect.width - (count - 1) * gap) / count);
            for (int i = 0; i < count; i++)
                Widgets.DrawRectFast(new Rect(rect.x + i * (width + gap), rect.y + 21, width, 9f),
                    i < used ? (i < capacity ? color : Color.red) : Empty);
        }
    }
    [StaticConstructorOnStartup]
    internal static class SummonerStatusCommands
    {
        static SummonerStatusCommands() => new Harmony("cross.rimcalamity.summoner.status").Patch(
            AccessTools.Method(typeof(Pawn), nameof(Pawn.GetGizmos)), postfix: new HarmonyMethod(typeof(SummonerStatusCommands), nameof(AfterGizmos)));
        private static void AfterGizmos(Pawn __instance, ref IEnumerable<Gizmo> __result) => __result = Append(__instance, __result);
        private static IEnumerable<Gizmo> Append(Pawn pawn, IEnumerable<Gizmo> original)
        {
            foreach (var gizmo in original) yield return gizmo;
            if (!SummonerStatusUtility.Relevant(pawn)) yield break;
            yield return new SummonerStatusGizmo(pawn);
            if (Find.Selector.SelectedPawns.Count == 1 && SummonerFocusCommand.CanShow(pawn))
                yield return SummonerFocusCommand.Create(pawn);
            if (Find.Selector.SelectedPawns.Count == 1 && AqueousHunterBarrageCommand.CanShow(pawn))
                yield return AqueousHunterBarrageCommand.Create(pawn);
        }
    }

    // One button on the pawn bar: choose or clear the manual focus target without
    // opening the management window. The clear entry only appears when a target exists.
    internal static class SummonerFocusCommand
    {
        public static bool CanShow(Pawn owner)
        {
            var bond = SummonerUtility.World?.BondFor(owner);
            return bond != null && bond.slots.Count > 0;
        }

        public static Gizmo Create(Pawn owner)
        {
            Thing focus = CurrentFocus(owner);
            string current = focus != null ? focus.LabelCap.ToString() : "RC_SummonerNoFocus".Translate().ToString();
            var command = new Command_Action
            {
                defaultLabel = "RC_SummonerFocusCommand".Translate(),
                defaultDesc = "RC_SummonerFocusCommandTip".Translate(current),
                icon = TexCommand.Attack,
                Order = -88f,
                action = () => OpenMenu(owner)
            };
            string reason = BlockReason(owner);
            if (!reason.NullOrEmpty()) command.defaultDesc += "\n\n" + reason;
            return command;
        }

        private static void OpenMenu(Pawn owner)
        {
            if (owner == null || owner.Destroyed || owner.Dead || owner.Faction != Faction.OfPlayer) return;
            var options = new List<FloatMenuOption>();
            string choose = "RC_SummonerFocusChoose".Translate().ToString();
            string reason = BlockReason(owner);
            options.Add(reason.NullOrEmpty()
                ? new FloatMenuOption(choose, () => BeginTargeting(owner))
                : new FloatMenuOption(choose + " (" + reason + ")", null));
            if (HasDesignatedTarget(owner))
                options.Add(new FloatMenuOption("RC_SummonerFocusClearMenu".Translate(),
                    () => SummonerControl.ClearFocus(owner)));
            Find.WindowStack.Add(new FloatMenu(options));
        }

        public static void BeginTargeting(Pawn owner)
        {
            if (owner == null) return;
            Find.Targeter.BeginTargeting(new TargetingParameters
            {
                canTargetLocations = false, canTargetPawns = true, canTargetBuildings = true,
                mapObjectTargetsMustBeAutoAttackable = false,
                validator = target => target.HasThing && SummonerControl.CanExplicitTarget(owner, target.Thing)
            }, target => SummonerControl.SetFocus(owner, target.Thing), owner);
        }

        private static Thing CurrentFocus(Pawn owner)
        {
            Thing focus = SummonerUtility.World?.BondFor(owner)?.focusTarget;
            return focus != null && !focus.Destroyed ? focus : null;
        }

        private static bool HasDesignatedTarget(Pawn owner)
        {
            if (CurrentFocus(owner) != null) return true;
            var bond = SummonerUtility.World?.BondFor(owner);
            return bond?.priorityTarget != null && !bond.priorityTarget.Destroyed &&
                bond.priorityUntil > Find.TickManager.TicksGame;
        }

        private static string BlockReason(Pawn owner)
        {
            if (!SummonerUtility.CanCommand(owner)) return "RC_SummonUnavailable".Translate();
            if (SummonerControl.GetMode(owner) == SummonControlMode.Passive) return "RC_SummonerFocusPassive".Translate();
            var bond = SummonerUtility.World?.BondFor(owner);
            if (bond == null || bond.slots.Count == 0) return "RC_SummonerFocusNoSummons".Translate();
            return null;
        }
    }
}
