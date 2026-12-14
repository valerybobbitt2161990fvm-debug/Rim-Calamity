using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_GuideVoodooDoll : CompProperties_UseEffect
    {
        public CompProperties_GuideVoodooDoll() => compClass = typeof(CompUseEffect_GuideVoodooDoll);
    }

    public sealed class CompUseEffect_GuideVoodooDoll : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.Faction != Faction.OfPlayer || pawn.Downed || !pawn.Spawned ||
                !parent.Spawned || pawn.Map != parent.Map)
                return "RC_WofDoll_NeedGround".Translate();
            if (pawn.Map.Biome?.defName != "RC_UnderworldBiome")
                return "RC_WofDoll_NotUnderworld".Translate();
            if (pawn.Map.mapPawns.AllPawnsSpawned.Any(other => other is WallOfFleshMouth && !other.Dead))
                return "RC_WofDoll_Already".Translate();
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
            bool fromLeft = usedBy.Position.x >= map.Size.x / 2;
            if (WallOfFleshMouth.TrySummon(map, fromLeft) == null)
            {
                Messages.Message("RC_WofDoll_Already".Translate(), usedBy, MessageTypeDefOf.RejectInput, false);
                return;
            }

            parent.SplitOff(1).Destroy(DestroyMode.Vanish);
        }
    }
}
