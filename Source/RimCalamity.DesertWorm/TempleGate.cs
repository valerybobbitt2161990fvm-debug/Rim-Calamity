using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class TempleGate : Building
    {
        internal static ThingDef KeyDef => DefDatabase<ThingDef>.GetNamed("RC_TempleKey");

        public override string GetInspectString() => "RC_Temple_GateSealed".Translate() + "\n" +
            (JungleProgression.PlanteraDefeated ? "RC_Temple_KeyRequired" : "RC_Temple_PlanteraRequired").Translate();

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed) => absorbed = true;

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            if (!Spawned || pawn?.Faction != Faction.OfPlayer || pawn.Map != Map) yield break;
            string label = "RC_Temple_Unlock".Translate();
            if (!JungleProgression.PlanteraDefeated)
            {
                yield return new FloatMenuOption(label + " (" + "RC_Temple_PlanteraRequired".Translate() + ")", null);
                yield break;
            }
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) ||
                !pawn.CanReserveAndReach(this, PathEndMode.Touch, Danger.Deadly))
            {
                yield return new FloatMenuOption(label + " (" + "RC_Temple_Unreachable".Translate() + ")", null);
                yield break;
            }
            Thing key = FindKey(pawn);
            if (key == null)
            {
                yield return new FloatMenuOption(label + " (" + "RC_Temple_KeyRequired".Translate() + ")", null);
                yield break;
            }
            yield return new FloatMenuOption(label, () =>
            {
                Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_UnlockTempleGate"), this, key);
                job.count = 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            });
        }

        private static Thing FindKey(Pawn pawn)
        {
            if (pawn.carryTracker.CarriedThing?.def == KeyDef) return pawn.carryTracker.CarriedThing;
            Thing carried = pawn.inventory?.innerContainer.FirstOrDefault(item => item.def == KeyDef);
            if (carried != null) return carried;
            return pawn.Map.listerThings.ThingsOfDef(KeyDef).Where(key => !key.IsForbidden(pawn) &&
                pawn.CanReserveAndReach(key, PathEndMode.Touch, Danger.Deadly, stackCount: 1))
                .OrderBy(key => key.Position.DistanceToSquared(pawn.Position)).FirstOrDefault();
        }

        internal bool TryUnlock(Pawn pawn)
        {
            Thing key = pawn.carryTracker.CarriedThing;
            if (!Spawned || !JungleProgression.PlanteraDefeated || pawn.Faction != Faction.OfPlayer ||
                pawn.Map != Map || !pawn.CanReachImmediate(this, PathEndMode.Touch) || key?.def != KeyDef)
                return false;
            Map map = Map;
            IntVec3 cell = Position;
            key.SplitOff(1).Destroy();
            map.GetComponent<TempleLockContents>().MarkUnlocked();
            Destroy(DestroyMode.Vanish);
            Messages.Message("RC_Temple_Unlocked".Translate(), new TargetInfo(cell, map), MessageTypeDefOf.PositiveEvent, false);
            return true;
        }
    }

    public sealed class JobDriver_UnlockTempleGate : JobDriver
    {
        private TempleGate Gate => job.targetA.Thing as TempleGate;

        private bool CanUnlock() => JungleProgression.PlanteraDefeated && pawn.Faction == Faction.OfPlayer &&
            Gate is { Spawned: true } gate && gate.Map == pawn.Map;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing key = job.targetB.Thing;
            return CanUnlock() && key?.def == TempleGate.KeyDef && !key.Destroyed &&
                pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed) &&
                (!key.Spawned || pawn.Reserve(job.targetB, job, stackCount: 1, errorOnFailed: errorOnFailed));
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !CanUnlock());
            Thing keyTarget = job.targetB.Thing;
            if (keyTarget == null || keyTarget.Destroyed)
            {
                yield return Toils_General.Do(() => EndJobWith(JobCondition.Incompletable));
                yield break;
            }
            if (keyTarget.Spawned)
            {
                yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch)
                    .FailOnDespawnedNullOrForbidden(TargetIndex.B);
                yield return Toils_Haul.StartCarryThing(TargetIndex.B, failIfStackCountLessThanJobCount: true);
            }
            else
            {
                yield return Toils_General.Do(() =>
                {
                    Thing key = job.targetB.Thing;
                    if (key != null && pawn.carryTracker.CarriedThing == key) return;
                    if (key == null || key.Destroyed || pawn.inventory == null ||
                        pawn.carryTracker.CarriedThing != null || key.holdingOwner != pawn.inventory.innerContainer ||
                        pawn.inventory.innerContainer.TryTransferToContainer(key, pawn.carryTracker.innerContainer, 1) != 1)
                        EndJobWith(JobCondition.Incompletable);
                });
            }
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.WaitWith(TargetIndex.A, 120, useProgressBar: true,
                face: TargetIndex.A, pathEndMode: PathEndMode.Touch)
                .FailOn(() => pawn.carryTracker.CarriedThing?.def != TempleGate.KeyDef);
            yield return Toils_General.Do(() =>
            {
                if (Gate?.TryUnlock(pawn) != true) EndJobWith(JobCondition.Incompletable);
            });
        }
    }

    public sealed class TempleLockContents : CustomMapComponent
    {
        private bool initialized;
        private bool unlocked;
        public TempleLockContents(Map map) : base(map) { }
        internal void MarkGenerated() => initialized = true;
        internal void MarkUnlocked() { initialized = true; unlocked = true; }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (!initialized) TryMigrate();
        }

        public override void MapComponentTick()
        {
            if (!initialized && Find.TickManager.TicksGame % 250 == 0) TryMigrate();
        }

        private void TryMigrate()
        {
            // The altar is local to this map; portal cross-references may still be
            // resolving when an old pocket map is finalized.
            if (map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("RC_TempleAltar")).Count == 0)
            { initialized = true; return; }
            Thing exit = map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("RC_JungleUndergroundExit"))
                .FirstOrDefault();
            if (unlocked) { initialized = true; return; }

            ThingDef gateDef = DefDatabase<ThingDef>.GetNamed("RC_TempleGate");
            Thing oldGate = map.listerThings.ThingsOfDef(gateDef).FirstOrDefault();
            IntVec3 entry = exit?.Position ?? new IntVec3(map.Center.x, 0, 9);
            IntVec3 center = oldGate?.Position ?? entry + new IntVec3(0, 0, 11);
            CellRect footprint = GenAdj.OccupiedRect(center, Rot4.North, gateDef.size);
            var obsolete = new HashSet<Thing>();
            foreach (IntVec3 cell in footprint)
            {
                if (!cell.InBounds(map)) return;
                foreach (Thing thing in cell.GetThingList(map))
                {
                    if (thing == oldGate) continue;
                    if (thing is Building building &&
                        (building.def.building?.isNaturalRock == true || building.def.defName == "RC_TempleWall"))
                        obsolete.Add(thing);
                    else if (thing is Plant || thing is Filth) continue;
                    else return; // Retry after a colonist/item clears the doorway; never erase it.
                }
            }
            foreach (Thing wall in obsolete) wall.Destroy(DestroyMode.Vanish);
            foreach (IntVec3 cell in footprint)
            {
                cell.GetPlant(map)?.Destroy();
                map.terrainGrid.SetTerrain(cell, DefDatabase<TerrainDef>.GetNamed("RC_TempleMosaic"));
            }
            // Old saves retain the serialized Building_Door class even after Def changes.
            if (oldGate is not TempleGate)
            {
                oldGate?.Destroy(DestroyMode.Vanish);
                GenSpawn.Spawn(gateDef, center, map, Rot4.North);
            }
            initialized = true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref initialized, "rcTempleGateMigrated");
            Scribe_Values.Look(ref unlocked, "rcTempleGateUnlocked");
        }
    }
}
