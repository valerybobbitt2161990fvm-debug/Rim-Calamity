using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class Building_BewitchingTable : Building
    {
        public static HediffDef BuffDef => DefDatabase<HediffDef>.GetNamed("RC_Bewitched");
        public static bool HasBuff(Pawn pawn) => pawn?.health?.hediffSet.HasHediff(BuffDef) == true;
        public bool CanUse(Pawn pawn) => Spawned && Faction == Faction.OfPlayer && pawn?.Spawned == true &&
            pawn.Map == Map && pawn.IsColonistPlayerControlled && !pawn.Dead && !pawn.Downed && !this.IsForbidden(pawn);
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            foreach (var option in base.GetFloatMenuOptions(pawn)) yield return option;
            if (pawn?.IsColonistPlayerControlled != true) yield break;
            if (Faction != Faction.OfPlayer)
            { yield return new FloatMenuOption("RC_BewitchClaimFirst".Translate(), null); yield break; }
            if (!CanUse(pawn)) yield break;
            bool remove = HasBuff(pawn);
            string label = (remove ? "RC_BewitchRemove" : "RC_BewitchGain").Translate();
            if (!pawn.CanReach(this, PathEndMode.Touch, Danger.Some))
            { yield return new FloatMenuOption(label + " (" + "NoPath".Translate() + ")", null); yield break; }
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(label, () =>
            {
                var job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_UseBewitchingTable"), this);
                job.count = remove ? 0 : 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            }), pawn, this);
        }
        public bool Apply(Pawn pawn, bool enable)
        {
            if (!CanUse(pawn) || !pawn.CanReachImmediate(this, PathEndMode.Touch)) return false;
            if (enable)
            { if (!HasBuff(pawn)) pawn.health.AddHediff(BuffDef); }
            else
            {
                foreach (var buff in pawn.health.hediffSet.hediffs.Where(h => h.def == BuffDef).ToArray())
                    pawn.health.RemoveHediff(buff);
            }
            SummonerUtility.World?.Reconcile();
            return true;
        }
    }
    public sealed class JobDriver_UseBewitchingTable : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, errorOnFailed:errorOnFailed);
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => job.targetA.Thing is not Building_BewitchingTable table || !table.CanUse(pawn));
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.Wait(60, TargetIndex.A);
            yield return Toils_General.Do(() => ((Building_BewitchingTable)job.targetA.Thing).Apply(pawn, job.count != 0));
        }
    }
    // Existing dungeon maps get one table near the archive. Remember placement even
    // if the player later takes it away; never overwrite furniture or respawn loot.
    public sealed class DungeonBewitchingTableUpgrade : MapComponent
    {
        private bool installed;
        public DungeonBewitchingTableUpgrade(Map map) : base(map) { }
        public override void MapComponentTick()
        {
            if (installed || map.Parent is not DungeonSite || Find.TickManager.TicksGame % 250 != 0) return;
            var def = DefDatabase<ThingDef>.GetNamed("RC_BewitchingTable");
            if (map.listerThings.ThingsOfDef(def).Count > 0) { installed = true; return; }
            var shelfDef = DefDatabase<ThingDef>.GetNamed("RC_DungeonArchiveShelf");
            foreach (Thing shelf in map.listerThings.ThingsOfDef(shelfDef))
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(shelf.Position, 5f, false))
                {
                    var rect = GenAdj.OccupiedRect(cell, Rot4.North, def.size);
                    if (rect.Any(c => !c.InBounds(map) || !c.Walkable(map) || c.GetEdifice(map) != null ||
                        c.GetThingList(map).Any(t => t.def.category == ThingCategory.Item || t.def.category == ThingCategory.Building))) continue;
                    var table = ThingMaker.MakeThing(def);
                    GenSpawn.Spawn(table, cell, map, Rot4.North);
                    installed = true; return;
                }
        }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref installed, "rcBewitchingTableInstalled"); }
    }
}
