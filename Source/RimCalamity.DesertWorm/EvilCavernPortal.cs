using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public static class EvilCavernUtility
    {
        public static bool IsCrimson(Map map) => map?.Parent?.MapGeneratorDef?.defName == "RC_CrimsonPocket";
        public static bool AppliesTo(Map map) => IsCrimson(map) || map?.Parent?.MapGeneratorDef?.defName == "RC_CorruptionPocket";
    }

    // Retain native MapPortal transit/cargo ownership and serialized exit references.
    public sealed class EvilCavernPortal : MapPortal
    {
        public const int MapSize = 200;
        public const int CooldownTicks = 60000;
        internal const string CrimsonPassage = "RC_CrimsonPassage";
        internal const string CorruptionPassage = "RC_CorruptionPassage";
        private int readyAtTick;
        public int CooldownRemaining => Math.Max(0,readyAtTick-Find.TickManager.TicksGame);
        public override bool AutoDraftOnEnter => false;
        public override string EnterString => "进入地穴";
        public override string CancelEnterString => "取消进入";
        public override string EnteringString => "正在进入地穴";
        internal bool NaturalEntrance => Spawned && SurfacePassageDef(Map) == def;

        internal static bool LegacyPassage(BuildableDef candidate) =>
            candidate?.defName is CrimsonPassage or CorruptionPassage;

        internal static ThingDef SurfacePassageDef(Map map)
        {
            if (map == null || map.IsPocketMap) return null;
            return map.Biome?.defName switch
            {
                EvilSurfacePylon.CrimsonBiome => DefDatabase<ThingDef>.GetNamedSilentFail(CrimsonPassage),
                EvilSurfacePylon.CorruptionBiome => DefDatabase<ThingDef>.GetNamedSilentFail(CorruptionPassage),
                _ => null
            };
        }

        internal static EvilCavernPortal FindSurfaceEntrance(Map map) => SurfacePassageDef(map) is ThingDef passage
            ? map.listerThings.ThingsOfDef(passage).OfType<EvilCavernPortal>().FirstOrDefault(gate => gate.Spawned)
            : null;

        public static bool EnsureSurfaceEntrance(Map map, IntVec3? accessibleFrom = null)
        {
            ThingDef passage = SurfacePassageDef(map);
            if (passage == null) return false;
            if (FindSurfaceEntrance(map) != null) return true;

            IntVec3 anchor = accessibleFrom ?? map.Center;
            if (!anchor.InBounds(map) || !anchor.Standable(map))
                anchor = GenRadial.RadialCellsAround(map.Center, 24f, true).FirstOrDefault(
                    cell => cell.InBounds(map) && cell.Standable(map), IntVec3.Invalid);

            bool Clear(IntVec3 root)
            {
                if (root.InNoBuildEdgeArea(map)) return false;
                foreach (IntVec3 cell in GenAdj.OccupiedRect(root, Rot4.North, passage.size))
                    if (!cell.InBounds(map) || !cell.Standable(map) || cell.GetTerrain(map).IsWater ||
                        cell.GetThingList(map).Count != 0) return false;
                return !anchor.IsValid || map.reachability.CanReach(anchor, root, PathEndMode.OnCell,
                    TraverseParms.For(TraverseMode.PassDoors));
            }

            // Leave the center free for the surface expedition's return pylon.
            IntVec3 focus = map.Center + new IntVec3(22, 0, 9);
            IntVec3 location = GenRadial.RadialCellsAround(focus, 14f, true).FirstOrDefault(Clear, IntVec3.Invalid);
            if (!location.IsValid && anchor.IsValid)
                location = GenRadial.RadialCellsAround(anchor, 36f, true).FirstOrDefault(Clear, IntVec3.Invalid);
            if (!location.IsValid) location = map.AllCells.FirstOrDefault(Clear, IntVec3.Invalid);
            if (!location.IsValid) return false;
            return GenSpawn.Spawn(passage, location, map, Rot4.North) is EvilCavernPortal { Spawned: true };
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyAtTick, "evilCavernReadyAtTick");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && Find.TickManager != null)
            {
                int maxReady = Find.TickManager.TicksGame + CooldownTicks;
                if (readyAtTick > maxReady) readyAtTick = maxReady;
            }
        }

        public override bool IsEnterable(out string reason)
        {
            if(!PocketMapExists && CooldownRemaining>0)
            { reason="通道冷却中："+CooldownRemaining.ToStringTicksToPeriod(); return false; }
            return base.IsEnterable(out reason);
        }

        protected override Map GeneratePocketMapInt()
        {
            Map.designationManager.TryRemoveDesignationOn(this,DesignationDefOf.Deconstruct);
            return base.GeneratePocketMapInt();
        }

        public override string GetInspectString() => (base.GetInspectString()+"\n"+
            (PocketMapExists ? "地穴通道已开启" : CooldownRemaining>0 ?
            "通道冷却中："+CooldownRemaining.ToStringTicksToPeriod() : "通道已就绪")).Trim();

        public bool CanClose(out string reason)
        {
            reason=null;
            if(!PocketMapExists) return false;
            if(MushroomPylonProtection.CrossingPending(this) || MushroomPylonProtection.CrossingPending(exit))
            { reason="有人或货物正在穿越通道"; return false; }
            if(pocketMap.mapPawns.AnyPawnBlockingMapRemoval || pocketMap.mapPawns.AllPawns.Any(p=>
                !p.Dead && (p.Faction==Faction.OfPlayer || p.HostFaction==Faction.OfPlayer || p.RaceProps.Humanlike)))
            { reason="请先带回地穴中的人员"; return false; }
            if(pocketMap.GetComponent<HiveMindEncounter>()?.ActiveOrPending == true)
            { reason="RC_HiveTumor_CloseBlocked".Translate().ToString(); return false; }
            return true;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach(Gizmo gizmo in MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos())) yield return gizmo;
            if(!PocketMapExists) yield break;
            var close=new Command_Action {
                defaultLabel="关闭地穴通道", defaultDesc="撤离人员后关闭并移除这片地穴，24 小时后可再次开启一张新的地穴地图；遗留物资将永久丢失",
                icon=TexCommand.ClearPrioritizedWork,
                action=()=>Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "关闭通道将删除这片地穴及所有遗留物品，并开始24 小时冷却，确认关闭？",ClosePocketMap))
            };
            if(!CanClose(out string reason)) close.Disable(reason);
            yield return close;
        }

        private void ClosePocketMap()
        {
            if(!CanClose(out string reason))
            { if(reason!=null) Messages.Message(reason,MessageTypeDefOf.RejectInput,false); return; }
            Map oldMap=pocketMap;
            if(Find.CurrentMap==oldMap) CameraJumper.TryJump(Position,Map);
            PocketMapUtility.DestroyPocketMap(oldMap);
            pocketMap=null; exit=null; beenEntered=false;
            readyAtTick=Find.TickManager.TicksGame+CooldownTicks;
            Messages.Message("地穴通道已关闭，24 小时后可再次开启",this,MessageTypeDefOf.NeutralEvent,false);
        }

        public override void Destroy(DestroyMode mode=DestroyMode.Vanish)
        {
            if(PocketMapExists)
            { Messages.Message("请先关闭地穴通道，再拆除入口",this,MessageTypeDefOf.RejectInput,false); return; }
            base.Destroy(mode);
        }
    }

    public sealed class EvilCavernExit : PocketMapExit
    {
        public override bool AutoDraftOnEnter => false;
        private bool ReturnsToSurface => entrance is EvilCavernPortal { NaturalEntrance: true };
        public override string EnterString => ReturnsToSurface ? "RC_EvilPylon_ReturnSurface".Translate() : "返回殖民地";
        public override string CancelEnterString => "取消返回";
        public override string EnteringString => ReturnsToSurface ? "RC_EvilPylon_ReturningSurface".Translate() : "正在返回殖民地";

        public override IEnumerable<Gizmo> GetGizmos() =>
            MushroomPylonProtection.WithoutTransferDialog(this, base.GetGizmos());

        public override bool IsEnterable(out string reason)
        {
            if (entrance is not { Spawned: true })
            {
                reason = "RC_EvilPylon_SurfaceMissing".Translate();
                return false;
            }
            return base.IsEnterable(out reason);
        }
    }

    public sealed class EvilSurfaceEntrance : MapComponent
    {
        private bool ensured;
        private int nextCheck;

        public EvilSurfaceEntrance(Map map) : base(map) { }

        public override void MapComponentTick()
        {
            if (ensured) return;
            int now = Find.TickManager.TicksGame;
            if (now < nextCheck) return;
            nextCheck = now + 600;
            ensured = EvilCavernPortal.EnsureSurfaceEntrance(map);
        }
    }

    [StaticConstructorOnStartup]
    internal static class EvilCavernPortalProtection
    {
        static EvilCavernPortalProtection()
        {
            var harmony = new Harmony("cross.rimcalamity.evilcaverns.portal");
            harmony.Patch(AccessTools.Method(typeof(Designator_Deconstruct), nameof(Designator_Deconstruct.CanDesignateThing)),
                postfix: new HarmonyMethod(typeof(EvilCavernPortalProtection), nameof(CheckDeconstruction)));
            // Keeping the legacy designation definition also keeps implied blueprints and frames loadable.
            harmony.Patch(AccessTools.PropertyGetter(typeof(Designator_Build), nameof(Designator_Build.Visible)),
                postfix: new HarmonyMethod(typeof(EvilCavernPortalProtection), nameof(HideLegacyPassage)));
            harmony.Patch(AccessTools.Method(typeof(Designator_Build), nameof(Designator_Build.CanDesignateCell)),
                postfix: new HarmonyMethod(typeof(EvilCavernPortalProtection), nameof(BlockLegacyPassage)));
        }

        private static void CheckDeconstruction(Thing t,ref AcceptanceReport __result)
        {
            if (t is not EvilCavernPortal portal) return;
            if (portal.NaturalEntrance) __result = "RC_EvilPylon_NaturalEntrance".Translate().ToString();
            else if (portal.PocketMapExists) __result = "请先关闭地穴通道，再拆除入口";
        }

        private static void HideLegacyPassage(Designator_Build __instance, ref bool __result)
        { if (EvilCavernPortal.LegacyPassage(__instance.PlacingDef)) __result = false; }

        private static void BlockLegacyPassage(Designator_Build __instance, ref AcceptanceReport __result)
        { if (EvilCavernPortal.LegacyPassage(__instance.PlacingDef)) __result = "RC_EvilPylon_NaturalEntrance".Translate().ToString(); }
    }
}
