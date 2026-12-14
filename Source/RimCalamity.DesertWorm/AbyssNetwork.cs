using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // A world has ONE abyss map. The two depths are areas of that same map;
    // neither visiting another layer nor building another pylon adds a map.
    public sealed class AbyssNetwork : GameComponent
    {
        private Map abyssMap;
        private int visitedMask;
        private bool slimeGodDefeated;
        private bool migrationChecked;
        private bool opening;
        private const int CooldownTicks = 60000;
        private int readyAtTick;
        public AbyssNetwork(Game game) { }
        public static AbyssNetwork Current => Verse.Current.Game?.GetComponent<AbyssNetwork>();
        public Map AbyssMap => abyssMap is { Disposed: false } ? abyssMap : null;
        public int VisitedMask => visitedMask;
        public bool SlimeGodDefeated => slimeGodDefeated;
        public bool Opening => opening;
        public int CooldownRemaining => Math.Max(0, readyAtTick - Find.TickManager.TicksGame);
        public bool Visited(int layer) => layer >= 1 && layer <= 2 && (visitedMask & (1 << (layer - 1))) != 0;

        public override void ExposeData()
        {
            Scribe_References.Look(ref abyssMap, "rcAbyssMap");
            Scribe_Values.Look(ref visitedMask, "rcAbyssVisitedLayers");
            Scribe_Values.Look(ref slimeGodDefeated, "rcAbyssSlimeGodDefeated");
            Scribe_Values.Look(ref readyAtTick, "rcAbyssReadyAtTick");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && Find.TickManager != null)
            {
                int maxReady = Find.TickManager.TicksGame + CooldownTicks;
                if (readyAtTick > maxReady) readyAtTick = maxReady;
            }
        }

        public override void GameComponentTick()
        {
            if (!migrationChecked)
            {
                migrationChecked = true;
                // Use recorded victories for existing saves, including rewards
                // already consumed. The research is a secondary legacy bridge.
                if (!slimeGodDefeated && (Find.Maps.Any(m => m.GetComponent<BossRewardQueue>()?.HasSettledTable("RC_Reward_SlimeGod") == true) ||
                    DefDatabase<ResearchProjectDef>.GetNamedSilentFail("RC_SlimeGodTaleResearch")?.IsFinished == true))
                    NotifySlimeGodDefeated();
            }
            if (Find.TickManager.TicksGame % 30 != 0 || AbyssMap is not Map map) return;
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned) Observe(pawn);
        }

        public void NotifySlimeGodDefeated()
        {
            bool first = !slimeGodDefeated;
            slimeGodDefeated = true;
            if (first) Messages.Message("史莱姆之神已被击败：阅读《史莱姆之神》解锁科技", MessageTypeDefOf.PositiveEvent, false);
        }

        public void Observe(Pawn pawn)
        {
            if (pawn is not { Spawned: true, Dead: false, IsColonist: true } || pawn.Faction != Faction.OfPlayer ||
                pawn.Map != AbyssMap || !AbyssUtility.AppliesTo(pawn.Map)) return;
            int layer = AbyssUtility.LayerAt(pawn.Map, pawn.Position);
            if (Visited(layer)) return;
            visitedMask |= 1 << (layer - 1);
            Messages.Message(string.Format("已探索深渊第{0}层：此层的晶塔直达权限已永久记录", layer), pawn, MessageTypeDefOf.PositiveEvent, false);
        }

        public void Open(AbyssPortal origin, int layer)
        {
            if (!origin.CanSelect(layer, out string reason)) { Messages.Message(reason, origin, MessageTypeDefOf.RejectInput, false); return; }
            if (opening) return;
            if (AbyssMap is Map existing) { origin.Link(existing, layer); return; }
            if (CooldownRemaining > 0)
            {
                Messages.Message("深渊通道冷却中：" + CooldownRemaining.ToStringTicksToPeriod(), origin, MessageTypeDefOf.RejectInput, false);
                return;
            }
            opening = true;
            Map source = origin.Map;
            LongEventHandler.QueueLongEvent(() =>
            {
                Map generated = null;
                Exception failure = null;
                try
                {
                    generated = PocketMapUtility.GeneratePocketMap(new IntVec3(AbyssUtility.MapWidth, 1, AbyssUtility.MapHeight),
                        DefDatabase<MapGeneratorDef>.GetNamed("RC_AbyssMap"), null, source);
                }
                catch (Exception e) { failure = e; }
                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    try
                    {
                        if (failure != null) throw failure;
                        if (generated == null || generated.Disposed || !origin.Spawned || source.Disposed)
                            throw new InvalidOperationException("Abyss origin disappeared while generating.");
                        abyssMap = generated;
                        origin.Link(generated, layer);
                        Messages.Message("深渊通道已开启", origin, MessageTypeDefOf.NeutralEvent, false);
                    }
                    catch (Exception e)
                    {
                        Log.Error("[Rim Calamity] Abyss connection failed: " + e);
                        if (generated is { Disposed: false }) PocketMapUtility.DestroyPocketMap(generated);
                        abyssMap = null;
                    }
                    finally { opening = false; }
                });
            }, "GeneratingMap", true, null);
        }

        public bool CanClose(out string reason)
        {
            reason = "没有可关闭的深渊地图";
            if (AbyssMap is not Map map) return false;
            if (opening || Find.Maps.SelectMany(m => m.listerThings.AllThings).OfType<MapPortal>().Any(p =>
                p is AbyssPortal or AbyssReturn && MushroomPylonProtection.CrossingPending(p)))
            { reason = "有人或货物正在穿越深渊通道"; return false; }
            if (map.mapPawns.AnyPawnBlockingMapRemoval || map.mapPawns.AllPawns.Any(p => !p.Dead &&
                (p.Faction == Faction.OfPlayer || p.HostFaction == Faction.OfPlayer || p.RaceProps.Humanlike)))
            { reason = "请先撤回深渊中的人员"; return false; }
            reason = null;
            return true;
        }

        public void Close(AbyssPortal origin)
        {
            if (!CanClose(out string reason)) { Messages.Message(reason, MessageTypeDefOf.RejectInput, false); return; }
            Map old = AbyssMap;
            if (Find.CurrentMap == old && origin is { Spawned: true }) CameraJumper.TryJump(origin.Position, origin.Map);
            // Clear all origin references before removing a shared destination.
            foreach (AbyssPortal portal in Find.Maps.SelectMany(m => m.listerThings.AllThings).OfType<AbyssPortal>().ToList()) portal.Unlink();
            abyssMap = null;
            PocketMapUtility.DestroyPocketMap(old);
            readyAtTick = Find.TickManager.TicksGame + CooldownTicks;
            Messages.Message("深渊已关闭，24 小时后可重新探索，已到访层级可直接传送", MessageTypeDefOf.NeutralEvent, false);
        }
    }
}
