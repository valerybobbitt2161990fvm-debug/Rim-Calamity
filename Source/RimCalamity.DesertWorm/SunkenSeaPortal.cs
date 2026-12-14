using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Native MapPortal owns the transit jobs, cargo lists, return link and save references.
    public sealed class SunkenSeaPortal : MapPortal
    {
        public const int MapSize = 300;
        public const int CooldownTicks = 60000;
        private int readyAtTick;

        public int CooldownRemaining => Math.Max(0, readyAtTick - Find.TickManager.TicksGame);
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_Sea_Enter".Translate();
        public override string CancelEnterString => "RC_Sea_Cancel".Translate();
        public override string EnteringString => "RC_Sea_Entering".Translate();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyAtTick, "sunkenSeaReadyAtTick");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && Find.TickManager != null)
            {
                int maxReady = Find.TickManager.TicksGame + CooldownTicks;
                if (readyAtTick > maxReady) readyAtTick = maxReady;
            }
        }

        public override bool IsEnterable(out string reason)
        {
            if (!PocketMapExists && CooldownRemaining > 0)
            {
                reason = "RC_Sea_Cooldown".Translate(CooldownRemaining.ToStringTicksToPeriod());
                return false;
            }
            return base.IsEnterable(out reason);
        }

        protected override Map GeneratePocketMapInt()
        {
            // An earlier deconstruction order must not survive opening a live portal.
            Map.designationManager.TryRemoveDesignationOn(this, DesignationDefOf.Deconstruct);
            return base.GeneratePocketMapInt();
        }

        public override string GetInspectString()
        {
            string status = PocketMapExists ? "RC_Sea_Open".Translate(pocketMap.Size.x, pocketMap.Size.z) :
                CooldownRemaining > 0 ? "RC_Sea_Cooldown".Translate(CooldownRemaining.ToStringTicksToPeriod()) :
                "RC_Sea_Ready".Translate();
            return (base.GetInspectString() + "\n" + status).Trim();
        }

        public bool CanClose(out string reason)
        {
            reason = null;
            if (!PocketMapExists) return false;
            if (LoadInProgress || (exit?.LoadInProgress ?? false))
            {
                reason = "RC_Sea_TransitBusy".Translate();
                return false;
            }
            // AllPawns also includes carried/contained pawns. Never discard a living expedition.
            if (pocketMap.mapPawns.AnyPawnBlockingMapRemoval || pocketMap.mapPawns.AllPawns.Any(p =>
                !p.Dead && (p.Faction == Faction.OfPlayer || p.HostFaction == Faction.OfPlayer || p.RaceProps.Humanlike)))
            {
                reason = "RC_Sea_PawnsRemain".Translate();
                return false;
            }
            return true;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
            if (!PocketMapExists) yield break;
            var close = new Command_Action
            {
                defaultLabel = "RC_Sea_Close".Translate(),
                defaultDesc = "RC_Sea_CloseDesc".Translate(),
                // Use the game's cached cancel icon; this gizmo is rebuilt every UI frame.
                icon = TexCommand.ClearPrioritizedWork,
                action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "RC_Sea_CloseConfirm".Translate(), ClosePocketMap))
            };
            if (!CanClose(out string reason)) close.Disable(reason);
            yield return close;
        }

        private void ClosePocketMap()
        {
            // Recheck after the confirmation window: pawns may have entered in the meantime.
            if (!CanClose(out string reason))
            {
                if (reason != null) Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Map oldMap = pocketMap;
            if (Find.CurrentMap == oldMap) CameraJumper.TryJump(Position, Map);
            PocketMapUtility.DestroyPocketMap(oldMap);
            pocketMap = null;
            exit = null;
            beenEntered = false;
            readyAtTick = Find.TickManager.TicksGame + CooldownTicks;
            Messages.Message("RC_Sea_Closed".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            // Includes stale deconstruction orders and developer destruction; close first.
            if (PocketMapExists)
            {
                Messages.Message("RC_Sea_CloseBeforeDismantle".Translate(), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            base.Destroy(mode);
        }
    }

    public sealed class SunkenSeaExit : PocketMapExit
    {
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_Sea_Return".Translate();
        public override string CancelEnterString => "RC_Sea_Cancel".Translate();
        public override string EnteringString => "RC_Sea_Returning".Translate();
    }

    [StaticConstructorOnStartup]
    internal static class SunkenSeaPortalProtection
    {
        static SunkenSeaPortalProtection()
        {
            new Harmony("cross.rimcalamity.sunkenSea").Patch(
                AccessTools.Method(typeof(Designator_Deconstruct), nameof(Designator_Deconstruct.CanDesignateThing)),
                postfix: new HarmonyMethod(typeof(SunkenSeaPortalProtection), nameof(CheckDeconstruction)));
        }

        private static void CheckDeconstruction(Thing t, ref AcceptanceReport __result)
        {
            if (t is SunkenSeaPortal portal && portal.PocketMapExists)
                __result = "RC_Sea_CloseBeforeDismantle".Translate().ToString();
        }
    }
}
