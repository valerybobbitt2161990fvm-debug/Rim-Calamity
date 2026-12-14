using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_SlimeCrown : CompProperties_UseEffect
    {
        public CompProperties_SlimeCrown() => compClass = typeof(CompUseEffect_SlimeCrown);
    }

    public sealed class CompUseEffect_SlimeCrown : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.Faction != Faction.OfPlayer || !parent.Spawned || pawn.Map != parent.Map)
                return "将史莱姆王冠放在地上，再由殖民者使用";
            return SlimeSummoning.CanSummon(parent.Map);
        }

        public override void DoEffect(Pawn usedBy)
        {
            if (!CanBeUsedBy(usedBy).Accepted) return;
            Map map = parent.Map;
            if (!SlimeSummoning.TrySummon(map, usedBy.Position, out Pawn king))
            {
                Messages.Message("地图边缘没有可到达的开阔露天地面，史莱姆王冠没有被消耗", parent, MessageTypeDefOf.RejectInput);
                return;
            }
            // Resolve the encounter before consuming one crown. A second queued
            // user rechecks CanSummon and cannot consume another crown for this boss.
            parent.SplitOff(1).Destroy(DestroyMode.Vanish);
            Find.LetterStack.ReceiveLetter("史莱姆王出现了", "一团巨大的凝胶正从地图边缘向殖民地逼近", LetterDefOf.ThreatBig, king);
        }
    }

    public static class SlimeSummoning
    {
        public static AcceptanceReport CanSummon(Map map)
        {
            if (map == null) return "只能在已加载的地图中使用";
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (!pawn.Dead && pawn.def.defName == "RC_KingSlime")
                    return "这张地图上已经存在史莱姆王";
            return true;
        }

        public static bool TrySummon(Map map, IntVec3 origin, out Pawn king)
        {
            king = null;
            if (!CanSummon(map).Accepted || !BossEdgeArrival.TryFind(map, origin, 18, 10, out IntVec3 cell)) return false;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_KingSlimeKind");
            Pawn created = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
            GenSpawn.Spawn(created, cell, map, Rot4.South);
            king = created;
            return true;
        }

    }
}
