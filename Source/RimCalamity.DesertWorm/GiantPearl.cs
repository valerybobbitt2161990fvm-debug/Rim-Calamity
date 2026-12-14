using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    /// <summary>A worn pearl, with a native 1.7 moving light rather than an invisible lamp.</summary>
    public class Apparel_GiantPearl : Apparel
    {
        internal const float LightRadius = 7f;
        private static readonly ColorInt LightColor = new ColorInt(190, 220, 255, 0);
        internal virtual float WornLightRadius => LightRadius;
        internal virtual ColorInt WornLightColor => LightColor;
        internal virtual bool IgnoresDarknessPenalty => true;
        internal virtual IntVec3 WornLightPosition(Pawn wearer, Map map) => wearer.Position;

        // GlowGrid handles belong to that particular runtime grid. Never serialize them.
        private GlowGrid lightGrid;
        private int lightHandle;
        private IntVec3 lightCell = IntVec3.Invalid;

        public override void Notify_Equipped(Pawn pawn)
        {
            base.Notify_Equipped(pawn);
            SynchronizeLight();
        }

        public override void Notify_Unequipped(Pawn pawn)
        {
            ReleaseLight();
            base.Notify_Unequipped(pawn);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            ReleaseLight();
            base.Destroy(mode);
        }

        internal void SynchronizeLight()
        {
            Pawn wearer = Wearer;
            Map map = wearer?.Map;
            if (Destroyed || wearer == null || wearer.Dead || !wearer.Spawned || map?.glowGrid == null)
            {
                ReleaseLight();
                return;
            }

            IntVec3 position = WornLightPosition(wearer, map);
            if (!position.InBounds(map))
            {
                ReleaseLight();
                return;
            }

            // Stationary wearers cost no grid updates. A moved wearer replaces just one light.
            if (lightGrid == map.glowGrid && lightCell == position) return;
            ReleaseLight();
            lightHandle = map.glowGrid.RegisterCustomGlower(position, WornLightRadius, WornLightColor);
            lightGrid = map.glowGrid;
            lightCell = position;
        }

        internal void ReleaseLight()
        {
            GlowGrid previousGrid = lightGrid;
            int previousHandle = lightHandle;
            lightGrid = null;
            lightHandle = 0;
            lightCell = IntVec3.Invalid;
            // Native DeregisterCustomGlower also safely handles a grid already disposed on map removal.
            previousGrid?.DeregisterCustomGlower(previousHandle);
        }
    }

    [StaticConstructorOnStartup]
    internal static class GiantPearlRuntime
    {
        private static readonly AccessTools.StructFieldRef<ShotReport, float> DarknessOffset =
            AccessTools.StructFieldRefAccess<ShotReport, float>("offsetFromDarkness");

        static GiantPearlRuntime()
        {
            var harmony = new Harmony("cross.rimcalamity.giantPearl");
            harmony.Patch(AccessTools.Method(typeof(ShotReport), nameof(ShotReport.HitReportFor)),
                postfix: new HarmonyMethod(typeof(GiantPearlRuntime), nameof(RemoveDarknessPenalty)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.ApparelTrackerTickInterval)),
                postfix: new HarmonyMethod(typeof(GiantPearlRuntime), nameof(UpdateWornLights)));
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DeSpawn)),
                prefix: new HarmonyMethod(typeof(GiantPearlRuntime), nameof(BeforePawnDespawn)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.Notify_PawnKilled)),
                prefix: new HarmonyMethod(typeof(GiantPearlRuntime), nameof(BeforeWearerKilled)));
        }

        private static void UpdateWornLights(Pawn_ApparelTracker __instance)
        {
            // Native Pawn.TickInterval dispatches this for worn gear, including loaded pawns.
            // No world scan, dummy building, special map component, or saved light handle is needed.
            var apparel = __instance.WornApparel;
            for (int i = 0; i < apparel.Count; i++)
                if (apparel[i] is Apparel_GiantPearl pearl) pearl.SynchronizeLight();
        }

        private static void BeforePawnDespawn(Pawn __instance) => ReleaseWornLights(__instance.apparel);
        private static void BeforeWearerKilled(Pawn_ApparelTracker __instance) => ReleaseWornLights(__instance);

        private static void ReleaseWornLights(Pawn_ApparelTracker tracker)
        {
            if (tracker == null) return;
            var apparel = tracker.WornApparel;
            for (int i = 0; i < apparel.Count; i++)
                if (apparel[i] is Apparel_GiantPearl pearl) pearl.ReleaseLight();
        }

        internal static bool IsWornBy(Thing caster)
        {
            var apparel = (caster as Pawn)?.apparel?.WornApparel;
            if (apparel == null) return false;
            for (int i = 0; i < apparel.Count; i++)
                if (apparel[i] is Apparel_GiantPearl { IgnoresDarknessPenalty: true, Destroyed: false }) return true;
            return false;
        }

        private static void RemoveDarknessPenalty(Thing caster, LocalTargetInfo target, ref ShotReport __result)
        {
            if (!IsWornBy(caster) || !target.HasThing) return;
            ref float offset = ref DarknessOffset(ref __result);
            if (offset >= 0f) return;

            // 1.7 evaluates darkness at the TARGET, not the shooter. Only dark-target
            // maluses are removed: lit-target ideological penalties, positive darkness
            // bonuses, weather, gas, cover, weapon accuracy and target posture are untouched.
            Thing targetThing = target.Thing;
            if (targetThing.Spawned && (DarknessCombatUtility.IsOutdoorsAndDark(targetThing)
                || DarknessCombatUtility.IsIndoorsAndDark(targetThing))) offset = 0f;
        }
    }
}
