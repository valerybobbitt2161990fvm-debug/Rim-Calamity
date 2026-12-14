using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using RimCalamity.Framework.Summoning;

namespace RimCalamity
{
    // All actions go through the same ownership/capacity checks as the normal summon commands.
    // The window only examines this owner's slots and carried items; it never scans the map.
    public sealed class Dialog_RCSummonerManagement : Window
    {
        public Pawn Owner { get; }
        private Vector2 scrollPosition;
        private float contentHeight = 650f;
        private readonly HashSet<ThingDef> expandedTypes = new HashSet<ThingDef>();
        private bool showSources;
        private string capacityExplanation;
        private int explanationTick = int.MinValue;
        private int explainedMinionCapacity = -1, explainedSentryCapacity = -1;
        private static readonly Color MinionColor = new Color(.45f, .82f, .95f);
        private static readonly Color SentryColor = new Color(.96f, .69f, .26f);

        public Dialog_RCSummonerManagement(Pawn owner)
        {
            Owner = owner;
            SummonerTutorial.ConsumeHint();
            doCloseX = true;
            closeOnClickedOutside = true;
            absorbInputAroundWindow = true;
            onlyOneOfTypeAllowed = true;
            draggable = true;
        }

        public override Vector2 InitialSize => new Vector2(Math.Min(760f, UI.screenWidth - 40f), Math.Min(740f, UI.screenHeight - 50f));
        private bool CanManage => Owner != null && !Owner.Destroyed && !Owner.Dead && Owner.Faction == Faction.OfPlayer;

        public override void DoWindowContents(Rect inRect)
        {
            var oldFont = Text.Font; var oldAnchor = Text.Anchor; var oldColor = GUI.color;
            try
            {
                Text.Font = GameFont.Medium;
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
                Widgets.Label(new Rect(0f, 0f, inRect.width - 25f, 35f), "RC_SummonerManagementTitle".Translate(Owner.LabelShortCap));
                Text.Font = GameFont.Small;
                if (!CanManage)
                {
                    Widgets.Label(new Rect(0f, 42f, inRect.width, 90f), "RC_SummonUnavailable".Translate());
                    return;
                }
                var scrollRect = new Rect(0f, 42f, inRect.width, Math.Max(40f, inRect.height - 42f));
                var view = new Rect(0f, 0f, scrollRect.width - 20f, contentHeight);
                Widgets.BeginScrollView(scrollRect, ref scrollPosition, view);
                try
                {
                    float y = 0f;
                    DrawOverview(view.width, ref y);
                    DrawControl(view.width, ref y);
                    DrawMinions(view.width, ref y);
                    DrawSentries(view.width, ref y);
                    contentHeight = y + 12f;
                }
                finally { Widgets.EndScrollView(); }
            }
            finally { Text.Font = oldFont; Text.Anchor = oldAnchor; GUI.color = oldColor; }
        }

        private void DrawOverview(float width, ref float y)
        {
            int minionCap = SummonerUtility.Capacity(Owner), sentryCap = SentryWorld.Capacity(Owner);
            float half = (width - 10f) / 2f;
            DrawCapacity(new Rect(0, y, half, 52f), "RC_SummonerMinionSlots".Translate(), SummonerUtility.Count(Owner), minionCap, MinionColor);
            DrawCapacity(new Rect(half + 10f, y, half, 52f), "RC_SummonerSentrySlots".Translate(), SentryWorld.Instance?.UsedSlots(Owner) ?? 0, sentryCap, SentryColor);
            y += 60f;
            string damage = SummonerStatusUtility.HoldingWhip(Owner) ? "RC_SummonerWhipReady".Translate() :
                "RC_SummonerWhipPenalty".Translate((SummonerStatusUtility.WeaponDamageFactor(Owner) * 100f).ToString("0"));
            damage += "\n" + "RC_SummonerEffectiveDamage".Translate((SummonerUtility.DamageFactor(Owner) * SummonerStatusUtility.WeaponDamageFactor(Owner) * 100f).ToString("0.#"));
            DrawParagraph(width, ref y, damage);
            if (Button(new Rect(0, y, width, 28f), showSources ? "RC_SummonerHideSources" : "RC_SummonerShowSources", true,
                "RC_SummonerSourcesTip".Translate()))
            {
                showSources = !showSources;
                capacityExplanation = null;
            }
            y += 34f;
            if (showSources)
            {
                int now = Find.TickManager.TicksGame;
                if (capacityExplanation == null || minionCap != explainedMinionCapacity || sentryCap != explainedSentryCapacity || now - explanationTick >= 60 || now < explanationTick)
                {
                    capacityExplanation = CapacityExplanation("RC_SummonCapacity") + "\n\n" + CapacityExplanation("RC_SentryCapacity");
                    explanationTick = now; explainedMinionCapacity = minionCap; explainedSentryCapacity = sentryCap;
                }
                DrawParagraph(width, ref y, capacityExplanation);
            }
        }

