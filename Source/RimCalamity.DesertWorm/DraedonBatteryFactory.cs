using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class CompProperties_DraedonBatteryFactory : CompProperties
    {
        public CompProperties_DraedonBatteryFactory() => compClass = typeof(CompDraedonBatteryFactory);
    }

    public sealed class CompDraedonBatteryFactory : ThingComp
    {
        private const int Capacity = 1000;
        private int storedCells;
        private int nextProductionTick = -1;
        private int packedRemainingTicks = -1;

        internal int StoredCells => storedCells;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref storedCells, "draedonStoredPowerCells");
            Scribe_Values.Look(ref nextProductionTick, "draedonNextPowerCellTick", -1);
            Scribe_Values.Look(ref packedRemainingTicks, "draedonPackedPowerCellTicks", -1);
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (packedRemainingTicks < 0) return;

            nextProductionTick = Find.TickManager.TicksGame + packedRemainingTicks;
            packedRemainingTicks = -1;
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            if (nextProductionTick >= 0)
                packedRemainingTicks = Math.Clamp(nextProductionTick - Find.TickManager.TicksGame, 0, GenDate.TicksPerHour);
            nextProductionTick = -1;
        }

        public override void CompTick()
        {
            if (!parent.Spawned) return;
            if (parent.Faction != Faction.OfPlayer || storedCells >= Capacity)
            {
                nextProductionTick = -1;
                return;
            }

            int now = Find.TickManager.TicksGame;
            if (nextProductionTick < 0)
                nextProductionTick = now + GenDate.TicksPerHour;
            if (now < nextProductionTick) return;

            int produced = 1 + (now - nextProductionTick) / GenDate.TicksPerHour;
            storedCells = Math.Min(Capacity, storedCells + produced);
            nextProductionTick = storedCells == Capacity ? -1 : nextProductionTick + produced * GenDate.TicksPerHour;
        }

        public override string CompInspectStringExtra() => $"{storedCells}/{Capacity}";

        public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn pawn)
        {
            if (!parent.Spawned || pawn?.Faction != Faction.OfPlayer || pawn.Map != parent.Map)
                yield break;

            string label = "RC_DraedonBattery_Withdraw".Translate();
            if (parent.Faction != Faction.OfPlayer)
            {
                yield return new FloatMenuOption(label + " (" + "RC_DraedonBattery_ClaimFirst".Translate() + ")", null);
                yield break;
            }
            if (storedCells == 0)
            {
                yield return new FloatMenuOption(label + " (" + "RC_DraedonBattery_Empty".Translate() + ")", null);
                yield break;
            }
            if (parent.IsForbidden(pawn) ||
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) ||
                !pawn.CanReserveAndReach(parent, PathEndMode.Touch, Danger.Deadly))
            {
                yield return new FloatMenuOption(label + " (" + "RC_DraedonBattery_Unavailable".Translate() + ")", null);
                yield break;
            }

            yield return new FloatMenuOption(label, () => pawn.jobs.TryTakeOrderedJob(
                JobMaker.MakeJob(DraedonDecryptionDefOf.RC_TakeDraedonPowerCells, parent), JobTag.Misc));
        }

        internal bool TryWithdraw(Pawn pawn)
        {
            if (storedCells <= 0 || !parent.Spawned || parent.Faction != Faction.OfPlayer ||
                pawn.Faction != Faction.OfPlayer || pawn.Map != parent.Map ||
                !pawn.CanReachImmediate(parent, PathEndMode.Touch))
                return false;

            ThingDef cellDef = DraedonDecryptionDefOf.RC_DraedonPowerCell;
            Map map = parent.Map;
            bool wasFull = storedCells == Capacity;
            int totalPlaced = 0;
            while (storedCells > 0)
            {
                Thing stack = ThingMaker.MakeThing(cellDef);
                stack.stackCount = Math.Min(storedCells, cellDef.stackLimit);
                int placed = 0;
                bool complete = GenPlace.TryPlaceThing(stack, pawn.Position, map, ThingPlaceMode.Near,
                    placedAction: (_, count) => placed += count,
                    extraValidator: cell => cell.Standable(map) &&
                        pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly));

                // A partial merge can place some cells even when placement returns false.
                storedCells -= placed;
                totalPlaced += placed;
                if (complete && placed > 0) continue;
                if (!stack.Destroyed && !stack.Spawned) stack.Destroy();
                break;
            }

            if (totalPlaced == 0)
            {
                Messages.Message("RC_DraedonBattery_NoSpace".Translate(), parent, MessageTypeDefOf.RejectInput);
                return false;
            }
            if (wasFull) nextProductionTick = Find.TickManager.TicksGame + GenDate.TicksPerHour;
            Messages.Message("RC_DraedonBattery_Withdrawn".Translate(totalPlaced), parent, MessageTypeDefOf.TaskCompletion);
            return true;
        }
    }
}
