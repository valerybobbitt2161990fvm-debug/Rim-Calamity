using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class AbyssAncientChest : Building_Crate
    {
        private bool prepared, unlocked;
        private string primaryReward;
        public string PrimaryReward => primaryReward;
        public bool Unlocked => unlocked;
        public override bool CanOpen => unlocked && base.CanOpen;
        public void SetReward(string name) { if (!prepared) primaryReward = name; }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (prepared || respawningAfterLoad) return;
            primaryReward ??= AbyssTreasureSites.Rewards.RandomElement();
            Add(primaryReward, 1);
            Add("Silver", Rand.RangeInclusive(25, 50));
            Add("Gold", Rand.RangeInclusive(2, 4));
            Add("MedicineHerbal", 1);
            Add("Pemmican", Rand.RangeInclusive(8, 15));
            prepared = true;
            BroadcastCompSignal("CrateContentsChanged");
        }
        private void Add(string name, int count)
        {
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(name));
            item.stackCount = count;
            item.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Outsider);
            if (!innerContainer.TryAdd(item)) item.Destroy();
        }
        public override void Open() { if (unlocked) base.Open(); }
        public override void EjectContents() { if (unlocked) base.EjectContents(); }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            // Native Building_Casket.Destroy drops its container directly for
            // KillFinalize/Deconstruct, bypassing EjectContents and CanOpen.
            if (!unlocked) innerContainer.ClearAndDestroyContents();
            base.Destroy(mode);
        }
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (!unlocked) { absorbed = true; return; }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }
        public override string GetInspectString() => unlocked ? base.GetInspectString() :
            (SkeletronProgression.Defeated ? "RC_AbyssChestReady" : "RC_AbyssChestSealed").Translate();

        public bool CanUnlock(Pawn pawn) => !unlocked && prepared && Spawned && SkeletronProgression.Defeated &&
            pawn is { Spawned: true, Dead: false, Downed: false } && pawn.Map == Map &&
            pawn.IsColonistPlayerControlled && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);
        public bool Unlock(Pawn pawn)
        {
            if (!CanUnlock(pawn) || !pawn.CanReachImmediate(this, PathEndMode.Touch)) return false;
            unlocked = true;
            Open();
            DirtyMapMesh(Map);
            return true;
        }
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            if (unlocked)
            {
                foreach (var option in base.GetFloatMenuOptions(pawn)) yield return option;
                yield break;
            }
            if (pawn?.IsColonistPlayerControlled != true || pawn.Map != Map) yield break;
            string label = "RC_AbyssChestOpen".Translate();
            if (!SkeletronProgression.Defeated)
            { yield return new FloatMenuOption(label + " (" + "RC_AbyssChestSealed".Translate() + ")", null); yield break; }
            if (!CanUnlock(pawn) || !pawn.CanReserveAndReach(this, PathEndMode.Touch, Danger.Deadly))
            { yield return new FloatMenuOption(label + " (" + "RC_Temple_Unreachable".Translate() + ")", null); yield break; }
            yield return new FloatMenuOption(label, () => pawn.jobs.TryTakeOrderedJob(
                JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_OpenAbyssChest"), this), JobTag.Misc));
        }
        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.LoadingVars && innerContainer == null) innerContainer = new ThingOwner<Thing>(this);
            Scribe_Values.Look(ref prepared, "abyssChestPrepared");
            Scribe_Values.Look(ref unlocked, "abyssChestUnlocked");
            Scribe_Values.Look(ref primaryReward, "abyssChestReward");
        }
    }

    public sealed class JobDriver_OpenAbyssChest : JobDriver
    {
        private AbyssAncientChest Chest => job.targetA.Thing as AbyssAncientChest;
        public override bool TryMakePreToilReservations(bool errorOnFailed) => Chest?.CanUnlock(pawn) == true &&
            pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            this.FailOn(() => Chest?.CanUnlock(pawn) != true);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.WaitWith(TargetIndex.A, 120, useProgressBar: true, face: TargetIndex.A, pathEndMode: PathEndMode.Touch);
            yield return Toils_General.Do(() => { if (!Chest.Unlock(pawn)) EndJobWith(JobCondition.Incompletable); });
        }
    }

    public sealed class AbyssTreasureSites : MapComponent
    {
        public static readonly string[] Rewards = { "RC_Archerfish", "RC_BallOFugu", "RC_BlackAnurian", "RC_HerringStaff",
            "RC_Lionfish", "RC_StrangeOrb", "RC_TorrentialTear" };
        private bool established, depthsCharmEstablished;
        private IntVec3 depthsCharmSite = IntVec3.Invalid;
        private int nextAttempt = -1;
        private List<IntVec3> sites = new();
        public bool Established => established;
        public bool DepthsCharmEstablished => depthsCharmEstablished;
        public IntVec3 DepthsCharmSite => depthsCharmSite;
        public IReadOnlyList<IntVec3> Sites => sites;
        public AbyssTreasureSites(Map map) : base(map) { }
        public override void FinalizeInit()
        { if ((!established || !depthsCharmEstablished) && AbyssUtility.AppliesTo(map)) nextAttempt = Find.TickManager.TicksGame + 1; }
        public override void MapComponentTick()
        {
            if (nextAttempt < 0 || Find.TickManager.TicksGame < nextAttempt) return;
            nextAttempt = -1;
            Establish();
            EstablishDepthsCharm();
        }
        public int Establish()
        {
            if (established || !AbyssUtility.AppliesTo(map)) return 0;
            var random = new Random(unchecked(map.uniqueID * 397 ^ 0x3AB71203));
            var rewards = Rewards.OrderBy(_ => random.Next()).ToArray();
            var players = map.mapPawns.AllPawnsSpawned.Where(p => p.Faction == Faction.OfPlayer).Select(p => p.Position).ToArray();
            var portals = map.listerThings.AllThings.Where(t => t is MapPortal or PocketMapExit ||
                t.def.defName == "RC_AbyssDescentPlaceholder").Select(t => t.Position).ToArray();
            var candidates = Reachable().Where(c => SafeCell(c, players, portals)).OrderBy(_ => random.Next()).ToList();
            int added = 0;
            // A shuffled cycle of seven rewards, spaced through the second band.
            // The ledger survives destruction and harvesting; absence is never a refill signal.
            for (int i = 0; i < rewards.Length; i++)
            {
                int desiredZ = 20 + i * 14;
                IntVec3 cell = candidates.Where(c => sites.All(s => s.DistanceToSquared(c) >= 12 * 12))
                    .OrderBy(c => Math.Abs(c.z - desiredZ)).FirstOrDefault(IntVec3.Invalid);
                if (!cell.IsValid) continue;
                var chest = (AbyssAncientChest)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_AncientTreasureChest"));
                chest.SetReward(rewards[i]);
                GenSpawn.Spawn(chest, cell, map, Rot4.South);
                sites.Add(cell); added++;
            }
            established = true;
            return added;
        }
        public int EstablishDepthsCharm()
        {
            if (!established || depthsCharmEstablished || !AbyssUtility.AppliesTo(map)) return 0;
            // A separate versioned supplement preserves every old chest and its
            // contents, including opened/destroyed chests. Never infer from absence.
            var players = map.mapPawns.AllPawnsSpawned.Where(p => p.Faction == Faction.OfPlayer).Select(p => p.Position).ToArray();
            var portals = map.listerThings.AllThings.Where(t => t is MapPortal or PocketMapExit ||
                t.def.defName == "RC_AbyssDescentPlaceholder").Select(t => t.Position).ToArray();
            IntVec3 cell = Reachable().Where(c => SafeCell(c, players, portals) &&
                sites.All(s => s.DistanceToSquared(c) >= 12 * 12))
                .OrderBy(c => System.Math.Abs(c.z - 70)).ThenBy(c => c.x).FirstOrDefault(IntVec3.Invalid);
            depthsCharmEstablished = true;
            if (!cell.IsValid)
            {
                Messages.Message("RC_DivingNoCharmSite".Translate(), MessageTypeDefOf.NeutralEvent, false);
                return 0;
            }
            var chest = (AbyssAncientChest)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_AncientTreasureChest"));
            chest.SetReward("RC_DepthsCharm");
            GenSpawn.Spawn(chest, cell, map, Rot4.South);
            sites.Add(cell); depthsCharmSite = cell;
            return 1;
        }
        private HashSet<IntVec3> Reachable()
        {
            var found = new HashSet<IntVec3>(); var pending = new Queue<IntVec3>();
            foreach (IntVec3 c in GenRadial.RadialCellsAround(AbyssUtility.LandingCell(map, 2), 5f, true))
                if (c.InBounds(map) && c.Standable(map)) { found.Add(c); pending.Enqueue(c); break; }
            while (pending.Count > 0)
            {
                IntVec3 current = pending.Dequeue();
                foreach (IntVec3 dir in GenAdj.CardinalDirections)
                {
                    IntVec3 c = current + dir;
                    if (c.InBounds(map) && c.Standable(map) && found.Add(c)) pending.Enqueue(c);
                }
            }
            return found;
        }
        private bool SafeCell(IntVec3 c, IntVec3[] players, IntVec3[] portals)
        {
            if (AbyssUtility.LayerAt(map, c) != 2 || c.CloseToEdge(map, 7) || c.Fogged(map) ||
                c.DistanceToSquared(AbyssUtility.LandingCell(map, 2)) < 14 * 14 ||
                players.Any(p => p.DistanceToSquared(c) < 18 * 18) || portals.Any(p => p.DistanceToSquared(c) < 12 * 12)) return false;
            string terrain = c.GetTerrain(map)?.defName;
            if (terrain is not ("RC_AbyssLowerBed" or "RC_AbyssLowerShelf" or "RC_AbyssGravelFloor")) return false;
            foreach (var p in GenRadial.RadialCellsAround(c, 2f, true))
            {
                if (!p.InBounds(map) || map.areaManager.Home[p] || p.GetZone(map) != null) return false;
                foreach (Thing t in p.GetThingList(map))
                    if (t.Faction == Faction.OfPlayer || t.def.category == ThingCategory.Item) return false;
            }
            foreach (IntVec3 offset in GenAdj.AdjacentCellsAndInside)
            {
                IntVec3 p = c + offset;
                if (!p.InBounds(map) || !p.Standable(map) || p.GetEdifice(map) != null || p.GetFirstPawn(map) != null) return false;
            }
            return c.GetThingList(map).All(t => t.def.category == ThingCategory.Filth);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref established, "abyssTreasureEstablished");
            Scribe_Values.Look(ref depthsCharmEstablished, "abyssDepthsCharmEstablished");
            Scribe_Values.Look(ref depthsCharmSite, "abyssDepthsCharmSite", IntVec3.Invalid);
            Scribe_Collections.Look(ref sites, "abyssTreasureSites", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) sites ??= new();
        }
    }
}
