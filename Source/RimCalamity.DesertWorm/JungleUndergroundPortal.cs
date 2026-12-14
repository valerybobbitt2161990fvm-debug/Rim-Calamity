using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    internal enum JungleUndergroundKind
    {
        Ordinary,
        Vernal,
        Temple,
        Laboratory
    }

    public sealed class JungleUndergroundEntrance : MapPortal
    {
        internal const string EntranceDefName = "RC_JungleUndergroundEntrance";
        private const string ReturnPylonDefName = "RC_JunglePylonExit";
        private JungleUndergroundKind kind;

        internal JungleUndergroundKind Kind => kind;
        private Map ReadyMap => PocketMap is { Disposed: false } map &&
            exit is JungleUndergroundExit { Spawned: true } gate && gate.Map == map && gate.entrance == this
            ? map : null;

        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_JungleUnderground_Enter".Translate();
        public override string CancelEnterString => "RC_JungleUnderground_CancelEnter".Translate();
        public override string EnteringString => "RC_JungleUnderground_Entering".Translate();

        internal static bool IsExplorationSite(Map map) =>
            map.Parent?.def?.defName == "RC_JunglePylonSite" &&
            map.Biome?.defName == "TropicalRainforest" && !map.IsPlayerHome;

        internal static JungleUndergroundEntrance FindOn(Map map)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamed(EntranceDefName);
            return map.listerThings.ThingsOfDef(def).OfType<JungleUndergroundEntrance>()
                .FirstOrDefault(entrance => entrance.Spawned);
        }

        internal static void EnsureOnSurface(Map map, Thing tree)
        {
            if (!IsExplorationSite(map) || tree == null || FindOn(map) != null) return;

            Thing returnPylon = map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed(ReturnPylonDefName))
                .FirstOrDefault(thing => thing.Spawned);
            IntVec3 start = returnPylon?.Position ?? GenStep_JungleSurfaceLandmark.TreeApproach(tree.Position, tree.def);
            bool IsDryWalkable(IntVec3 cell) => cell.InBounds(map) && cell.Standable(map) && !cell.GetTerrain(map).IsWater;
            if (!IsDryWalkable(start))
                start = GenRadial.RadialCellsAround(start, 10f, true).FirstOrDefault(IsDryWalkable, IntVec3.Invalid);
            if (!start.IsValid) return;

            var connected = new HashSet<IntVec3>();
            map.floodFiller.FloodFill(start, IsDryWalkable, cell => { connected.Add(cell); });
            ThingDef entranceDef = DefDatabase<ThingDef>.GetNamed(EntranceDefName);
            IntVec3 focus = tree.Position + new IntVec3(23, 0, -15);

            bool CanPlace(IntVec3 center, CellRect treeClearance)
            {
                foreach (IntVec3 cell in GenAdj.OccupiedRect(center, Rot4.North, entranceDef.size))
                {
                    if (!connected.Contains(cell) || cell.CloseToEdge(map, 5) || cell.Roofed(map) ||
                        treeClearance.Contains(cell) || map.areaManager.Home[cell] || map.zoneManager.ZoneAt(cell) != null ||
                        !cell.GetTerrain(map).natural || cell.GetTerrain(map).IsWater ||
                        cell.GetThingList(map).Any(thing => thing is not Plant { sown: false }))
                        return false;
                }
                return true;
            }

            IntVec3[] candidates = connected.OrderBy(cell => cell.DistanceToSquared(focus))
                .ThenBy(cell => cell.x).ThenBy(cell => cell.z).ToArray();
            CellRect treeClearance = tree.OccupiedRect().ExpandedBy(8);
            IntVec3 location = candidates.FirstOrDefault(cell => CanPlace(cell, treeClearance), IntVec3.Invalid);
            if (!location.IsValid)
            {
                treeClearance = tree.OccupiedRect().ExpandedBy(3);
                location = candidates.FirstOrDefault(cell => CanPlace(cell, treeClearance), IntVec3.Invalid);
            }
            if (!location.IsValid) return;
            foreach (IntVec3 cell in GenAdj.OccupiedRect(location, Rot4.North, entranceDef.size))
                cell.GetPlant(map)?.Destroy();
            GenSpawn.Spawn(entranceDef, location, map);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref kind, "rcJungleUndergroundKind");
        }

        public override Map GetOtherMap() => ReadyMap;

        public override bool IsEnterable(out string reason)
        {
            if (ReadyMap == null)
            {
                reason = "RC_JungleUnderground_NotOpen".Translate();
                return false;
            }
            return base.IsEnterable(out reason);
        }

        public override string GetInspectString() => ReadyMap == null ? base.GetInspectString() :
            (base.GetInspectString() + "\n" + "RC_JungleUnderground_Connected".Translate(KindLabel(kind))).Trim();

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos()))
                yield return gizmo;

            if (!PocketMapExists)
            {
                bool directSelect = RimCalamityCoreMod.Settings?.AllowDirectTerrainChoice == true;
                yield return new Command_Action
                {
                    defaultLabel = "RC_JungleUnderground_Open".Translate(),
                    defaultDesc = (directSelect ? "RC_JungleUnderground_OpenSelectDesc" : "RC_JungleUnderground_OpenDesc").Translate(),
                    icon = def.uiIcon,
                    action = directSelect
                        ? ShowTerrainMenu
                        : () => Open(Enum.GetValues<JungleUndergroundKind>().RandomElement())
                };
                if (!directSelect && Prefs.DevMode)
                {
                    yield return new Command_Action
                    {
                        defaultLabel = "RC_JungleUnderground_DebugOpen".Translate(),
                        action = ShowTerrainMenu
                    };
                }
                yield break;
            }

            var close = new Command_Action
            {
                defaultLabel = "RC_JungleUnderground_Close".Translate(),
                defaultDesc = "RC_JungleUnderground_CloseDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "RC_JungleUnderground_CloseConfirm".Translate(), Close))
            };
            if (!CanClose(out string reason)) close.Disable(reason);
            yield return close;
        }

        private void ShowTerrainMenu()
        {
            List<FloatMenuOption> options = Enum.GetValues<JungleUndergroundKind>()
                .Select(choice => new FloatMenuOption(KindLabel(choice), () => Open(choice)))
                .ToList();
            options.Add(new FloatMenuOption("RC_Portal_KindRandom".Translate(),
                () => Open(Enum.GetValues<JungleUndergroundKind>().RandomElement())));
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private static string KindLabel(JungleUndergroundKind choice) =>
            ("RC_JungleUnderground_Kind" + choice).Translate();

        protected override Map GeneratePocketMapInt()
        {
            if (kind != JungleUndergroundKind.Temple) return base.GeneratePocketMapInt();

            int size = def.portal.pocketMapSize;
            var templeSize = new IntVec3(size, 1, size + TempleLayoutPlan.ExtraMapDepth);
            return PocketMapUtility.GeneratePocketMap(templeSize, def.portal.pocketMapGenerator, GetExtraGenSteps(), Map);
        }

        private void Open(JungleUndergroundKind choice)
        {
            if (!Spawned || PocketMapExists) return;
            Map surface = Map;
            var existing = new HashSet<Map>(Find.Maps);
            MapPortal previous = PocketMapUtility.currentlyGeneratingPortal;
            kind = choice;
            try
            {
                PocketMapUtility.currentlyGeneratingPortal = this;
                pocketMap = GeneratePocketMapInt();
                if (ReadyMap == null)
                    throw new InvalidOperationException("The jungle underground did not generate a linked exit.");
                Messages.Message("RC_JungleUnderground_Connected".Translate(KindLabel(kind)), this,
                    MessageTypeDefOf.NeutralEvent, false);
            }
            catch (Exception exception)
            {
                foreach (Map failed in Find.Maps.Where(map => !existing.Contains(map) &&
                    map.Parent is PocketMapParent parent && parent.sourceMap == surface &&
                    parent.mapGenerator == def.portal.pocketMapGenerator).ToArray())
                    PocketMapUtility.DestroyPocketMap(failed);
                ResetLink();
                Log.Warning("[Rim Calamity] Jungle underground generation failed: " + exception);
                Messages.Message("RC_JungleUnderground_OpenFailed".Translate(), this, MessageTypeDefOf.RejectInput, false);
            }
            finally
            {
                PocketMapUtility.currentlyGeneratingPortal = previous;
            }
        }

        private bool CanClose(out string reason)
        {
            reason = null;
            if (!Spawned || !PocketMapExists) return false;
            if (MushroomPylonProtection.CrossingPending(this) || MushroomPylonProtection.CrossingPending(exit))
            {
                reason = "RC_LivingHive_TransitBusy".Translate();
                return false;
            }
            if (PocketMap.mapPawns.AnyPawnBlockingMapRemoval || PocketMap.mapPawns.AllPawns.Any(pawn =>
                !pawn.Dead && (pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer || pawn.RaceProps.Humanlike)))
            {
                reason = "RC_JungleUnderground_PawnsRemain".Translate();
                return false;
            }
            return true;
        }

        private void Close()
        {
            if (!CanClose(out string reason))
            {
                if (reason != null) Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Map underground = PocketMap;
            if (Find.CurrentMap == underground) CameraJumper.TryJump(Position, Map);
            PocketMapUtility.DestroyPocketMap(underground);
            ResetLink();
        }

        private void ResetLink()
        {
            pocketMap = null;
            exit = null;
            beenEntered = false;
        }
    }

    public sealed class JungleUndergroundExit : PocketMapExit
    {
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "RC_JungleUnderground_Return".Translate();
        public override string CancelEnterString => "RC_JungleUnderground_CancelEnter".Translate();
        public override string EnteringString => "RC_JungleUnderground_Returning".Translate();

        public override IEnumerable<Gizmo> GetGizmos() =>
            MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos());

        public override bool IsEnterable(out string reason)
        {
            if (entrance is not JungleUndergroundEntrance { Spawned: true } surface || surface.GetOtherMap() != Map)
            {
                reason = "RC_JungleUnderground_ExitUnlinked".Translate();
                return false;
            }
            return base.IsEnterable(out reason);
        }

        public override IntVec3 GetDestinationLocation()
        {
            if (entrance is not { Spawned: true } surface) return IntVec3.Invalid;
            Map map = surface.Map;
            CellRect footprint = surface.OccupiedRect();
            return GenRadial.RadialCellsAround(surface.Position, 6f, true).FirstOrDefault(cell =>
                !footprint.Contains(cell) && cell.InBounds(map) && cell.Standable(map) && !cell.GetTerrain(map).IsWater,
                surface.Position);
        }
    }
}
