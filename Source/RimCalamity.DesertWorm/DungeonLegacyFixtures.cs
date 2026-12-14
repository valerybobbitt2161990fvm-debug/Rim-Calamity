using System;
using System.Linq;
using System.Xml;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class DungeonLegacyFixtures : MapComponent
    {
        // Each bit describes a chest that has already been supplied, even if the
        // player subsequently opens, destroys or moves it. Keep this order fixed.
        private static readonly (string defName, int x, int z)[] locations =
        {
            ("RC_DungeonJungleChest", 37, 94), ("RC_DungeonIceChest", 37, 131),
            ("RC_DungeonCrimsonChest", 151, 94), ("RC_DungeonHallowedChest", 152, 131),
            ("RC_DungeonCorruptionChest", 79, 156), ("RC_DungeonDesertChest", 120, 157),
            ("RC_DungeonAstralChest", 99, 181)
        };
        private int supplied;
        private bool checkedMerlons;
        private bool archiveFurnished;
        private static int AllSupplied => (1 << locations.Length) - 1;

        public DungeonLegacyFixtures(Map map) : base(map) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref supplied, "rcDungeonBiomeChestMask");
            Scribe_Values.Look(ref checkedMerlons, "rcDungeonCheckedMerlons");
            Scribe_Values.Look(ref archiveFurnished, "rcDungeonArchiveFurnished");
        }

        internal void MarkNewLayout()
        {
            supplied = AllSupplied;
            checkedMerlons = true;
            archiveFurnished = true;
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (map.Parent is not DungeonSite) return;
            RestoreFixtures();
            map.GetComponent<DungeonLoot>().SupplyKeys();
        }

        private void RestoreFixtures()
        {
            // Keep the retired defs loadable for old saves and preserve original
            // bit positions. Existing map geometry is not rebuilt under the player.
            foreach (int i in new[] { 1, 5 })
            {
                supplied |= 1 << i;
                var retired = DefDatabase<ThingDef>.GetNamed(locations[i].defName);
                foreach (DungeonBiomeChest chest in map.listerThings.ThingsOfDef(retired).OfType<DungeonBiomeChest>().ToArray())
                {
                    var contents = chest.GetDirectlyHeldThings();
                    contents.TryDropAll(chest.Position, map, ThingPlaceMode.Near);
                    if (contents.Count == 0) chest.Destroy(DestroyMode.Vanish);
                }
            }
            if (!archiveFurnished && (map.Size.x is 150 or 200) && map.Size.x == map.Size.z)
            {
                RestoreArchive();
                archiveFurnished = true;
            }
            if (!checkedMerlons)
            {
                RemoveRedundantMerlons();
                checkedMerlons = true;
            }
            if (supplied == AllSupplied) return;

            TerrainDef brick = DefDatabase<TerrainDef>.GetNamed("RC_DungeonBlueBrickFloor");
            TerrainDef inlay = DefDatabase<TerrainDef>.GetNamed("RC_DungeonFlagstone");
            TerrainDef navy = DefDatabase<TerrainDef>.GetNamed("RC_DungeonArchiveNavyFloor");
            TerrainDef violet = DefDatabase<TerrainDef>.GetNamed("RC_DungeonArchiveVioletInlay");
            IntVec3 entry = new(map.Size.x / 2, 0, map.Size.z == 150 ? 7 : 10);
            for (int i = 0; i < locations.Length; i++)
            {
                int bit = 1 << i;
                if ((supplied & bit) != 0) continue;
                var (name, x, z) = locations[i];
                ThingDef def = DefDatabase<ThingDef>.GetNamed(name);
                if (map.listerThings.ThingsOfDef(def).Count == 0)
                {
                    IntVec3 center = new(x * map.Size.x / 200, 0, z * map.Size.z / 200);
                    IntVec3 cell = GenRadial.RadialCellsAround(center, 24, true).FirstOrDefault(candidate =>
                        candidate.InBounds(map) && candidate.GetRoof(map) == RoofDefOf.RoofRockThick &&
                        (candidate.GetTerrain(map) == brick || candidate.GetTerrain(map) == inlay ||
                         candidate.GetTerrain(map) == navy || candidate.GetTerrain(map) == violet) &&
                        !map.areaManager.Home[candidate] && candidate.GetZone(map) == null &&
                        !map.designationManager.HasMapDesignationAt(candidate) &&
                        candidate.GetThingList(map).Count == 0 && candidate.Standable(map) &&
                        map.reachability.CanReach(entry, candidate, PathEndMode.OnCell, TraverseMode.PassDoors),
                        IntVec3.Invalid);
                    if (!cell.IsValid) continue;
                    GenSpawn.Spawn(def, cell, map);
                }
                supplied |= bit;
            }
        }

        private void RestoreArchive()
        {
            // Both historical room sizes share the same proportions. Only treat
            // intact dungeon masonry which has no player claim, items or orders.
            bool small = map.Size.x == 150;
            int west = small ? 51 : 68, south = small ? 107 : 144;
            int width = small ? 48 : 64, depth = small ? 36 : 48;
            var brick = DefDatabase<TerrainDef>.GetNamed("RC_DungeonBlueBrickFloor");
            var oldInlay = DefDatabase<TerrainDef>.GetNamed("RC_DungeonFlagstone");
            var navy = DefDatabase<TerrainDef>.GetNamed("RC_DungeonArchiveNavyFloor");
            var violet = DefDatabase<TerrainDef>.GetNamed("RC_DungeonArchiveVioletInlay");
            bool Free(IntVec3 cell) =>
                cell.InBounds(map) && cell.GetRoof(map) == RoofDefOf.RoofRockThick && cell.Standable(map)
                && !map.areaManager.Home[cell] && cell.GetZone(map) == null && !map.designationManager.HasMapDesignationAt(cell)
                && cell.GetThingList(map).Count == 0;

            for (int dx = 0; dx < width; dx++)
            for (int dz = 0; dz < depth; dz++)
            {
                IntVec3 cell = new(west + dx, 0, south + dz);
                TerrainDef present = cell.GetTerrain(map);
                if ((present != brick && present != oldInlay) || !Free(cell)) continue;
                TerrainDef paving = DungeonLayoutPlan.ArchivePaving(68 + dx * 64 / width, 144 + dz * 48 / depth) switch
                {
                    DungeonTile.ArchiveNavy => navy,
                    DungeonTile.ArchiveViolet => violet,
                    _ => brick
                };
                if (paving != present) map.terrainGrid.SetTerrain(cell, paving);
            }

            foreach (DungeonFixture f in DungeonLayoutPlan.ArchiveFurnishings())
            {
                IntVec3 cell = new(west + (f.X - 68) * width / 64, 0, south + (f.Z - 144) * depth / 48);
                ThingDef def = DefDatabase<ThingDef>.GetNamed(GenStep_DungeonLayout.FixtureName(f.Kind));
                Rot4 rotation = new(f.Rotation);
                bool fits = GenAdj.OccupiedRect(cell, rotation, def.size).All(c =>
                {
                    if (!Free(c)) return false;
                    TerrainDef ground = c.GetTerrain(map);
                    return ground == brick || ground == oldInlay || ground == navy || ground == violet;
                });
                if (!fits) continue;
                var stuff = def.MadeFromStuff ? DefDatabase<ThingDef>.GetNamed("BlocksSlate") : null;
                GenSpawn.Spawn(ThingMaker.MakeThing(def, stuff), cell, map, rotation);
            }
        }

        private void RemoveRedundantMerlons()
        {
            var def = DefDatabase<ThingDef>.GetNamed("RC_DungeonCrenel");
            foreach (Thing merlon in map.listerThings.ThingsOfDef(def).ToArray())
            {
                IntVec3 p = merlon.Position;
                bool original = map.Size.x == 150
                    ? p.z == 45 && p.x is >= 53 and <= 95 && (p.x - 53) % 3 == 0 && (p.x < 71 || p.x > 79)
                    : p.z == 60 && ((p.x is >= 70 and <= 82 && (p.x - 70) % 3 == 0) ||
                                     (p.x is >= 116 and <= 128 && (p.x - 116) % 3 == 0));
                if (!original || merlon.Faction != null || map.areaManager.Home[p] || p.GetZone(map) != null ||
                    map.designationManager.DesignationOn(merlon) != null) continue;
                // Check sequentially so two redundant-looking supports cannot both be
                // removed when one of them is still needed by the roof.
                if (GenRadial.RadialCellsAround(p, 6.9f, true).All(c =>
                    !c.InBounds(map) || !c.Roofed(map) || HasAnotherSupport(c, merlon)))
                    merlon.Destroy(DestroyMode.Vanish);
            }
        }

        private bool HasAnotherSupport(IntVec3 roof, Thing ignored)
        {
            // Same connected-roof search and support range as vanilla, excluding
            // the single merlon under review without despawning it as a test.
            bool supported = false;
            map.floodFiller.FloodFill(roof, c => c.InHorDistOf(roof, 6.9f) && c.Roofed(map), c =>
            {
                foreach (IntVec3 delta in GenAdj.CardinalDirectionsAndInside)
                {
                    IntVec3 near = c + delta;
                    if (!near.InBounds(map) || !near.InHorDistOf(roof, 6.9f)) continue;
                    Building holder = near.GetEdifice(map);
                    if (holder == null || holder == ignored || !holder.def.holdsRoof) continue;
                    supported = true;
                    return true;
                }
                return false;
            });
            return supported;
        }
    }

    // Old saves wrote the generic Building class for the decorative gold chest.
    // Resolve its new class before Scribe creates it so cross-references, IDs,
    // health, faction, designations and its exact map position all survive.
    [StaticConstructorOnStartup]
    internal static class DungeonGoldChestSaveUpgrade
    {
        static DungeonGoldChestSaveUpgrade()
        {
            new Harmony("cross.rimcalamity.dungeonGoldChestSave").Patch(
                AccessTools.Method(typeof(BackCompatibility), nameof(BackCompatibility.GetBackCompatibleType),
                    new[] { typeof(Type), typeof(string), typeof(XmlNode) }),
                postfix: new HarmonyMethod(typeof(DungeonGoldChestSaveUpgrade), nameof(ResolveOldChest)));
        }

        private static void ResolveOldChest(XmlNode __2, ref Type __result)
        {
            if (__result == typeof(Building) && __2?["def"]?.InnerText == "RC_DungeonGoldChest")
                __result = typeof(DungeonBiomeChest);
        }
    }
}
