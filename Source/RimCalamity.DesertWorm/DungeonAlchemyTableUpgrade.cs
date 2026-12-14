using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Add one lootable brewing table to older dungeons. Persist successful placement
    // so taking the table home never causes a fresh copy to appear on reload.
    public sealed class DungeonAlchemyTableUpgrade : MapComponent
    {
        private bool installed;
        private bool checkedThisLoad;

        public DungeonAlchemyTableUpgrade(Map map) : base(map) { }

        public override void MapComponentTick()
        {
            if (installed || checkedThisLoad || map.Parent is not DungeonSite ||
                Find.TickManager.TicksGame % 250 != 0) return;
            checkedThisLoad = true;
            EnsureInstalled();
        }

        public void MarkInstalled()
        {
            installed = true;
            checkedThisLoad = true;
        }

        public bool EnsureInstalled()
        {
            if (installed) return true;
            if (map.Parent is not DungeonSite) return false;
            ThingDef def = DefDatabase<ThingDef>.GetNamed("RC_AlchemyTable");
            if (map.listerThings.ThingsOfDef(def).Count > 0 ||
                map.listerThings.AllThings.OfType<MinifiedThing>().Any(t => t.InnerThing?.def == def))
            {
                MarkInstalled();
                return true;
            }

            ThingDef shelfDef = DefDatabase<ThingDef>.GetNamed("RC_DungeonArchiveShelf");
            foreach (Thing shelf in map.listerThings.ThingsOfDef(shelfDef))
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(shelf.Position, 6f, false))
            {
                // Match the table's north-facing interactionCellOffset. Do not
                // overwrite player buildings, storage or orders.
                IntVec3 interaction = cell + new IntVec3(0, 0, -1);
                if (!FreeDungeonCell(cell) || !FreeDungeonCell(interaction) ||
                    !GenSight.LineOfSight(shelf.Position, cell, map, true)) continue;
                GenSpawn.Spawn(ThingMaker.MakeThing(def), cell, map, Rot4.North);
                MarkInstalled();
                return true;
            }
            // A fully occupied archive is left alone; retry only after a reload.
            return false;
        }

        private bool FreeDungeonCell(IntVec3 cell)
        {
            if (!cell.InBounds(map) || !cell.Standable(map) || !cell.Roofed(map) ||
                map.areaManager.Home[cell] || cell.GetZone(map) != null ||
                map.designationManager.HasMapDesignationAt(cell) || cell.GetThingList(map).Count != 0)
                return false;
            string floor = cell.GetTerrain(map).defName;
            return floor is "RC_DungeonBlueBrickFloor" or "RC_DungeonFlagstone" or
                "RC_DungeonArchiveNavyFloor" or "RC_DungeonArchiveVioletInlay";
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref installed, "rcDungeonAlchemyTableInstalled");
        }
    }
}
