using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_CrabulonSummon : CompProperties_UseEffect
    {
        public CompProperties_CrabulonSummon() => compClass = typeof(CompUseEffect_CrabulonSummon);
    }

    public sealed class CompUseEffect_CrabulonSummon : CompUseEffect
    {
        private const string BiomeName = "RC_GlowingMushroomBiome";
        private const string KindName = "RC_CrabulonKind";

        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.Faction != Faction.OfPlayer || !parent.Spawned || pawn.Map != parent.Map)
                return "请将菌蟹芽放在地上，再由殖民者使用";
            if (parent.Map.Biome?.defName != BiomeName)
                return "菌蟹芽只能在发光蘑菇地使用";
            foreach (Pawn other in parent.Map.mapPawns.AllPawnsSpawned)
                if (other is Crabulon && !other.Dead)
                    return "这片菌林里已经有一只菌生蟹";
            return true;
        }

        public override void DoEffect(Pawn usedBy)
        {
            if (!CanBeUsedBy(usedBy).Accepted) return;
            Map map = parent.Map;
            if (!BossEdgeArrival.TryFind(map, usedBy.Position, 16, 10, out IntVec3 cell))
            {
                Messages.Message("找不到可到达的开阔地，菌蟹芽没有消耗", parent, MessageTypeDefOf.RejectInput);
                return;
            }

            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed(KindName);
            Pawn boss = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
            GenSpawn.Spawn(boss, cell, map, Rot4.South);
            if (!boss.Spawned) return;
            parent.SplitOff(1).Destroy(DestroyMode.Vanish);
            FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), map, 3f);
            Find.LetterStack.ReceiveLetter("菌生蟹出现了", "菌蟹芽散出一阵孢子，惊动了菌林边缘的菌生蟹", LetterDefOf.ThreatBig, boss);
        }
    }

}