        private string CapacityExplanation(string defName)
        {
            var stat = DefDatabase<StatDef>.GetNamedSilentFail(defName);
            if (stat == null) return string.Empty;
            return stat.LabelCap + "\n" + stat.Worker.GetExplanationFull(StatRequest.For(Owner), ToStringNumberSense.Absolute, Owner.GetStatValue(stat));
        }

        private static void DrawCapacity(Rect rect, string label, int used, int capacity, Color color)
        {
            Widgets.DrawBoxSolid(rect, new Color(.12f, .14f, .16f));
            GUI.color = color;
            Widgets.Label(new Rect(rect.x + 8f, rect.y + 3f, rect.width - 16f, 23f), label);
            GUI.color = Color.white;
            Widgets.Label(new Rect(rect.x + 8f, rect.y + 26f, rect.width - 16f, 23f), used + " / " + capacity);
        }

        private void DrawControl(float width, ref float y)
        {
            Heading(width, ref y, "RC_SummonerOrders");
            SummonControlMode current = SummonerControl.GetMode(Owner);
            var modes = new[] { SummonControlMode.Aggressive, SummonControlMode.Guard, SummonControlMode.Passive };
            float buttonWidth = (width - 12f) / 3f;
            for (int i = 0; i < modes.Length; i++)
            {
                var mode = modes[i];
                var rect = new Rect(i * (buttonWidth + 6f), y, buttonWidth, 32f);
                string key = "RC_SummonerMode" + mode;
                string tip = (key + "Tip").Translate(SummonerControl.GuardRadius.ToString("0.#"));
                if (current == mode) GUI.color = MinionColor;
                if (Button(rect, key, true, tip)) SummonerControl.SetMode(Owner, mode);
                GUI.color = Color.white;
            }
            y += 38f;
            DrawParagraph(width, ref y, "RC_SummonerModeScope".Translate());
            var bond = SummonerUtility.World?.BondFor(Owner);
            Thing focus = bond?.focusTarget;
            string target = focus != null && !focus.Destroyed ? focus.LabelCap.ToString() : "RC_SummonerNoFocus".Translate().ToString();
            DrawParagraph(width, ref y, "RC_SummonerFocusCurrent".Translate(target));
            bool hasWhipMark = bond?.priorityTarget != null && !bond.priorityTarget.Destroyed && bond.priorityUntil > Find.TickManager.TicksGame;
            if (hasWhipMark) DrawParagraph(width, ref y, "RC_SummonerWhipTarget".Translate(bond.priorityTarget.LabelCap,
                ((bond.priorityUntil - Find.TickManager.TicksGame) / 60f).ToString("0.0")));
            float half = (width - 6f) / 2f;
            bool canFocus = current != SummonControlMode.Passive && SummonerUtility.CanCommand(Owner) && (bond?.slots.Count ?? 0) > 0;
            if (Button(new Rect(0, y, half, 30f), "RC_SummonerFocusChoose", canFocus, "RC_SummonerFocusTip".Translate(SummonerControl.GuardRadius.ToString("0.#")))) BeginFocusTargeting();
            if (Button(new Rect(half + 6f, y, half, 30f), "RC_SummonerFocusClear", focus != null || hasWhipMark, "RC_SummonerFocusClearTip".Translate())) SummonerControl.ClearFocus(Owner);
            y += 38f;

            // These are independent species abilities, not aliases for the three general orders.
            foreach (string kind in new[] { "Droid", "Star" })
            {
                var matching = bond?.slots.Where(s => s.minionDef?.GetModExtension<CompanionSettings>()?.kind == kind).ToList();
                if (matching == null || matching.Count == 0) continue;
                bool active = matching.All(s => s.defensiveMode);
                string key = kind == "Droid" ? "RC_DroidSupportMode" : "RC_StarGuardMode";
                string text = "RC_SummonerSpecialMode".Translate(key.Translate(), (active ? "RC_SummonerEnabled" : "RC_SummonerDisabled").Translate());
                if (ButtonText(new Rect(0, y, width, 30f), text, SummonerUtility.CanCommand(Owner), (key + "Desc").Translate()))
                    CompanionUtility.SetMode(Owner, kind, !active);
                y += 36f;
            }
        }

