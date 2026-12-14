using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    internal static class JungleUndergroundLaboratory
    {
        internal static void Generate(Map map, IntVec3 entry)
        {
            JungleLabLayoutPlan plan = JungleLabLayoutPlan.Create(Rand.Range(0f, MathF.Tau));
            var terrain = new Dictionary<JungleLabFloor, TerrainDef>
            {
                [JungleLabFloor.Earth] = DefDatabase<TerrainDef>.GetNamed("RC_JungleCaveEarth"),
                [JungleLabFloor.Moss] = DefDatabase<TerrainDef>.GetNamed("RC_JungleCaveMoss"),
                [JungleLabFloor.Scorched] = DefDatabase<TerrainDef>.GetNamed("RC_JungleLabScorchedRock"),
                [JungleLabFloor.Metal] = DefDatabase<TerrainDef>.GetNamed("RC_LabFloor"),
                [JungleLabFloor.Service] = DefDatabase<TerrainDef>.GetNamed("RC_LabServiceFloor"),
                [JungleLabFloor.Hazard] = DefDatabase<TerrainDef>.GetNamed("RC_LabHazardFloor"),
                [JungleLabFloor.Plagueplate] = DefDatabase<TerrainDef>.GetNamed("RC_JunglePlagueplate"),
                [JungleLabFloor.Shaft] = DefDatabase<TerrainDef>.GetNamed("RC_JungleLabShaftFloor")
            };
            ThingDef wall = DefDatabase<ThingDef>.GetNamed("RC_LabWall");
            IntVec3 At(JungleLabCell cell) => new(entry.x + cell.X, 0, cell.Z);

            foreach (var floor in plan.Floors)
                if (!At(floor.Key).InBounds(map))
                    throw new InvalidOperationException("Jungle laboratory layout exceeds map bounds.");

            // Check the plan against loaded Defs before touching the map.
            var occupied = new HashSet<JungleLabCell>();
            var fixtures = new List<(ThingDef Def, IntVec3 Cell, Rot4 Rotation)>();
            foreach (JungleLabFixture fixture in plan.Fixtures)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(fixture.DefName);
                Rot4 rotation = fixture.FacesEast ? Rot4.East : Rot4.North;
                var size = def.size;
                if (size.x != fixture.Width || size.z != fixture.Depth)
                    throw new InvalidOperationException("Jungle laboratory fixture size changed: " + def.defName);
                IntVec3 position = At(fixture.Cell);
                foreach (IntVec3 cell in GenAdj.OccupiedRect(position, rotation, size))
                {
                    var local = new JungleLabCell(cell.x - entry.x, cell.z);
                    if (!plan.Floors.ContainsKey(local) || plan.Walls.Contains(local) || !occupied.Add(local))
                        throw new InvalidOperationException("Jungle laboratory fixture conflicts with another part of the layout: " + def.defName);
                }
                fixtures.Add((def, position, rotation));
            }

            foreach (var floor in plan.Floors)
            {
                IntVec3 cell = At(floor.Key);
                if (cell.GetEdifice(map) is Building stone && stone.def.building.isNaturalRock) stone.Destroy();
                map.terrainGrid.SetTerrain(cell, terrain[floor.Value]);
                if (floor.Value == JungleLabFloor.Scorched && !plan.BreachRubble.Contains(floor.Key) &&
                    !plan.BreachSlag.Contains(floor.Key) && Rand.Chance(.11f))
                    FilthMaker.TryMakeFilth(cell, map, ThingDefOf.Filth_RubbleRock);
            }
            foreach (JungleLabCell cell in plan.Walls)
                Spawn(wall, At(cell), Rot4.North);
            foreach (var fixture in fixtures)
                Spawn(fixture.Def, fixture.Cell, fixture.Rotation);

            ThingDef rubble = DefDatabase<ThingDef>.GetNamed("Filth_RubbleBuilding");
            foreach (JungleLabCell cell in plan.BreachRubble)
                FilthMaker.TryMakeFilth(At(cell), map, rubble);
            ThingDef slag = DefDatabase<ThingDef>.GetNamed("ChunkSlagSteel");
            foreach (JungleLabCell cell in plan.BreachSlag)
            {
                Thing chunk = ThingMaker.MakeThing(slag);
                GenSpawn.Spawn(chunk, At(cell), map).SetForbidden(true, false);
            }

            void Spawn(ThingDef def, IntVec3 cell, Rot4 rotation)
            {
                Thing thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? ThingDefOf.Steel : null);
                if (def.defName == "RC_DraedonJungleTurret")
                    thing.SetFaction(Faction.OfAncientsHostile);
                GenSpawn.Spawn(thing, cell, map, rotation);
            }
        }
    }
}
