using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class AbyssPortal : MapPortal
    {
        private int selectedLayer = 1;
        public bool Natural => def.defName == "RC_AbyssEntrance";
        public int SelectedLayer => selectedLayer;
        public Map Ready => pocketMap is { Disposed: false } map && map == AbyssNetwork.Current?.AbyssMap &&
            exit is AbyssReturn { Spawned: true } gate && gate.Map == map && gate.entrance == this && gate.Layer == selectedLayer ? map : null;
        public bool PreventDismantling => Natural || Ready != null || AbyssNetwork.Current?.Opening == true;
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "进入深渊第" + selectedLayer + "层";
        public override string EnteringString => "正在进入深渊";
        public override string CancelEnterString => "取消进入";
        public override Map GetOtherMap() => Ready;
        public override IntVec3 GetDestinationLocation() => exit?.Position ?? IntVec3.Invalid;
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref selectedLayer, "rcAbyssSelectedLayer", 1); }

        public bool CanSelect(int layer, out string reason)
        {
            reason = "入口已失效";
            if (!Spawned || Map.Disposed) return false;
            reason = "当前只开放深渊第一、二层";
            if (layer < 1 || layer > 2 || (Natural && layer != 1)) return false;
            if (!Natural)
            {
                if (DefDatabase<ResearchProjectDef>.GetNamedSilentFail("RC_SlimeGodTaleResearch")?.IsFinished != true)
                { reason = "阅读《史莱姆之神》解锁科技后才能使用深渊晶塔"; return false; }
                if (AbyssNetwork.Current?.Visited(layer) != true) { reason = "需要先让殖民者亲自抵达深渊第" + layer + "层"; return false; }
                if (!Map.IsPlayerHome) { reason = "深渊晶塔需要建在殖民地"; return false; }
            }
            if (MushroomPylonProtection.CrossingPending(this) || ReturnGates().Any(MushroomPylonProtection.CrossingPending))
            { reason = "有人或货物正在穿越，请等传送结束"; return false; }
            reason = null;
            return true;
        }

        public void SelectLayer(int layer) => AbyssNetwork.Current?.Open(this, layer);
        public void RequestOpen() => SelectLayer(selectedLayer);
        public bool CanClose(out string reason)
        {
            if (AbyssNetwork.Current != null) return AbyssNetwork.Current.CanClose(out reason);
            reason = "没有深渊连接"; return false;
        }
        public void Close() => AbyssNetwork.Current?.Close(this);

        internal IEnumerable<AbyssReturn> ReturnGates() => AbyssNetwork.Current?.AbyssMap is Map map
            ? map.listerThings.AllThings.OfType<AbyssReturn>().Where(g => g.entrance == this)
            : Enumerable.Empty<AbyssReturn>();

        internal void Link(Map destination, int layer)
        {
            AbyssReturn gate = destination.listerThings.AllThings.OfType<AbyssReturn>().FirstOrDefault(g => g.entrance == this && g.Layer == layer);
            if (gate == null)
            {
                ThingDef gateDef = DefDatabase<ThingDef>.GetNamed("RC_AbyssReturn");
                bool Clear(IntVec3 p) => p.InBounds(destination) && AbyssUtility.LayerAt(destination, p) == layer &&
                    GenAdj.OccupiedRect(p, Rot4.North, gateDef.size).ExpandedBy(1).Cells.All(c => c.InBounds(destination) && c.Standable(destination) &&
                        c.GetEdifice(destination) == null && !c.GetThingList(destination).Any(t => t is Building));
                IntVec3 position = GenRadial.RadialCellsAround(AbyssUtility.LandingCell(destination, layer), 20f, true).FirstOrDefault(Clear, IntVec3.Invalid);
                if (!position.IsValid) throw new InvalidOperationException("No safe abyss landing for this origin.");
                MapPortal previous = PocketMapUtility.currentlyGeneratingPortal;
                try
                {
                    PocketMapUtility.currentlyGeneratingPortal = this;
                    gate = (AbyssReturn)ThingMaker.MakeThing(gateDef);
                    gate.Layer = layer;
                    GenSpawn.Spawn(gate, position, destination);
                }
                finally { PocketMapUtility.currentlyGeneratingPortal = previous; }
            }
            gate.entrance = this;
            exit = gate;
            selectedLayer = layer;
            pocketMap = destination;
        }

        public override bool IsEnterable(out string reason)
        {
            reason = "请先开启深渊连接";
            if (Ready == null) return false;
            if (!Natural && (AbyssNetwork.Current?.SlimeGodDefeated != true || AbyssNetwork.Current?.Visited(selectedLayer) != true))
            { reason = "该层尚未获得晶塔直达权限"; return false; }
            return base.IsEnterable(out reason);
        }

        public override void OnEntered(Pawn pawn)
        {
            base.OnEntered(pawn);
            AbyssNetwork.Current?.Observe(pawn);
            AbyssDarkness.For(pawn.Map)?.RefreshNow();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos())) yield return gizmo;
            int count = Natural ? 1 : 2;
            for (int i = 1; i <= count; i++)
            {
                int layer = i;
                var command = new Command_Action { defaultLabel = Natural ? "开启深渊入口" : "前往第" + layer + "层",
                    defaultDesc = Natural ? "开启通往硫磺海下方的深渊" :
                        "选择已亲自到访过的层，返程门始终回到这座晶塔",
                    icon = def.uiIcon, action = () => SelectLayer(layer) };
                if (!CanSelect(layer, out string reason)) command.Disable(reason);
                else if (AbyssNetwork.Current?.Opening == true) command.Disable("正在开启深渊……");
                else if (AbyssNetwork.Current is AbyssNetwork net && net.AbyssMap == null && net.CooldownRemaining > 0)
                    command.Disable("冷却中：" + net.CooldownRemaining.ToStringTicksToPeriod());
                yield return command;
            }
            if (AbyssNetwork.Current?.AbyssMap == null) yield break;
            var close = new Command_Action { defaultLabel = "关闭深渊探索", defaultDesc = "撤离所有人员后移除整张深渊地图，24 小时后可重新开启，两层遗留物资都会丢失，已探索层级的直达权限保留",
                icon = TexCommand.ClearPrioritizedWork, action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "关闭会移除深渊第一、二层的全部遗留物资，并让所有深渊入口冷却24 小时，永久直达权限保留，确认关闭？", Close)) };
            if (!CanClose(out string why)) close.Disable(why);
            yield return close;
        }

        public override string GetInspectString() => (base.GetInspectString() + "\n" + (Ready == null ? "未连接" : "已连接深渊第" + selectedLayer + "层") +
            "\n" + "直达记录：第一层" + (AbyssNetwork.Current?.Visited(1) == true ? "已探索" : "未探索") +
            "；第二层" + (AbyssNetwork.Current?.Visited(2) == true ? "已探索" : "未探索")).Trim();
        internal void Unlink() { pocketMap = null; exit = null; beenEntered = false; }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            if (PreventDismantling) { Messages.Message("自然入口不可拆除；已连接的晶塔请先关闭深渊", this, MessageTypeDefOf.RejectInput, false); return; }
            base.Destroy(mode);
        }
    }

    public sealed class AbyssReturn : PocketMapExit
    {
        public int Layer = 1;
        private Map fallbackMap;
        private IntVec3 fallbackCell = IntVec3.Invalid;
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => entrance is { Spawned: true } ? "返回" + entrance.Map.Parent.Label : "紧急返回殖民地";
        public override string EnteringString => "正在离开深渊";
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref Layer, "rcAbyssReturnLayer", 1); }
        private bool OriginValid => entrance is { Spawned: true } && !entrance.Map.Disposed;
        private bool ResolveFallback()
        {
            bool Safe(Map m, IntVec3 c) => c.InBounds(m) && c.Standable(m) && !c.Fogged(m) &&
                !c.GetTerrain(m).IsWater && c.GetEdifice(m) == null;
            // Keep one coherent map/cell pair across the native driver's two
            // destination calls. A mountainous map center is not a lost colony.
            if (fallbackMap is { Disposed: false, IsPlayerHome: true } && Safe(fallbackMap, fallbackCell)) return true;
            fallbackMap = null;
            fallbackCell = IntVec3.Invalid;
            foreach (Map home in Find.Maps.Where(m => m.IsPlayerHome && !m.Disposed && !AbyssUtility.AppliesTo(m)))
            {
                foreach (Pawn colonist in home.mapPawns.FreeColonistsSpawned)
                {
                    IntVec3 near = GenRadial.RadialCellsAround(colonist.Position, 8f, true).FirstOrDefault(c => Safe(home, c), IntVec3.Invalid);
                    if (near.IsValid) { fallbackMap = home; fallbackCell = near; return true; }
                }
                IntVec3 clear = home.AllCells.FirstOrDefault(c => Safe(home, c), IntVec3.Invalid);
                if (clear.IsValid) { fallbackMap = home; fallbackCell = clear; return true; }
            }
            return false;
        }
        public override Map GetOtherMap() => OriginValid ? entrance.Map : ResolveFallback() ? fallbackMap : null;
        public override IntVec3 GetDestinationLocation() => OriginValid ? entrance.Position : ResolveFallback() ? fallbackCell : IntVec3.Invalid;
        public override bool IsEnterable(out string reason)
        {
            if (OriginValid) return base.IsEnterable(out reason);
            reason = ResolveFallback() ? null : "原入口已失效，当前没有可接应的殖民地，请先恢复一处殖民地";
            return reason == null;
        }
        public override void OnEntered(Pawn pawn)
        {
            // PocketMapExit's native implementation assumes entrance exists.
            if (OriginValid) base.OnEntered(pawn);
            else Notify_ThingAdded(pawn);
            AbyssDarkness.For(Map)?.RefreshNow();
        }
        public override IEnumerable<Gizmo> GetGizmos() => MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos());
        public override string GetInspectString() => "深渊第" + Layer + "层\n" + (OriginValid ? "回程：" + entrance.Map.Parent.Label + "（" + entrance.Label + "）" : "原入口已失效：可紧急返回现存殖民地");
    }
}
