using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    public sealed class LivingMahoganyPortal : MapPortal
    {
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_LivingHive_Enter".Translate();
        public override string CancelEnterString => "RC_LivingHive_CancelEnter".Translate();
        public override string EnteringString => "RC_LivingHive_Entering".Translate();

        private bool HasLinkedExit => exit is LivingBeeHiveExit { Spawned: true } gate &&
            gate.Map == PocketMap && gate.entrance == this;

        public override bool IsEnterable(out string reason)
        {
            if (!Spawned || (PocketMapExists && !HasLinkedExit))
            {
                reason = "RC_LivingHive_EntranceUnavailable".Translate();
                return false;
            }
            return base.IsEnterable(out reason);
        }

        internal bool TryOpenHive()
        {
            if (PocketMapExists) return HasLinkedExit;
            if (!Spawned) return false;

            Map surface = Map;
            MapPortal previous = PocketMapUtility.currentlyGeneratingPortal;
            var existingMaps = new HashSet<Map>(Find.Maps);
            try
            {
                PocketMapUtility.currentlyGeneratingPortal = this;
                pocketMap = GeneratePocketMapInt();
                if (PocketMap == null || !HasLinkedExit)
                    throw new InvalidOperationException("The living mahogany did not create a linked hive exit.");
                return true;
            }
            catch (Exception exception)
            {
                // A failed generator can leave a partial map in Find.Maps.
                foreach (Map failed in Find.Maps.Where(map => !existingMaps.Contains(map) &&
                    map.Parent is PocketMapParent parent && parent.sourceMap == surface &&
                    parent.mapGenerator == def.portal.pocketMapGenerator).ToArray())
                {
                    PocketMapUtility.DestroyPocketMap(failed);
                }
                ResetHive();
                Log.Warning("[Rim Calamity] The giant bee hive could not be opened: " + exception);
                Messages.Message("RC_LivingHive_OpenFailed".Translate(), this, MessageTypeDefOf.RejectInput, false);
                return false;
            }
            finally
            {
                PocketMapUtility.currentlyGeneratingPortal = previous;
            }
        }

        public override Map GetOtherMap() => PocketMap ?? (TryOpenHive() ? PocketMap : null);

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos()))
                yield return gizmo;
            if (!PocketMapExists) yield break;

            var close = new Command_Action
            {
                defaultLabel = "RC_LivingHive_Close".Translate(),
                defaultDesc = "RC_LivingHive_CloseDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "RC_LivingHive_CloseConfirm".Translate(), CloseHive))
            };
            if (!CanCloseHive(out string reason)) close.Disable(reason);
            yield return close;
        }

        private bool CanCloseHive(out string reason)
        {
            reason = null;
            if (!Spawned || !PocketMapExists) return false;
            if (MushroomPylonProtection.CrossingPending(this) || MushroomPylonProtection.CrossingPending(exit))
            {
                reason = "RC_LivingHive_TransitBusy".Translate();
                return false;
            }
            if (PocketMap.mapPawns.AnyPawnBlockingMapRemoval || PocketMap.mapPawns.AllPawns.Any(pawn =>
                !pawn.Dead && (pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer ||
                pawn.RaceProps.Humanlike)))
            {
                reason = "RC_LivingHive_PawnsRemain".Translate();
                return false;
            }
            return true;
        }

        private void CloseHive()
        {
            if (!CanCloseHive(out string reason))
            {
                if (reason != null) Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Map hive = PocketMap;
            if (Find.CurrentMap == hive) CameraJumper.TryJump(Position, Map);
            PocketMapUtility.DestroyPocketMap(hive);
            ResetHive();
            Messages.Message("RC_LivingHive_Closed".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
        }

        private void ResetHive()
        {
            pocketMap = null;
            exit = null;
            beenEntered = false;
        }
    }

    public sealed class LivingBeeHiveExit : PocketMapExit
    {
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_LivingHive_Return".Translate();
        public override string CancelEnterString => "RC_LivingHive_CancelReturn".Translate();
        public override string EnteringString => "RC_LivingHive_Returning".Translate();

        public override IEnumerable<Gizmo> GetGizmos() =>
            MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos());

        public override bool IsEnterable(out string reason)
        {
            if (entrance is not LivingMahoganyPortal { Spawned: true })
            {
                reason = "RC_LivingHive_EntranceUnavailable".Translate();
                return false;
            }
            return base.IsEnterable(out reason);
        }

        public override IntVec3 GetDestinationLocation() =>
            GenStep_JungleSurfaceLandmark.TreeApproach(entrance.Position, entrance.def);
    }
}
