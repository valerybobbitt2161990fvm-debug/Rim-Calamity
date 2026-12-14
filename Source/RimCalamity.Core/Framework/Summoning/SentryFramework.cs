using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity.Framework.Summoning
{
    // Shared ownership contract. Combat effects remain in the consuming content assembly.
    public interface ISummonedSource
    {
        Pawn Owner { get; }
        ThingDef WeaponDef { get; }
    }

    public sealed class SentryDef : Def
    {
        public ThingDef thingDef;
        public int slotCost = 1;
        public int lifetimeTicks = 36000;
        public int deploymentCooldownTicks = 60;
        public float deploymentRange = 12f;
        public float attackRange = 12f;
        public bool requireDeploymentLineOfSight = true;
        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            if (thingDef == null || !typeof(Sentry).IsAssignableFrom(thingDef.thingClass))
                yield return "thingDef must use Sentry or a subclass";
            if (slotCost < 1 || lifetimeTicks < 1 || deploymentRange <= 0 || attackRange <= 0)
                yield return "Sentry slots, lifetime and ranges must be positive";
        }
    }
    public sealed class SentryWeaponSettings : DefModExtension
    {
        public SentryDef sentry;
    }
    // Optional per-weapon rules for encounters with a shared resource and tower budget.
    public class SentryDeploymentPolicy : DefModExtension
    {
        public virtual string Rejection(Pawn owner, ThingDef weapon, IntVec3 cell) => null;
        public virtual bool ExternalCapacity(Pawn owner, ThingDef weapon) => false;
        public virtual bool Commit(SentryRecord record) => true;
        public virtual bool Keep(SentryRecord record) => true;
        public virtual string CommandLabel(Pawn owner, ThingDef weapon) => null;
        public virtual string CommandDescription(Pawn owner, ThingDef weapon) => null;
    }
    public sealed class SentryRecord : IExposable
    {
        public int id, deployedTick, expiresTick, nextAttackTick;
        public Pawn owner;
        public ThingDef weaponDef;
        public SentryDef definition;
        public Sentry visual;
        public bool externalCapacity;
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id");
            Scribe_Values.Look(ref deployedTick, "deployedTick");
            Scribe_Values.Look(ref expiresTick, "expiresTick");
            Scribe_Values.Look(ref nextAttackTick, "nextAttackTick");
            Scribe_References.Look(ref owner, "owner");
            Scribe_References.Look(ref visual, "visual");
            Scribe_Defs.Look(ref weaponDef, "weaponDef");
            Scribe_Defs.Look(ref definition, "definition");
            Scribe_Values.Look(ref externalCapacity, "externalCapacity");
        }
    }
    public sealed class SentryDeploymentClock : IExposable
    {
        public Pawn owner;
        public int nextTick;
        public void ExposeData()
        {
            Scribe_References.Look(ref owner, "owner");
            Scribe_Values.Look(ref nextTick, "nextTick");
        }
    }
    public sealed class SentryWorld : GameComponent
    {
        private List<SentryRecord> records = new();
        private List<SentryDeploymentClock> clocks = new();
        private int nextId = 1;
        public SentryWorld(Game game) { }
        public static SentryWorld Instance => Current.Game?.GetComponent<SentryWorld>();
        public IReadOnlyList<SentryRecord> Records => records;
        public static bool CanCommand(Pawn p) => p?.Spawned == true && !p.Dead && !p.Downed &&
            !p.Suspended && p.MentalStateDef == null && p.Faction == Faction.OfPlayer;
        public static int Capacity(Pawn p)
        {
            var stat = DefDatabase<StatDef>.GetNamedSilentFail("RC_SentryCapacity");
            return p == null ? 0 : Mathf.Clamp(Mathf.FloorToInt((stat == null ? 1 : p.GetStatValue(stat)) + .001f), 0, 30);
        }
        public int UsedSlots(Pawn owner) => records.Where(r => r.owner == owner && !r.externalCapacity).Sum(r => r.definition?.slotCost ?? 1);
        public int NextDeploymentTick(Pawn owner) => clocks.FirstOrDefault(c => c.owner == owner)?.nextTick ?? 0;
        public SentryRecord RecordFor(Sentry sentry, int id) => records.FirstOrDefault(r => r.id == id && r.visual == sentry);
        public bool CanPlace(Pawn owner, SentryDef definition, IntVec3 cell)
        {
            if (!CanCommand(owner) || definition?.thingDef == null || !cell.InBounds(owner.Map) ||
                cell.Fogged(owner.Map) || !cell.Standable(owner.Map) || cell.GetFirstPawn(owner.Map) != null ||
                (cell - owner.Position).LengthHorizontalSquared > definition.deploymentRange * definition.deploymentRange)
                return false;
            if (cell.GetEdifice(owner.Map) != null) return false;
            if (definition.requireDeploymentLineOfSight && !GenSight.LineOfSight(owner.Position, cell, owner.Map, true)) return false;
            return !cell.GetThingList(owner.Map).Any(t => t is Sentry);
        }
        public bool TryDeploy(Pawn owner, ThingDef weaponDef, IntVec3 cell, bool showMessage = true)
        {
            var definition = weaponDef?.GetModExtension<SentryWeaponSettings>()?.sentry;
            if (owner?.equipment?.Primary?.def != weaponDef || !CanPlace(owner, definition, cell)) return false;
            var policy = weaponDef.GetModExtension<SentryDeploymentPolicy>();
            string rejection = policy?.Rejection(owner, weaponDef, cell);
            if (rejection != null)
            {
                if (showMessage) Messages.Message(rejection, MessageTypeDefOf.RejectInput, false);
                return false;
            }
            bool external = policy?.ExternalCapacity(owner, weaponDef) == true;
            int now = Find.TickManager.TicksGame, capacity = Capacity(owner);
            if ((!external && definition.slotCost > capacity) || now < NextDeploymentTick(owner)) return false;
            var visual = ThingMaker.MakeThing(definition.thingDef) as Sentry;
            if (visual == null) return false;
            var record = new SentryRecord { id = nextId++, owner = owner, weaponDef = weaponDef, definition = definition,
                visual = visual, deployedTick = now, expiresTick = now + definition.lifetimeTicks, nextAttackTick = now + 30, externalCapacity = external };
            visual.Bind(owner, record.id);
            records.Add(record);
            try
            {
                GenSpawn.Spawn(visual, cell, owner.Map);
                if (policy?.Commit(record) == false) { Remove(record); return false; }
            }
            catch { records.Remove(record); if (!visual.Destroyed) visual.Destroy(); throw; }
            // A rejected placement must never remove the owner's previous sentry.
            while (!external && UsedSlots(owner) > capacity)
            {
                var oldest = records.Where(r => r.owner == owner && !r.externalCapacity && r != record).OrderBy(r => r.deployedTick).ThenBy(r => r.id).FirstOrDefault();
                if (oldest == null) break;
                Remove(oldest);
            }
            var clock = clocks.FirstOrDefault(c => c.owner == owner);
            if (clock == null) { clock = new SentryDeploymentClock { owner = owner }; clocks.Add(clock); }
            clock.nextTick = now + Math.Max(1, definition.deploymentCooldownTicks);
            return true;
        }
        public void Dismiss(Pawn owner)
        {
            foreach (var r in records.Where(r => r.owner == owner).ToArray()) Remove(r);
        }
        private void Remove(SentryRecord r)
        {
            records.Remove(r);
            if (r.visual?.Destroyed == false) r.visual.Destroy();
        }
        public void Forget(Sentry sentry) => records.RemoveAll(r => r.visual == sentry);
        public void Reconcile()
        {
            int now = Find.TickManager.TicksGame;
            foreach (var r in records.ToArray())
                if (r.owner == null || r.owner.Destroyed || r.owner.Dead || r.owner.Faction != Faction.OfPlayer ||
                    r.owner.Spawned != true || r.visual?.Spawned != true || r.visual.Map != r.owner.Map ||
                    r.definition == null || now >= r.expiresTick ||
                    (r.externalCapacity && r.weaponDef?.GetModExtension<SentryDeploymentPolicy>()?.Keep(r) != true)) Remove(r);
            foreach (Pawn owner in records.Select(r => r.owner).Distinct().ToArray())
                while (UsedSlots(owner) > Capacity(owner))
                    Remove(records.Where(r => r.owner == owner && !r.externalCapacity).OrderBy(r => r.deployedTick).ThenBy(r => r.id).First());
            clocks.RemoveAll(c => c.owner == null || c.owner.Destroyed || c.owner.Dead);
        }
        public override void GameComponentTick() { if (Find.TickManager.TicksGame % 30 == 0) Reconcile(); }
        public override void ExposeData()
        {
            Scribe_Collections.Look(ref records, "rcSentryRecords", LookMode.Deep);
            Scribe_Collections.Look(ref clocks, "rcSentryClocks", LookMode.Deep);
            Scribe_Values.Look(ref nextId, "rcNextSentryId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { records ??= new(); clocks ??= new(); }
        }
    }
    // Independent from Pawns and minion slots: no threat, health body, food or path reservations.
    public abstract class Sentry : Thing, ISummonedSource
    {
        private Pawn owner;
        private int recordId;
        public Pawn Owner => owner;
        public SentryRecord Record => SentryWorld.Instance?.RecordFor(this, recordId);
        public ThingDef WeaponDef => Record?.weaponDef;
        public SentryDef Definition => Record?.definition;
        public int RemainingTicks => Math.Max(0, (Record?.expiresTick ?? 0) - Find.TickManager.TicksGame);
        public void Bind(Pawn pawn, int id) { owner = pawn; recordId = id; }
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed) => absorbed = true;
        protected override void Tick()
        {
            var r = Record;
            if (r == null || owner?.Spawned != true || owner.Dead || owner.Faction != Faction.OfPlayer ||
                owner.Map != Map || Find.TickManager.TicksGame >= r.expiresTick) { Destroy(); return; }
            if (SentryWorld.CanCommand(owner)) TickSentry(r);
        }
        protected abstract void TickSentry(SentryRecord record);
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        { SentryWorld.Instance?.Forget(this); base.Destroy(mode); }
        public override string GetInspectString() => "RC_SentryInspect".Translate(owner?.LabelShort ?? "?", (RemainingTicks / 60f).ToString("0"));
        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var g in base.GetGizmos()) yield return g;
            if (owner?.Faction == Faction.OfPlayer)
                yield return new Command_Action { defaultLabel = "RC_DismissThisSentry".Translate(),
                    defaultDesc = "RC_DismissThisSentryDesc".Translate(), icon = def.uiIcon, action = () => Destroy() };
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcSentryOwner");
            Scribe_Values.Look(ref recordId, "rcSentryRecordId");
        }
    }
    [StaticConstructorOnStartup]
    internal static class SentryCommands
    {
        static SentryCommands()
        {
            var harmony = new Harmony("cross.rimcalamity.framework.sentries");
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.GetGizmos)),
                postfix: new HarmonyMethod(typeof(SentryCommands), nameof(AfterGizmos)));
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DeSpawn)),
                prefix: new HarmonyMethod(typeof(SentryCommands), nameof(BeforeDespawn)));
        }
        private static void BeforeDespawn(Pawn __instance) => SentryWorld.Instance?.Dismiss(__instance);
        private static void AfterGizmos(Pawn __instance, ref IEnumerable<Gizmo> __result) => __result = Append(__instance, __result);
        private static IEnumerable<Gizmo> Append(Pawn pawn, IEnumerable<Gizmo> original)
        {
            foreach (var g in original) yield return g;
            if (pawn.Faction != Faction.OfPlayer || !pawn.RaceProps.Humanlike) yield break;
            var world = SentryWorld.Instance;
            var weapon = pawn.equipment?.Primary?.def;
            var definition = weapon?.GetModExtension<SentryWeaponSettings>()?.sentry;
            int used = world?.UsedSlots(pawn) ?? 0, capacity = SentryWorld.Capacity(pawn);
            if (definition != null)
            {
                var policy = weapon.GetModExtension<SentryDeploymentPolicy>();
                bool external = policy?.ExternalCapacity(pawn, weapon) == true;
                var command = new Command_Target
                {
                    defaultLabel = policy?.CommandLabel(pawn, weapon) ?? "RC_DeploySentry".Translate(definition.label, used, capacity),
                    defaultDesc = policy?.CommandDescription(pawn, weapon) ?? "RC_DeploySentryDesc".Translate(definition.deploymentRange.ToString("0.#"), (definition.lifetimeTicks / 60f).ToString("0")),
                    icon = weapon.uiIcon,
                    targetingParams = new TargetingParameters { canTargetLocations = true, canTargetPawns = false, canTargetBuildings = false,
                        validator = t => world?.CanPlace(pawn, definition, t.Cell) == true },
                    action = t => world?.TryDeploy(pawn, weapon, t.Cell)
                };
                string rejection = policy?.Rejection(pawn, weapon, IntVec3.Invalid);
                if (!SentryWorld.CanCommand(pawn)) command.Disable("RC_SummonUnavailable".Translate());
                else if (rejection != null) command.Disable(rejection);
                else if (!external && capacity < definition.slotCost) command.Disable("RC_SentryNoCapacity".Translate());
                else if (Find.TickManager.TicksGame < world.NextDeploymentTick(pawn)) command.Disable("RC_SummonCoolingDown".Translate());
                yield return command;
            }
            int count = world?.Records.Count(r => r.owner == pawn) ?? 0;
            if (count > 0)
                yield return new Command_Action { defaultLabel = "RC_DismissSentries".Translate(count),
                    defaultDesc = "RC_DismissSentriesDesc".Translate(), icon = recordsIcon(world, pawn),
                    groupable = false, action = () => world.Dismiss(pawn) };
        }
        private static Texture2D recordsIcon(SentryWorld world, Pawn pawn) => world.Records.First(r => r.owner == pawn).weaponDef.uiIcon;
    }
}
