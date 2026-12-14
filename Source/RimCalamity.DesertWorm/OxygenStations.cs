using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class OxygenAirStation : Building
    {
        public string sourceKind;
        public const float Radius = 4f;
        public override void SpawnSetup(Map map, bool respawningAfterLoad = false)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            map.GetComponent<OxygenMap>()?.Register(this);
        }
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map?.GetComponent<OxygenMap>()?.Unregister(this);
            base.DeSpawn(mode);
        }
        public override string GetInspectString() => (base.GetInspectString() + "\n" + "RC_OxygenStationInspect".Translate(Radius)).Trim();
        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays(); GenDraw.DrawRadiusRing(Position, Radius);
        }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref sourceKind, "oxygenSourceKind"); }
    }

    // Entry stations supply a small radius; the laboratory supplies only its
    // recorded roofed footprint and is never an evacuation destination.
    public sealed partial class OxygenMap : MapComponent
    {
        private readonly HashSet<OxygenAirStation> stations = new();
        private bool seaBellPlaced, abyssBellPlaced;
        private int nextSeedTick = -1, attempts;
        public IEnumerable<OxygenAirStation> Stations => stations.Where(s => s.Spawned && !s.Destroyed && s.Map == map && s.sourceKind != "Laboratory");
        public bool Established => SunkenSeaEnvironment.AppliesTo(map) ? seaBellPlaced : abyssBellPlaced;
        public OxygenMap(Map map) : base(map) { }
        public void Register(OxygenAirStation station)
        {
            stations.Add(station);
            if (station.sourceKind == "Laboratory") retireLaboratoryStations = true;
        }
        public void Unregister(OxygenAirStation station) => stations.Remove(station);
        public bool Supplied(IntVec3 cell)
        {
            if (!cell.InBounds(map)) return false;
            if (LaboratorySupplied(cell)) return true;
            foreach (OxygenAirStation station in stations)
                if (station.Spawned && !station.Destroyed && station.Map == map && station.sourceKind != "Laboratory" &&
                    station.Position.DistanceToSquared(cell) <= OxygenAirStation.Radius * OxygenAirStation.Radius &&
                    GenSight.LineOfSight(cell, station.Position, map, true)) return true;
            return false;
        }
        public override void FinalizeInit()
        {
            InitializeLaboratoryAir();
            if (OxygenUtility.IsOxygenMap(map) && !Established) nextSeedTick = Find.TickManager.TicksGame + 1;
        }
        public override void MapComponentTick()
        {
            RetireLaboratoryStations();
            if (nextSeedTick < 0 || Find.TickManager.TicksGame < nextSeedTick) return;
            nextSeedTick = -1; Establish();
        }
        public void Establish()
        {
            if (!OxygenUtility.IsOxygenMap(map)) return;
            attempts++;
            if (SunkenSeaEnvironment.AppliesTo(map))
            {
                if (!seaBellPlaced)
                {
                    Thing entry = First("RC_SunkenSeaExit");
                    if (entry != null) seaBellPlaced = Place("SeaBell", entry.Position, 12f);
                }
            }
            else if (!abyssBellPlaced)
                abyssBellPlaced = Place("AbyssEntrance", AbyssUtility.LandingCell(map, 1), 9f);
            if (!Established && attempts < 3) nextSeedTick = Find.TickManager.TicksGame + 300;
        }
        private Thing First(string name)
        {
            ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(name);
            return d == null ? null : map.listerThings.ThingsOfDef(d).FirstOrDefault(t => t.Spawned && !t.Destroyed);
        }
        private bool Place(string kind, IntVec3 center, float radius)
        {
            if (Stations.Any(s => s.sourceKind == kind)) return true;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, radius, true))
            {
                if (!cell.InBounds(map) || cell.DistanceToSquared(center) < 9 || !cell.Standable(map) ||
                    map.areaManager.Home[cell] || cell.GetZone(map) != null || cell.GetFirstPawn(map) != null) continue;
                if (AbyssUtility.AppliesTo(map) && AbyssUtility.LayerAt(map, cell) != 1) continue;
                if (cell.GetThingList(map).Any(t => t.def.category != ThingCategory.Filth && t.def.category != ThingCategory.Plant)) continue;
                if (GenRadial.RadialCellsAround(cell, 2f, true).Any(c => !c.InBounds(map) || c.GetThingList(map).Any(t => t is MapPortal))) continue;
                var station = (OxygenAirStation)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_OxygenAirStation"));
                station.sourceKind = kind;
                GenSpawn.Spawn(station, cell, map);
                return true;
            }
            return false;
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref seaBellPlaced, "oxygenSeaBellPlaced");
            Scribe_Values.Look(ref abyssBellPlaced, "oxygenAbyssBellPlaced");
            ExposeLaboratoryAir();
        }
    }
}
