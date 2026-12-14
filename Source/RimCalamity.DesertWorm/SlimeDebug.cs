using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public static class SlimeDebug
    {
        private const float FixedDevDamage = 50f;

        [DebugAction("Rim Calamity", "开发者伤害：固定50点（点击目标）",
            actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DealFixedFiftyDamage()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            IntVec3 cell = UI.MouseCell();
            if (!cell.InBounds(map)) return;
            Vector3 clickPos = UI.MouseMapPosition().Yto0();

            // 优先匹配鼠标附近 2.8 格内最近的 RC Boss 或灾虫命中体，大体型/浮空 Boss 一点即中
            Thing bestTarget = null;
            float bestDistSq = 2.8f * 2.8f;
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
            {
                if (p.Dead || p is not IBossHealthPool) continue;
                float dSq = (p.DrawPos.Yto0() - clickPos).sqrMagnitude;
                if (dSq <= bestDistSq) { bestDistSq = dSq; bestTarget = p; }
            }
            if (bestTarget == null)
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(cell, 2f, true))
                {
                    if (!c.InBounds(map)) continue;
                    foreach (Thing t in c.GetThingList(map))
                    {
                        if (t is DesertWormHitbox hb && hb.LiveOwner is { Dead: false })
                        { bestTarget = hb.LiveOwner; break; }
                    }
                    if (bestTarget != null) break;
                }
            }
            if (bestTarget == null)
            {
                foreach (Thing t in cell.GetThingList(map))
                {
                    if (t is Pawn { Dead: false }) { bestTarget = t; break; }
                }
            }
            if (bestTarget == null)
            {
                foreach (Thing t in cell.GetThingList(map))
                {
                    if (t.def.useHitPoints && !t.Destroyed) { bestTarget = t; break; }
                }
            }

            if (bestTarget == null)
            {
                MoteMaker.ThrowText(clickPos, map, "无目标", Color.gray, 1.2f);
                return;
            }

            Vector3 popPos = bestTarget.DrawPos;
            if (bestTarget is IBossHealthPool boss && bestTarget is Pawn bossPawn)
            {
                float dealt = boss.ReceiveBossDamage(FixedDevDamage);
                FleckMaker.ThrowMicroSparks(popPos, map);
                if (dealt > 0f)
                {
                    MoteMaker.ThrowText(popPos, map, $"-{dealt:F0} ({Mathf.Max(0f, boss.CurrentBossHealth):F0}/{boss.MaxBossHealth:F0})", new Color(1f, .42f, .24f), 1.6f);
                    if (boss.CurrentBossHealth <= 0f && !bossPawn.Dead) bossPawn.Kill(null);
                }
                else
                {
                    MoteMaker.ThrowText(popPos, map, "0（当前无敌/护盾）", new Color(.85f, .85f, .95f), 1.4f);
                }
                return;
            }

            // 普通生物或建筑：无视护甲造成固定 50 点伤害
            bestTarget.TakeDamage(new DamageInfo(DamageDefOf.Blunt, FixedDevDamage, 999f));
            FleckMaker.ThrowMicroSparks(popPos, map);
            MoteMaker.ThrowText(popPos, map, $"-{FixedDevDamage:F0}", new Color(1f, .42f, .24f), 1.4f);
        }

        [DebugAction("Rim Calamity", "King Slime: summon from map edge",
            actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void Summon()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            if (SlimeSummoning.TrySummon(map, UI.MouseCell(), out Pawn boss))
                Find.Selector.Select(boss, false);
            else
                Messages.Message("已有史莱姆王，或地图边缘没有可用的开阔区域", MessageTypeDefOf.RejectInput);
        }

        [DebugAction("Rim Calamity", "Slime: spawn neutral blue slime",
            actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void SpawnWild()
        {
            Map map = Find.CurrentMap;
            IntVec3 cell = UI.MouseCell();
            if (map == null || !cell.InBounds(map) || !cell.Standable(map)) return;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_BlueSlimeKind");
            Pawn pawn = PawnGenerator.GeneratePawn(kind, null);
            GenSpawn.Spawn(pawn, cell, map);
        }
    }
}
