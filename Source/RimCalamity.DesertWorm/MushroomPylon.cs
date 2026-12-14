using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // This site is a real surface MapParent. "pocketMap" in the portal base is only
    // the saved destination reference used by its native transit and cargo jobs.
    public sealed class MushroomPylonSite : MapParent
    {
        public override AcceptanceReport CanBeSettled => "RC_MushroomPylon_CannotSettle".Translate().ToString();
        protected override bool UseGenericEnterMapFloatMenuOption => HasMap;

        public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject)
        {
            alsoRemoveWorldObject = false;
            return false;
        }
    }

    public class MushroomPylon : MapPortal
    {
        private const int CooldownTicks = 60000;
        private MushroomPylonSite site;
        private int readyAtTick;
        private bool opening;

        private Map LinkedMap => site is { Destroyed: false } && site.Map is { Disposed: false } map ? map : null;
        private Map ReadyMap => LinkedMap is Map map && exit is MushroomPylonExit returnGate &&
            returnGate.Spawned && returnGate.Map == map && returnGate.entrance == this ? map : null;
        private int CooldownRemaining => Math.Max(0, readyAtTick - Find.TickManager.TicksGame);
        internal bool PreventDismantling => opening || LinkedMap != null;

        public override bool AutoDraftOnEnter => false;
        protected virtual string DestinationBiome => "RC_GlowingMushroomBiome";
        protected virtual string DestinationSite => "RC_GlowingMushroomSite";
        protected virtual string Text(string suffix) => ("RC_MushroomPylon_" + suffix).Translate();

        public override string EnterString => Text("Enter");
        public override string EnteringString => Text("Entering");

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref site, "mushroomPylonSite");
            Scribe_Values.Look(ref readyAtTick, "mushroomPylonReadyAtTick");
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

        // Open the map before any transit job starts. Native JobDriver_EnterPortal
        // assumes GetOtherMap has already provided a non-null destination.
        public override Map GetOtherMap() => ReadyMap;
        public override string GetInspectString() => (base.GetInspectString() + "\n" + Status()).Trim();

        private string Status()
        {
            if (opening) return "RC_MushroomPylon_Opening".Translate();
            if (ReadyMap != null) return Text("Open");
            return CooldownRemaining > 0
                ? "RC_MushroomPylon_Cooldown".Translate(CooldownRemaining.ToStringTicksToPeriod())
                : "RC_MushroomPylon_Ready".Translate();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos()))
                yield return gizmo;
            if (ReadyMap == null)
            {
                var activate = new Command_Action
                {
                    defaultLabel = Text("Connect"),
                    defaultDesc = Text("ConnectDesc"),
                    icon = def.uiIcon,
                    action = Open
                };
                if (!CanOpen(out string reason)) activate.Disable(reason);
                yield return activate;
            }
            if (LinkedMap == null) yield break;

            yield return new Command_Action
            {
                defaultLabel = "RC_MushroomPylon_Locate".Translate(),
                defaultDesc = "RC_MushroomPylon_LocateDesc".Translate(),
                icon = def.uiIcon,
                action = () => CameraJumper.TryJumpAndSelect(site)
            };
            var close = new Command_Action
            {
                defaultLabel = "RC_MushroomPylon_Close".Translate(),
                defaultDesc = "RC_MushroomPylon_CloseDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "RC_MushroomPylon_CloseConfirm".Translate(), Close))
            };
            if (!CanClose(out string closeReason)) close.Disable(closeReason);
            yield return close;
        }

        private bool CanOpen(out string reason)
        {
            if (!Spawned || !Map.IsPlayerHome)
            {
                reason = "RC_MushroomPylon_ColonyOnly".Translate();
                return false;
            }
            if (opening || CooldownRemaining > 0)
            {
                reason = Status();
                return false;
            }
            reason = null;
            return true;
        }

        private void Open()
        {
            if (!CanOpen(out string reason))
            {
                Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (ReadyMap != null) return;
            // A lost exit can be repaired without replacing a generated map.
            if (LinkedMap is Map existing)
            {
                CompleteOpen(site, existing, null, discardOnFailure: false);
                return;
            }

            if (site == null || site.Destroyed)
            {
                PlanetTile tile = FindDestination();
                if (!tile.Valid)
                {
                    Messages.Message(Text("NoDestination"), this, MessageTypeDefOf.RejectInput, false);
                    return;
                }
                site = (MushroomPylonSite)WorldObjectMaker.MakeWorldObject(
                    DefDatabase<WorldObjectDef>.GetNamed(DestinationSite));
                site.Tile = tile;
                Find.WorldObjects.Add(site);
            }

            Map.designationManager.TryRemoveDesignationOn(this, DesignationDefOf.Deconstruct);
            opening = true;
            MushroomPylonSite destination = site;
            int size = def.portal.pocketMapSize;
            LongEventHandler.QueueLongEvent(() =>
            {
                Map generated = null;
                Exception failure = null;
                try
                {
                    generated = GetOrGenerateMapUtility.GetOrGenerateMap(destination.Tile,
                        new IntVec3(size, 1, size), destination.def, destination.ExtraGenStepDefs, false);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
                LongEventHandler.ExecuteWhenFinished(() => CompleteOpen(destination, generated, failure, discardOnFailure: true));
            }, "GeneratingMap", true, null);
        }

        protected virtual PlanetTile FindDestination()
        {
            var occupied = new HashSet<PlanetTile>(Find.Maps.Select(map => map.Tile));
            string requiredBiome = DestinationBiome;
            PlanetTile chosen = PlanetTile.Invalid;
            int available = 0;
            foreach (SurfaceTile tile in Find.WorldGrid.Tiles)
            {
                if (tile.PrimaryBiome?.defName != requiredBiome || tile.WaterCovered || tile.hilliness == Hilliness.Impassable ||
                    occupied.Contains(tile.tile) || Find.WorldObjects.AnyWorldObjectAt(tile.tile)) continue;
                // Reservoir sampling chooses evenly without building a list of world tiles.
                if (Rand.Range(0, ++available) == 0) chosen = tile.tile;
            }
            return chosen;
        }

        private void CompleteOpen(MushroomPylonSite destination, Map generated, Exception failure, bool discardOnFailure)
        {
            bool connected = false;
            try
            {
                if (failure != null) throw failure;
                if (!Spawned || generated == null || generated.Disposed || generated.Parent != destination ||
                    generated.Tile != destination.Tile || generated.IsPocketMap)
                    throw new InvalidOperationException("The selected world site did not generate its own surface map.");

                PrepareDestination(generated);
                LinkExit(generated);
                pocketMap = generated;
                connected = true;
            }
            catch (Exception exception)
            {
                Log.Warning("[Rim Calamity] " + def.defName + " connection failed: " + exception);
                if (discardOnFailure && destination != null)
                {
                    Map partialMap = destination.Map;
                    if (partialMap != null) Current.Game.DeinitAndRemoveMap(partialMap, false);
                    if (!destination.Destroyed) destination.Destroy();
                    ResetLink();
                }
                Messages.Message("RC_MushroomPylon_ConnectFailed".Translate(), this, MessageTypeDefOf.RejectInput, false);
            }
            finally
            {
                opening = false;
            }
            if (connected && Find.CurrentMap == Map)
                Messages.Message(Text("Open"), this, MessageTypeDefOf.NeutralEvent, false);
        }

        protected virtual void PrepareDestination(Map map) { }

        private void LinkExit(Map destination)
        {
            ThingDef exitDef = def.portal.exitDef;
            if (destination.listerThings.ThingsOfDef(exitDef).FirstOrDefault() is MushroomPylonExit existing)
            {
                existing.entrance = this;
                exit = existing;
                return;
            }
            bool Clear(IntVec3 position)
            {
                foreach (IntVec3 cell in GenAdj.OccupiedRect(position, Rot4.North, exitDef.size))
                    if (!cell.InBounds(destination) || !cell.Standable(destination) || cell.GetThingList(destination).Count != 0)
                        return false;
                return IsReturnGateCellReachable(destination, position);
            }
            IntVec3 location = GenRadial.RadialCellsAround(ReturnGateFocus(destination), 14f, true).FirstOrDefault(Clear, IntVec3.Invalid);
            if (!location.IsValid && !CellFinder.TryFindRandomCell(destination, Clear, out location))
                throw new InvalidOperationException("No clear ground was available for the return pylon.");

            // PocketMapExit.SpawnSetup consumes this native context and links both
            // buildings. It does not require the generated map to be a pocket map.
            MapPortal previous = PocketMapUtility.currentlyGeneratingPortal;
            try
            {
                PocketMapUtility.currentlyGeneratingPortal = this;
                GenSpawn.Spawn(exitDef, location, destination, Rot4.North);
            }
            finally
            {
                PocketMapUtility.currentlyGeneratingPortal = previous;
            }
            if (exit is not MushroomPylonExit returnGate || returnGate.entrance != this || returnGate.Map != destination)
                throw new InvalidOperationException("The return pylon did not link back to the colony.");
        }

        protected virtual IntVec3 ReturnGateFocus(Map map) => map.Center;
        protected virtual bool IsReturnGateCellReachable(Map map, IntVec3 position) => true;

        private bool CanClose(out string reason)
        {
            reason = "RC_MushroomPylon_Opening".Translate();
            if (opening || LinkedMap is not Map map) return false;
            if (MushroomPylonProtection.CrossingPending(this) || MushroomPylonProtection.CrossingPending(exit))
            {
                reason = "RC_MushroomPylon_Busy".Translate();
                return false;
            }
            if (map.mapPawns.AnyPawnBlockingMapRemoval || map.mapPawns.AllPawns.Any(p =>
                !p.Dead && (p.Faction == Faction.OfPlayer || p.HostFaction == Faction.OfPlayer || p.RaceProps.Humanlike)))
            {
                reason = "RC_MushroomPylon_PawnsRemain".Translate();
                return false;
            }
            return CanCloseDestination(map, out reason);
        }

        protected virtual bool CanCloseDestination(Map map, out string reason)
        {
            reason = null;
            return true;
        }

        private void Close()
        {
            if (!Spawned) return;
            if (!CanClose(out string reason))
            {
                Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Map map = LinkedMap;
            if (Find.CurrentMap == map) CameraJumper.TryJump(Position, Map);
            Current.Game.DeinitAndRemoveMap(map, false);
            if (!site.Destroyed) site.Destroy();
            ResetLink();
            readyAtTick = Find.TickManager.TicksGame + CooldownTicks;
            Messages.Message("RC_MushroomPylon_Closed".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
        }

        private void ResetLink()
        {
            site = null;
            pocketMap = null;
            exit = null;
            beenEntered = false;
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            if (PreventDismantling)
            {
                Messages.Message("RC_MushroomPylon_CloseFirst".Translate(), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (site != null && !site.Destroyed) site.Destroy();
            base.Destroy(mode);
        }
    }

    public sealed class MushroomPylonExit : PocketMapExit
    {
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_MushroomPylon_Return".Translate();
        public override string EnteringString => "RC_MushroomPylon_Returning".Translate();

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

    [StaticConstructorOnStartup]
    internal static class MushroomPylonProtection
    {
        private static readonly Func<Pawn, MapPortal, AcceptanceReport> CanEnterPortal =
            AccessTools.MethodDelegate<Func<Pawn, MapPortal, AcceptanceReport>>(
                AccessTools.Method(typeof(FloatMenuOptionProvider_EnterMapPortal), "CanEnterPortal",
                    new[] { typeof(Pawn), typeof(MapPortal) }));

        static MushroomPylonProtection()
        {
            var harmony = new Harmony("cross.rimcalamity.mushroomPylon");
            harmony.Patch(
                AccessTools.Method(typeof(Designator_Deconstruct), nameof(Designator_Deconstruct.CanDesignateThing)),
                postfix: new HarmonyMethod(typeof(MushroomPylonProtection), nameof(CheckDeconstruction)));
            harmony.Patch(
                AccessTools.Method(typeof(FloatMenuOptionProvider_EnterMapPortal), "GetSingleOptionFor",
                    new[] { typeof(Thing), typeof(FloatMenuContext) }),
                prefix: new HarmonyMethod(typeof(MushroomPylonProtection), nameof(SelectedPawnOrders)));
            // The legacy float menu bridge (FloatMenuOptionProvider_FromThing) always runs for a
            // selected pawn, so this option appears even if the native portal provider stays silent.
            harmony.Patch(
                AccessTools.Method(typeof(Thing), nameof(Thing.GetFloatMenuOptions), new[] { typeof(Pawn) }),
                postfix: new HarmonyMethod(typeof(MushroomPylonProtection), nameof(AddOrganizeTransferOption)));
        }

        internal static bool IsRcPortal(MapPortal portal) =>
            portal is MushroomPylon or DungeonPylon or UnderworldExpress or UnderworldReturn or SunkenSeaPortal or SunkenSeaExit or
                EvilCavernPortal or EvilCavernExit or SkyIslandPylon or SkyIslandExit or LivingMahoganyPortal or LivingBeeHiveExit or
                JungleUndergroundEntrance or JungleUndergroundExit or AbyssPortal or AbyssReturn;

        // Restored native behaviour: the MapPortal "Enter..." button opens Dialog_EnterPortal,
        // the caravan-style pawn + cargo transfer window (colony mechanoids included).
        internal static IEnumerable<Gizmo> WithoutTransferDialog(MapPortal portal, IEnumerable<Gizmo> commands) => commands;

        // Right-clicking a portal with a pawn selected opens the organize-transfer window.
        // Multi-select keeps using SelectedPawnOrders below for direct batch jobs.
        private static IEnumerable<FloatMenuOption> AddOrganizeTransferOption(IEnumerable<FloatMenuOption> __result, Thing __instance, Pawn selPawn)
        {
            if (__instance is not MapPortal portal || !IsRcPortal(portal) || selPawn?.Spawned != true || selPawn.Map != portal.Map ||
                !portal.Spawned || !portal.IsEnterable(out _) || !CanEnterPortal(selPawn, portal).Accepted) return __result;
            var options = __result == null ? new List<FloatMenuOption>() : __result.ToList();
            options.Add(new FloatMenuOption("RC_EnterPortalOrganize".Translate(), () =>
                Find.WindowStack.Add(new Dialog_EnterPortal(portal)), MenuOptionPriority.High));
            return options;
        }

        internal static bool CrossingPending(MapPortal portal)
        {
            if (portal is not { Spawned: true }) return false;
            return portal.LoadInProgress || portal.Map.mapPawns.AllPawnsSpawned.Any(pawn =>
                pawn.jobs != null && (IsCrossing(pawn.jobs.curJob, portal) ||
                    pawn.jobs.jobQueue.Any(queued => IsCrossing(queued.job, portal))));
        }

        private static bool IsCrossing(Job job, MapPortal portal) =>
            job != null && job.def == JobDefOf.EnterPortal && job.targetA.Thing == portal;

        private static bool SelectedPawnOrders(Thing __0, FloatMenuContext __1, ref FloatMenuOption __result)
        {
            if (__0 is not MapPortal portal || !IsRcPortal(portal) ||
                !portal.IsEnterable(out _)) return true;

            // The stock multi-select provider reuses the first pawn's reachability for all
            // selected pawns. Check each pawn and capture only this order's eligible group.
            var eligible = new List<Pawn>();
            string reject = null;
            foreach (Pawn pawn in __1.ValidSelectedPawns)
            {
                AcceptanceReport access = CanEnterPortal(pawn, portal);
                if (access.Accepted) eligible.Add(pawn);
                else reject ??= access.Reason;
            }
            if (eligible.Count == 0)
            {
                // No pawn-level rejection reason: let the native provider describe the state
                // instead of suppressing every option for this portal.
                if (reject == null) return true;
                __result = new FloatMenuOption("CannotEnterPortal".Translate(portal.Label) + ": " + reject, null);
                return false;
            }

            __result = new FloatMenuOption(portal.EnterString, () =>
            {
                if (!portal.Spawned || !portal.IsEnterable(out _)) return;
                foreach (Pawn pawn in eligible)
                {
                    if (!pawn.Spawned || pawn.Map != portal.Map || pawn.jobs == null ||
                        !CanEnterPortal(pawn, portal).Accepted) continue;
                    if (portal is LivingMahoganyPortal tree && !tree.PocketMapExists && !tree.TryOpenHive()) return;
                    Job job = JobMaker.MakeJob(JobDefOf.EnterPortal, portal);
                    job.playerForced = true;
                    pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                }
            }, MenuOptionPriority.High);
            return false;
        }

        private static void CheckDeconstruction(Thing t, ref AcceptanceReport __result)
        {
            if (t is MushroomPylon { PreventDismantling: true } or DungeonPylon { PreventDismantling: true } or UnderworldExpress { PreventDismantling: true })
                __result = "RC_MushroomPylon_CloseFirst".Translate().ToString();
            else if (t is SkyIslandPylon { PreventDismantling: true })
                __result = "RC_SkyPylon_CloseFirst".Translate().ToString();
        }
    }
}

