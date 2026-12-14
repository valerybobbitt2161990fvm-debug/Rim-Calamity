using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_DungeonLayout : GenStep
    {
        public override int SeedPart => 146728391;

        public override void Generate(Map map, GenStepParams parms)
        {
            if (map.Size.x != DungeonLayoutPlan.Size || map.Size.z != DungeonLayoutPlan.Size)
                throw new InvalidOperationException($"The dungeon landmark requires a {DungeonLayoutPlan.Size} x {DungeonLayoutPlan.Size} map.");

            DungeonLayoutPlan plan = DungeonLayoutPlan.Create(Rand.Int);
            TerrainDef brick = DefDatabase<TerrainDef>.GetNamed("RC_DungeonBlueBrickFloor");
            TerrainDef flagstone = DefDatabase<TerrainDef>.GetNamed("RC_DungeonFlagstone");
            TerrainDef navy = DefDatabase<TerrainDef>.GetNamed("RC_DungeonArchiveNavyFloor");
            TerrainDef violet = DefDatabase<TerrainDef>.GetNamed("RC_DungeonArchiveVioletInlay");
            TerrainDef rough = DefDatabase<TerrainDef>.GetNamed("Slate_Rough");
            ThingDef slate = DefDatabase<ThingDef>.GetNamed("Slate");
            ThingDef blocks = DefDatabase<ThingDef>.GetNamed("BlocksSlate");
            ThingDef wall = DefDatabase<ThingDef>.GetNamed("RC_DungeonBlueBrickWall");
            ThingDef cracked = DefDatabase<ThingDef>.GetNamed("RC_DungeonCrackedBrickWall");
            ThingDef grass = DefDatabase<ThingDef>.GetNamed("Plant_Grass");
            ThingDef bush = DefDatabase<ThingDef>.GetNamed("Plant_Bush");
            ThingDef poplar = DefDatabase<ThingDef>.GetNamed("Plant_TreePoplar");
            ThingDef flowers = DefDatabase<ThingDef>.GetNamed("Plant_Dandelion");
            var fixtureSpace = new HashSet<IntVec3>();
            var supportExclusions = new HashSet<IntVec3>();
            foreach (DungeonFixture fixture in plan.Fixtures)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(FixtureName(fixture.Kind));
                var rect = GenAdj.OccupiedRect(new IntVec3(fixture.X, 0, fixture.Z), new Rot4(fixture.Rotation), def.size);
                foreach (IntVec3 occupied in rect) fixtureSpace.Add(occupied);
                // Keep the row in front of every coffer clear as well as its own tile.
                if (def.thingClass == typeof(DungeonBiomeChest))
                    foreach (IntVec3 nearChest in rect.ExpandedBy(1)) supportExclusions.Add(nearChest);
            }
            var coveredFloor = new List<IntVec3>();
            float noiseOffset = Rand.Range(10f, 190f);
            foreach (IntVec3 cell in map.AllCells)
            {
                DungeonTile tile = plan.TileAt(cell.x, cell.z);
                if (tile is DungeonTile.Outside or DungeonTile.Garden)
                {
                    bool garden = tile == DungeonTile.Garden;
                    float noise = Mathf.PerlinNoise(noiseOffset + cell.x * .07f, cell.z * .07f);
                    bool track = Math.Abs(cell.x - DungeonLayoutPlan.Entry.X) < 3;
                    bool soil = garden || (!track && noise > .32f);
                    map.terrainGrid.SetTerrain(cell, soil ? TerrainDefOf.Soil : TerrainDefOf.Gravel);
                    if (soil && !fixtureSpace.Contains(cell) && Rand.Chance(noise * (garden ? .48f : .18f)))
                    {
                        ThingDef vegetation = garden && Rand.Chance(.035f) ? poplar :
                            Rand.Chance(.15f) ? bush : garden && Rand.Chance(.20f) ? flowers : grass;
                        var plant = (Plant)GenSpawn.Spawn(vegetation, cell, map);
                        plant.Growth = Rand.Range(.42f, .96f);
                    }
                    continue;
                }
                if (tile == DungeonTile.Rock)
                {
                    map.terrainGrid.SetTerrain(cell, rough);
                    GenSpawn.Spawn(slate, cell, map);
                    map.roofGrid.SetRoof(cell, RoofDefOf.RoofRockThick);
                    continue;
                }
                if (tile == DungeonTile.RuinWall)
                {
                    map.terrainGrid.SetTerrain(cell, flagstone);
                    Thing remnant = ThingMaker.MakeThing(wall, blocks);
                    GenSpawn.Spawn(remnant, cell, map);
                    remnant.HitPoints = Math.Max(1, (int)(remnant.MaxHitPoints * Rand.Range(.36f, .66f)));
                    continue;
                }
                TerrainDef paving = tile switch
                {
                    DungeonTile.ArchiveNavy => navy,
                    DungeonTile.ArchiveViolet => violet,
                    DungeonTile.Courtyard or DungeonTile.Inlay => flagstone,
                    _ => brick
                };
                map.terrainGrid.SetTerrain(cell, paving);
                if (tile == DungeonTile.Courtyard) continue;
                if (tile is DungeonTile.Wall or DungeonTile.CrackedWall)
                {
                    ThingDef masonry = tile == DungeonTile.Wall ? wall : cracked;
                    GenSpawn.Spawn(ThingMaker.MakeThing(masonry, masonry.MadeFromStuff ? blocks : null), cell, map);
                }
                else coveredFloor.Add(cell);
                bool gatehouse = tile == DungeonTile.GateFloor || (tile == DungeonTile.Wall && cell.z <= DungeonLayoutPlan.GatehouseNorthZ);
                map.roofGrid.SetRoof(cell, gatehouse ? RoofDefOf.RoofConstructed : RoofDefOf.RoofRockThick);
            }

            foreach (DungeonFixture fixture in plan.Fixtures)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(FixtureName(fixture.Kind));
                var cell = new IntVec3(fixture.X, 0, fixture.Z);
                var rotation = new Rot4(fixture.Rotation);
                var rect = GenAdj.OccupiedRect(cell, rotation, def.size);
                Thing obstruction = FindObstruction(rect, map);
                if (obstruction != null)
                {
                    // Preserve pre-existing worldgen scenery. A door must stay in its
                    // doorway; incidental scenery in the doorway is cleared on this new map.
                    if (fixture.Kind == DungeonProp.Door)
                    {
                        Log.Message($"[RC] Cleared {obstruction.def.defName} at {cell} for dungeon doorway.");
                        foreach (IntVec3 c in rect)
                            while (FindObstruction(CellRect.SingleCell(c), map) is Thing blocker)
                                blocker.Destroy(DestroyMode.Vanish);
                    }
                    else
                    {
                        IntVec3 alternative = NearbySpace(cell, rotation, def, map, plan, fixtureSpace, supportExclusions);
                        if (!alternative.IsValid)
                        {
                            if (def.thingClass == typeof(DungeonBiomeChest))
                                throw new InvalidOperationException($"Dungeon chest {def.defName} has no free site near {cell}; blocked by {obstruction.def.defName}.");
                            Log.Warning($"[RC] No room for {def.defName} near {cell} due to {obstruction.def.defName}.");
                            continue;
                        }
                        Log.Message($"[RC] {def.defName} shifted from {cell} to {alternative} around {obstruction.def.defName}.");
                        cell = alternative;
                        rect = GenAdj.OccupiedRect(cell, rotation, def.size);
                    }
                }
                ThingDef stuff = fixture.Kind is DungeonProp.Column or DungeonProp.Sarcophagus ? blocks :
                    def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null;
                Thing furniture = GenSpawn.Spawn(ThingMaker.MakeThing(def, stuff), cell, map, rotation);
                if (fixture.Kind == DungeonProp.AlchemyTable)
                {
                    // Roof supports must not occupy the brewing interaction cell.
                    supportExclusions.Add(furniture.InteractionCell);
                    map.GetComponent<DungeonAlchemyTableUpgrade>().MarkInstalled();
                }
                foreach (IntVec3 occupied in rect) fixtureSpace.Add(occupied);
                if (def.thingClass == typeof(DungeonBiomeChest))
                    foreach (IntVec3 nearChest in rect.ExpandedBy(1)) supportExclusions.Add(nearChest);
            }

            supportExclusions.UnionWith(fixtureSpace);
            SupportVaults(map, coveredFloor, blocks, supportExclusions);
            MapGenerator.PlayerStartSpot = new IntVec3(DungeonLayoutPlan.Entry.X, 0, DungeonLayoutPlan.Entry.Z);
            // Vanilla flood-unfog stops at doors and cracked masonry. Opening or
            // breaching them later naturally reveals the next room.
            new GenStep_Fog().Generate(map, parms);
            map.GetComponent<DungeonLegacyFixtures>().MarkNewLayout();
        }

        // Standable furniture is not necessarily registered in the edifice grid.
        private static Thing FindObstruction(CellRect footprint, Map map)
        {
            foreach (IntVec3 c in footprint)
                foreach (Thing thing in c.GetThingList(map))
                    if (thing is Building or Plant) return thing;
            return null;
        }

        private static IntVec3 NearbySpace(IntVec3 origin, Rot4 rotation, ThingDef def, Map map,
            DungeonLayoutPlan plan, HashSet<IntVec3> fixtureSpace, HashSet<IntVec3> chestApproaches)
        {
            DungeonTile paving = plan.TileAt(origin.x, origin.z);
            foreach (IntVec3 candidate in GenRadial.RadialCellsAround(origin, 6.9f, false))
            {
                var rect = GenAdj.OccupiedRect(candidate, rotation, def.size);
                bool usable = true;
                foreach (IntVec3 c in rect)
                    if (!c.InBounds(map) || plan.TileAt(c.x, c.z) != paving || fixtureSpace.Contains(c)
                        || chestApproaches.Contains(c))
                    {
                        usable = false;
                        break;
                    }
                if (usable && FindObstruction(rect, map) == null && GenSight.LineOfSight(origin, candidate, map, true))
                    return candidate;
            }
            return IntVec3.Invalid;
        }

        internal static string FixtureName(DungeonProp kind) => kind switch
        {
            DungeonProp.Torch => "RC_DungeonLamp",
            DungeonProp.Shelf => "RC_DungeonArchiveShelf",
            DungeonProp.BewitchingTable => "RC_BewitchingTable",
            DungeonProp.AlchemyTable => "RC_AlchemyTable",
            DungeonProp.Chest => "RC_DungeonGoldChest",
            DungeonProp.Rack => "RC_DungeonWeaponRack",
            DungeonProp.Bed => "Bed",
            DungeonProp.Stool => "Stool",
            DungeonProp.Bars => "RC_DungeonBars",
            DungeonProp.Pot => "RC_DungeonPot",
            DungeonProp.Door => "RC_DungeonDoor",
            DungeonProp.Column => "Column",
            DungeonProp.Sarcophagus => "Sarcophagus",
            DungeonProp.Candle => "RC_DungeonArchiveCandle",
            DungeonProp.JungleChest => "RC_DungeonJungleChest",
            DungeonProp.CorruptionChest => "RC_DungeonCorruptionChest",
            DungeonProp.CrimsonChest => "RC_DungeonCrimsonChest",
            DungeonProp.HallowedChest => "RC_DungeonHallowedChest",
            DungeonProp.AstralChest => "RC_DungeonAstralChest",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        private static void SupportVaults(Map map, List<IntVec3> floor, ThingDef slateBlocks, HashSet<IntVec3> chestApproaches)
        {
            ThingDef column = DefDatabase<ThingDef>.GetNamed("Column");
            // Space columns on a regular grid in the broader halls. Vanilla
            // columns hold the mountain up without blocking movement or sight.
            foreach (IntVec3 cell in floor)
                if (cell.x % 8 == 3 && cell.z % 8 == 4 && cell.GetEdifice(map) == null && !chestApproaches.Contains(cell)
                    && !RoofCollapseUtility.WithinRangeOfRoofHolder(cell, map, false))
                    GenSpawn.Spawn(ThingMaker.MakeThing(column, slateBlocks), cell, map);

            foreach (IntVec3 cell in floor)
            {
                if (RoofCollapseUtility.WithinRangeOfRoofHolder(cell, map, false)) continue;
                foreach (IntVec3 support in GenRadial.RadialCellsAround(cell, 3.9f, true))
                {
                    if (!support.InBounds(map) || !support.Roofed(map) || support.GetEdifice(map) != null ||
                        chestApproaches.Contains(support) || !GenSight.LineOfSight(cell, support, map, true)) continue;
                    GenSpawn.Spawn(ThingMaker.MakeThing(column, slateBlocks), support, map);
                    break;
                }
            }
        }
    }
}
