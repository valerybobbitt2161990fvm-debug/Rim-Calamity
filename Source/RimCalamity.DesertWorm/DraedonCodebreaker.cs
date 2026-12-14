using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [DefOf]
    public static class DraedonDecryptionDefOf
    {
        public static ThingDef RC_DraedonCodebreakerBase;
        public static ThingDef RC_DraedonDecryptionComputer;
        public static ThingDef RC_DraedonLongRangeSensor;
        public static ThingDef RC_DraedonAdvancedDisplay;
        public static ThingDef RC_DraedonPowerCell;
        public static ThingDef RC_SchematicPlanetoid;
        public static ThingDef RC_SchematicJungle;
        public static ResearchProjectDef RC_Research_SunkenSeaSchematic;
        public static ResearchProjectDef RC_Research_PlanetoidSchematic;
        public static ResearchProjectDef RC_Research_JungleSchematic;
        public static JobDef RC_DecryptPlanetoidSchematic;
        public static JobDef RC_DecryptJungleSchematic;
        public static JobDef RC_InstallDraedonDecryptionComputer;
        public static JobDef RC_InstallDraedonUpgrade;
        public static JobDef RC_TakeDraedonPowerCells;

        static DraedonDecryptionDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(DraedonDecryptionDefOf));
    }

    public sealed class Building_DraedonCodebreaker : Building
    {
        private bool hasDecryptionComputer;
        private bool hasLongRangeSensor;
        private bool hasAdvancedDisplay;
        // Complete stage sprites share the same footprint, perspective and attachment points.
        // Cache per building so a different ThingDef cannot supply another station's draw data.
        private readonly GraphicData[] installedGraphics = new GraphicData[3];
        internal bool HasDecryptionComputer => hasDecryptionComputer;
        internal bool HasLongRangeSensor => hasDecryptionComputer && hasLongRangeSensor;
        private bool HasAdvancedDisplay => HasLongRangeSensor && hasAdvancedDisplay;

        internal ThingDef NextUpgrade
        {
            get
            {
                if (!hasDecryptionComputer && DraedonDecryptionDefOf.RC_Research_SunkenSeaSchematic.IsFinished)
                    return DraedonDecryptionDefOf.RC_DraedonDecryptionComputer;
                if (hasDecryptionComputer && !hasLongRangeSensor &&
                    DraedonDecryptionDefOf.RC_Research_PlanetoidSchematic.IsFinished)
                    return DraedonDecryptionDefOf.RC_DraedonLongRangeSensor;
                if (HasLongRangeSensor && !hasAdvancedDisplay &&
                    DraedonDecryptionDefOf.RC_Research_JungleSchematic.IsFinished)
                    return DraedonDecryptionDefOf.RC_DraedonAdvancedDisplay;
                return null;
            }
        }

        public override Graphic Graphic
        {
            get
            {
                if (!hasDecryptionComputer) return base.Graphic;
                int stage = HasAdvancedDisplay ? 2 : HasLongRangeSensor ? 1 : 0;
                if (installedGraphics[stage] == null)
                {
                    var stageGraphic = new GraphicData();
                    stageGraphic.CopyFrom(def.graphicData);
                    stageGraphic.texPath = stage switch
                    {
                        2 => "RimCalamity/DraedonLab/CodebreakerWithDisplay",
                        1 => "RimCalamity/DraedonLab/CodebreakerWithSensor",
                        _ => "RimCalamity/DraedonLab/CodebreakerWithComputer"
                    };
                    installedGraphics[stage] = stageGraphic;
                }
                return installedGraphics[stage].GraphicColoredFor(this);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref hasDecryptionComputer, "draedonDecryptionComputerInstalled");
            Scribe_Values.Look(ref hasLongRangeSensor, "draedonLongRangeSensorInstalled");
            Scribe_Values.Look(ref hasAdvancedDisplay, "draedonAdvancedDisplayInstalled");
        }

        internal bool InstallUpgrade(Thing component)
        {
            if (!Spawned || Faction != Faction.OfPlayer || component == null ||
                component.Destroyed || component.stackCount < 1 || component.def != NextUpgrade)
                return false;

            ThingDef upgrade = component.def;
            component.SplitOff(1).Destroy();
            if (upgrade == DraedonDecryptionDefOf.RC_DraedonDecryptionComputer)
                hasDecryptionComputer = true;
            else if (upgrade == DraedonDecryptionDefOf.RC_DraedonLongRangeSensor)
            {
                hasLongRangeSensor = true;
                CompRefuelable cells = this.TryGetComp<CompRefuelable>();
                if (cells != null && cells.TargetFuelLevel < DraedonSchematicDecryption.JungleCells)
                    cells.TargetFuelLevel = DraedonSchematicDecryption.JungleCells;
            }
            else
                hasAdvancedDisplay = true;

            DirtyMapMesh(Map);
            string message = upgrade == DraedonDecryptionDefOf.RC_DraedonDecryptionComputer
                ? "RC_DraedonInstall_Complete".Translate()
                : "RC_DraedonInstall_UpgradeComplete".Translate(upgrade.LabelCap);
            Messages.Message(message, this, MessageTypeDefOf.PositiveEvent);
            return true;
        }

        public override string GetInspectString()
        {
            string status = (hasDecryptionComputer ? "RC_DraedonInstall_Installed" : "RC_DraedonInstall_Empty").Translate();
            if (HasLongRangeSensor) status += "\n" + "RC_DraedonInstall_SensorInstalled".Translate();
            if (HasAdvancedDisplay) status += "\n" + "RC_DraedonInstall_DisplayInstalled".Translate();
            string original = base.GetInspectString();
            return original.NullOrEmpty() ? status : original + "\n" + status;
        }

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            foreach (FloatMenuOption option in base.GetFloatMenuOptions(pawn))
                yield return option;
            if (pawn?.Faction != Faction.OfPlayer ||
                Faction != Faction.OfPlayer || !Spawned || pawn.Map != Map)
                yield break;

            ThingDef upgrade = NextUpgrade;
            if (upgrade == null) yield break;
            bool isComputer = upgrade == DraedonDecryptionDefOf.RC_DraedonDecryptionComputer;
            string label = isComputer ? "RC_DraedonInstall_Action".Translate()
                : "RC_DraedonInstall_UpgradeAction".Translate(upgrade.LabelCap);
            if (this.IsForbidden(pawn) || !pawn.CanReserveAndReach(this, PathEndMode.InteractionCell, Danger.Deadly))
            {
                yield return new FloatMenuOption(label + " (" + "RC_DraedonInstall_StationUnavailable".Translate() + ")", null);
                yield break;
            }

            Thing available = GenClosest.ClosestThingReachable(pawn.Position, Map,
                ThingRequest.ForDef(upgrade),
                PathEndMode.Touch, TraverseParms.For(pawn), validator: item => !item.IsForbidden(pawn) &&
                    pawn.CanReserve(item, stackCount: 1));
            if (available == null)
            {
                string reason = isComputer ? "RC_DraedonInstall_NeedComponent".Translate()
                    : "RC_DraedonInstall_UpgradeNeedComponent".Translate(upgrade.LabelCap);
                yield return new FloatMenuOption(label + " (" + reason + ")", null);
                yield break;
            }

            yield return new FloatMenuOption(label, () =>
            {
                JobDef install = isComputer ? DraedonDecryptionDefOf.RC_InstallDraedonDecryptionComputer
                    : DraedonDecryptionDefOf.RC_InstallDraedonUpgrade;
                Job job = JobMaker.MakeJob(install, available, this);
                job.count = 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            });
        }
    }

    public sealed class CompProperties_EncryptedDraedonSchematic : CompProperties
    {
        public CompProperties_EncryptedDraedonSchematic() => compClass = typeof(CompEncryptedDraedonSchematic);
    }

    internal static class DraedonSchematicDecryption
    {
        internal const int JungleCells = 95;

        internal readonly record struct Blueprint(ThingDef Schematic, ResearchProjectDef Research,
            ResearchProjectDef Prerequisite, JobDef Job, int RequiredCells, bool NeedsSensor,
            string ActionKey, string AlreadyDoneKey, string PrerequisiteKey, string CompleteKey)
        {
            internal AcceptanceReport CheckResearch()
            {
                if (Research.IsFinished) return AlreadyDoneKey.Translate();
                if (!Prerequisite.IsFinished) return PrerequisiteKey.Translate();
                return true;
            }

            internal AcceptanceReport CheckStation(Thing station, Pawn pawn, out int stage)
            {
                stage = 0;
                if (station is not { Spawned: true } || station.Map != pawn.Map ||
                    station.Faction != Faction.OfPlayer ||
                    station.def != DraedonDecryptionDefOf.RC_DraedonCodebreakerBase)
                    return "RC_DraedonDecrypt_NeedStation".Translate();

                stage = 1;
                if (station.def == DraedonDecryptionDefOf.RC_DraedonCodebreakerBase &&
                    station is not Building_DraedonCodebreaker { HasDecryptionComputer: true })
                    return "RC_DraedonDecrypt_NeedComputer".Translate();

                stage = 2;
                if (NeedsSensor && station is not Building_DraedonCodebreaker { HasLongRangeSensor: true })
                    return "RC_DraedonDecrypt_NeedSensor".Translate();

                stage = 3;
                if (station.TryGetComp<CompPowerTrader>()?.PowerOn != true)
                    return "RC_DraedonDecrypt_NoPower".Translate();

                stage = 4;
                if (station.TryGetComp<CompRefuelable>() is not { } cells || cells.Fuel < RequiredCells)
                    return "RC_DraedonDecrypt_NeedCells".Translate(RequiredCells);

                stage = 5;
                return true;
            }

            internal bool CanDecrypt(Thing station, Pawn pawn) =>
                CheckResearch().Accepted && CheckStation(station, pawn, out _).Accepted;
        }

        internal static Blueprint? ForItem(ThingDef source)
        {
            if (source == DraedonDecryptionDefOf.RC_SchematicPlanetoid)
                return ForJob(DraedonDecryptionDefOf.RC_DecryptPlanetoidSchematic);
            if (source == DraedonDecryptionDefOf.RC_SchematicJungle)
                return ForJob(DraedonDecryptionDefOf.RC_DecryptJungleSchematic);
            return null;
        }

        internal static Blueprint? ForJob(JobDef job)
        {
            if (job == DraedonDecryptionDefOf.RC_DecryptPlanetoidSchematic)
                return new Blueprint(DraedonDecryptionDefOf.RC_SchematicPlanetoid,
                    DraedonDecryptionDefOf.RC_Research_PlanetoidSchematic,
                    DraedonDecryptionDefOf.RC_Research_SunkenSeaSchematic, job, 50, false,
                    "RC_DraedonDecrypt_Action", "RC_DraedonDecrypt_AlreadyDone",
                    "RC_DraedonDecrypt_NeedSea", "RC_DraedonDecrypt_Complete");
            if (job == DraedonDecryptionDefOf.RC_DecryptJungleSchematic)
                return new Blueprint(DraedonDecryptionDefOf.RC_SchematicJungle,
                    DraedonDecryptionDefOf.RC_Research_JungleSchematic,
                    DraedonDecryptionDefOf.RC_Research_PlanetoidSchematic, job, JungleCells, true,
                    "RC_DraedonDecrypt_JungleAction", "RC_DraedonDecrypt_JungleAlreadyDone",
                    "RC_DraedonDecrypt_NeedPlanetoid", "RC_DraedonDecrypt_JungleComplete");
            return null;
        }
    }

    public sealed class CompEncryptedDraedonSchematic : ThingComp
    {
        public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn pawn)
        {
            if (pawn?.Faction != Faction.OfPlayer || !parent.Spawned || pawn.Map != parent.Map ||
                DraedonSchematicDecryption.ForItem(parent.def) is not { } blueprint)
                yield break;

            string label = blueprint.ActionKey.Translate();
            AcceptanceReport report = FindStation(blueprint, pawn, out Thing station);
            if (!report.Accepted)
            {
                yield return new FloatMenuOption(label + " (" + report.Reason + ")", null);
                yield break;
            }
            if (parent.IsForbidden(pawn) ||
                !pawn.CanReserveAndReach(parent, PathEndMode.Touch, Danger.Deadly, stackCount: 1))
            {
                yield return new FloatMenuOption(label + " (" + "RC_DraedonDecrypt_BlueprintUnavailable".Translate() + ")", null);
                yield break;
            }

            yield return new FloatMenuOption(label, () =>
            {
                Job job = JobMaker.MakeJob(blueprint.Job, parent, station);
                job.count = 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            });
        }

        private static AcceptanceReport FindStation(DraedonSchematicDecryption.Blueprint blueprint, Pawn pawn, out Thing station)
        {
            station = null;
            AcceptanceReport research = blueprint.CheckResearch();
            if (!research.Accepted) return research;

            AcceptanceReport blocked = "RC_DraedonDecrypt_NeedStation".Translate();
            int bestStationProgress = 0;
            int closestDistance = int.MaxValue;
            ThingDef[] stationDefs =
            {
                DraedonDecryptionDefOf.RC_DraedonCodebreakerBase
            };
            foreach (ThingDef stationDef in stationDefs)
            foreach (Thing candidate in pawn.Map.listerThings.ThingsOfDef(stationDef))
            {
                AcceptanceReport ready = blueprint.CheckStation(candidate, pawn, out int progress);
                if (!ready.Accepted)
                {
                    if (progress > bestStationProgress)
                    {
                        bestStationProgress = progress;
                        blocked = ready;
                    }
                    continue;
                }

                bestStationProgress = progress;
                blocked = "RC_DraedonDecrypt_StationUnavailable".Translate();
                int distance = pawn.Position.DistanceToSquared(candidate.Position);
                if (distance >= closestDistance || candidate.IsForbidden(pawn) ||
                    !pawn.CanReserveAndReach(candidate, PathEndMode.InteractionCell, Danger.Deadly))
                    continue;

                station = candidate;
                closestDistance = distance;
            }
            return station != null ? true : blocked;
        }

        public override string CompInspectStringExtra() =>
            DraedonSchematicDecryption.ForItem(parent.def) is { } blueprint && blueprint.Research.IsFinished
                ? blueprint.AlreadyDoneKey.Translate().Resolve() : null;
    }

    public sealed class JobDriver_DecryptDraedonSchematic : JobDriver
    {
        private const int DecryptionTicks = 1800;

        public override bool TryMakePreToilReservations(bool errorOnFailed) =>
            DraedonSchematicDecryption.ForJob(job.def) is { } blueprint &&
            job.targetA.Thing?.def == blueprint.Schematic &&
            pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed) &&
            pawn.Reserve(job.targetA, job, stackCount: 1, errorOnFailed: errorOnFailed);

        protected override IEnumerable<Toil> MakeNewToils()
        {
            if (DraedonSchematicDecryption.ForJob(job.def) is not { } blueprint)
            {
                yield return Toils_General.Do(() => EndJobWith(JobCondition.Incompletable));
                yield break;
            }
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            this.FailOnDespawnedNullOrForbidden(TargetIndex.B);
            this.FailOn(() => !blueprint.CanDecrypt(job.targetB.Thing, pawn));

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch)
                .FailOnDespawnedNullOrForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A, failIfStackCountLessThanJobCount: true);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.InteractionCell);
            yield return Toils_General.WaitWith(TargetIndex.B, DecryptionTicks, useProgressBar: true,
                    face: TargetIndex.B, pathEndMode: PathEndMode.InteractionCell)
                .FailOn(() => pawn.carryTracker.CarriedThing?.def != blueprint.Schematic);

            yield return Toils_General.Do(() => CompleteDecryption(blueprint));
        }

        private void CompleteDecryption(DraedonSchematicDecryption.Blueprint blueprint)
        {
            Thing station = job.targetB.Thing;
            Thing schematic = pawn.carryTracker.CarriedThing;
            if (pawn.Faction != Faction.OfPlayer || schematic?.def != blueprint.Schematic ||
                pawn.Position != station?.InteractionCell ||
                !blueprint.CanDecrypt(station, pawn))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            Find.ResearchManager.FinishProject(blueprint.Research, doCompletionDialog: false);
            station.TryGetComp<CompRefuelable>().ConsumeFuel(blueprint.RequiredCells);
            Messages.Message(blueprint.CompleteKey.Translate(), station, MessageTypeDefOf.PositiveEvent);
        }
    }
}
