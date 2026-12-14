using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class GiantBeeHiveTreasure : CustomMapComponent
    {
        private const string ChestDefName = "RC_HiveHoneyChest";
        private int placedRooms;
        private bool oldPlacementComplete;
        private bool stingersAdded;

        public GiantBeeHiveTreasure(Map map) : base(map) { }

        internal static void PlaceDuringGeneration(Map map, GiantBeeHiveLayout layout)
        {
            var rooms = GiantBeeHiveLayout.SideChamberCenters(map.Size.x, map.Size.z, layout.EntryX).ToArray();
            ThingDef chestDef = DefDatabase<ThingDef>.GetNamed(ChestDefName);
            int completed = 0;
            for (int i = 0; i < rooms.Length; i++)
            {
                var (x, z) = rooms[i];
                if (layout.Cells[x, z] != GiantBeeHiveLayout.Tile.WaxFloor) continue;
                SpawnChest(map, chestDef, new IntVec3(x, 0, z));
                completed |= 1 << i;
            }

            if (map.GetComponent<GiantBeeHiveTreasure>() is GiantBeeHiveTreasure placement)
            {
                placement.placedRooms |= completed;
                placement.stingersAdded = true;
            }
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();

            ThingDef exitDef = DefDatabase<ThingDef>.GetNamed("RC_LivingBeeHiveExit");
            Thing exit = map.listerThings.ThingsOfDef(exitDef).FirstOrDefault(thing => thing.Spawned);
            if (exit == null) return;
            AddStingersToSealedChests();

            var rooms = GiantBeeHiveLayout.SideChamberCenters(map.Size.x, map.Size.z, exit.Position.x).ToArray();
            int allRooms = (1 << rooms.Length) - 1;
            if ((placedRooms & allRooms) == allRooms) return;
            TerrainDef wax = DefDatabase<TerrainDef>.GetNamed("RC_HiveWaxFloor");
            ThingDef chestDef = DefDatabase<ThingDef>.GetNamed(ChestDefName);
            var existingChests = map.listerThings.ThingsOfDef(chestDef);

            // The first implementation marked even an empty map complete.
            if (oldPlacementComplete && placedRooms == 0 && existingChests.Count > 0)
            {
                placedRooms = allRooms;
                return;
            }

            for (int i = 0; i < rooms.Length; i++)
            {
                int room = 1 << i;
                if ((placedRooms & room) != 0) continue;
                var center = new IntVec3(rooms[i].x, 0, rooms[i].z);
                if (existingChests.Any(chest => chest.Position.DistanceToSquared(center) <= 25))
                {
                    placedRooms |= room;
                    continue;
                }

                IntVec3 cell = GenRadial.RadialCellsAround(center, 5f, true).FirstOrDefault(candidate =>
                    candidate.InBounds(map) && map.terrainGrid.TopTerrainAt(candidate) == wax &&
                    candidate.GetZone(map) == null && candidate.GetThingList(map).Count == 0, IntVec3.Invalid);
                if (!cell.IsValid) continue;
                SpawnChest(map, chestDef, cell);
                placedRooms |= room;
            }
        }

        private static void SpawnChest(Map map, ThingDef chestDef, IntVec3 cell)
        {
            ThingDef bottledHoney = DefDatabase<ThingDef>.GetNamed("RC_BottledHoney");
            var chest = (JungleIvyChest)GenSpawn.Spawn(chestDef, cell, map, Rot4.North);
            chest.Fill(new[]
            {
                new ThingDefCountClass(bottledHoney, Rand.RangeInclusive(3, 6)),
                new ThingDefCountClass(ThingDefOf.Gold, Rand.RangeInclusive(2, 4)),
                new ThingDefCountClass(ThingDefOf.Silver, Rand.RangeInclusive(12, 25)),
                new ThingDefCountClass(DefDatabase<ThingDef>.GetNamed("RC_Stinger"), Rand.RangeInclusive(3, 6))
            });
        }

        private void AddStingersToSealedChests()
        {
            if (stingersAdded) return;
            ThingDef honey = DefDatabase<ThingDef>.GetNamed("RC_BottledHoney");
            ThingDef stinger = DefDatabase<ThingDef>.GetNamed("RC_Stinger");
            foreach (JungleIvyChest chest in map.listerThings.ThingsOfDef(
                DefDatabase<ThingDef>.GetNamed(ChestDefName)).OfType<JungleIvyChest>())
            {
                ThingOwner contents = chest.GetDirectlyHeldThings();
                // Only the exact old reward bundle qualifies. Empty or altered chests stay spent.
                if (contents.Count == 3 &&
                    contents.Any(item => item.def == honey && item.stackCount >= 3 && item.stackCount <= 6) &&
                    contents.Any(item => item.def == ThingDefOf.Gold && item.stackCount >= 2 && item.stackCount <= 4) &&
                    contents.Any(item => item.def == ThingDefOf.Silver && item.stackCount >= 12 && item.stackCount <= 25))
                    chest.Fill(new[] { new ThingDefCountClass(stinger, Rand.RangeInclusive(3, 6)) });
            }
            stingersAdded = true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref placedRooms, "rcHiveHoneyChestRooms");
            Scribe_Values.Look(ref oldPlacementComplete, "rcHiveHoneyChestsPlaced");
            Scribe_Values.Look(ref stingersAdded, "rcHiveHoneyChestStingersAdded");
        }
    }
}
