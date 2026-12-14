using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCalamity
{
    // One natural entrance per sulphurous coast, including maps already in saves.
    // Placement never changes terrain, removes buildings or carves a land bridge.
    public sealed class AbyssSurfaceEntrance : MapComponent
    {
        private bool entrancePlaced;
        private bool applies;
        private int nextAttemptTick;
        private bool warned;

        public AbyssSurfaceEntrance(Map map) : base(map) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref entrancePlaced, "abyssEntrancePlaced");
        }

        public override void FinalizeInit()
        {
            applies = GenStep_SulphurousSeaTerrain.AppliesTo(map);
            if (applies && !entrancePlaced) TryPlaceEntrance();
        }

        public override void MapComponentTick()
        {
            if (!applies || entrancePlaced || Find.TickManager.TicksGame < nextAttemptTick) return;
            TryPlaceEntrance();
        }

        // Exposed to the generation/QA code; a successful map is never rescanned.
        public bool TryPlaceEntrance()
        {
            if (entrancePlaced) return true;
            if (!GenStep_SulphurousSeaTerrain.AppliesTo(map)) return false;
            nextAttemptTick = (Find.TickManager?.TicksGame ?? 0) + 600;
            ThingDef entranceDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_AbyssEntrance");
            if (entranceDef == null) return false;
            if (map.listerThings.ThingsOfDef(entranceDef).Count != 0)
                return entrancePlaced = true;

            IntVec3 cell = FindEntranceCell(map, entranceDef);
            if (!cell.IsValid)
            {
                if (!warned)
                {
                    warned = true;
                    Log.Warning("[Rim Calamity] No unobstructed near-shore shallow-water location for an Abyss entrance; will retry without altering this coast.");
                }
                return false;
            }
            GenSpawn.Spawn(entranceDef, cell, map, Rot4.North);
            entrancePlaced = true;
            return true;
        }

        public static IntVec3 FindEntranceCell(Map map, ThingDef entranceDef)
        {
            if (map == null || entranceDef == null || !GenStep_SulphurousSeaTerrain.AppliesTo(map))
                return IntVec3.Invalid;
            HashSet<IntVec3> mainland = SulphurousSeaPylon.BuildDryLandAccess(map);
            if (mainland.Count == 0) return IntVec3.Invalid;
            TerrainDef shallow = DefDatabase<TerrainDef>.GetNamed("RC_SulphurousWaterShallow");
            var distances = new Dictionary<IntVec3, int>();
            var pending = new Queue<IntVec3>();
            var nearVent = new HashSet<IntVec3>();
            foreach (Thing vent in map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("RC_SulphurousSteamVent")))
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(vent.Position, 4f, true))
                    if (cell.InBounds(map)) nearVent.Add(cell);

            bool Shallow(IntVec3 cell) => cell.InBounds(map) && cell.GetTerrain(map) == shallow &&
                cell.Standable(map) && !nearVent.Contains(cell);

            // Seed from the actual, cardinally connected dry mainland. Crossing a
            // deep channel to reach an isolated shallow island is never permitted.
            foreach (IntVec3 dry in mainland)
                foreach (IntVec3 offset in GenAdj.CardinalDirections)
                {
                    IntVec3 cell = dry + offset;
                    if (distances.ContainsKey(cell) || !Shallow(cell)) continue;
                    distances.Add(cell, 1);
                    pending.Enqueue(cell);
                }
            while (pending.Count > 0)
            {
                IntVec3 current = pending.Dequeue();
                int distance = distances[current];
                if (distance == 8) continue;
                foreach (IntVec3 offset in GenAdj.CardinalDirections)
                {
                    IntVec3 cell = current + offset;
                    if (distances.ContainsKey(cell) || !Shallow(cell)) continue;
                    distances.Add(cell, distance + 1);
                    pending.Enqueue(cell);
                }
            }

            IntVec3 best = IntVec3.Invalid;
            long bestScore = long.MaxValue;
            foreach (IntVec3 cell in distances.Keys)
            {
                CellRect footprint = GenAdj.OccupiedRect(cell, Rot4.North, entranceDef.size);
                int deepest = 0;
                bool suitable = true;
                foreach (IntVec3 occupied in footprint)
                {
                    if (!distances.TryGetValue(occupied, out int distance) || occupied.Roofed(map) ||
                        occupied.Fogged(map) || !Unoccupied(occupied, map))
                    {
                        suitable = false;
                        break;
                    }
                    deepest = Math.Max(deepest, distance);
                }
                if (!suitable) continue;
                // Leave a clear approach/arrival apron, avoiding player work and
                // existing structures without deleting or moving any of them.
                foreach (IntVec3 margin in footprint.ExpandedBy(1))
                    if (!margin.InBounds(map) || !margin.Standable(map) || nearVent.Contains(margin) ||
                        !(mainland.Contains(margin) || distances.ContainsKey(margin)) || !Unoccupied(margin, map))
                    {
                        suitable = false;
                        break;
                    }
                if (!suitable) continue;
                long score = (long)deepest * 1000000L + cell.DistanceToSquared(map.Center);
                if (score >= bestScore) continue;
                bestScore = score;
                best = cell;
            }
            return best;
        }

        private static bool Unoccupied(IntVec3 cell, Map map)
        {
            foreach (Thing thing in cell.GetThingList(map))
                if (thing is Building || thing is Pawn || thing is Blueprint || thing.Faction == Faction.OfPlayer ||
                    thing.def.category == ThingCategory.Item)
                    return false;
            return true;
        }

        public static bool CanRemoveSurface(Map map, out string reason)
        {
            reason = null;
            Map abyss = AbyssNetwork.Current?.AbyssMap;
            if (map == null || abyss is not { Disposed: false }) return true;
            bool needed = abyss.Parent is PocketMapParent parent && parent.sourceMap == map;
            ThingDef entranceDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_AbyssEntrance");
            if (!needed && entranceDef != null)
                foreach (Thing thing in map.listerThings.ThingsOfDef(entranceDef))
                    if (thing is AbyssPortal portal && portal.GetOtherMap() == abyss)
                    {
                        needed = true;
                        break;
                    }
            if (!needed) return true;
            reason = "RC_Abyss_CloseBeforeSurface".Translate();
            return false;
        }
    }

    [StaticConstructorOnStartup]
    internal static class AbyssPortalDeconstructionProtection
    {
        static AbyssPortalDeconstructionProtection()
        {
            var harmony = new Harmony("cross.rimcalamity.abyss.portalProtection");
            harmony.Patch(
                AccessTools.Method(typeof(Designator_Deconstruct), nameof(Designator_Deconstruct.CanDesignateThing)),
                postfix: new HarmonyMethod(typeof(AbyssPortalDeconstructionProtection), nameof(CheckDeconstruction)));
        }

        private static void CheckDeconstruction(Thing t, ref AcceptanceReport __result)
        {
            if (t?.def?.defName == "RC_AbyssEntrance")
                __result = "RC_Abyss_NaturalEntrance".Translate().ToString();
            else if (t is AbyssPortal { PreventDismantling: true })
                __result = "RC_Abyss_CloseFirst".Translate().ToString();
        }
    }
}
