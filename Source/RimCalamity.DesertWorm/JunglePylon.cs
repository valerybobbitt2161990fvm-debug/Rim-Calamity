using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class JungleLandmarkPlacement : MapComponent
    {
        private bool checkedPlacement;

        public JungleLandmarkPlacement(Map map) : base(map) { }

        public override void FinalizeInit()
        {
            if (!JungleUndergroundEntrance.IsExplorationSite(map)) return;
            if (!checkedPlacement)
            {
                GenStep_JungleSurfaceLandmark.RepositionObstructedTree(map);
                checkedPlacement = true;
            }
            JungleUndergroundEntrance.EnsureOnSurface(map, GenStep_JungleSurfaceLandmark.FindTree(map));
        }

        public override void ExposeData() => Scribe_Values.Look(ref checkedPlacement, "rcJungleCheckedLandmarkPlacement");

        internal void MarkGenerated() => checkedPlacement = true;
    }

    public sealed class JunglePylon : MushroomPylon
    {
        protected override string DestinationBiome => "TropicalRainforest";
        protected override string DestinationSite => "RC_JunglePylonSite";
        protected override string Text(string suffix) => ("RC_JunglePylon_" + suffix).Translate();

        protected override void PrepareDestination(Map map)
        {
            Thing tree = GenStep_JungleSurfaceLandmark.FindTree(map);
            if (map.Biome?.defName != DestinationBiome || tree == null)
                throw new InvalidOperationException("The jungle pylon destination did not generate its rainforest landmark.");
            JungleUndergroundEntrance.EnsureOnSurface(map, tree);
            if (JungleUndergroundEntrance.FindOn(map) == null)
                throw new InvalidOperationException("The jungle pylon destination did not generate an underground entrance.");
        }

        protected override IntVec3 ReturnGateFocus(Map map) => GenStep_JungleSurfaceLandmark.FindTree(map) is Thing tree
            ? GenStep_JungleSurfaceLandmark.ArrivalFocus(tree.Position)
            : base.ReturnGateFocus(map);

        protected override bool IsReturnGateCellReachable(Map map, IntVec3 position)
        {
            Thing tree = GenStep_JungleSurfaceLandmark.FindTree(map);
            return tree != null && !position.GetTerrain(map).IsWater &&
                GenStep_JungleSurfaceLandmark.CanReach(map, GenStep_JungleSurfaceLandmark.TreeApproach(tree.Position, tree.def), position);
        }

        protected override bool CanCloseDestination(Map map, out string reason)
        {
            if (JungleUndergroundEntrance.FindOn(map) is { PocketMapExists: true })
            {
                reason = "RC_JungleUnderground_CloseBeforeJungle".Translate();
                return false;
            }
            if (GenStep_JungleSurfaceLandmark.FindTree(map) is LivingMahoganyPortal { PocketMapExists: true })
            {
                reason = "RC_LivingHive_CloseBeforeJungle".Translate();
                return false;
            }
            return base.CanCloseDestination(map, out reason);
        }
    }

    public sealed class GenStep_JungleSurfaceLandmark : GenStep
    {
        private const string TreeDefName = "RC_LivingMahoganyTree";
        private const string ReturnGateDefName = "RC_JunglePylonExit";
        private const int MaximumClearedCanopyCells = 12;
        public override int SeedPart => 875612043;

        internal static Thing FindTree(Map map) => map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed(TreeDefName))
            .FirstOrDefault(tree => tree.Spawned);

        internal static IntVec3 ArrivalFocus(IntVec3 tree) => tree + new IntVec3(0, 0, -36);

        internal static IntVec3 TreeApproach(IntVec3 tree, ThingDef treeDef)
        {
            CellRect footprint = GenAdj.OccupiedRect(tree, Rot4.North, treeDef.size);
            return new IntVec3(tree.x, 0, footprint.minZ - 1);
        }

        internal static bool CanReach(Map map, IntVec3 start, IntVec3 target) =>
            start.InBounds(map) && start.Standable(map) && map.reachability.CanReach(start, target,
                PathEndMode.OnCell, TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly));

        public override void Generate(Map map, GenStepParams parms)
        {
            if (!JungleUndergroundEntrance.IsExplorationSite(map) || FindTree(map) != null) return;

            ThingDef treeDef = DefDatabase<ThingDef>.GetNamed(TreeDefName);
            IntVec3 start = MapGenerator.PlayerStartSpot;
            HashSet<IntVec3> reachable = WalkableArea(map, start);
            IntVec3[] candidates = CandidateSites(map).ToArray();

            bool HasClearCanopy(IntVec3 cell) => CanopyObstructions(map, cell, treeDef) == 0;
            bool HasApproach(IntVec3 cell) => reachable.Contains(TreeApproach(cell, treeDef));
            IntVec3 position = candidates.FirstOrDefault(cell => HasApproach(cell) &&
                HasDryFooting(map, cell, treeDef) && HasClearCanopy(cell), IntVec3.Invalid);
            if (!position.IsValid)
                position = candidates.FirstOrDefault(cell => HasDryFooting(map, cell, treeDef) &&
                    HasClearCanopy(cell), IntVec3.Invalid);
            if (!position.IsValid)
            {
                position = candidates.FirstOrDefault(cell => HasApproach(cell) && HasDryFooting(map, cell, treeDef) &&
                    CanopyObstructions(map, cell, treeDef, repairLimit: MaximumClearedCanopyCells) <= MaximumClearedCanopyCells,
                    IntVec3.Invalid);
                if (position.IsValid)
                {
                    foreach (IntVec3 cell in CanopyBounds(position, treeDef))
                        if (cell.Roofed(map) || cell.GetEdifice(map) != null) ClearNaturalGround(map, cell);
                }
            }
            if (!position.IsValid)
                position = candidates.FirstOrDefault(cell => HasApproach(cell) && HasDryFooting(map, cell, treeDef),
                    IntVec3.Invalid);
            if (!position.IsValid)
                position = candidates.FirstOrDefault(cell => HasDryFooting(map, cell, treeDef), IntVec3.Invalid);
            if (!position.IsValid)
                position = candidates.FirstOrDefault(cell => CanPrepareFooting(map, cell, treeDef), IntVec3.Invalid);
            if (!position.IsValid)
                throw new InvalidOperationException("No safe ground was available for the giant mahogany.");

            CellRect clearing = GenAdj.OccupiedRect(position, Rot4.North, treeDef.size).ExpandedBy(1);
            foreach (IntVec3 cell in clearing)
                ClearNaturalGround(map, cell);

            GenSpawn.Spawn(treeDef, position, map, Rot4.North);
            ReserveReturnGate(map, position, treeDef, clearing);
            map.GetComponent<JungleLandmarkPlacement>()?.MarkGenerated();
        }

        internal static void RepositionObstructedTree(Map map)
        {
            Thing tree = FindTree(map);
            if (tree == null || tree is LivingMahoganyPortal { PocketMapExists: true } ||
                CanopyObstructions(map, tree.Position, tree.def, tree) == 0) return;

            var exitDef = DefDatabase<ThingDef>.GetNamed(ReturnGateDefName);
            if (map.listerThings.ThingsOfDef(exitDef).FirstOrDefault(thing => thing.Spawned) is not Thing exit) return;

            bool CanMoveTo(IntVec3 cell)
            {
                if (!HasDryFooting(map, cell, tree.def) || CanopyObstructions(map, cell, tree.def, tree) != 0 ||
                    !CanReach(map, exit.Position, TreeApproach(cell, tree.def))) return false;

                foreach (IntVec3 root in GenAdj.OccupiedRect(cell, Rot4.North, tree.def.size))
                {
                    TerrainDef terrain = root.GetTerrain(map);
                    if (map.areaManager.Home[root] || map.zoneManager.ZoneAt(root) != null || !terrain.natural ||
                        terrain.IsFloor || terrain.IsRoad || map.terrainGrid.FoundationAt(root) != null ||
                        root.GetThingList(map).Any(thing => thing is not Plant { sown: false })) return false;
                }
                return true;
            }

            IntVec3 position = CandidateSites(map).FirstOrDefault(CanMoveTo, IntVec3.Invalid);
            if (!position.IsValid) return;

            IntVec3 originalPosition = tree.Position;
            tree.DeSpawn();
            try
            {
                foreach (IntVec3 cell in GenAdj.OccupiedRect(position, Rot4.North, tree.def.size))
                    cell.GetPlant(map)?.Destroy();
                GenSpawn.Spawn(tree, position, map, Rot4.North);
            }
            finally
            {
                if (!tree.Spawned) GenSpawn.Spawn(tree, originalPosition, map, Rot4.North);
            }
        }

        private static IntVec3 NorthFocus(Map map) => new IntVec3(map.Center.x, 0, map.Size.z * 3 / 4);

        private static IEnumerable<IntVec3> CandidateSites(Map map)
        {
            IntVec3 focus = NorthFocus(map);
            CellRect inset = CellRect.FromLimits(12, 7, map.Size.x - 13, map.Size.z - 18);
            return inset.Cells.OrderByDescending(cell => cell.z >= map.Size.z * 2 / 3)
                .ThenBy(cell => cell.DistanceToSquared(focus));
        }

        private static CellRect CanopyBounds(IntVec3 position, ThingDef treeDef)
        {
            GraphicData graphic = treeDef.graphicData;
            Vector3 offset = graphic.DrawOffsetForRot(Rot4.North);
            return CellRect.FromLimits(
                position.x + Mathf.FloorToInt(offset.x - graphic.drawSize.x / 2f),
                position.z + Mathf.FloorToInt(offset.z - graphic.drawSize.y / 2f),
                position.x + Mathf.CeilToInt(offset.x + graphic.drawSize.x / 2f),
                position.z + Mathf.CeilToInt(offset.z + graphic.drawSize.y / 2f));
        }

        private static int CanopyObstructions(Map map, IntVec3 position, ThingDef treeDef, Thing tree = null, int repairLimit = 0)
        {
            CellRect bounds = CanopyBounds(position, treeDef);
            if (!bounds.Min.InBounds(map) || !bounds.Max.InBounds(map)) return int.MaxValue;

            int obstructed = 0;
            foreach (IntVec3 cell in bounds)
            {
                Building edifice = cell.GetEdifice(map);
                if (!cell.Roofed(map) && (edifice == null || edifice == tree)) continue;
                if (edifice != null && edifice != tree && !edifice.def.IsNonResourceNaturalRock) return int.MaxValue;
                if (map.roofGrid.RoofAt(cell) is RoofDef roof && (!roof.isNatural || roof.isThickRoof)) return int.MaxValue;
                if (++obstructed > repairLimit) return int.MaxValue;
            }
            return obstructed;
        }

        private static bool HasDryFooting(Map map, IntVec3 position, ThingDef def)
        {
            foreach (IntVec3 cell in GenAdj.OccupiedRect(position, Rot4.North, def.size).ExpandedBy(1))
            {
                if (!cell.Standable(map) || cell.Roofed(map) || cell.GetTerrain(map).IsWater ||
                    cell.GetThingList(map).Any(thing => thing is not Plant)) return false;
            }
            return true;
        }

        private static bool CanPrepareFooting(Map map, IntVec3 position, ThingDef def) =>
            GenAdj.OccupiedRect(position, Rot4.North, def.size).ExpandedBy(1).Cells.All(cell => CanClearNaturalGround(map, cell));

        private static bool CanClearNaturalGround(Map map, IntVec3 cell) => cell.InBounds(map) &&
            map.roofGrid.RoofAt(cell) is not RoofDef { isNatural: false } &&
            cell.GetThingList(map).All(thing => thing is Plant { sown: false } || thing.def.IsNonResourceNaturalRock);

        private static void ReserveReturnGate(Map map, IntVec3 tree, ThingDef treeDef, CellRect clearing)
        {
            ThingDef gateDef = DefDatabase<ThingDef>.GetNamed(ReturnGateDefName);
            IntVec3 focus = ArrivalFocus(tree);
            IntVec3 approach = TreeApproach(tree, treeDef);
            HashSet<IntVec3> reachable = WalkableArea(map, approach);
            bool HasRoom(IntVec3 cell) => GenAdj.OccupiedRect(cell, Rot4.North, gateDef.size).Cells.All(candidate =>
                !clearing.Contains(candidate) && reachable.Contains(candidate) && !candidate.Roofed(map) &&
                !candidate.GetTerrain(map).IsWater && candidate.GetThingList(map).All(thing => thing is Plant));

            IntVec3 landing = GenRadial.RadialCellsAround(focus, 14f, true).FirstOrDefault(HasRoom, IntVec3.Invalid);
            if (!landing.IsValid)
                landing = GenRadial.RadialCellsAround(approach, 12f, true).FirstOrDefault(HasRoom, IntVec3.Invalid);
            if (!landing.IsValid)
            {
                landing = approach + new IntVec3(0, 0, -3);
                CellRect approachStrip = CellRect.FromLimits(approach.x, landing.z, approach.x, approach.z - 1);
                CellRect gateFootprint = GenAdj.OccupiedRect(landing, Rot4.North, gateDef.size);
                if (!approachStrip.Cells.Concat(gateFootprint.Cells).All(cell => CanClearNaturalGround(map, cell))) return;
                for (int z = landing.z; z < approach.z; z++)
                    ClearNaturalGround(map, new IntVec3(approach.x, 0, z));
                foreach (IntVec3 cell in GenAdj.OccupiedRect(landing, Rot4.North, gateDef.size))
                    ClearNaturalGround(map, cell);
            }
            foreach (IntVec3 cell in GenAdj.OccupiedRect(landing, Rot4.North, gateDef.size))
                cell.GetPlant(map)?.Destroy();
        }

        private static HashSet<IntVec3> WalkableArea(Map map, IntVec3 start)
        {
            // Region updates begin in Map.FinalizeInit, after map generation.
            var cells = new HashSet<IntVec3>();
            if (start.InBounds(map) && start.Standable(map))
                map.floodFiller.FloodFill(start, cell => cell.Standable(map), cell => { cells.Add(cell); });
            return cells;
        }

        private static void ClearNaturalGround(Map map, IntVec3 cell)
        {
            cell.GetPlant(map)?.Destroy();
            Building edifice = cell.GetEdifice(map);
            if (edifice?.def.building?.isNaturalRock == true) edifice.Destroy();
            if (cell.Roofed(map)) map.roofGrid.SetRoof(cell, null);
            if (cell.GetTerrain(map).passability == Traversability.Impassable || cell.GetTerrain(map).IsWater)
                map.terrainGrid.SetTerrain(cell, TerrainDefOf.Soil);
        }
    }
}
