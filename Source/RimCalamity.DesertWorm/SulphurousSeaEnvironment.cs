using System;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class SulphurousEnvironmentSettings : DefModExtension
    {
        public float exposureSeconds = 12f;
        public float recoverySeconds = 6f;
        public float damagePerSecond = 2f;
        public float ventDamage = 6f;
        public int ventIntervalTicks = 360;
    }

    // One bounded pass over spawned pawns per second; no per-pawn ticking comp or map scan.
    public sealed class SulphurousSeaEnvironment : MapComponent
    {
        private int nextPulse;
        public SulphurousSeaEnvironment(Map map) : base(map) { }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref nextPulse, "nextSulphurPulse", 0); }

        internal static bool AcidWater(TerrainDef terrain) => terrain != null &&
            (terrain.defName == "RC_SulphurousWaterShallow" || terrain.defName == "RC_SulphurousWaterDeep" || terrain.defName == "RC_SulphurousTrench");

        internal static bool Susceptible(Pawn pawn) => pawn != null && !pawn.Dead && pawn.RaceProps.IsFlesh &&
            pawn.def.GetModExtension<SulphurousSeaCreatureSettings>()?.acidImmune != true &&
            pawn.def.defName != "RC_NuclearToad" && pawn.def.defName != "RC_WildNuclearToad" &&
            !pawn.def.defName.StartsWith("RC_NuclearToad");

        public override void MapComponentTick()
        {
            int tick = Find.TickManager.TicksGame;
            if (tick < nextPulse) return;
            nextPulse = tick + 60;
            if (map.Biome?.defName != "RC_SulphurousSea") return;
            Pulse();
        }

        internal void Pulse()
        {
            SulphurousEnvironmentSettings settings = map.Biome.GetModExtension<SulphurousEnvironmentSettings>() ?? new SulphurousEnvironmentSettings();
            HediffDef exposure = DefDatabase<HediffDef>.GetNamed("RC_SulphurExposure");
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned.ToArray())
            {
                if (pawn.Dead || pawn.health == null) continue;
                Hediff h = pawn.health.hediffSet.GetFirstHediffOfDef(exposure);
                // TerrainAt returns a bridge/floor if present, so covered water is safe.
                bool immersed = Susceptible(pawn) && AcidWater(pawn.Position.GetTerrain(map));
                if (immersed)
                {
                    if (h == null) { h = HediffMaker.MakeHediff(exposure, pawn); h.Severity = 0; pawn.health.AddHediff(h); }
                    HediffComp_Disappears expiry = h.TryGetComp<HediffComp_Disappears>();
                    if (expiry != null) expiry.ticksToDisappear = Math.Max(60, (int)(settings.recoverySeconds * 60));
                    float protection = BloodPotions.SulphurFactor(pawn) * SulphurousArmor.AcidFactor(pawn);
                    h.Severity = Math.Min(1f, h.Severity + protection / Math.Max(1f, settings.exposureSeconds));
                    if (h.Severity >= .999f && settings.damagePerSecond > 0)
                        pawn.TakeDamage(new DamageInfo(DamageDefOf.Burn, settings.damagePerSecond * protection, 0f));
                }
                else if (h != null)
                {
                    h.Severity -= 1f / Math.Max(1f, settings.recoverySeconds);
                    if (h.Severity <= .001f) pawn.health.RemoveHediff(h);
                }
            }

            // Local vents use the map's def-indexed lister, never enumerate every cell.
            ThingDef ventDef = DefDatabase<ThingDef>.GetNamed("RC_SulphurousSteamVent");
            int interval = Math.Max(120, settings.ventIntervalTicks);
            int tickNow = Find.TickManager.TicksGame;
            foreach (Thing vent in map.listerThings.ThingsOfDef(ventDef).ToArray())
            {
                if (!vent.Spawned || vent.Position.Roofed(map)) continue;
                if ((tickNow + vent.thingIDNumber * 37) % interval >= 60) continue;
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(vent.Position, 1.4f, true))
                {
                    if (!cell.InBounds(map) || !GenSight.LineOfSight(vent.Position, cell, map)) continue;
                    foreach (Pawn pawn in cell.GetThingList(map).OfType<Pawn>().ToArray())
                        if (Susceptible(pawn) && settings.ventDamage > 0) pawn.TakeDamage(new DamageInfo(DamageDefOf.Burn, settings.ventDamage, 0f, instigator: vent));
                }
                if (Find.CurrentMap == map && !vent.Position.Fogged(map))
                {
                    // Visual randomness does not advance the simulation stream.
                    Rand.PushState(unchecked(tickNow ^ vent.thingIDNumber));
                    try { FleckMaker.ThrowSmoke(vent.DrawPos, map, 1.4f); FleckMaker.ThrowAirPuffUp(vent.DrawPos, map); }
                    finally { Rand.PopState(); }
                }
            }
            DrawWaterBubbles(tickNow);
        }

        private void DrawWaterBubbles(int tick)
        {
            if (Find.CurrentMap != map || Find.CameraDriver == null) return;
            CellRect view = Find.CameraDriver.CurrentViewRect;
            view.ClipInsideMap(map);
            if (view.Area <= 0) return;
            var random = new Random(unchecked(tick * 397 ^ map.uniqueID));
            Rand.PushState(unchecked(tick ^ map.uniqueID));
            try
            {
                for (int i = 0; i < 10; i++)
                {
                    var cell = new IntVec3(random.Next(view.minX, view.maxX + 1), 0, random.Next(view.minZ, view.maxZ + 1));
                    if (cell.Fogged(map) || cell.Roofed(map) || !AcidWater(cell.GetTerrain(map))) continue;
                    FleckMaker.WaterRipple(cell.ToVector3Shifted(), map, .4f);
                    FleckMaker.WaterSplash(cell.ToVector3Shifted(), map, .35f, .3f);
                }
            }
            finally { Rand.PopState(); }
        }
    }
}
