using RimWorld;
using Verse;

namespace RimCalamity
{
    // Rolled at generation, physically stored in the native container and saved
    // with it. Reopening, reinstalling or reloading cannot roll a second item.
    public sealed class SkywareChest : Building_Crate
    {
        private bool contentsInitialized;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (contentsInitialized || respawningAfterLoad) return;

            string reward = Rand.Range(0, 3) switch
            {
                0 => "RC_Starfury",
                1 => "RC_ShinyRedBalloon",
                _ => "RC_FledglingWings"
            };
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(reward));
            item.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Outsider);
            innerContainer.TryAdd(item);
            contentsInitialized = true;
            BroadcastCompSignal("CrateContentsChanged");
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref contentsInitialized, "skywareContentsInitialized");
        }

        internal static void Place(Map map, IntVec3 cell)
        {
            GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("RC_SkywareChest"), cell, map, Rot4.North);
        }

        internal static void AddToLegacyHouse(Map map)
        {
            ThingDef chest = DefDatabase<ThingDef>.GetNamed("RC_SkywareChest");
            if (map.listerThings.ThingsOfDef(chest).Count > 0) return;

            // Only the original small house near the island centre is eligible.
            // Do not replace player furniture or put rewards onto the open island
            // if the player has already dismantled the house.
            IntVec3 expectedCenter = map.Center + new IntVec3(0, 0, 4);
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(expectedCenter, 5f, true))
            {
                if (!cell.InBounds(map) || !cell.Standable(map) || !cell.Roofed(map) ||
                    map.terrainGrid.TopTerrainAt(cell)?.defName != "WoodPlankFloor") continue;
                bool clear = true;
                foreach (Thing thing in cell.GetThingList(map))
                    if (thing.def.category != ThingCategory.Filth) { clear = false; break; }
                if (!clear) continue;

                Place(map, cell);
                return;
            }
        }
    }
}
