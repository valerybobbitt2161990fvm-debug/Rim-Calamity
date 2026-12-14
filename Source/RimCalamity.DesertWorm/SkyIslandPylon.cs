using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class SkyIslandPylon : MapPortal
    {
        private const int CooldownTicks = 60000;
        private int readyAtTick;
        internal SkyIslandKind GeneratingKind { get; private set; }

        private Map ReadyMap => PocketMap is { Disposed: false } map &&
            exit is SkyIslandExit { Spawned: true } gate && gate.Map == map && gate.entrance == this ? map : null;
        private int CooldownRemaining => Math.Max(0, readyAtTick - Find.TickManager.TicksGame);
        internal bool PreventDismantling => PocketMapExists;

        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_SkyPylon_Enter".Translate();
        public override string CancelEnterString => "RC_SkyPylon_Cancel".Translate();
        public override string EnteringString => "RC_SkyPylon_Entering".Translate();
        public override Map GetOtherMap() => ReadyMap;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyAtTick, "skyIslandPylonReadyAtTick");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && Find.TickManager != null)
            {
                int maxReady = Find.TickManager.TicksGame + CooldownTicks;
                if (readyAtTick > maxReady) readyAtTick = maxReady;
            }
        }

        public override bool IsEnterable(out string reason)
        {
            if (ReadyMap == null)
            {
                reason = Status();
                return false;
            }
            return base.IsEnterable(out reason);
        }

        public override string GetInspectString() => (base.GetInspectString() + "\n" + Status()).Trim();

        private string Status()
        {
            if (ReadyMap is Map map)
                return (map.GetComponent<SkyIslandLayoutState>()?.Kind switch
                {
                    SkyIslandKind.Lake => "RC_SkyPylon_OpenLake",
                    SkyIslandKind.DraedonLab => "RC_SkyPylon_OpenDraedon",
                    _ => "RC_SkyPylon_OpenHouse"
                }).Translate();
            if (PocketMapExists) return "RC_SkyPylon_ExitMissing".Translate();
            return CooldownRemaining > 0
                ? "RC_MushroomPylon_Cooldown".Translate(CooldownRemaining.ToStringTicksToPeriod())
                : "RC_SkyPylon_Ready".Translate();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in ReadyMap != null ? base.GetGizmos() :
                MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos()))
                yield return gizmo;

            if (!PocketMapExists)
            {
                bool directSelect = RimCalamityCoreMod.Settings?.AllowDirectTerrainChoice == true;
                var open = new Command_Action
                {
                    defaultLabel = "RC_SkyPylon_Open".Translate(),
                    defaultDesc = (directSelect ? "RC_SkyPylon_OpenSelectDesc" : "RC_SkyPylon_OpenDesc").Translate(),
                    icon = def.uiIcon,
                    action = directSelect ? ShowTerrainMenu : () => Open(null)
                };
                if (!CanOpen(out string reason)) open.Disable(reason);
                yield return open;
                yield break;
            }

            var close = new Command_Action
            {
                defaultLabel = "RC_SkyPylon_Close".Translate(),
                defaultDesc = "RC_SkyPylon_CloseDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "RC_SkyPylon_CloseConfirm".Translate(), Close))
            };
            if (!CanClose(out string closeReason)) close.Disable(closeReason);
            yield return close;
        }

        private bool CanOpen(out string reason)
        {
            reason = null;
            if (!Spawned || !Map.IsPlayerHome)
            {
                reason = "RC_MushroomPylon_ColonyOnly".Translate();
                return false;
            }
            if (PocketMapExists || CooldownRemaining > 0)
            {
                reason = Status();
                return false;
            }
            return true;
        }

        private void ShowTerrainMenu()
        {
            if (!CanOpen(out string reason))
            {
                Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            var options = new List<FloatMenuOption>
            {
                new FloatMenuOption("RC_SkyPylon_KindHouse".Translate(), () => Open(SkyIslandKind.House)),
                new FloatMenuOption("RC_SkyPylon_KindLake".Translate(), () => Open(SkyIslandKind.Lake)),
                new FloatMenuOption("RC_SkyPylon_KindDraedonLab".Translate(), () => Open(SkyIslandKind.DraedonLab)),
                new FloatMenuOption("RC_Portal_KindRandom".Translate(), () => Open(null))
            };
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void Open(SkyIslandKind? forcedKind)
        {
            if (!CanOpen(out string reason))
            {
                Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }

            Map.designationManager.TryRemoveDesignationOn(this, DesignationDefOf.Deconstruct);
            GeneratingKind = forcedKind ?? GenStep_SkyIsland.RollIslandKind();
            MapPortal previous = PocketMapUtility.currentlyGeneratingPortal;
            try
            {
                base.GetOtherMap();
                if (ReadyMap == null)
                    throw new InvalidOperationException("The generated sky island has no linked return pylon.");
                Messages.Message(Status(), this, MessageTypeDefOf.NeutralEvent, false);
            }
            catch (Exception exception)
            {
                if (pocketMap is { Disposed: false } failed) PocketMapUtility.DestroyPocketMap(failed);
                ResetLink();
                Log.Warning("[Rim Calamity] Sky island generation failed: " + exception);
                Messages.Message("RC_SkyPylon_OpenFailed".Translate(), this, MessageTypeDefOf.RejectInput, false);
            }
            finally
            {
                PocketMapUtility.currentlyGeneratingPortal = previous;
            }
        }

        private bool CanClose(out string reason)
        {
            reason = null;
            if (!PocketMapExists) return false;
            if (MushroomPylonProtection.CrossingPending(this) || MushroomPylonProtection.CrossingPending(exit))
            {
                reason = "RC_Sea_TransitBusy".Translate();
                return false;
            }
            if (pocketMap.mapPawns.AnyPawnBlockingMapRemoval || pocketMap.mapPawns.AllPawns.Any(pawn =>
                !pawn.Dead && (pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer || pawn.RaceProps.Humanlike)))
            {
                reason = "RC_SkyPylon_PawnsRemain".Translate();
                return false;
            }
            return true;
        }

        private void Close()
        {
            if (!Spawned) return;
            if (!CanClose(out string reason))
            {
                if (reason != null) Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (Find.CurrentMap == pocketMap) CameraJumper.TryJump(Position, Map);
            PocketMapUtility.DestroyPocketMap(pocketMap);
            ResetLink();
            readyAtTick = Find.TickManager.TicksGame + CooldownTicks;
            Messages.Message("RC_SkyPylon_Closed".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
        }

        private void ResetLink()
        {
            pocketMap = null;
            exit = null;
            beenEntered = false;
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            if (PocketMapExists)
            {
                Messages.Message("RC_SkyPylon_CloseFirst".Translate(), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            base.Destroy(mode);
        }
    }

    public sealed class SkyIslandExit : PocketMapExit
    {
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_SkyPylon_Return".Translate();
        public override string CancelEnterString => "RC_SkyPylon_Cancel".Translate();
        public override string EnteringString => "RC_SkyPylon_Returning".Translate();

        public override bool IsEnterable(out string reason)
        {
            if (entrance is not SkyIslandPylon { Spawned: true } pylon || pylon.GetOtherMap() != Map)
            {
                reason = "RC_SkyPylon_EntranceMissing".Translate();
                return false;
            }
            return base.IsEnterable(out reason);
        }
    }
}
