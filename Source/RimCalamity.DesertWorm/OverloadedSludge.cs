using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_OverloadedSludge : CompProperties_UseEffect
    {
        public CompProperties_OverloadedSludge() => compClass = typeof(CompUseEffect_OverloadedSludge);
    }

    public sealed class CompUseEffect_OverloadedSludge : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            var report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.IsColonistPlayerControlled != true || pawn.Downed || !pawn.Spawned ||
                !parent.Spawned || pawn.Map != parent.Map)
                return "RC_OverloadedSludgeNeedColonist".Translate();
            if (SlimeGodEncounter.Active(pawn.Map))
                return "RC_OverloadedSludgeAlreadyActive".Translate();
            return true;
        }

        public override void DoEffect(Pawn usedBy)
        {
            AcceptanceReport report = CanBeUsedBy(usedBy);
            if (!report.Accepted)
            {
                Messages.Message(report.Reason, parent, MessageTypeDefOf.RejectInput, false);
                return;
            }

            if (!SlimeGodEncounter.TrySummon(usedBy))
                Messages.Message("RC_OverloadedSludgeNoSpace".Translate(), parent, MessageTypeDefOf.RejectInput, false);
        }
    }
}
