using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // Each colony pylon owns one return gate. The map belongs to the world landmark.
    public sealed class UnderworldExpress : MapPortal
    {
        private bool opening;
        private Map LinkedMap => pocketMap is { Disposed: false, Parent: UnderworldSite } ? pocketMap : null;
        private bool Connected => LinkedMap != null && exit is { Spawned: true } &&
            exit.Map == LinkedMap && exit.entrance == this;
        internal bool PreventDismantling => opening || LinkedMap != null;

        private static bool Unlocked => PrehardEventWorld.Current?.EyeUnlocked == true;

        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_UnderworldExpress_Enter".Translate();
        public override string EnteringString => "RC_UnderworldExpress_Entering".Translate();
        public override Map GetOtherMap() => Connected ? LinkedMap : null;
        public override bool IsEnterable(out string reason)
        {
            if (Connected) return base.IsEnterable(out reason);
            reason = Status();
            return false;
        }

        private string Status()
        {
            if (opening) return "RC_UnderworldExpress_Opening".Translate();
            return Connected ? "RC_UnderworldExpress_Open".Translate() : "RC_UnderworldExpress_Ready".Translate();
        }

        public override string GetInspectString() => (base.GetInspectString() + "\n" + Status()).Trim();

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos()))
                yield return gizmo;
            if (!Connected)
            {
                var connect = new Command_Action
                {
                    defaultLabel = "RC_UnderworldExpress_Connect".Translate(),
                    defaultDesc = "RC_UnderworldExpress_ConnectDesc".Translate(),
                    icon = def.uiIcon,
                    action = Connect
                };
                if (opening) connect.Disable(Status());
                else if (!Unlocked) connect.Disable("RC_UnderworldExpress_Locked".Translate());
                else if (!Spawned || !Map.IsPlayerHome) connect.Disable("RC_MushroomPylon_ColonyOnly".Translate());
                yield return connect;
            }
            if (LinkedMap == null) yield break;

            var disconnect = new Command_Action
            {
                defaultLabel = "RC_UnderworldExpress_Disconnect".Translate(),
                defaultDesc = "RC_UnderworldExpress_DisconnectDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = Disconnect
            };
            if (!CanDisconnect(out string reason)) disconnect.Disable(reason);
            yield return disconnect;
        }

        private void Connect()
        {
            if (opening || Connected || !Spawned || !Map.IsPlayerHome || !Unlocked) return;
            UnderworldSite site = LinkedMap?.Parent as UnderworldSite ?? UnderworldDiscovery.FindOrCreate();
            if (site == null)
            {
                Messages.Message("RC_UnderworldNoSite".Translate(), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Map.designationManager.TryRemoveDesignationOn(this, DesignationDefOf.Deconstruct);
            opening = true;
            if (site.Map is { Disposed: false } existing)
            {
                FinishConnect(site, existing, null);
                return;
            }
            LongEventHandler.QueueLongEvent(() =>
            {
                Map generated = null;
                Exception failure = null;
                try
                {
                    generated = site.Map ?? GetOrGenerateMapUtility.GetOrGenerateMap(site.Tile,
                        new IntVec3(UnderworldLayoutPlan.Width, 1, UnderworldLayoutPlan.Height), site.def, null, false);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
                LongEventHandler.ExecuteWhenFinished(() => FinishConnect(site, generated, failure));
            }, "GeneratingMap", true, null);
        }

        private void FinishConnect(UnderworldSite site, Map destination, Exception failure)
        {
            try
            {
                if (!Spawned) return;
                if (failure != null) throw new InvalidOperationException("Underworld generation failed.", failure);
                if (destination == null || destination.Disposed || destination.Parent != site)
                    throw new InvalidOperationException("The world Underworld has no available map.");
                LinkReturnGate(destination);
                pocketMap = destination;
                Messages.Message("RC_UnderworldExpress_Open".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
            }
            catch (Exception exception)
            {
                Log.Warning("[Rim Calamity] Could not connect the Underworld pylon: " + exception);
                Messages.Message("RC_MushroomPylon_ConnectFailed".Translate(), this, MessageTypeDefOf.RejectInput, false);
            }
            finally
            {
                opening = false;
            }
        }

        private void LinkReturnGate(Map destination)
        {
            ThingDef gateDef = def.portal.exitDef;
            var existing = destination.listerThings.ThingsOfDef(gateDef).OfType<UnderworldReturn>()
                .FirstOrDefault(gate => gate.entrance == this);
            if (existing != null)
            {
                exit = existing;
                return;
            }

            var entry = new IntVec3(destination.Size.x / 2, 0, UnderworldLayoutPlan.EntryZ);
            bool Clear(IntVec3 position)
            {
                foreach (IntVec3 cell in GenAdj.OccupiedRect(position, Rot4.North, gateDef.size))
                    if (!cell.InBounds(destination) || cell.Fogged(destination) ||
                        !cell.Standable(destination) || cell.GetThingList(destination).Count != 0)
                        return false;
                return destination.reachability.CanReach(entry, position, PathEndMode.OnCell, TraverseMode.PassDoors);
            }
            IntVec3 cell = GenRadial.RadialCellsAround(entry, 26f, true).FirstOrDefault(Clear, IntVec3.Invalid);
            if (!cell.IsValid) throw new InvalidOperationException("No free return gate site near the Underworld entrance.");

            MapPortal previous = PocketMapUtility.currentlyGeneratingPortal;
            try
            {
                PocketMapUtility.currentlyGeneratingPortal = this;
                GenSpawn.Spawn(gateDef, cell, destination, Rot4.North);
            }
            finally
            {
                PocketMapUtility.currentlyGeneratingPortal = previous;
            }
            if (exit is not UnderworldReturn || exit.entrance != this || exit.Map != destination)
                throw new InvalidOperationException("The return gate did not pair with its origin.");
        }

        private bool CanDisconnect(out string reason)
        {
            if (opening || MushroomPylonProtection.CrossingPending(this) || MushroomPylonProtection.CrossingPending(exit))
            {
                reason = "RC_MushroomPylon_Busy".Translate();
                return false;
            }
            if (LinkedMap is Map map && map.mapPawns.AllPawns.Any(pawn => !pawn.Dead &&
                (pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer)))
            {
                reason = "RC_MushroomPylon_PawnsRemain".Translate();
                return false;
            }
            reason = null;
            return true;
        }

        private void Disconnect()
        {
            if (!CanDisconnect(out string reason))
            {
                Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Unlink();
        }

        private void Unlink()
        {
            if (exit is { Spawned: true } && exit.entrance == this) exit.Destroy();
            exit = null;
            pocketMap = null;
            beenEntered = false;
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            if (PreventDismantling && (mode == DestroyMode.Deconstruct || !CanDisconnect(out _)))
            {
                Messages.Message("RC_UnderworldExpress_CloseFirst".Translate(), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Unlink();
            base.Destroy(mode);
        }
    }
    // Each return passage retains its own surface entrance when several colonies share this map.
    public sealed class UnderworldReturn : PocketMapExit
    {
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_UnderworldExpress_Return".Translate();
        public override string EnteringString => "RC_UnderworldExpress_Returning".Translate();
        public override Map GetOtherMap() => entrance is { Spawned: true } ? entrance.Map : null;
        public override IntVec3 GetDestinationLocation() => entrance is { Spawned: true } ? entrance.Position : IntVec3.Invalid;
        public override IEnumerable<Gizmo> GetGizmos() =>
            MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos());

        public override bool IsEnterable(out string reason)
        {
            if (entrance is not { Spawned: true })
            {
                reason = "RC_MushroomPylon_EntranceMissing".Translate();
                return false;
            }
            return base.IsEnterable(out reason);
        }
    }
}
