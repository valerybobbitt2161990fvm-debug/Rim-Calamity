using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // Aggressive is zero so old saves preserve their existing behaviour.
    public enum SummonControlMode { Aggressive, Guard, Passive }

    public static class SummonerControl
    {
        public const float GuardRadius = 6f;
        public static SummonControlMode GetMode(Pawn owner) =>
            SummonerUtility.World?.BondFor(owner)?.controlMode ?? SummonControlMode.Aggressive;

        public static void SetMode(Pawn owner, SummonControlMode mode)
        {
            if (owner?.Faction != Faction.OfPlayer || !Enum.IsDefined(typeof(SummonControlMode), mode)) return;
            SummonBond bond = SummonerUtility.World?.BondFor(owner, true);
            if (bond == null || bond.controlMode == mode) return;
            bond.controlMode = mode; bond.focusTarget = bond.priorityTarget = null;
            bond.priorityUntil = 0; bond.candidateTick = -999; bond.commandVersion++;
        }
        public static bool SetFocus(Pawn owner, Thing target)
        {
            if (!CanExplicitTarget(owner, target)) return false;
            SummonBond bond = SummonerUtility.World?.BondFor(owner, true);
            if (bond == null) return false;
            bond.focusTarget = target; bond.focusJobId = owner.CurJob?.loadID ?? -1;
            bond.priorityTarget = null; bond.priorityUntil = 0; bond.commandVersion++;
            return true;
        }
        public static void ClearFocus(Pawn owner)
        {
            if (owner?.Faction != Faction.OfPlayer) return;
            SummonBond bond = SummonerUtility.World?.BondFor(owner);
            if (bond == null) return;
            bond.focusTarget = bond.priorityTarget = null; bond.priorityUntil = 0; bond.commandVersion++;
        }
        public static bool CanExplicitTarget(Pawn owner, Thing target) => SummonerUtility.CanCommand(owner) &&
            SafeTarget(owner, target) && WithinMode(owner, target, float.MaxValue);

        // This checks friend protection without requiring hostility. Only an explicit
        // attack order, focus order or primary whip hit may authorize a neutral target.
        internal static bool SafeTarget(Pawn owner, Thing target)
        {
            if (owner?.Spawned != true || target?.Spawned != true || target.Destroyed || target.Map != owner.Map ||
                target == owner || target.Position.Fogged(owner.Map) || target is RimCalamity.Framework.Summoning.ISummonedSource ||
                target is DesertWorm { Untargetable: true }) return false;
            Thing identity = SummonerWhipWorld.Identity(target);
            if (identity == null || identity.Destroyed || identity is DesertWorm { Untargetable: true }) return false;
            Faction faction = identity.Faction;
            if (faction != null && (faction == owner.Faction || faction.RelationKindWith(owner.Faction) == FactionRelationKind.Ally)) return false;
            if (identity is Pawn pawn && (pawn.Dead || pawn.Downed || pawn.HostFaction == owner.Faction)) return false;
            return target is DesertWormHitbox || target is Pawn || target is Building && target.def.useHitPoints;
        }
        private static bool WithinMode(Pawn owner, Thing target, float controlRange)
        {
            SummonControlMode mode = GetMode(owner);
            if (mode == SummonControlMode.Passive) return false;
            float range = mode == SummonControlMode.Guard ? Math.Min(controlRange, GuardRadius) : controlRange;
            return range == float.MaxValue || (target.Position - owner.Position).LengthHorizontalSquared <= range * range;
        }
        private static bool SameTarget(Thing a, Thing b) => a != null && b != null &&
            SummonerWhipWorld.Identity(a) == SummonerWhipWorld.Identity(b);
        internal static Thing RawOrderedTarget(Pawn owner)
        {
            Job job = owner?.CurJob;
            if (job == null || !(job.def == JobDefOf.AttackMelee || job.def == JobDefOf.AttackStatic || job.verbToUse?.verbProps.violent == true)) return null;
            Thing target = job.targetA.Thing;
            return SafeTarget(owner, target) ? target : null;
        }
        public static bool CanEngage(Pawn owner, Thing target, float controlRange = float.MaxValue)
        {
            if (!SummonerUtility.CanCommand(owner) || !SafeTarget(owner, target) || !WithinMode(owner, target, controlRange)) return false;
            return AuthorizedTarget(owner, target);
        }
        // Stationary sentries retain their independent defence; follower orders do not turn them off.
        public static bool CanEngageSentry(Pawn owner, Thing target) => SummonerUtility.CanCommand(owner) &&
            SafeTarget(owner, target) && AuthorizedTarget(owner, target);
        // A projectile/meteor already committed to an authorized target survives a later
        // stop-fire order, but becoming friendly/held/downed still protects the victim.
        public static bool CanResolveShot(Pawn owner, Thing target, Thing authorizedTarget) =>
            SummonerUtility.CanCommand(owner) && SafeTarget(owner, target) &&
            (SummonerWhipWorld.Identity(target).HostileTo(owner) || SameTarget(target, authorizedTarget));
        private static bool AuthorizedTarget(Pawn owner, Thing target)
        {
            if (SummonerWhipWorld.Identity(target).HostileTo(owner)) return true;
            SummonBond bond = SummonerUtility.World?.BondFor(owner);
            if (bond != null) Refresh(owner, bond);
            return SameTarget(target, bond?.focusTarget) || SameTarget(target, RawOrderedTarget(owner)) ||
                bond != null && Find.TickManager.TicksGame < bond.priorityUntil && SameTarget(target, bond.priorityTarget);
        }
        internal static bool CanAutoTarget(Pawn owner, Thing target, float controlRange = float.MaxValue) =>
            SafeTarget(owner, target) && SummonerWhipWorld.Identity(target).HostileTo(owner) && WithinMode(owner, target, controlRange);
        internal static bool CanAutoTargetSentry(Pawn owner, Thing target) =>
            SafeTarget(owner, target) && SummonerWhipWorld.Identity(target).HostileTo(owner);

        public static int CommandVersion(Pawn owner)
        {
            SummonBond bond = SummonerUtility.World?.BondFor(owner, owner != null);
            if (bond == null) return 0;
            Refresh(owner, bond); return bond.commandVersion;
        }
        internal static void Refresh(Pawn owner, SummonBond bond)
        {
            int now = Find.TickManager.TicksGame;
            if (bond.observedTick == now) return;
            bond.observedTick = now;
            Thing ordered = RawOrderedTarget(owner);
            int jobId = ordered != null ? owner.CurJob.loadID : -1;
            if (jobId != bond.observedJobId || ordered != bond.observedJobTarget)
            {
                bond.observedJobId = jobId; bond.observedJobTarget = ordered; bond.commandVersion++;
                // A newly issued pawn attack takes over; the job that was already
                // running when the player clicked Focus does not override that click.
                if (ordered != null && jobId != bond.focusJobId) bond.focusTarget = null;
            }
            if (bond.focusTarget != null && !CanExplicitTarget(owner, bond.focusTarget))
            { bond.focusTarget = null; bond.commandVersion++; }
            if (bond.priorityTarget != null && (now >= bond.priorityUntil || !SummonerUtility.CanCommand(owner) || !SafeTarget(owner, bond.priorityTarget)))
            { bond.priorityTarget = null; bond.priorityUntil = 0; bond.commandVersion++; }
        }
        internal static Thing OrderedTarget(Pawn owner, bool sentry = false)
        {
            SummonBond bond = SummonerUtility.World?.BondFor(owner);
            if (bond != null) Refresh(owner, bond);
            Thing target = bond?.focusTarget ?? RawOrderedTarget(owner);
            return (sentry ? SummonerUtility.CanCommand(owner) && SafeTarget(owner, target) : CanExplicitTarget(owner, target)) ? target : null;
        }
        internal static IReadOnlyList<Thing> HostileCandidates(Pawn owner)
        {
            SummonBond bond = SummonerUtility.World.BondFor(owner, true);
            int now = Find.TickManager.TicksGame;
            if (bond.candidateMap != owner.Map || now < bond.candidateTick || now - bond.candidateTick >= 15)
            {
                bond.candidates.Clear(); bond.candidateMap = owner.Map; bond.candidateTick = now;
                foreach (Pawn pawn in owner.Map.mapPawns.AllPawnsSpawned)
                    if (CanAutoTarget(owner, pawn)) bond.candidates.Add(pawn);
            }
            return bond.candidates;
        }
        public static IEnumerable<Thing> AvailableStaves(Pawn owner)
        {
            if (owner == null) yield break;
            Thing primary = owner.equipment?.Primary;
            if (primary?.def.GetModExtension<SummonStaffSettings>()?.minion != null) yield return primary;
            if (owner.equipment != null)
                foreach (Thing item in owner.equipment.AllEquipmentListForReading)
                    if (item != primary && item.def.GetModExtension<SummonStaffSettings>()?.minion != null) yield return item;
            if (owner.inventory != null)
                foreach (Thing item in owner.inventory.innerContainer)
                    if (item.def.GetModExtension<SummonStaffSettings>()?.minion != null) yield return item;
        }
        public static bool CanSummonCarried(Pawn owner, Thing staff, out string reason)
        {
            reason = null;
            if (!SummonerUtility.CanCommand(owner) || SummonerUtility.World == null)
            { reason = "RC_SummonUnavailable".Translate(); return false; }
            bool carried = false;
            foreach (Thing item in AvailableStaves(owner)) if (item == staff && !item.Destroyed) { carried = true; break; }
            if (!carried) { reason = "RC_SummonStaffNotCarried".Translate(); return false; }
            ThingDef minion = staff.def.GetModExtension<SummonStaffSettings>()?.minion;
            if (minion?.thingClass == null || !typeof(SummonedSlime).IsAssignableFrom(minion.thingClass))
            { reason = "RC_SummonUnavailable".Translate(); return false; }
            int cost = SummonerUtility.SlotCost(staff.def);
            if (SummonerUtility.Count(owner) + cost > SummonerUtility.Capacity(owner))
            {
                reason = cost > 1
                    ? $"召唤此单位需要 {cost} 个空闲召唤栏位"
                    : "RC_SummonNoFreeSlot".Translate().ToString();
                return false;
            }
            if (Find.TickManager.TicksGame < (SummonerUtility.World.BondFor(owner)?.nextSummonTick ?? 0))
            { reason = "RC_SummonCoolingDown".Translate(); return false; }
            return true;
        }
        public static bool TrySummonCarried(Pawn owner, Thing staff, bool showMessage = true) =>
            SummonerUtility.World?.TrySummonCarried(owner, staff, showMessage) ?? false;
    }
}
