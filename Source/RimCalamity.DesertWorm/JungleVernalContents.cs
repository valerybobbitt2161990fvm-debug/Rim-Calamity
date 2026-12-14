using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class JungleVernalContents : CustomMapComponent
    {
        private int contentsVersion;
        private static readonly string[] PrimaryRewards = { "RC_Boomstick", "RC_FeralClaws", "RC_AnkletOfTheWind" };

        public JungleVernalContents(Map map) : base(map) { }

        internal static ThingDefCountClass[] Rewards(int index) => new[]
        {
            new ThingDefCountClass(DefDatabase<ThingDef>.GetNamed(
                index < PrimaryRewards.Length ? PrimaryRewards[index] : PrimaryRewards.RandomElement()), 1),
            new ThingDefCountClass(DefDatabase<ThingDef>.GetNamed("RC_BottledHoney"), Rand.RangeInclusive(2, 4)),
            new ThingDefCountClass(ThingDefOf.Silver, Rand.RangeInclusive(25, 45))
        };

        internal static void PlaceDuringGeneration(Map map, IntVec3 entry)
        {
            PlaceFauna(map, entry);
            map.GetComponent<JungleVernalContents>().contentsVersion = 1;
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (contentsVersion >= 1 || map.listerThings.ThingsOfDef(
                    DefDatabase<ThingDef>.GetNamed("RC_VernalHollowMahogany")).Count == 0) return;

            // Old saves retain their serialized Building class despite a new thingClass.
            ThingDef bulbDef = DefDatabase<ThingDef>.GetNamed("RC_VernalGiantBulb");
            foreach (Thing oldBulb in map.listerThings.ThingsOfDef(bulbDef).ToArray())
            {
                if (oldBulb is VernalGiantBulb) continue;
                IntVec3 cell = oldBulb.Position;
                Rot4 rotation = oldBulb.Rotation;
                Faction faction = oldBulb.Faction;
                oldBulb.Destroy(DestroyMode.Vanish);
                Thing replacement = GenSpawn.Spawn(bulbDef, cell, map, rotation);
                if (faction != null) replacement.SetFaction(faction);
            }

            int index = 0;
            foreach (JungleIvyChest chest in map.listerThings.ThingsOfDef(
                         DefDatabase<ThingDef>.GetNamed("RC_JungleIvyChest")).OfType<JungleIvyChest>()
                         .OrderBy(chest => chest.Position.z).ThenBy(chest => chest.Position.x).ToArray())
                chest.UpgradeVernalRewards(Rewards(index++));

            Thing exit = map.listerThings.ThingsOfDef(
                DefDatabase<ThingDef>.GetNamed("RC_JungleUndergroundExit")).FirstOrDefault();
            PlaceFauna(map, exit?.Position ?? new IntVec3(map.Center.x, 0, 9));
            contentsVersion = 1;
        }

        private static void PlaceFauna(Map map, IntVec3 entry)
        {
            // Five isolated encounters leave the central arena mostly open.
            string[] kinds = { "RC_JungleBatKind", "RC_JungleHornetKind", "RC_SpikedJungleSlimeKind",
                "RC_JungleBatKind", "RC_JungleHornetKind" };
            var candidates = map.AllCells.Where(cell => cell.DistanceToSquared(entry) >= 576 &&
                cell.Standable(map) && cell.GetEdifice(map) == null && cell.GetZone(map) == null &&
                !map.areaManager.Home[cell] && cell.GetTerrain(map).defName is "RC_VernalSoil" or "RC_JungleCaveEarth" &&
                cell.GetThingList(map).All(thing => thing is Plant { sown: false })).ToList();
            candidates.Shuffle();
            IntVec3 center = new IntVec3(map.Center.x, 0, map.Size.z / 2 + 4);
            int placed = 0;
            foreach (IntVec3 cell in candidates)
            {
                if (placed == kinds.Length) break;
                if (cell.DistanceToSquared(center) < 196 || map.mapPawns.AllPawnsSpawned.Any(pawn =>
                    pawn.Position.DistanceToSquared(cell) < (pawn.Faction == Faction.OfPlayer ? 361 : 225))) continue;
                if (JungleUndergroundFauna.SpawnNear(map, cell, kinds[placed])) placed++;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref contentsVersion, "rcVernalContentsVersion");
        }
    }

    public sealed class VernalGiantBulb : Building
    {
        private static GraphicData matureGraphic;
        private bool? displayedMaturity;

        public override Graphic Graphic
        {
            get
            {
                if (!JungleProgression.Hardmode) return base.Graphic;
                if (matureGraphic == null)
                {
                    matureGraphic = new GraphicData();
                    matureGraphic.CopyFrom(def.graphicData);
                    matureGraphic.texPath = "RimCalamity/Jungle/Underground/GiantVernalBulb";
                }
                return matureGraphic.GraphicColoredFor(this);
            }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            RefreshMaturity();
        }

        public override void TickRare()
        {
            base.TickRare();
            RefreshMaturity();
        }

        private void RefreshMaturity()
        {
            if (!Spawned || displayedMaturity == JungleProgression.Hardmode) return;
            displayedMaturity = JungleProgression.Hardmode;
            CompGlower glower = GetComp<CompGlower>();
            if (glower != null)
                glower.GlowColor = displayedMaturity.Value ? new ColorInt(184, 56, 104, 0) : new ColorInt(85, 166, 65, 0);
            DirtyMapMesh(Map);
        }

        public override string GetInspectString()
        {
            string status = (JungleProgression.Hardmode ? "RC_VernalBulb_Mature" : "RC_VernalBulb_Dormant").Translate();
            string original = base.GetInspectString();
            return original.NullOrEmpty() ? status : original + "\n" + status;
        }
    }
}