        private void BeginFocusTargeting()
        {
            Close();
            SummonerFocusCommand.BeginTargeting(Owner);
        }

        private void DrawMinions(float width, ref float y)
        {
            Heading(width, ref y, "RC_SummonerTeam");
            var bond = SummonerUtility.World?.BondFor(Owner);
            var slots = bond?.slots.ToList() ?? new List<SummonSlot>();
            // AvailableStaves includes equipped and inventory items, never nearby ground items.
            var staves = SummonerControl.AvailableStaves(Owner).ToList();
            var types = slots.Select(s => s.minionDef).Concat(staves.Select(s => s.def.GetModExtension<SummonStaffSettings>()?.minion))
                .Where(d => d != null).Distinct().OrderBy(d => d.label).ToList();
            int ticksLeft = Math.Max(0, (bond?.nextSummonTick ?? 0) - Find.TickManager.TicksGame);
            DrawParagraph(width, ref y, ticksLeft > 0 ? "RC_SummonerCooldownSeconds".Translate((ticksLeft / 60f).ToString("0.0")) : "RC_SummonerReady".Translate());
            DrawParagraph(width, ref y, "RC_SummonerSwapTip".Translate());
            if (types.Count == 0) DrawParagraph(width, ref y, "RC_SummonerNoTeamOrStaves".Translate());
            foreach (ThingDef type in types)
            {
                var matching = slots.Where(s => s.minionDef == type).ToList();
                Thing staff = staves.FirstOrDefault(s => s.def.GetModExtension<SummonStaffSettings>()?.minion == type);
                bool expanded = expandedTypes.Contains(type);
                var header = new Rect(0f, y, width, 42f);
                Widgets.DrawBoxSolid(header, new Color(.13f, .15f, .17f));
                Widgets.ThingIcon(new Rect(5f, y + 3f, 36f, 36f), type);
                Widgets.LabelEllipses(new Rect(47f, y + 8f, width - 150f, 26f), type.LabelCap + " ×" + matching.Count);
                TooltipHandler.TipRegion(new Rect(0, y, width - 100f, 42f), type.LabelCap.ToString() +
                    (staff != null ? "\n" + "RC_SummonerCarriedStaff".Translate(staff.LabelCap).ToString() : string.Empty));
                if (matching.Count > 0 && Button(new Rect(width - 98f, y + 6f, 94f, 30f), expanded ? "RC_SummonerHideUnits" : "RC_SummonerShowUnits", true))
                {
                    if (expanded) expandedTypes.Remove(type); else expandedTypes.Add(type);
                    expanded = !expanded;
                }
                y += 47f;
                string summonReason = "RC_SummonStaffNotCarried".Translate();
                bool canSummon = staff != null && SummonerControl.CanSummonCarried(Owner, staff, out summonReason);
                float third = (width - 12f) / 3f;
                if (Button(new Rect(0, y, third, 29f), "RC_SummonerAddOne", canSummon,
                    canSummon ? "RC_SummonerAddOneTip".Translate(staff.LabelCap) : summonReason))
                    SummonerControl.TrySummonCarried(Owner, staff);
                if (Button(new Rect(third + 6f, y, third, 29f), "RC_SummonerRecallOne", matching.Count > 0,
                    "RC_SummonerRecallOneTip".Translate()))
                    SummonerUtility.World?.DismissSlot(Owner, matching[matching.Count - 1].id);
                if (Button(new Rect(2f * (third + 6f), y, third, 29f), "RC_SummonerRecallType", matching.Count > 0,
                    "RC_SummonerRecallTypeTip".Translate(type.LabelCap)))
                    SummonerUtility.World?.DismissType(Owner, type);
                y += 36f;
                if (expanded)
                    for (int index = 0; index < matching.Count; index++)
                    {
                        var slot = matching[index];
                        bool present = slot.visual?.Spawned == true;
                        string unit = "RC_SummonerUnitNumber".Translate(index + 1);
                        if (!present) unit += " · " + "RC_SummonerUnitWaiting".Translate();
                        Widgets.LabelEllipses(new Rect(12f, y + 4f, width - 170f, 26f), unit);
                        if (Button(new Rect(width - 150f, y, 70f, 28f), "RC_SummonerLocate", present)) Locate(slot.visual);
                        if (Button(new Rect(width - 74f, y, 70f, 28f), "RC_SummonerRecall", true)) SummonerUtility.World?.DismissSlot(Owner, slot.id);
                        y += 33f;
                    }
                y += 6f;
            }
        }

