using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class JungleOrdinaryContents : CustomMapComponent
    {
        private const string Boomstick = "RC_Boomstick";
        private const string FeralClaws = "RC_FeralClaws";
        private const string Anklet = "RC_AnkletOfTheWind";
        private bool initialized;
        private int contentsVersion;

        public JungleOrdinaryContents(Map map) : base(map) { }

        internal static void PlaceDuringGeneration(Map map, List<IntVec3> chestCells, IntVec3 entry)
        {
            var rewards = new List<string> { Boomstick, FeralClaws, Anklet };
            rewards.Shuffle();
            for (int i = 0; i < chestCells.Count; i++)
                PlaceChest(map, chestCells[i], i < rewards.Count ? rewards[i] : rewards.RandomElement());
            PlaceAdditionalFauna(map, entry, Rand.RangeInclusive(9, 12));
            JungleMaterialPlants.Place(map, entry);
            var contents = map.GetComponent<JungleOrdinaryContents>();
            contents.initialized = true;
            contents.contentsVersion = 2;
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (contentsVersion >= 2) return;

            ThingDef exitDef = DefDatabase<ThingDef>.GetNamed("RC_JungleUndergroundExit");
            Thing exit = map.listerThings.ThingsOfDef(exitDef).FirstOrDefault(thing =>
                thing is JungleUndergroundExit { entrance: JungleUndergroundEntrance { Kind: JungleUndergroundKind.Ordinary } });
            if (exit == null) return;

            if (!initialized) UpgradeOriginalTreasures();

            PlaceExtraChests(map, exit.Position, Rand.RangeInclusive(1, 3));
            PlaceAdditionalFauna(map, exit.Position, Rand.RangeInclusive(6, 9));
            JungleMaterialPlants.Place(map, exit.Position);
            initialized = true;
            contentsVersion = 2;
        }

        private void UpgradeOriginalTreasures()
        {
            FindChest(JungleUndergroundOrdinary.ShrineChest)?.UpgradeRewards(DefDatabase<ThingDef>.GetNamed(Anklet),
                ThingDefOf.Silver, 45, DefDatabase<ThingDef>.GetNamed("Jade"), 8);
            FindChest(JungleUndergroundOrdinary.RootsChest)?.UpgradeRewards(DefDatabase<ThingDef>.GetNamed(FeralClaws),
                DefDatabase<ThingDef>.GetNamed("MedicineHerbal"), 6, ThingDefOf.WoodLog, 24);
            IntVec3 cabin = JungleUndergroundOrdinary.CabinChest;
            if (cabin.GetTerrain(map).defName == "WoodPlankFloor" &&
                cabin.GetZone(map) == null && cabin.GetThingList(map).Count == 0)
                PlaceChest(map, cabin, Boomstick);
        }

        private JungleIvyChest FindChest(IntVec3 cell) => cell.GetThingList(map).OfType<JungleIvyChest>().FirstOrDefault();

        private static void PlaceChest(Map map, IntVec3 cell, string reward) =>
            JungleUndergroundVernal.PlaceIvyChest(map, cell,
                new ThingDefCountClass(DefDatabase<ThingDef>.GetNamed(reward), 1));

        private static void PlaceExtraChests(Map map, IntVec3 entry, int count)
        {
            var existing = map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("RC_JungleIvyChest"));
            var candidates = NaturalCells(map, entry);
            candidates.Shuffle();
            string[] rewards = { Boomstick, FeralClaws, Anklet };
            foreach (IntVec3 cell in candidates)
            {
                if (count == 0) break;
                if (existing.Any(chest => chest.Position.DistanceToSquared(cell) < 100)) continue;
                PlaceChest(map, cell, rewards.RandomElement());
                count--;
            }
        }

        private static void PlaceAdditionalFauna(Map map, IntVec3 entry, int count)
        {
            var candidates = NaturalCells(map, entry);
            candidates.Shuffle();
            string[] kinds = { "RC_JungleBatKind", "RC_JungleHornetKind", "RC_SpikedJungleSlimeKind" };
            int placed = 0;
            foreach (IntVec3 cell in candidates)
            {
                if (placed >= count) break;
                if (map.mapPawns.AllPawnsSpawned.Any(pawn =>
                    pawn.Position.DistanceToSquared(cell) < (pawn.Faction == Faction.OfPlayer ? 225 : 49))) continue;
                string kind = placed < 2 ? "RC_JungleManEaterKind" : kinds[(placed - 2) % kinds.Length];
                if (JungleUndergroundFauna.SpawnNear(map, cell, kind)) placed++;
            }
        }

        private static List<IntVec3> NaturalCells(Map map, IntVec3 entry) => map.AllCells.Where(cell =>
        {
            if (cell.DistanceToSquared(entry) < 400 || !cell.Standable(map) ||
                cell.GetZone(map) != null || map.areaManager.Home[cell] || cell.GetThingList(map).Count != 0) return false;
            string terrain = cell.GetTerrain(map).defName;
            return terrain is "Mud" or "RC_JungleCaveMoss" or "RC_JungleCaveEarth" or "RC_HiveRootFloor";
        }).ToList();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref initialized, "rcOrdinaryJungleContentsPlaced");
            Scribe_Values.Look(ref contentsVersion, "rcOrdinaryJungleContentsVersion");
        }
    }
}
