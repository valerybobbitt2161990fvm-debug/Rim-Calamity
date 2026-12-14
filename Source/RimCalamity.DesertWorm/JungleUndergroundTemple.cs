using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    internal static class JungleUndergroundTemple
    {
        internal static void Generate(Map map, IntVec3 entry)
        {
            TempleLayoutPlan plan = TempleLayoutPlan.Create(Rand.Int);
            var terrain = new Dictionary<TempleFloorKind, TerrainDef>
            {
                [TempleFloorKind.Approach] = TerrainDefOf.Gravel,
                [TempleFloorKind.Brick] = DefDatabase<TerrainDef>.GetNamed("RC_TempleFloor"),
                [TempleFloorKind.Border] = DefDatabase<TerrainDef>.GetNamed("RC_TempleBorderFloor"),
                [TempleFloorKind.Mosaic] = DefDatabase<TerrainDef>.GetNamed("RC_TempleMosaic"),
                [TempleFloorKind.Pressure] = DefDatabase<TerrainDef>.GetNamed("RC_TemplePressureTile")
            };
            ThingDef wall = DefDatabase<ThingDef>.GetNamed("RC_TempleWall");
            ThingDef sandstone = DefDatabase<ThingDef>.GetNamed("BlocksSandstone");
            IntVec3 At(TempleCell cell) => entry + new IntVec3(cell.X, 0, cell.Z);

            // Validate before mutating the map: no silent clipping of corridors or
            // the final hall if someone later changes this pocket map's dimensions.
            foreach (TempleCell cell in plan.Floors.Keys)
                if (!At(cell).InBounds(map)) throw new InvalidOperationException("Temple floor plan exceeds map bounds.");
            foreach (TempleCell cell in plan.Walls)
                if (!At(cell).InBounds(map)) throw new InvalidOperationException("Temple masonry exceeds map bounds.");

            foreach (KeyValuePair<TempleCell, TempleFloorKind> floor in plan.Floors)
            {
                IntVec3 cell = At(floor.Key);
                ClearRock(map, cell);
                map.terrainGrid.SetTerrain(cell, terrain[floor.Value]);
            }
            foreach (TempleCell planned in plan.Walls)
            {
                IntVec3 cell = At(planned);
                ClearRock(map, cell);
                map.terrainGrid.SetTerrain(cell, terrain[TempleFloorKind.Border]);
                GenSpawn.Spawn(ThingMaker.MakeThing(wall, sandstone), cell, map);
            }

            foreach (TempleDecoration decoration in plan.Decorations)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamed(decoration.DefName);
                IntVec3 center = entry + new IntVec3(decoration.X, 0, decoration.Z);
                Rot4 rotation = decoration.FaceSouth ? Rot4.South : Rot4.North;
                foreach (IntVec3 cell in GenAdj.OccupiedRect(center, rotation, def.size))
                {
                    var local = new TempleCell(cell.x - entry.x, cell.z - entry.z);
                    if (!plan.Floors.ContainsKey(local))
                        throw new InvalidOperationException("Temple decoration falls outside its room: " + def.defName);
                }
                ThingDef stuff = def.defName == "TrapSpike" ? ThingDefOf.WoodLog :
                    def.MadeFromStuff ? sandstone : null;
                GenSpawn.Spawn(ThingMaker.MakeThing(def, stuff), center, map, rotation);
            }
            map.GetComponent<TempleLockContents>().MarkGenerated();
        }

        private static void ClearRock(Map map, IntVec3 cell)
        {
            Building rock = cell.GetEdifice(map);
            if (rock?.def.building?.isNaturalRock == true) rock.Destroy(DestroyMode.Vanish);
        }
    }

    public sealed class TempleChest : Building_Crate
    {
        private bool stockPlaced;

        public override bool CanOpen => JungleProgression.PlanteraDefeated && base.CanOpen;

        public override void Open()
        {
            if (JungleProgression.PlanteraDefeated) base.Open();
        }

        public override void EjectContents()
        {
            if (JungleProgression.PlanteraDefeated) base.EjectContents();
        }

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            if (!JungleProgression.PlanteraDefeated)
            {
                yield return new FloatMenuOption("RC_Temple_ChestSealed".Translate(), null);
                yield break;
            }
            foreach (FloatMenuOption option in base.GetFloatMenuOptions(pawn)) yield return option;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            if (!JungleProgression.PlanteraDefeated)
            {
                var locked = new Command_Action
                {
                    defaultLabel = "RC_Temple_ChestSealed".Translate(),
                    defaultDesc = "RC_Temple_PlanteraRequired".Translate(),
                    icon = def.uiIcon
                };
                locked.Disable("RC_Temple_PlanteraRequired".Translate());
                yield return locked;
                yield break;
            }
            foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
        }

        public override string GetInspectString() => !JungleProgression.PlanteraDefeated
            ? "RC_Temple_ChestSealed".Translate() + "\n" + "RC_Temple_PlanteraRequired".Translate()
            : base.GetInspectString();

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (!JungleProgression.PlanteraDefeated) { absorbed = true; return; }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            // Direct destroy/deconstruct calls must not eject a locked cache.
            if (!JungleProgression.PlanteraDefeated) innerContainer.ClearAndDestroyContents();
            base.Destroy(mode);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (stockPlaced || respawningAfterLoad) return;

            Thing treasure = ThingMaker.MakeThing(Rand.Bool ? ThingDefOf.Jade : ThingDefOf.Gold);
            treasure.stackCount = Rand.RangeInclusive(8, 15);
            innerContainer.TryAdd(treasure);
            stockPlaced = true;
            BroadcastCompSignal("CrateContentsChanged");
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stockPlaced, "rcTempleChestStockPlaced");
        }
    }
}

