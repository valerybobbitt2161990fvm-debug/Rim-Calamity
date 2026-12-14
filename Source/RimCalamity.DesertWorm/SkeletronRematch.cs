using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class CompProperties_SkeletronVoodooDoll : CompProperties_UseEffect
    {
        public CompProperties_SkeletronVoodooDoll() => compClass = typeof(CompUseEffect_SkeletronVoodooDoll);
    }

    public sealed class CompUseEffect_SkeletronVoodooDoll : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.IsColonistPlayerControlled != true || pawn.Downed || !pawn.Spawned ||
                !parent.Spawned || pawn.Map != parent.Map)
                return "RC_SkeletronDollNeedColonist".Translate();
            if (!SkeletronProgression.Defeated ||
                !DefDatabase<ResearchProjectDef>.GetNamed("RC_SkeletronTaleResearch").IsFinished)
                return "RC_SkeletronDollLocked".Translate();
            if (pawn.Map.mapPawns.AllPawnsSpawned.Any(other => other is SkeletronHead && !other.Dead))
                return "RC_SkeletronDollOccupied".Translate();
            return true;
        }

        public override void DoEffect(Pawn usedBy)
        {
            AcceptanceReport usable = CanBeUsedBy(usedBy);
            if (!usable.Accepted)
            {
                Messages.Message(usable.Reason, usedBy, MessageTypeDefOf.RejectInput, false);
                return;
            }

            Map map = usedBy.Map;
            IntVec3 left = IntVec3.Invalid, right = IntVec3.Invalid;
            bool CanArrive(IntVec3 center)
            {
                if (!EmptyGround(center, map) || !usedBy.CanReach(center, PathEndMode.OnCell, Danger.Deadly))
                    return false;
                left = HandCell(map, center, -1, IntVec3.Invalid);
                if (!left.IsValid) return false;
                right = HandCell(map, center, 1, left);
                return right.IsValid;
            }

            // Prefer some reaction distance, but allow the fight in tight, roofed dungeon rooms.
            if (!CellFinder.TryFindRandomCellNear(usedBy.Position, map, 18,
                    cell => cell.DistanceToSquared(usedBy.Position) >= 64 && CanArrive(cell), out IntVec3 headCell) &&
                !CellFinder.TryFindRandomCellNear(usedBy.Position, map, 8, CanArrive, out headCell))
            {
                Messages.Message("RC_SkeletronDollNoSpace".Translate(), usedBy, MessageTypeDefOf.RejectInput, false);
                return;
            }

            SkeletronHead head = SkeletronHead.SpawnFight(map, headCell, true, left, right);
            parent.SplitOff(1).Destroy(DestroyMode.Vanish);
            Find.LetterStack.ReceiveLetter("RC_SkeletronRematchAwoke".Translate(),
                "RC_SkeletronRematchFight".Translate(), LetterDefOf.ThreatBig, head);
        }

        private static bool EmptyGround(IntVec3 cell, Map map) =>
            cell.InBounds(map) && !cell.Fogged(map) && cell.Standable(map) &&
            cell.GetEdifice(map) == null && cell.GetFirstPawn(map) == null;

        private static IntVec3 HandCell(Map map, IntVec3 center, int side, IntVec3 reserved)
        {
            IntVec3 preferred = center + new IntVec3(3 * side, 0, -1);
            return GenRadial.RadialCellsAround(preferred, 4f, true).FirstOrDefault(
                cell => cell != center && cell != reserved && EmptyGround(cell, map) &&
                        cell.InHorDistOf(center, 4f) && GenSight.LineOfSight(center, cell, map), IntVec3.Invalid);
        }
    }
}
