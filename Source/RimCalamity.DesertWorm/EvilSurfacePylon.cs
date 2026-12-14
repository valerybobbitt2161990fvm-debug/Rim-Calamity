using System;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class EvilSurfacePylon : MushroomPylon
    {
        internal const string CrimsonBiome = "RC_CrimsonSurface";
        internal const string CorruptionBiome = "RC_CorruptionSurface";

        private bool Crimson => def.defName == "RC_CrimsonPylon";
        protected override string DestinationBiome => Crimson ? CrimsonBiome : CorruptionBiome;
        protected override string DestinationSite => Crimson ? "RC_CrimsonPylonSite" : "RC_CorruptionPylonSite";
        protected override string Text(string suffix) => ("RC_EvilPylon_" + suffix).Translate(BiomeLabel());

        private string BiomeLabel() => Crimson ? "RC_EvilPylon_Crimson".Translate() : "RC_EvilPylon_Corruption".Translate();

        protected override void PrepareDestination(Map map)
        {
            if (map.Biome?.defName != DestinationBiome || !EvilCavernPortal.EnsureSurfaceEntrance(map))
                throw new InvalidOperationException("The evil surface map has no matching cavern entrance.");
        }

        protected override IntVec3 ReturnGateFocus(Map map) =>
            EvilCavernPortal.FindSurfaceEntrance(map)?.Position ?? base.ReturnGateFocus(map);

        protected override bool IsReturnGateCellReachable(Map map, IntVec3 position) =>
            map.reachability.CanReach(ReturnGateFocus(map), position, PathEndMode.OnCell, TraverseParms.For(TraverseMode.PassDoors));

        protected override bool CanCloseDestination(Map map, out string reason)
        {
            if (map.GetComponent<HiveMindEncounter>()?.ActiveOrPending == true)
            {
                reason = "RC_HiveTumor_CloseBlocked".Translate();
                return false;
            }
            EvilCavernPortal gate = EvilCavernPortal.FindSurfaceEntrance(map);
            if (gate != null && (gate.PocketMapExists || MushroomPylonProtection.CrossingPending(gate)))
            {
                reason = "RC_EvilPylon_CloseCavernFirst".Translate();
                return false;
            }
            return base.CanCloseDestination(map, out reason);
        }
    }
}
