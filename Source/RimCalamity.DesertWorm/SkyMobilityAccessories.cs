using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // A worn-item command, like the shield rush: removing the item removes its command
    // immediately. Each physical accessory keeps its cooldown through transfer/save/load.
    public abstract class Apparel_SkyMobility : Apparel
    {
        internal const int CooldownTicks = 600;
        private int readyTick;
        protected abstract float Range { get; }
        protected abstract bool LowFlight { get; }
        protected abstract string CommandKey { get; }
        protected abstract string FlyerDefName { get; }
        public int CooldownRemaining => Mathf.Max(0, readyTick - (Find.TickManager?.TicksGame ?? 0));

        private bool CanUse(Pawn pawn) => pawn != null && Wearer == pawn && !Destroyed &&
            pawn.Spawned && !pawn.Dead && !pawn.Downed && !pawn.Suspended && pawn.Faction == Faction.OfPlayer &&
            pawn.GetPosture() == PawnPosture.Standing && pawn.stances?.stunner?.Stunned != true &&
            pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving) && CooldownRemaining == 0 &&
            pawn.jobs?.curDriver is not JobDriver_CthulhuShieldDash;

        private bool ValidDestination(Pawn pawn, IntVec3 cell) => pawn?.Spawned == true &&
            cell != pawn.Position && (cell - pawn.Position).LengthHorizontalSquared <= Range * Range &&
            SkyMobilityLanding.Safe(pawn, pawn.Map, cell, LowFlight) &&
            (!LowFlight || SkyMobilityLanding.ClearFlight(pawn.Map, pawn.Position, cell));

        private void Cast(Pawn pawn, LocalTargetInfo target)
        {
            if (!CanUse(pawn) || pawn.Map != Find.CurrentMap || !ValidDestination(pawn, target.Cell)) return;
            // MakeFlyer handles job suspension, carried items, drafting and saveable pawn ownership.
            Map map = pawn.Map;
            IntVec3 start = pawn.Position;
            var flyerDef = DefDatabase<ThingDef>.GetNamed(FlyerDefName);
            var flyer = (SkyMobilityFlyer)PawnFlyer.MakeFlyer(flyerDef, pawn, target.Cell, null, null, true);
            if (flyer == null) return;
            flyer.Configure(start, target.Cell, Range, LowFlight);
            readyTick = Find.TickManager.TicksGame + CooldownTicks;
            GenSpawn.Spawn(flyer, start, map);
        }

        public override IEnumerable<Gizmo> GetWornGizmos()
        {
            foreach (Gizmo gizmo in base.GetWornGizmos()) yield return gizmo;
            Pawn pawn = Wearer;
            if (pawn?.Faction != Faction.OfPlayer) yield break;
            int remaining = CooldownRemaining;
            var command = new Command_Target
            {
                defaultLabel = remaining > 0
                    ? "RC_SkyMobilityCooldownLabel".Translate(CommandKey.Translate(), (remaining / 60f).ToString("0.0"))
                    : CommandKey.Translate(),
                defaultDesc = (CommandKey + "Desc").Translate(),
                icon = def.uiIcon,
                // Keep individual item cooldowns and ranges distinct under multi-selection.
                groupable = false,
                targetingParams = new TargetingParameters
                {
                    canTargetLocations = true, canTargetPawns = false, canTargetBuildings = false,
                    validator = info => ValidDestination(pawn, info.Cell)
                },
                action = target => Cast(pawn, target),
                onUpdate = target =>
                {
                    if (pawn.Spawned && pawn.Map == Find.CurrentMap) GenDraw.DrawRadiusRing(pawn.Position, Range);
                }
            };
            if (!CanUse(pawn)) command.Disable(remaining > 0
                ? "RC_SkyMobilityCoolingDown".Translate((remaining / 60f).ToString("0.0"))
                : "RC_SkyMobilityUnavailable".Translate());
            else if (LowFlight && !SkyMobilityLanding.ClearAirCell(pawn.Map, pawn.Position))
                command.Disable("RC_FledglingWingsNeedOpenSky".Translate());
            yield return command;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyTick, "skyMobilityReadyTick");
        }
    }

    public sealed class Apparel_ShinyRedBalloon : Apparel_SkyMobility
    {
        protected override float Range => 6f;
        protected override bool LowFlight => false;
        protected override string CommandKey => "RC_BalloonJump";
        protected override string FlyerDefName => "RC_BalloonFlyer";
    }

    public sealed class Apparel_FledglingWings : Apparel_SkyMobility
    {
        protected override float Range => 8f;
        protected override bool LowFlight => true;
        protected override string CommandKey => "RC_FledglingFlight";
        protected override string FlyerDefName => "RC_FledglingFlyer";
    }

    internal static class SkyMobilityLanding
    {
        internal static bool Safe(Pawn pawn, Map map, IntVec3 cell, bool lowFlight)
        {
            if (pawn == null || map == null || !cell.InBounds(map) || cell.Fogged(map) ||
                !cell.Standable(map) || !cell.WalkableBy(map, pawn)) return false;
            // Pawn flight must not inherit an exotic race's ability to stand in the island void.
            TerrainDef terrain = cell.GetTerrain(map);
            if (terrain == null || terrain.passability == Traversability.Impassable ||
                terrain.defName == "RC_SkyIslandVoid") return false;
            if (cell.GetEdifice(map) is Building_Door door && !door.Open) return false;
            foreach (Thing thing in cell.GetThingList(map))
                if (thing is Pawn other && other != pawn) return false;
            return !lowFlight || ClearAirCell(map, cell);
        }

        internal static bool ClearAirCell(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map) || cell.Roofed(map)) return false;
            foreach (Thing thing in cell.GetThingList(map))
            {
                if (thing is Building_Door door)
                {
                    if (!door.Open) return false;
                    continue;
                }
                if (thing.def.passability == Traversability.Impassable || thing.def.Fillage == FillCategory.Full)
                    return false;
            }
            return true;
        }

        // Supercover traversal, including both side cells at an exact diagonal corner.
        // This prevents low flight through the seam between walls or roof tiles.
        internal static bool ClearFlight(Map map, IntVec3 start, IntVec3 end)
        {
            int nx = Math.Abs(end.x - start.x), nz = Math.Abs(end.z - start.z);
            int sx = Math.Sign(end.x - start.x), sz = Math.Sign(end.z - start.z);
            int ix = 0, iz = 0;
            IntVec3 cell = start;
            if (!ClearAirCell(map, cell)) return false;
            while (ix < nx || iz < nz)
            {
                int decision = (1 + 2 * ix) * nz - (1 + 2 * iz) * nx;
                if (decision == 0)
                {
                    if (!ClearAirCell(map, cell + new IntVec3(sx, 0, 0)) ||
                        !ClearAirCell(map, cell + new IntVec3(0, 0, sz))) return false;
                    cell += new IntVec3(sx, 0, sz);
                    ++ix; ++iz;
                }
                else if (decision < 0) { cell.x += sx; ++ix; }
                else { cell.z += sz; ++iz; }
                if (!ClearAirCell(map, cell)) return false;
            }
            return true;
        }
    }

    // Retain the native flyer animation and serialized pawn holder, but constrain its
    // automatic landing correction to the item's range and flight rules.
    public sealed class SkyMobilityFlyer : PawnFlyer
    {
        private static readonly AccessTools.FieldRef<PawnFlyer, IntVec3> Destination =
            AccessTools.FieldRefAccess<PawnFlyer, IntVec3>("destCell");
        private IntVec3 departure, requestedDestination;
        private float maximumRange;
        private bool lowFlight;

        internal void Configure(IntVec3 start, IntVec3 target, float range, bool low)
        {
            departure = start;
            requestedDestination = target;
            maximumRange = range;
            lowFlight = low;
        }

        private bool ValidLanding(IntVec3 cell) =>
            (cell - departure).LengthHorizontalSquared <= maximumRange * maximumRange &&
            SkyMobilityLanding.Safe(FlyingPawn, Map, cell, lowFlight) &&
            (!lowFlight || SkyMobilityLanding.ClearFlight(Map, departure, cell));

        private bool EnsureLanding()
        {
            if (FlyingPawn == null) return true;
            if (ValidLanding(Destination(this))) return true;
            // Doors/roofs can change and another pawn can occupy the target in midair.
            // Try nearby legal cells, then the departure point; never fall into the void.
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(requestedDestination, maximumRange * 2, true))
                if (ValidLanding(cell)) { Destination(this) = cell; return true; }
            return false;
        }

        protected override void TickInterval(int delta)
        {
            // If every legal landing is temporarily obstructed, hold the pawn safely
            // inside the saved flyer until a legal landing becomes available.
            if (!EnsureLanding()) return;
            base.TickInterval(delta);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref departure, "skyMobilityDeparture");
            Scribe_Values.Look(ref requestedDestination, "skyMobilityDestination");
            Scribe_Values.Look(ref maximumRange, "skyMobilityRange");
            Scribe_Values.Look(ref lowFlight, "skyMobilityLowFlight");
        }
    }
}
