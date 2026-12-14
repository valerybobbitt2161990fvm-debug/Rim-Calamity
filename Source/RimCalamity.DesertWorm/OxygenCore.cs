using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class OxygenPawnProperties : DefModExtension
    {
        public bool doesNotBreathe;
    }

    public sealed class OxygenRecord : IExposable
    {
        public Pawn pawn;
        public float oxygen = 1f;
        public IntVec3 lastCell = IntVec3.Invalid;
        public int lastMapId = -1, stationaryTicks, graceUntil, warningLevel;
        internal int nextRouteTick, routeMap = -1, lastAutoOrder = -99999;
        internal Thing routeTarget;
        internal float routeTicks;
        internal IntVec3 routeOrigin = IntVec3.Invalid;
        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref oxygen, "oxygen", 1f);
            Scribe_Values.Look(ref lastCell, "lastCell", IntVec3.Invalid);
            Scribe_Values.Look(ref lastMapId, "lastMapId", -1);
            Scribe_Values.Look(ref stationaryTicks, "stationaryTicks");
            Scribe_Values.Look(ref graceUntil, "graceUntil");
            Scribe_Values.Look(ref warningLevel, "warningLevel");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) oxygen = Mathf.Clamp01(oxygen);
        }
    }

    public static class OxygenUtility
    {
        public const int FullOxygenTicks = 12000;
        public const int MigrationGraceTicks = 6000;
        public static OxygenWorld World => Current.Game?.GetComponent<OxygenWorld>();
        public static bool IsOxygenMap(Map map) => map is { Disposed: false } &&
            (SunkenSeaEnvironment.AppliesTo(map) || AbyssUtility.AppliesTo(map));
        public static bool NeedsAir(Pawn pawn) => pawn != null && !pawn.Dead && !pawn.Destroyed && !pawn.Suspended && pawn.RaceProps.IsFlesh &&
            !pawn.RaceProps.IsMechanoid && pawn is not (AbyssCreature or SunkenSeaCreature or SulphurousSeaCreature or ClamPawn or NuclearToad) &&
            pawn.def.GetModExtension<OxygenPawnProperties>()?.doesNotBreathe != true;
        public static bool Supplied(Pawn pawn)
        {
            Map map = pawn?.MapHeld;
            return !IsOxygenMap(map) || map.GetComponent<OxygenMap>()?.Supplied(pawn.PositionHeld) == true;
        }
        public static bool IsUnderwater(Pawn pawn) => pawn != null && IsOxygenMap(pawn.MapHeld) && !Supplied(pawn);
        public static int CurrentLayer(Pawn pawn) => pawn?.MapHeld is Map m ? AbyssUtility.LayerAt(m, pawn.PositionHeld) : 0;
        public static float MapUseFactor(Pawn pawn) => CurrentLayer(pawn) switch { 1 => 1.5f, 2 => 2.5f, _ => 1f };
        public static float EquipmentUseFactor(Pawn pawn)
        {
            float factor = 1f;
            if (pawn?.apparel != null)
                foreach (Apparel item in pawn.apparel.WornApparel)
                    if (!item.Destroyed && item.def.GetModExtension<DivingProperties>() is DivingProperties props)
                        factor = Math.Min(factor, Mathf.Clamp(props.oxygenUseFactor, .05f, 1f));
            return factor;
        }
        public static bool HasCrest(Pawn pawn) => pawn?.apparel?.WornApparel.Any(a => !a.Destroyed && a.def.GetModExtension<DivingProperties>()?.oceanCrest == true) == true;
        public static bool HasDepthsCharm(Pawn pawn) => pawn?.apparel?.WornApparel.Any(a => !a.Destroyed && a.def.GetModExtension<DivingProperties>()?.depthsCharm == true) == true;
        public static bool RestingWithCrest(Pawn pawn) => HasCrest(pawn) && pawn?.Spawned == true &&
            pawn.pather?.Moving != true && (World?.RecordFor(pawn, false)?.stationaryTicks ?? 0) >= 120;
        public static float ConsumeFactor(Pawn pawn) => MapUseFactor(pawn) * EquipmentUseFactor(pawn) *
            (CurrentLayer(pawn) > 0 && RestingWithCrest(pawn) ? .5f : 1f);
        // Future Crush Depth must opt into this named interface. Riptide and ordinary toxins do not call it.
        public static float CrushDepthExtraUseFactor(Pawn pawn) => HasDepthsCharm(pawn) ? 0f : 1f;
        public static float Oxygen(Pawn pawn) => World?.RecordFor(pawn, false)?.oxygen ?? 1f;
        public static int GraceTicks(Pawn pawn) => Math.Max(0, (World?.RecordFor(pawn, false)?.graceUntil ?? 0) - Find.TickManager.TicksGame);
        public static float RemainingTicks(Pawn pawn) => Oxygen(pawn) * FullOxygenTicks / Math.Max(.01f, ConsumeFactor(pawn));
        public static bool RequestEvacuation(Pawn pawn, out string reason) => OxygenEvacuation.Request(pawn, true, out reason);
    }

    public sealed class OxygenWorld : GameComponent
    {
        private List<OxygenRecord> records = new();
        private readonly Dictionary<Pawn, OxygenRecord> index = new();
        private int version, lastPulse = -1;
        private bool legacyMigration;
        public IReadOnlyList<OxygenRecord> Records => records;
        public OxygenWorld(Game game) { }
        public OxygenRecord RecordFor(Pawn pawn, bool create = true)
        {
            if (pawn == null) return null;
            if (index.TryGetValue(pawn, out OxygenRecord existing)) return existing;
            if (!create) return null;
            var result = new OxygenRecord { pawn = pawn };
            records.Add(result); index.Add(pawn, result);
            return result;
        }
        public override void StartedNewGame() { version = 1; legacyMigration = false; }
        public override void LoadedGame() { legacyMigration |= version == 0; version = 1; lastPulse = -1; }
        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % 60 == 0) Pulse();
        }
        public void Pulse()
        {
            int now = Find.TickManager.TicksGame;
            if (lastPulse == now) return;
            lastPulse = now;
            foreach (Map map in Find.Maps)
            {
                if (!OxygenUtility.IsOxygenMap(map)) continue;
                foreach (Pawn pawn in map.mapPawns.AllPawns)
                {
                    if (pawn.MapHeld != map) continue;
                    if (OxygenUtility.NeedsAir(pawn))
                    {
                        OxygenRecord record = RecordFor(pawn);
                        if (legacyMigration) record.graceUntil = now + OxygenUtility.MigrationGraceTicks;
                    }
                    if (pawn.carryTracker?.CarriedThing is Pawn carried && OxygenUtility.NeedsAir(carried))
                    {
                        OxygenRecord passenger = RecordFor(carried);
                        if (legacyMigration) passenger.graceUntil = now + OxygenUtility.MigrationGraceTicks;
                    }
                }
            }
            legacyMigration = false;
            // Records outside the two maps are kept until they recover; a cross-map
            // handoff never resets air, and carried pawns use their holder's map/cell.
            for (int i = records.Count - 1; i >= 0; --i)
            {
                OxygenRecord record = records[i]; Pawn pawn = record.pawn;
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                { if (pawn != null) index.Remove(pawn); records.RemoveAt(i); continue; }
                Advance(record, now);
                if (!OxygenUtility.IsOxygenMap(pawn.MapHeld) && record.oxygen >= 1f && Hypoxia(pawn) == null)
                { index.Remove(pawn); records.RemoveAt(i); }
            }
        }
        private void Advance(OxygenRecord record, int now)
        {
            Pawn pawn = record.pawn;
            Map map = pawn.MapHeld; IntVec3 cell = pawn.PositionHeld;
            int mapId = map?.uniqueID ?? -1;
            bool stationary = pawn.Spawned && pawn.pather?.Moving != true && cell == record.lastCell && mapId == record.lastMapId;
            record.stationaryTicks = stationary ? Math.Min(1200, record.stationaryTicks + 60) : 0;
            record.lastCell = cell; record.lastMapId = mapId;
            bool supplied = OxygenUtility.Supplied(pawn) || !OxygenUtility.NeedsAir(pawn);
            bool crestRecovery = !supplied && OxygenUtility.CurrentLayer(pawn) == 0 && OxygenUtility.RestingWithCrest(pawn);
            if (supplied) record.oxygen = Math.Min(1f, record.oxygen + .025f);
            else if (crestRecovery) record.oxygen = Math.Min(1f, record.oxygen + .015f);
            else if (now >= record.graceUntil)
                record.oxygen = Math.Max(0f, record.oxygen - 60f / OxygenUtility.FullOxygenTicks * OxygenUtility.ConsumeFactor(pawn));

            Hediff deprivation = Hypoxia(pawn);
            if (record.oxygen <= .000001f && !supplied && !crestRecovery && now >= record.graceUntil)
            {
                if (deprivation == null)
                    deprivation = pawn.health.AddHediff(DefDatabase<HediffDef>.GetNamed("RC_OxygenDeprivation"));
                deprivation.Severity += OxygenUtility.CurrentLayer(pawn) > 0 && OxygenUtility.HasDepthsCharm(pawn) ? .005f : .01f;
                if (deprivation.Severity >= 1f && !pawn.Dead) pawn.Kill(null, deprivation);
            }
            else if (deprivation != null && (supplied || crestRecovery))
            {
                deprivation.Severity -= .04f;
                if (deprivation.Severity <= .0001f) pawn.health.RemoveHediff(deprivation);
            }
            if (pawn.Dead) return;
            if (record.oxygen >= .5f) record.warningLevel = 0;
            int warning = record.oxygen <= .1f ? 2 : record.oxygen <= .25f ? 1 : 0;
            if (warning > record.warningLevel && pawn.IsColonist && pawn.Faction == Faction.OfPlayer)
            {
                record.warningLevel = warning;
                Messages.Message((warning == 2 ? "RC_OxygenCritical" : "RC_OxygenLow").Translate(pawn.LabelShort),
                    pawn, MessageTypeDefOf.NegativeEvent, false);
            }
            if (!supplied && now >= record.graceUntil) OxygenEvacuation.CheckAutomatic(record, now);
        }
        public static Hediff Hypoxia(Pawn pawn) => pawn?.health?.hediffSet.hediffs.FirstOrDefault(h => h.def.defName == "RC_OxygenDeprivation");
        public override void ExposeData()
        {
            Scribe_Values.Look(ref version, "rcOxygenVersion");
            Scribe_Values.Look(ref legacyMigration, "rcOxygenMigrationPending");
            Scribe_Collections.Look(ref records, "rcOxygenRecords", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                records ??= new(); index.Clear();
                records.RemoveAll(r => r?.pawn == null);
                foreach (OxygenRecord record in records) index[record.pawn] = record;
            }
        }
    }

    public sealed class Hediff_OxygenDeprivation : Hediff { }

    internal static class OxygenEvacuation
    {
        private static bool Controllable(Pawn pawn) => pawn?.Spawned == true && pawn.IsColonistPlayerControlled &&
            !pawn.Dead && !pawn.Downed && !pawn.InMentalState && pawn.jobs != null;
        internal static void CheckAutomatic(OxygenRecord record, int now)
        {
            Pawn pawn = record.pawn;
            if (!Controllable(pawn) || pawn.Drafted || pawn.CurJob?.def == JobDefOf.EnterPortal ||
                pawn.CurJob?.def.defName == "RC_OxygenRecover" || now - record.lastAutoOrder < 300) return;
            Pawn carried = pawn.carryTracker?.CarriedThing as Pawn;
            float oxygen = Math.Min(record.oxygen, carried != null && OxygenUtility.NeedsAir(carried) ? OxygenUtility.Oxygen(carried) : 1f);
            if (oxygen > .85f) return;
            if (!FindRoute(pawn, record, false))
            {
                if (oxygen <= .25f && now - record.lastAutoOrder >= 1800)
                {
                    record.lastAutoOrder = now;
                    Messages.Message("RC_OxygenNoRoute".Translate(pawn.LabelShort), pawn, MessageTypeDefOf.NegativeEvent, false);
                }
                return;
            }
            float factor = OxygenUtility.MapUseFactor(pawn) * OxygenUtility.EquipmentUseFactor(pawn);
            if (carried != null && OxygenUtility.NeedsAir(carried))
                factor = Math.Max(factor, OxygenUtility.MapUseFactor(carried) * OxygenUtility.EquipmentUseFactor(carried));
            float reserve = .15f;
            float localDrift = record.routeOrigin.DistanceTo(pawn.Position) * pawn.TicksPerMoveCardinal * 2f;
            if (oxygen <= (record.routeTicks + localDrift + 240f) * factor / OxygenUtility.FullOxygenTicks + reserve)
                Request(pawn, false, out _);
        }
        internal static bool Request(Pawn pawn, bool manual, out string reason)
        {
            reason = "RC_OxygenCannotEvacuate".Translate();
            if (!Controllable(pawn) || !OxygenUtility.IsOxygenMap(pawn.Map)) return false;
            OxygenRecord record = OxygenUtility.World.RecordFor(pawn);
            if (!FindRoute(pawn, record, manual)) { reason = "RC_OxygenRouteUnavailable".Translate(); return false; }
            Thing destination = record.routeTarget;
            Job job = JobMaker.MakeJob(destination is MapPortal ? JobDefOf.EnterPortal : DefDatabase<JobDef>.GetNamed("RC_OxygenRecover"), destination);
            job.playerForced = manual; job.locomotionUrgency = LocomotionUrgency.Jog;
            record.lastAutoOrder = Find.TickManager.TicksGame;
            // Native EnterPortal preserves carried people across its actual map handoff.
            // Preserve them while replacing the current rescue/haul job as well.
            pawn.jobs.StartJob(job, JobCondition.InterruptForced, tag: JobTag.Misc, keepCarryingThingOverride: true);
            reason = null;
            if (!manual) Messages.Message("RC_OxygenAutoReturn".Translate(pawn.LabelShort), pawn, MessageTypeDefOf.NeutralEvent, false);
            return true;
        }
        private static bool FindRoute(Pawn pawn, OxygenRecord record, bool force)
        {
            int now = Find.TickManager.TicksGame;
            // Old cached laboratory outlets are never valid return targets.
            if (record.routeTarget is OxygenAirStation { sourceKind: "Laboratory" }) record.nextRouteTick = 0;
            bool nearCachedStart = record.routeOrigin.IsValid && record.routeOrigin.DistanceToSquared(pawn.Position) <= 16;
            if (!force && nearCachedStart && now < record.nextRouteTick && record.routeMap == pawn.Map.uniqueID &&
                record.routeTarget is { Spawned: true } && record.routeTarget.Map == pawn.Map) return true;
            if (!force && nearCachedStart && now < record.nextRouteTick && record.routeMap == pawn.Map.uniqueID && record.routeTarget == null) return false;
            record.nextRouteTick = now + 300; record.routeMap = pawn.Map.uniqueID; record.routeTarget = null; record.routeTicks = float.MaxValue;
            record.routeOrigin = pawn.Position;
            IEnumerable<Thing> candidates = pawn.Map.GetComponent<OxygenMap>().Stations.Cast<Thing>();
            foreach (string name in new[] { "RC_SunkenSeaExit", "RC_AbyssReturn" })
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                if (d != null) candidates = candidates.Concat(pawn.Map.listerThings.ThingsOfDef(d).Where(t =>
                    t is MapPortal portal && portal.IsEnterable(out _) && portal.GetOtherMap() is Map other && !OxygenUtility.IsOxygenMap(other)));
            }
            foreach (Thing candidate in candidates.Where(t => t.Spawned && !t.Destroyed).OrderBy(t => t.Position.DistanceToSquared(pawn.Position)).Take(4))
            {
                using PawnPath path = pawn.Map.pathFinder.FindPathNow(pawn.Position, candidate, pawn,
                    peMode: candidate is MapPortal ? PathEndMode.Touch : PathEndMode.OnCell);
                if (!path.Found) continue;
                float estimate = path.TotalCost * 1.25f + (candidate is MapPortal ? 90f : 0f);
                if (estimate < record.routeTicks) { record.routeTarget = candidate; record.routeTicks = estimate; }
            }
            return record.routeTarget != null;
        }
    }

    public sealed class JobDriver_OxygenRecover : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.OnCell);
            Toil recover = ToilMaker.MakeToil("RecoverOxygen");
            recover.defaultCompleteMode = ToilCompleteMode.Never;
            recover.tickIntervalAction = delta =>
            {
                if (!OxygenUtility.Supplied(pawn)) { EndJobWith(JobCondition.Incompletable); return; }
                Pawn carried = pawn.carryTracker?.CarriedThing as Pawn;
                if (OxygenUtility.Oxygen(pawn) < .95f || carried != null && OxygenUtility.NeedsAir(carried) && OxygenUtility.Oxygen(carried) < .95f) return;
                if (carried != null && !pawn.Drafted) pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
                ReadyForNextToil();
            };
            yield return recover;
        }
    }
}
