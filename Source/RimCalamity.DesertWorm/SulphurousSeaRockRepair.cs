using System;
using System.Linq;
using Verse;

namespace RimCalamity
{
    // Repair the old surface-rock-pool leak without regenerating any part of a saved map.
    public sealed class SulphurousSeaRockRepair : MapComponent
    {
        public const int CurrentRepairVersion = 1;
        private int repairVersion;
        public int RepairVersion => repairVersion;

        public SulphurousSeaRockRepair(Map map) : base(map) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref repairVersion, "sulphurousRockRepairVersion", 0);
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            try { RepairOnce(); }
            catch (Exception exception)
            {
                // Keep version zero so a later load can retry; completed replacements are idempotent.
                Log.Error("[RimCalamity] Sulphurous rock repair failed on map " + map.uniqueID + ": " + exception);
            }
        }

        internal int RepairOnce()
        {
            if (repairVersion >= CurrentRepairVersion || map.IsPocketMap || map.Biome?.defName != "RC_SulphurousSea")
                return 0;

            ThingDef wrongRock = DefDatabase<ThingDef>.GetNamed("RC_UnderworldRock");
            ThingDef correctRock = DefDatabase<ThingDef>.GetNamed("RC_SulphurousSandstone");
            if (correctRock.building == null || correctRock.building.isResourceRock ||
                wrongRock.Size != correctRock.Size || correctRock.Size != IntVec2.One || !correctRock.holdsRoof)
                throw new InvalidOperationException("Sulphurous repair requires a one-cell, non-ore, roof-supporting replacement.");

            int replaced = 0;
            foreach (Thing thing in map.listerThings.ThingsOfDef(wrongRock).ToArray())
            {
                // Only the exact misplaced ambient rock is eligible. Claimed rocks, ore, smoothed walls,
                // other biomes and the native sulphurous sandstone are deliberately outside this migration.
                if (!(thing is Building rock) || !rock.Spawned || rock.Map != map ||
                    rock.Faction != null || rock.def.building.isResourceRock)
                    continue;
                ReplaceRock(rock, correctRock);
                replaced++;
            }

            repairVersion = CurrentRepairVersion;
            if (replaced > 0)
                Log.Message("[RimCalamity] Repaired " + replaced + " misplaced underworld rocks on sulphurous map " + map.uniqueID + ".");
            return replaced;
        }

        private void ReplaceRock(Building oldRock, ThingDef replacementDef)
        {
            IntVec3 cell = oldRock.Position;
            Rot4 rotation = oldRock.Rotation;
            bool canChangeTerrain = oldRock.canChangeTerrainOnDestroyed;
            // Mine and MineVein are cell designations; Building.DeSpawn removes them even for WillReplace.
            // Keep any other cell orders and rebind orders targeting this rock without touching attachments.
            Designation[] designations = map.designationManager.AllDesignationsAt(cell)
                .Where(d => !d.target.HasThing || d.target.Thing == oldRock).ToArray();
            Building replacement = (Building)ThingMaker.MakeThing(replacementDef);
            replacement.HitPoints = Math.Max(1, Math.Min(replacement.MaxHitPoints,
                (int)Math.Round((double)oldRock.HitPoints / Math.Max(1, oldRock.MaxHitPoints) * replacement.MaxHitPoints)));
            replacement.Position = cell;
            replacement.Rotation = rotation;

            oldRock.canChangeTerrainOnDestroyed = false;
            try
            {
                // WillReplace preserves roof support, fog and wall attachments. SpawnSetup registers the
                // replacement normally without GenSpawn's destructive wipe of coexisting conduits/objects.
                oldRock.DeSpawn(DestroyMode.WillReplace);
                replacement.SpawnSetup(map, respawningAfterLoad: false);
                if (!replacement.Spawned)
                    throw new InvalidOperationException("Could not spawn sulphurous replacement at " + cell);
            }
            catch
            {
                // Retain the original object until the replacement has successfully registered.
                if (replacement.Spawned)
                {
                    replacement.canChangeTerrainOnDestroyed = false;
                    replacement.DeSpawn(DestroyMode.WillReplace);
                }
                if (!oldRock.Spawned)
                {
                    oldRock.Position = cell;
                    oldRock.Rotation = rotation;
                    oldRock.SpawnSetup(map, respawningAfterLoad: false);
                }
                RestoreDesignations(designations, oldRock, oldRock);
                throw;
            }
            finally
            {
                oldRock.canChangeTerrainOnDestroyed = canChangeTerrain;
            }

            // Destroying the already despawned original cannot remove roofs or modify the terrain.
            oldRock.Destroy(DestroyMode.WillReplace);
            RestoreDesignations(designations, oldRock, replacement);
        }

        private void RestoreDesignations(Designation[] designations, Thing oldRock, Thing replacement)
        {
            foreach (Designation designation in designations)
            {
                LocalTargetInfo target = designation.target.HasThing && designation.target.Thing == oldRock
                    ? new LocalTargetInfo(replacement) : designation.target;
                Designation existing = target.HasThing
                    ? map.designationManager.DesignationOn(target.Thing, designation.def)
                    : map.designationManager.DesignationAt(target.Cell, designation.def);
                if (existing == null)
                    map.designationManager.AddDesignation(new Designation(target, designation.def, designation.colorDef));
            }
        }
    }
}
