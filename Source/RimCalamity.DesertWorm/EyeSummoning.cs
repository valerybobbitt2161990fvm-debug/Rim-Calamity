using LudeonTK;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_EyeSummon : CompProperties_UseEffect
    {
        public CompProperties_EyeSummon() => compClass = typeof(CompUseEffect_EyeSummon);
    }

    public sealed class CompUseEffect_EyeSummon : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.Faction != Faction.OfPlayer || !parent.Spawned || pawn.Map != parent.Map)
                return "将可疑眼球放在殖民地地上，再由殖民者使用";
            return EyeSummoning.CanSummon(parent.Map);
        }

        public override void DoEffect(Pawn usedBy)
        {
            if (!CanBeUsedBy(usedBy).Accepted) return;
            if (!EyeSummoning.TrySummon(parent.Map, usedBy.Position, out Pawn boss))
            {
                Messages.Message("地图边缘没有可到达的开阔露天地面，可疑眼球没有被消耗", parent, MessageTypeDefOf.RejectInput);
                return;
            }
            parent.SplitOff(1).Destroy(DestroyMode.Vanish);
            Find.LetterStack.ReceiveLetter("克苏鲁之眼出现了",
                "一只巨大的眼睛从地图边缘飞来，正在注视着你的殖民地",
                LetterDefOf.ThreatBig, boss);
        }
    }

    public static class EyeSummoning
    {
        public static AcceptanceReport CanSummon(Map map, bool debug = false)
        {
            if (map == null) return "只能在已加载的地图中使用";
            if (!debug && !map.IsPlayerHome) return "请在自己的殖民地召唤克苏鲁之眼";
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (!pawn.Dead && pawn.def.defName == "RC_EyeOfCthulhu")
                    return "这张地图上已经存在克苏鲁之眼";
            return true;
        }

        public static bool TrySummon(Map map, IntVec3 origin, out Pawn boss, bool debug = false)
        {
            boss = null;
            if (!CanSummon(map, debug).Accepted || !BossEdgeArrival.TryFind(map, origin, 20, 12, out IntVec3 cell)) return false;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_EyeOfCthulhuKind");
            Pawn created = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
            GenSpawn.Spawn(created, cell, map, Rot4.South);
            boss = created;
            FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), map, 2f);
            return true;
        }

        [DebugAction("Rim Calamity", "Eye of Cthulhu: summon from map edge",
            actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DebugSummon()
        {
            Map map = Find.CurrentMap;
            if (TrySummon(map, UI.MouseCell(), out Pawn boss, debug: true))
                Find.Selector.Select(boss, false);
            else
                Messages.Message("已有克苏鲁之眼，或地图边缘没有可用的开阔区域", MessageTypeDefOf.RejectInput);
        }
    }
}