        private void DrawSentries(float width, ref float y)
        {
            Heading(width, ref y, "RC_SummonerDeployedSentries");
            DrawParagraph(width, ref y, "RC_SummonerSentryManageTip".Translate());
            var records = SentryWorld.Instance?.Records.Where(r => r.owner == Owner).ToList() ?? new List<SentryRecord>();
            if (records.Count == 0) DrawParagraph(width, ref y, "RC_SummonerNoSentries".Translate());
            foreach (var record in records)
            {
                ThingDef icon = record.definition?.thingDef ?? record.weaponDef;
                if (icon != null) Widgets.ThingIcon(new Rect(0f, y + 2f, 36f, 36f), icon);
                string label = record.visual?.LabelCap.ToString() ?? record.definition?.thingDef?.LabelCap.ToString() ?? record.definition?.LabelCap.ToString() ?? string.Empty;
                Widgets.LabelEllipses(new Rect(43f, y, width - 205f, 24f), label);
                string remaining = "RC_SentryRemainingShort".Translate(Math.Max(0, record.expiresTick - Find.TickManager.TicksGame) / 60);
                if (record.externalCapacity) remaining += " · " + "RC_OOA_EventTowerNoPersonalSlot".Translate();
                Widgets.Label(new Rect(43f, y + 23f, width - 50f, 24f), remaining);
                if (Button(new Rect(width - 150f, y, 70f, 28f), "RC_SummonerLocate", record.visual?.Spawned == true)) Locate(record.visual);
                if (Button(new Rect(width - 74f, y, 70f, 28f), "RC_SummonerRecall", record.visual != null && !record.visual.Destroyed,
                    "RC_DismissThisSentryDesc".Translate()))
                    record.visual.Destroy(); // Sentry.Destroy unregisters its own record and frees the slot immediately.
                y += 54f;
            }
        }

        private void Locate(Thing thing)
        {
            if (thing?.Spawned != true) return;
            Close();
            CameraJumper.TryJumpAndSelect(thing);
        }

        private static void Heading(float width, ref float y, string key)
        {
            y += 8f;
            Widgets.Label(new Rect(0f, y, width, 25f), key.Translate());
            y += 28f;
        }

        private static void DrawParagraph(float width, ref float y, string text)
        {
            float height = Text.CalcHeight(text, width);
            Widgets.Label(new Rect(0f, y, width, height), text);
            y += height + 7f;
        }

        private static bool Button(Rect rect, string key, bool active, string tip = null) => ButtonText(rect, key.Translate(), active, tip);
        private static bool ButtonText(Rect rect, string text, bool active, string tip = null)
        {
            var color = GUI.color;
            if (!active) GUI.color = Color.gray;
            bool pressed = Widgets.ButtonText(rect, text, active: active);
            GUI.color = color;
            if (!tip.NullOrEmpty()) TooltipHandler.TipRegion(rect, tip);
            return pressed;
        }
    }
}
