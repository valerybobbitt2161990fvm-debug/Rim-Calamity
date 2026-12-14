using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class DungeonChestProperties : DefModExtension
    {
        // Astral chests require Astrum Aureus instead of a physical key.
        public ThingDef key;
        public string signatureReward;
        public List<ThingDef> goldRewards;
        public bool retired;
        public bool requiresPlantera = true;
        public IntRange gold = new IntRange(4, 10);
    }

    public sealed class DungeonChestProgress : GameComponent
    {
        private bool aureusDefeated;
        public DungeonChestProgress(Game game) { }
        public static bool AureusDefeated => Current.Game?.GetComponent<DungeonChestProgress>()?.aureusDefeated == true;

        public static void NotifyAstrumAureusDefeated()
        {
            Current.Game.GetComponent<DungeonChestProgress>().aureusDefeated = true;
        }

        public override void ExposeData() => Scribe_Values.Look(ref aureusDefeated, "rcDungeonAureusDefeated");

    }

    public sealed class DungeonBiomeChest : Building_Crate
    {
        private bool unlocked;
        private bool signaturePlaced;
        private bool testThisChest;
        private GraphicData openedGraphic;
        internal bool Unlocked => unlocked;
        public override Graphic Graphic
        {
            get
            {
                if (!unlocked || Props.retired) return base.Graphic;
                if (openedGraphic == null)
                {
                    openedGraphic = new GraphicData();
                    openedGraphic.CopyFrom(def.graphicData);
                    openedGraphic.texPath = def.graphicData.texPath + "Open";
                }
                return openedGraphic.GraphicColoredFor(this);
            }
        }
        internal DungeonChestProperties Props => def.GetModExtension<DungeonChestProperties>();
        internal bool ProgressReady => (testThisChest && Prefs.DevMode) || (Props.key != null
            ? !Props.requiresPlantera || JungleProgression.PlanteraDefeated : DungeonChestProgress.AureusDefeated);
        private string Requirement => Props.key == null ? "RC_DungeonChestAureus".Translate().ToString() :
            (Props.requiresPlantera ? "RC_DungeonChestPlanteraKey" : "RC_DungeonChestMissingKey").Translate(Props.key.LabelCap).ToString();

        public override bool CanOpen => unlocked && base.CanOpen;

        public override void Open()
        {
            if (unlocked) base.Open();
        }

        public override void EjectContents()
        {
            if (unlocked) base.EjectContents();
        }

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (!unlocked) { absorbed = true; return; }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        // A chest which has already been opened can receive its exclusive item
        // when the corresponding equipment is added in a later release.
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (unlocked) AddSignatureIfAvailable();
        }

        private void AddSignatureIfAvailable()
        {
            if (signaturePlaced || Props.signatureReward.NullOrEmpty()) return;
            ThingDef rewardDef = DefDatabase<ThingDef>.GetNamedSilentFail(Props.signatureReward);
            if (rewardDef == null) return;
            Thing item = ThingMaker.MakeThing(rewardDef, rewardDef.MadeFromStuff ? GenStuff.DefaultStuffFor(rewardDef) : null);
            item.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Outsider);
            signaturePlaced = innerContainer.TryAdd(item);
            if (!signaturePlaced) item.Destroy();
            else BroadcastCompSignal("CrateContentsChanged");
        }

        public override string GetInspectString() => unlocked ? base.GetInspectString() :
            "RC_DungeonChestSealed".Translate() + "\n" + Requirement;

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo command in base.GetGizmos()) yield return command;
            if (!unlocked && Prefs.DevMode)
                yield return new Command_Action
                {
                    defaultLabel = "RC_DungeonChestTest".Translate(),
                    defaultDesc = "RC_DungeonChestTestDesc".Translate(),
                    icon = def.uiIcon,
                    action = PrepareTest
                };
        }

        private void PrepareTest()
        {
            if (!Prefs.DevMode || !Spawned || unlocked) return;
            testThisChest = true;
            if (Props.key != null)
                GenPlace.TryPlaceThing(ThingMaker.MakeThing(Props.key), Position, Map, ThingPlaceMode.Near);
            Messages.Message("RC_DungeonChestTestReady".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
        }

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            if (unlocked)
            {
                foreach (FloatMenuOption option in base.GetFloatMenuOptions(pawn)) yield return option;
                yield break;
            }
            if (!Spawned || pawn?.Faction != Faction.OfPlayer || pawn.Map != Map) yield break;
            string open = "RC_DungeonChestUnlock".Translate();
            if (!ProgressReady)
            {
                yield return new FloatMenuOption(open + " (" + Requirement + ")", null);
                yield break;
            }
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) ||
                !pawn.CanReserveAndReach(this, PathEndMode.Touch, Danger.Deadly))
            {
                yield return new FloatMenuOption(open + " (" + "RC_Temple_Unreachable".Translate() + ")", null);
                yield break;
            }
            Thing key = FindKey(pawn);
            if (Props.key != null && key == null)
            {
                yield return new FloatMenuOption(open + " (" + "RC_DungeonChestMissingKey".Translate(Props.key.LabelCap) + ")", null);
                yield break;
            }
            yield return new FloatMenuOption(open, () =>
            {
                Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_UnlockDungeonChest"), this, key);
                job.count = 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            });
        }

        private Thing FindKey(Pawn pawn)
        {
            ThingDef def = Props.key;
            if (def == null) return null;
            if (pawn.carryTracker.CarriedThing?.def == def) return pawn.carryTracker.CarriedThing;
            Thing pocket = pawn.inventory?.innerContainer.FirstOrDefault(t => t.def == def);
            return pocket ?? GenClosest.ClosestThingReachable(pawn.Position, Map, ThingRequest.ForDef(def),
                PathEndMode.Touch, TraverseParms.For(pawn, Danger.Deadly), validator: t =>
                    !t.IsForbidden(pawn) && pawn.CanReserve(t, stackCount: 1));
        }

        internal bool CanUnlock(Pawn pawn) => !unlocked && Spawned && ProgressReady && pawn.Spawned &&
            pawn.Faction == Faction.OfPlayer && pawn.Map == Map;

        internal bool Unlock(Pawn pawn, Thing key)
        {
            if (!CanUnlock(pawn) || !pawn.CanReachImmediate(this, PathEndMode.Touch)) return false;
            if (Props.key != null)
            {
                if (key == null || key.Destroyed || key.def != Props.key ||
                    (key != pawn.carryTracker.CarriedThing && key.holdingOwner != pawn.inventory?.innerContainer)) return false;
            }
            if (Props.goldRewards != null && !Map.GetComponent<DungeonLoot>().TryGiveGoldReward(Props.goldRewards, innerContainer)) return false;
            if (Props.key != null) key.SplitOff(1).Destroy();
            unlocked = true;
            DirtyMapMesh(Map);
            testThisChest = false;
            var gold = ThingMaker.MakeThing(ThingDefOf.Gold);
            gold.stackCount = Props.gold.RandomInRange;
            innerContainer.TryAdd(gold);
            if (Props.key != null && !Props.requiresPlantera)
            {
                var silver = ThingMaker.MakeThing(ThingDefOf.Silver);
                silver.stackCount = Rand.RangeInclusive(12, 32);
                innerContainer.TryAdd(silver);
                innerContainer.TryAdd(ThingMaker.MakeThing(ThingDefOf.MedicineHerbal));
            }
            AddSignatureIfAvailable();
            Open();
            return true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            // Old golden chests were plain buildings and have no saved container.
            if (Scribe.mode == LoadSaveMode.LoadingVars && innerContainer == null)
                innerContainer = new ThingOwner<Thing>(this);
            Scribe_Values.Look(ref unlocked, "rcDungeonChestUnlocked");
            Scribe_Values.Look(ref signaturePlaced, "rcDungeonChestSignaturePlaced");
        }
    }

    public sealed class JobDriver_UnlockDungeonChest : JobDriver
    {
        private DungeonBiomeChest Chest => job.targetA.Thing as DungeonBiomeChest;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing key = job.targetB.Thing;
            return Chest?.CanUnlock(pawn) == true && pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed) &&
                (Chest.Props.key == null || key != null && !key.Destroyed && key.def == Chest.Props.key &&
                (!key.Spawned || pawn.Reserve(key, job, stackCount: 1, errorOnFailed: errorOnFailed)));
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => Chest?.CanUnlock(pawn) != true);

            // Keep a stable set of toils across a save/load even after picking up the key.
            Toil touchChest = Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_Jump.JumpIf(touchChest, () => Chest.Props.key == null || job.targetB.Thing is not { Spawned: true });
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch).FailOnDespawnedNullOrForbidden(TargetIndex.B);
            yield return Toils_Haul.StartCarryThing(TargetIndex.B, failIfStackCountLessThanJobCount: true);
            yield return touchChest;
            yield return Toils_General.WaitWith(TargetIndex.A, 90, useProgressBar: true, face: TargetIndex.A, pathEndMode: PathEndMode.Touch);
            yield return Toils_General.Do(() =>
            {
                Thing key = Chest.Props.key != null && pawn.carryTracker.CarriedThing?.def == Chest.Props.key ?
                    pawn.carryTracker.CarriedThing : job.targetB.Thing;
                if (!Chest.Unlock(pawn, key)) EndJobWith(JobCondition.Incompletable);
            });
        }
    }
}
