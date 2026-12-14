using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    // Native abandonment can remove a home while its colonists are in another
    // map. Keep the last usable Abyss return destination until they leave.
    [StaticConstructorOnStartup]
    internal static class AbyssAbandonment
    {
        private const string BlockedReason = "深渊中仍有需要撤离的人员，放弃此地图会切断最后的返程通道；请先撤回人员，或保留另一处可接应的殖民地/入口";

        static AbyssAbandonment()
        {
            var harmony = new Harmony("cross.rimcalamity.abyss.abandonment");
            harmony.Patch(AccessTools.Method(typeof(SettlementAbandonUtility), nameof(SettlementAbandonUtility.AbandonCommand),
                    new[] { typeof(MapParent) }),
                postfix: new HarmonyMethod(typeof(AbyssAbandonment), nameof(CheckCommand)));
            // Also recheck at execution time: an already-open confirmation may
            // outlive another return destination, and callers can bypass the UI.
            harmony.Patch(AccessTools.Method(typeof(MapParent), nameof(MapParent.Abandon), new[] { typeof(bool) }),
                prefix: new HarmonyMethod(typeof(AbyssAbandonment), nameof(CheckAbandon)));
        }

        internal static bool CanAbandon(Map removing, out string reason)
        {
            reason = null;
            Map abyss = AbyssNetwork.Current?.AbyssMap;
            if (removing == null || removing.Disposed || removing == abyss || abyss is not { Disposed: false }) return true;
            if (!abyss.mapPawns.AnyPawnBlockingMapRemoval && !abyss.mapPawns.AllPawns.Any(p =>
                    !p.Dead && (p.Faction == Faction.OfPlayer || p.HostFaction == Faction.OfPlayer || p.RaceProps.Humanlike)))
                return true;

            bool removingDestination = removing.IsPlayerHome;
            foreach (AbyssReturn gate in abyss.listerThings.AllThings.OfType<AbyssReturn>())
            {
                MapPortal origin = gate.entrance;
                if (origin is not { Spawned: true } || origin.Map is not { Disposed: false } target ||
                    target == abyss || AbyssUtility.AppliesTo(target)) continue;
                if (target != removing) return true;
                removingDestination = true;
            }
            // Do not interfere with abandoning an unrelated settlement/site,
            // including a world where the original return was already lost.
            if (!removingDestination) return true;
            if (Find.Maps.Any(m => m != removing && m is { Disposed: false, IsPlayerHome: true } &&
                    !AbyssUtility.AppliesTo(m) && HasFallbackLanding(m))) return true;
            reason = BlockedReason;
            return false;
        }

        private static bool HasFallbackLanding(Map home) => home.AllCells.Any(c =>
            c.Standable(home) && !c.Fogged(home) && !c.GetTerrain(home).IsWater && c.GetEdifice(home) == null);

        private static void CheckCommand(MapParent settlement, Command __result)
        {
            if (__result != null && !CanAbandon(settlement?.Map, out string reason)) __result.Disable(reason);
        }

        private static bool CheckAbandon(MapParent __instance)
        {
            if (CanAbandon(__instance?.Map, out string reason)) return true;
            Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
            return false;
        }
    }
}
