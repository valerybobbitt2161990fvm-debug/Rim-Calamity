using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class RecipeWorker_DesertWormBait : RecipeWorker
    {
        public override void Notify_IterationCompleted(Pawn billDoer, List<Thing> ingredients)
        {
            base.Notify_IterationCompleted(billDoer, ingredients);
            // Discovery now requires explicitly using the bait outside the arena.
        }
    }

    public sealed class CompProperties_DesertWormUsable : CompProperties_Usable
    {
        public CompProperties_DesertWormUsable() => compClass = typeof(CompUsable_DesertWormBait);
    }

    public sealed class CompUsable_DesertWormBait : CompUsable
    {
        public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn pawn)
        {
            foreach (FloatMenuOption option in base.CompFloatMenuOptions(pawn))
            {
                if (parent.Map?.Parent is not DesertWormSite && !option.Disabled)
                    option.Label = "RC_DesertWorm_MysteriousSound".Translate();
                yield return option;
            }
        }
    }

    public sealed class CompProperties_DesertWormBait : CompProperties_UseEffect
    {
        public CompProperties_DesertWormBait() => compClass = typeof(CompUseEffect_DesertWormBait);
    }

    public sealed class CompUseEffect_DesertWormBait : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted)
                return report;
            if (!parent.Spawned || parent.Map != pawn.Map)
                return "RC_DesertWorm_BaitNeedsArena".Translate();
            if (parent.Map.Parent is not DesertWormSite) return true;
            return parent.Map.GetComponent<DesertWormEncounter>().CanSummon();
        }

        public override void DoEffect(Pawn usedBy)
        {
            if (!CanBeUsedBy(usedBy).Accepted)
                return;

            Map map = parent.Map;
            if (map.Parent is not DesertWormSite)
            {
                DesertWormSites.NotifyLocated(DesertWormSites.GetOrCreate(map, out _));
                return; // Keep this bait for the ten-second summoning countdown at the site.
            }
            IntVec3 cell = parent.Position;
            map.GetComponent<DesertWormEncounter>().BeginSummon();
            parent.SplitOff(1).Destroy(DestroyMode.Vanish);
            Find.LetterStack.ReceiveLetter("RC_DesertWorm_BaitUsed".Translate(),
                "RC_DesertWorm_BaitUsedText".Translate(), LetterDefOf.ThreatBig, new TargetInfo(cell, map));
        }
    }

    public sealed class DesertWormEncounter : MapComponent
    {
        private const int SummonDelay = 600;
        private static PawnKindDef wormKind;
        private int summonAt = -1;

        public DesertWormEncounter(Map map) : base(map) { }

        private static PawnKindDef WormKind => wormKind ??= DefDatabase<PawnKindDef>.GetNamed("HORG_DesertWorm");
        private bool WormPresent => map.listerThings.ThingsOfDef(WormKind.race).Count > 0;

        internal AcceptanceReport CanSummon()
        {
            if (summonAt >= 0)
                return "RC_DesertWorm_SummonPending".Translate();
            if (WormPresent)
                return "RC_DesertWorm_AlreadyPresent".Translate();
            return true;
        }

        internal void BeginSummon()
        {
            if (map.Parent is DesertWormSite arena) arena.previewingEmptyMap = false;
            summonAt = Find.TickManager.TicksGame + SummonDelay;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref summonAt, "desertWormSummonAt", -1);
        }

        public override void MapComponentTick()
        {
            if (summonAt < 0 || Find.TickManager.TicksGame < summonAt)
                return;

            if (WormPresent)
            {
                summonAt = -1;
                return;
            }

            if (!TryPickSpawn(out IntVec3 cell, out Rot4 facing))
            {
                summonAt = Find.TickManager.TicksGame + 60;
                return;
            }

            Pawn worm = PawnGenerator.GeneratePawn(WormKind, Faction.OfInsects);
            GenSpawn.Spawn(worm, cell, map, facing);
            summonAt = -1;
        }

        private bool TryPickSpawn(out IntVec3 selected, out Rot4 facing)
        {
            selected = IntVec3.Invalid;
            facing = Rot4.North;
            int choices = 0;
            CellRect interior = CellRect.WholeMap(map).ContractedBy(5);
            foreach (IntVec3 cell in interior)
            {
                if (!cell.Standable(map) || cell.GetFirstPawn(map) != null)
                    continue;

                for (int direction = 0; direction < 4; ++direction)
                {
                    var rotation = new Rot4(direction);
                    IntVec3 tail = cell - rotation.FacingCell * DesertWorm.SpawnTrailCells;
                    if (!interior.Contains(tail) || Rand.Range(0, ++choices) != 0)
                        continue;
                    selected = cell;
                    facing = rotation;
                }
            }
            return selected.IsValid;
        }
    }
}
