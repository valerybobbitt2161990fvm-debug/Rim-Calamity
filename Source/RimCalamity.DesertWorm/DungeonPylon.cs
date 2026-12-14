using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // Each colony pylon owns one return gate. The map belongs to the world landmark.
    public sealed class DungeonPylon : MapPortal
    {
        private bool opening;
        private Map LinkedMap => pocketMap is { Disposed: false, Parent: DungeonSite } ? pocketMap : null;
        private bool Connected => LinkedMap != null && exit is { Spawned: true } &&
            exit.Map == LinkedMap && exit.entrance == this;
        internal bool PreventDismantling => opening || LinkedMap != null;

        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_DungeonPylon_Enter".Translate();
        public override string EnteringString => "RC_DungeonPylon_Entering".Translate();
        public override Map GetOtherMap() => Connected ? LinkedMap : null;
        public override bool IsEnterable(out string reason)
        {
            if (Connected) return base.IsEnterable(out reason);
            reason = Status();
            return false;
        }

        private string Status()
        {
            if (opening) return "RC_MushroomPylon_Opening".Translate();
            return Connected ? "RC_DungeonPylon_Open".Translate() : "RC_MushroomPylon_Ready".Translate();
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
                    defaultLabel = "RC_DungeonPylon_Connect".Translate(),
                    defaultDesc = "RC_DungeonPylon_ConnectDesc".Translate(),
                    icon = def.uiIcon,
                    action = Connect
                };
                if (opening) connect.Disable(Status());
                else if (!Spawned || !Map.IsPlayerHome) connect.Disable("RC_MushroomPylon_ColonyOnly".Translate());
                yield return connect;
            }
            if (LinkedMap == null) yield break;

            var disconnect = new Command_Action
            {
                defaultLabel = "RC_DungeonPylon_Disconnect".Translate(),
                defaultDesc = "RC_DungeonPylon_DisconnectDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = Disconnect
            };
            if (!CanDisconnect(out string reason)) disconnect.Disable(reason);
            yield return disconnect;
        }

        private void Connect()
        {
            if (opening || Connected || !Spawned || !Map.IsPlayerHome) return;
            DungeonSite site = LinkedMap?.Parent as DungeonSite ?? DungeonDiscovery.FindOrCreate();
            if (site == null)
            {
                Messages.Message("RC_DungeonNoSite".Translate(), this, MessageTypeDefOf.RejectInput, false);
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
                        new IntVec3(DungeonLayoutPlan.Size, 1, DungeonLayoutPlan.Size), site.def, null, false);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
                LongEventHandler.ExecuteWhenFinished(() => FinishConnect(site, generated, failure));
            }, "GeneratingMap", true, null);
        }

        private void FinishConnect(DungeonSite site, Map destination, Exception failure)
        {
            try
            {
                if (!Spawned) return;
                if (failure != null) throw new InvalidOperationException("Dungeon generation failed.", failure);
                if (destination == null || destination.Disposed || destination.Parent != site)
                    throw new InvalidOperationException("The world dungeon has no available map.");
                LinkReturnGate(destination);
                pocketMap = destination;
                Messages.Message("RC_DungeonPylon_Open".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
            }
            catch (Exception exception)
            {
                Log.Warning("[Rim Calamity] Could not connect the dungeon pylon: " + exception);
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
            var existing = destination.listerThings.ThingsOfDef(gateDef).OfType<MushroomPylonExit>()
                .FirstOrDefault(gate => gate.entrance == this);
            if (existing != null)
            {
                exit = existing;
                return;
            }

            // Maps generated before the expansion have their original 150-cell courtyard.
            var entry = destination.Size.z == 150 ? new IntVec3(75, 0, 7) :
                new IntVec3(DungeonLayoutPlan.Entry.X, 0, DungeonLayoutPlan.Entry.Z);
            bool Clear(IntVec3 position)
            {
                foreach (IntVec3 cell in GenAdj.OccupiedRect(position, Rot4.North, gateDef.size))
                    if (!cell.InBounds(destination) || cell.Fogged(destination) || cell.Roofed(destination) ||
                        !cell.Standable(destination) || cell.GetThingList(destination).Count != 0)
                        return false;
                return destination.reachability.CanReach(entry, position, PathEndMode.OnCell, TraverseMode.PassDoors);
            }
            IntVec3 cell = GenRadial.RadialCellsAround(entry, 26f, true).FirstOrDefault(Clear, IntVec3.Invalid);
            if (!cell.IsValid) throw new InvalidOperationException("No free return gate site near the dungeon entrance.");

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
            if (exit is not MushroomPylonExit || exit.entrance != this || exit.Map != destination)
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
            if (mode == DestroyMode.Deconstruct && PreventDismantling)
            {
                Messages.Message("RC_MushroomPylon_CloseFirst".Translate(), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Unlink();
            base.Destroy(mode);
        }
    }
}
