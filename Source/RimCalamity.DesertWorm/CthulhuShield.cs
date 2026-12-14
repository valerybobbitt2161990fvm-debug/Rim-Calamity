using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class Apparel_CthulhuShield : Apparel
    {
        public const float DashRange = 6f;
        public const float ImpactDamage = 20f;
        public const float ReboundDistance = 1.5f;
        public const int CooldownTicks = 300;
        private int readyTick;
        public int CooldownRemaining => Mathf.Max(0, readyTick - (Find.TickManager?.TicksGame ?? 0));

        internal bool CanUse(Pawn owner, bool startingJob = false)
        {
            return owner != null && Wearer == owner && !Destroyed && owner.Spawned &&
                !owner.Dead && !owner.Downed && !owner.Suspended && owner.Faction == Faction.OfPlayer &&
                owner.GetPosture() == PawnPosture.Standing && owner.stances?.stunner?.Stunned != true &&
                !owner.WorkTagIsDisabled(WorkTags.Violent) && CooldownRemaining == 0 &&
                (startingJob || owner.jobs?.curDriver is not JobDriver_CthulhuShieldDash);
        }

        internal bool ValidDestination(Pawn owner, IntVec3 cell)
        {
            if (owner?.Spawned != true || !cell.InBounds(owner.Map) || cell.Fogged(owner.Map) || cell == owner.Position)
                return false;
            return (cell - owner.Position).LengthHorizontalSquared <= DashRange * DashRange + .0001f &&
                CthulhuShieldCollision.OpenCell(owner, cell) &&
                GenSight.LineOfSight(owner.Position, cell, owner.Map, true);
        }

        internal void CommitCooldown() => readyTick = Find.TickManager.TicksGame + CooldownTicks;

        private void Cast(Pawn owner, LocalTargetInfo target)
        {
            // Revalidate after the targeting cursor: the pawn may have moved or removed the shield.
            if (!CanUse(owner) || !ValidDestination(owner, target.Cell)) return;
            Job dash = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_CthulhuShieldDash"), target.Cell, this);
            owner.jobs.TryTakeOrderedJob(dash);
        }

        public override IEnumerable<Gizmo> GetWornGizmos()
        {
            foreach (Gizmo gizmo in base.GetWornGizmos()) yield return gizmo;
            Pawn owner = Wearer;
            if (owner?.Faction != Faction.OfPlayer) yield break;
            int remaining = CooldownRemaining;
            var command = new Command_Target
            {
                defaultLabel = remaining > 0
                    ? "RC_EyeShieldCooldownLabel".Translate((remaining / 60f).ToString("0.0"))
                    : "RC_EyeShieldDashLabel".Translate(),
                defaultDesc = "RC_EyeShieldDashDesc".Translate(),
                icon = def.uiIcon,
                targetingParams = new TargetingParameters
                {
                    canTargetLocations = true, canTargetPawns = true, canTargetBuildings = true,
                    validator = t => ValidDestination(owner, t.Cell)
                },
                action = t => Cast(owner, t),
                onUpdate = t => { if (owner.Spawned && owner.Map == Find.CurrentMap) GenDraw.DrawRadiusRing(owner.Position, DashRange); }
            };
            if (!CanUse(owner)) command.Disable(remaining > 0
                ? "RC_EyeShieldCoolingDown".Translate((remaining / 60f).ToString("0.0"))
                : "RC_EyeShieldUnavailable".Translate());
            yield return command;
        }

        public override void DrawWornExtras()
        {
            base.DrawWornExtras();
            Pawn owner = Wearer;
            if (owner?.jobs?.curDriver is not JobDriver_CthulhuShieldDash dash || !dash.Active || dash.Shield != this) return;
            Vector3 point = owner.DrawPos + dash.Facing * .48f;
            point.y = AltitudeLayer.PawnState.AltitudeFor() + .02f;
            float angle = -dash.Facing.x * 18f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, Quaternion.Euler(0, angle, 0), new Vector3(.9f, 1f, .9f)), Graphic.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyTick, "cthulhuShieldReadyTick");
        }
    }
}
