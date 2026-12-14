using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using RimCalamity.Framework.Summoning;

namespace RimCalamity
{
    public sealed class SummonStaffSettings : DefModExtension
    {
        public ThingDef minion;
        public int summonCooldownTicks = 60;
        public int slotCost = 1;
    }
    // Equipment modifies the amount. Damage still goes through native armor and DamageDefs.
    public class SummonedMinionSettings : DefModExtension
    {
        public DamageDef damageDef;
        public float damage = 8f, armorPenetration = .08f;
        public int attackCooldownTicks = 75, hopTicks = 22;
        public int slotCost = 1;
        public float controlRange = 18f, autoAcquireRange = 10f, recallRange = 24f;
        public float contactRange = 1.45f, hopHeight = .4f;
    }
    public sealed class SummonSlot : IExposable
    {
        public int id;
        public ThingDef minionDef, weaponDef;
        public SummonedSlime visual;
        public int nextAttackTick;
        public bool defensiveMode;
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id");
            Scribe_Defs.Look(ref minionDef, "minionDef");
            Scribe_Defs.Look(ref weaponDef, "weaponDef");
            Scribe_References.Look(ref visual, "visual");
            Scribe_Values.Look(ref nextAttackTick, "nextAttackTick");
            Scribe_Values.Look(ref defensiveMode, "defensiveMode");
        }
    }
    public sealed class SummonBond : IExposable
    {
        public Pawn owner;
        public List<SummonSlot> slots = new List<SummonSlot>();
        public Thing priorityTarget;
        public int priorityUntil, nextSummonTick, nextAqueousBarrageTick;
        public SummonControlMode controlMode;
        public Thing focusTarget;
        public int focusJobId = -1;
        // Runtime search state is rebuilt after loading; it is not part of the save format.
        internal int commandVersion, observedJobId = -1, observedTick = -1, candidateTick = -999;
        internal Thing observedJobTarget;
        internal Map candidateMap;
        internal readonly List<Thing> candidates = new();
        public void ExposeData()
        {
            Scribe_References.Look(ref owner, "owner");
            Scribe_Collections.Look(ref slots, "slots", LookMode.Deep);
            Scribe_References.Look(ref priorityTarget, "priorityTarget");
            Scribe_Values.Look(ref priorityUntil, "priorityUntil");
            Scribe_Values.Look(ref nextSummonTick, "nextSummonTick");
            Scribe_Values.Look(ref nextAqueousBarrageTick, "nextAqueousBarrageTick");
            Scribe_Values.Look(ref controlMode, "controlMode", SummonControlMode.Aggressive);
            Scribe_References.Look(ref focusTarget, "focusTarget");
            Scribe_Values.Look(ref focusJobId, "focusJobId", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) slots ??= new List<SummonSlot>();
        }
    }
    public sealed class SummonerWorld : GameComponent
    {
        private List<SummonBond> bonds = new List<SummonBond>();
        private int nextSlotId = 1;
        public SummonerWorld(Game game) { }
        public IReadOnlyList<SummonBond> Bonds => bonds;
        public SummonBond BondFor(Pawn pawn, bool create = false)
        {
            SummonBond bond = bonds.FirstOrDefault(b => b.owner == pawn);
            if (bond == null && create && pawn != null)
            { bond = new SummonBond { owner = pawn }; bonds.Add(bond); }
            return bond;
        }
        public bool TrySummon(Pawn owner, ThingDef staff, bool showMessage = true)
        {
            Thing primary = owner?.equipment?.Primary;
            return primary?.def == staff && TrySummonCarried(owner, primary, showMessage);
        }
        public bool TrySummonCarried(Pawn owner, Thing staff, bool showMessage = true)
        {
            if (!SummonerControl.CanSummonCarried(owner, staff, out string reason))
            {
                if (showMessage && owner != null && !string.IsNullOrEmpty(reason))
                    Messages.Message(reason, owner, MessageTypeDefOf.RejectInput, false);
                return false;
            }
            SummonStaffSettings props = staff.def.GetModExtension<SummonStaffSettings>();
            SummonBond bond = BondFor(owner, true);
            int now = Find.TickManager.TicksGame;
            var slot = new SummonSlot { id = nextSlotId++, minionDef = props.minion, weaponDef = staff.def, nextAttackTick = now + 30 };
            bond.slots.Add(slot);
            try
            {
                if (!SpawnVisual(bond, slot)) { bond.slots.Remove(slot); return false; }
            }
            catch
            {
                bond.slots.Remove(slot); RemoveVisual(slot); throw;
            }
            bond.nextSummonTick = now + Math.Max(1, props.summonCooldownTicks);
            return true;
        }
        public bool DismissSlot(Pawn owner, int slotId)
        {
            if (owner?.Faction != Faction.OfPlayer) return false;
            SummonBond bond = BondFor(owner);
            SummonSlot slot = bond?.slots.FirstOrDefault(s => s.id == slotId);
            if (slot == null) return false;
            RemoveVisual(slot); bond.slots.Remove(slot); CompanionUtility.RefreshSupport(owner);
            return true;
        }
        public int DismissType(Pawn owner, ThingDef minionDef) => DismissMatching(owner, s => s.minionDef == minionDef);
        public int DismissWeapon(Pawn owner, ThingDef weaponDef) => DismissMatching(owner, s => s.weaponDef == weaponDef);
        private int DismissMatching(Pawn owner, Predicate<SummonSlot> matches)
        {
            if (owner?.Faction != Faction.OfPlayer) return 0;
            SummonBond bond = BondFor(owner);
            if (bond == null) return 0;
            int removed = 0;
            for (int i = bond.slots.Count - 1; i >= 0; --i)
                if (matches(bond.slots[i])) { RemoveVisual(bond.slots[i]); bond.slots.RemoveAt(i); removed++; }
            CompanionUtility.RefreshSupport(owner); return removed;
        }
        public void Dismiss(Pawn owner)
        {
            SummonBond bond = BondFor(owner);
            if (bond == null) return;
            foreach (SummonSlot slot in bond.slots) RemoveVisual(slot);
            bond.slots.Clear();
            bond.priorityTarget = null;
            bond.focusTarget = null;
            bond.commandVersion++;
            CompanionUtility.RefreshSupport(owner);
        }
        private static void RemoveVisual(SummonSlot slot)
        {
            if (slot.visual?.Destroyed == false) slot.visual.Destroy();
            slot.visual = null;
        }
        private static bool SpawnVisual(SummonBond bond, SummonSlot slot)
        {
            if (slot.minionDef == null || bond.owner?.Spawned != true) return false;
            var minion = ThingMaker.MakeThing(slot.minionDef) as SummonedSlime;
            if (minion == null) return false;
            minion.Bind(bond.owner, slot.id);
            slot.visual = minion;
            GenSpawn.Spawn(minion, bond.owner.Position, bond.owner.Map);
            return true;
        }
        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % 30 == 0) Reconcile();
        }
        public void Reconcile()
        {
            for (int i = bonds.Count - 1; i >= 0; --i)
            {
                SummonBond bond = bonds[i];
                if (bond.owner == null || bond.owner.Destroyed || bond.owner.Dead || bond.owner.Faction != Faction.OfPlayer)
                {
                    foreach (SummonSlot slot in bond.slots) RemoveVisual(slot);
                    bonds.RemoveAt(i);
                    continue;
                }
                int capacity = SummonerUtility.Capacity(bond.owner);
                SummonerControl.Refresh(bond.owner, bond);
                while (SummonerUtility.Count(bond.owner) > capacity && bond.slots.Count > 0)
                {
                    int last = bond.slots.Count - 1;
                    RemoveVisual(bond.slots[last]);
                    bond.slots.RemoveAt(last);
                }
                foreach (SummonSlot slot in bond.slots)
                {
                    if (!SummonerUtility.CanCommand(bond.owner)) { RemoveVisual(slot); continue; }
                    if (slot.visual?.Spawned == true && slot.visual.Map != bond.owner.Map) RemoveVisual(slot);
                    if (slot.visual == null || slot.visual.Destroyed || !slot.visual.Spawned) SpawnVisual(bond, slot);
                }
                CompanionUtility.RefreshSupport(bond.owner);
            }
        }
        public override void ExposeData()
        {
            Scribe_Collections.Look(ref bonds, "rcSummonBonds", LookMode.Deep);
            Scribe_Values.Look(ref nextSlotId, "rcNextSummonSlot", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) bonds ??= new List<SummonBond>();
        }
    }
    public static class SummonerUtility
    {
        public static SummonerWorld World => Current.Game?.GetComponent<SummonerWorld>();
        public static int Capacity(Pawn owner) => owner == null ? 0 : Mathf.Clamp(Mathf.FloorToInt(
            owner.GetStatValue(DefDatabase<StatDef>.GetNamed("RC_SummonCapacity")) + .001f), 0, 30);
        public static float DamageFactor(Pawn owner) => owner == null ? 1f : Mathf.Max(0f,
            owner.GetStatValue(DefDatabase<StatDef>.GetNamed("RC_SummonDamageFactor")));
        public static int SlotCost(ThingDef def)
        {
            if (def == null) return 1;
            var staff = def.GetModExtension<SummonStaffSettings>();
            if (staff != null) return Math.Max(1, staff.slotCost);
            var minion = def.GetModExtension<SummonedMinionSettings>();
            if (minion != null) return Math.Max(1, minion.slotCost);
            return 1;
        }
        public static int SlotCost(SummonSlot slot) => slot == null ? 1 : Math.Max(SlotCost(slot.weaponDef), SlotCost(slot.minionDef));
        public static int Count(Pawn owner)
        {
            SummonBond bond = World?.BondFor(owner);
            if (bond == null) return 0;
            int total = 0;
            for (int i = 0; i < bond.slots.Count; i++) total += SlotCost(bond.slots[i]);
            return total;
        }
        public static bool CanCommand(Pawn owner) => owner?.Spawned == true && !owner.Dead && !owner.Downed &&
            !owner.Suspended && owner.Faction == Faction.OfPlayer && owner.MentalStateDef == null;
        public static void SetPriorityTarget(Pawn owner, Thing target)
        {
            if (World == null || !CanCommand(owner) || !SummonerControl.SafeTarget(owner, target)) return;
            SummonBond bond = World.BondFor(owner, true);
            int now = Find.TickManager.TicksGame;
            bool changed = SummonerWhipWorld.Identity(bond.priorityTarget) != SummonerWhipWorld.Identity(target) || now >= bond.priorityUntil;
            bond.priorityTarget = target;
            bond.priorityUntil = now + 300;
            // Renewing the same tag must not repeatedly cancel a minion's warmup or dash.
            if (changed) bond.commandVersion++;
        }
        public static bool ValidEnemy(Pawn owner, Thing target) => SummonerControl.CanEngage(owner, target);
        public static Thing OrderedTarget(Pawn owner) => SummonerControl.OrderedTarget(owner);
        public static Thing PickTarget(Pawn owner, Vector3 from, SummonedMinionSettings props, Thing current, Thing excluded = null)
        {
            if (!CanCommand(owner) || props == null || SummonerControl.GetMode(owner) == SummonControlMode.Passive) return null;
            // Minions cannot see or shoot through walls, so only acquire targets visible from
            // the minion itself. Owner-based sight made followers lock a target behind a wall
            // and grind against it because they could not path around.
            IntVec3 eye = from.ToIntVec3();
            if (!eye.InBounds(owner.Map)) eye = owner.Position;
            bool Within(Thing t) => t != null && t != excluded && SummonerControl.CanEngage(owner, t, props.controlRange) &&
                GenSight.LineOfSight(eye, t.Position, owner.Map, true);
            Thing ordered = OrderedTarget(owner);
            if (Within(ordered)) return ordered;
            SummonBond bond = World?.BondFor(owner);
            if (bond != null && Find.TickManager.TicksGame < bond.priorityUntil && Within(bond.priorityTarget)) return bond.priorityTarget;
            if (Within(current)) return current;
            Thing nearest = null;
            float best = float.MaxValue;
            foreach (Thing p in SummonerControl.HostileCandidates(owner))
            {
                if (p == excluded || !SummonerControl.CanAutoTarget(owner, p, props.controlRange) ||
                    (p.Position - owner.Position).LengthHorizontalSquared > props.autoAcquireRange * props.autoAcquireRange ||
                    !GenSight.LineOfSight(eye, p.Position, owner.Map, true)) continue;
                float dist = (p.DrawPos - from).Yto0().sqrMagnitude;
                if (dist < best) { best = dist; nearest = p; }
            }
            return nearest;
        }
        public static bool ClearCell(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map) || cell.Fogged(map) || !cell.Walkable(map)) return false;
            if (cell.GetEdifice(map) is Building_Door door && !door.Open) return false;
            return cell.GetTerrain(map)?.passability != Traversability.Impassable;
        }
        public static bool StepAllowed(Map map, IntVec3 a, IntVec3 b)
        {
            if (!ClearCell(map, b)) return false;
            int dx = b.x - a.x, dz = b.z - a.z;
            return Math.Abs(dx) <= 1 && Math.Abs(dz) <= 1 &&
                (dx == 0 || dz == 0 || ClearCell(map, a + new IntVec3(dx, 0, 0)) && ClearCell(map, a + new IntVec3(0, 0, dz)));
        }
        public static IntVec3 NextStep(Map map, IntVec3 start, IntVec3 goal)
        {
            if (start == goal) return start;
            IntVec3 direct = start + new IntVec3(Math.Sign(goal.x - start.x), 0, Math.Sign(goal.z - start.z));
            IntVec3 scan = start;
            bool clear = true;
            while (scan != goal)
            {
                IntVec3 next = scan + new IntVec3(Math.Sign(goal.x - scan.x), 0, Math.Sign(goal.z - scan.z));
                if (!StepAllowed(map, scan, next)) { clear = false; break; }
                scan = next;
            }
            if (clear) return direct;
            // Local ground navigation, without pawn jobs, reservations, targets or caravan bodies.
            // The budget covers a roughly 28-cell radius, matching minion control and recall
            // ranges; the old 700-cell cap failed around base walls and made followers stall.
            var queue = new Queue<IntVec3>();
            var first = new Dictionary<IntVec3, IntVec3> { [start] = start };
            IntVec3 closest = start;
            int bestDistance = (start - goal).LengthHorizontalSquared;
            queue.Enqueue(start);
            while (queue.Count > 0 && first.Count < 2400)
            {
                IntVec3 p = queue.Dequeue();
                foreach (IntVec3 d in GenAdj.AdjacentCells)
                {
                    IntVec3 next = p + d;
                    if (first.ContainsKey(next) || !StepAllowed(map, p, next)) continue;
                    first[next] = p == start ? next : first[p];
                    int distance = (next - goal).LengthHorizontalSquared;
                    if (distance < bestDistance) { bestDistance = distance; closest = next; }
                    if (next == goal || (next - goal).LengthHorizontalSquared <= 1) return first[next];
                    queue.Enqueue(next);
                }
            }
            return first[closest];
        }
    }
    // No IAttackTarget and no Pawn health; both targeting and accidental area damage are excluded.
    public class SummonedSlime : Thing, ISummonedSource
    {
        private Pawn owner;
        private int slotId;
        private Thing target, unreachableTarget;
        private Vector3 hopStart, hopEnd;
        private int hopStartTick, hopEndTick, nextHopTick, stuckSince, unreachableUntil;
        private int lastCommandVersion = -1;
        private GlowGrid accessoryLightGrid;
        private int accessoryLightHandle;
        private IntVec3 accessoryLightCell = IntVec3.Invalid;
        public bool HasAccessoryLight => accessoryLightGrid != null;
        public Pawn Owner => owner;
        public ThingDef WeaponDef => Slot?.weaponDef;
        public virtual Thing CombatTarget => target;
        public int SlotId => slotId;
        private SummonedMinionSettings Props => def.GetModExtension<SummonedMinionSettings>();
        public void Bind(Pawn pawn, int id) { owner = pawn; slotId = id; }
        private SummonSlot Slot => SummonerUtility.World?.BondFor(owner)?.slots.FirstOrDefault(s => s.id == slotId && s.visual == this);
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override void SpawnSetup(Map map, bool respawningAfterLoad = false)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad)
            {
                hopStart = hopEnd = Position.ToVector3Shifted();
                nextHopTick = Find.TickManager.TicksGame + slotId % 12;
            }
        }
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed) => absorbed = true;
        public void SynchronizeAccessoryLight()
        {
            SummonerAccessorySettings settings = SummonerAccessoryUtility.LightConfig(owner);
            if (!Spawned || owner?.Spawned != true || owner.Dead || owner.Map != Map || settings?.minionLight != true)
            { ReleaseAccessoryLight(); return; }
            if (accessoryLightGrid == Map.glowGrid && accessoryLightCell == Position) return;
            ReleaseAccessoryLight();
            accessoryLightHandle = Map.glowGrid.RegisterCustomGlower(Position, settings.lightRadius, settings.lightColor);
            accessoryLightGrid = Map.glowGrid; accessoryLightCell = Position;
        }
        public void ReleaseAccessoryLight()
        {
            GlowGrid previous = accessoryLightGrid; int handle = accessoryLightHandle;
            accessoryLightGrid = null; accessoryLightHandle = 0; accessoryLightCell = IntVec3.Invalid;
            previous?.DeregisterCustomGlower(handle);
        }
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        { ReleaseAccessoryLight(); base.DeSpawn(mode); }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        { ReleaseAccessoryLight(); base.Destroy(mode); }
        public override Vector3 DrawPos
        {
            get
            {
                int now = Find.TickManager?.TicksGame ?? 0;
                float t = hopEndTick > hopStartTick ? Mathf.Clamp01((now - hopStartTick) / (float)(hopEndTick - hopStartTick)) : 1f;
                Vector3 pos = Vector3.Lerp(hopStart, hopEnd, t);
                pos.z += Mathf.Sin(t * Mathf.PI) * Props.hopHeight;
                pos.y = def.Altitude;
                return pos;
            }
        }
        protected override void Tick()
        {
            SummonSlot slot = Slot;
            if (slot == null || !SummonerUtility.CanCommand(owner) || owner.Map != Map) { Destroy(); return; }
            SynchronizeAccessoryLight();
            int now = Find.TickManager.TicksGame;
            int commandVersion = SummonerControl.CommandVersion(owner);
            if (commandVersion != lastCommandVersion)
            {
                lastCommandVersion = commandVersion; unreachableTarget = null; unreachableUntil = 0;
                target = SummonerUtility.PickTarget(owner, hopEnd, Props, null);
                nextHopTick = Math.Min(nextHopTick, now);
            }
            if (!SummonerControl.CanEngage(owner, target, Props.controlRange)) target = null;
            if ((Position - owner.Position).LengthHorizontalSquared > Props.recallRange * Props.recallRange) Recall(now);
            if (now < hopEndTick)
            {
                float t = Mathf.Clamp01((now - hopStartTick) / (float)Math.Max(1, hopEndTick - hopStartTick));
                IntVec3 cell = Vector3.Lerp(hopStart, hopEnd, t).ToIntVec3();
                // If a door closes or a wall is built, cancel the hop at its last free cell.
                if (cell != Position && !SummonerUtility.StepAllowed(Map, Position, cell))
                { hopStart = hopEnd = Position.ToVector3Shifted(); hopEndTick = now; }
                else if (cell != Position) Position = cell;
                return;
            }
            if (now < nextHopTick) return;
            target = SummonerUtility.PickTarget(owner, hopEnd, Props, target, now < unreachableUntil ? unreachableTarget : null);
            if (SummonerUtility.ValidEnemy(owner, target) && now >= slot.nextAttackTick &&
                (target.DrawPos - Position.ToVector3Shifted()).Yto0().sqrMagnitude <= Props.contactRange * Props.contactRange &&
                GenSight.LineOfSight(Position, target.Position, Map, true) &&
                ContactClear(target.Position))
            {
                slot.nextAttackTick = now + Math.Max(1, Props.attackCooldownTicks);
                float baseDamage = Props.damage * SummonerUtility.DamageFactor(owner);
                SummonCombat.ContactHit(owner, this, slot.weaponDef, target, Props.damageDef, baseDamage, Props.armorPenetration);
            }
            bool attacking = target?.Spawned == true;
            IntVec3 destination = attacking ? target.Position : owner.Position + GenAdj.AdjacentCells[slotId % 8];
            // A turret/building occupies an unwalkable cell. Navigate to its neighbor instead of discarding the target.
            if (!attacking && !SummonerUtility.ClearCell(Map, destination)) destination = owner.Position;
            IntVec3 step = SummonerUtility.NextStep(Map, Position, destination);
            if (step == Position && target != null && (target.DrawPos - Position.ToVector3Shifted()).Yto0().sqrMagnitude > Props.contactRange * Props.contactRange)
            {
                if (stuckSince == 0) stuckSince = now;
                // Give up quickly instead of grinding against a wall for three seconds. An
                // explicitly ordered target is retried after the unreachable window.
                if (now - stuckSince > 60)
                {
                    unreachableTarget = target; unreachableUntil = now + 180;
                    target = null; stuckSince = 0; nextHopTick = now + 30;
                    return;
                }
            }
            else if (step == Position && target == null && (Position - owner.Position).LengthHorizontalSquared > 16)
            {
                if (stuckSince == 0) stuckSince = now;
                if (now - stuckSince > 90) { Recall(now); return; }
            }
            else stuckSince = 0;
            if (step == Position && target == null && now % 97 > 24) { nextHopTick = now + 20; return; }
            hopStart = Position.ToVector3Shifted(); hopEnd = step.ToVector3Shifted();
            hopStartTick = now;
            hopEndTick = now + Math.Max(8, Props.hopTicks);
            nextHopTick = hopEndTick + (target != null ? 3 : 10);
        }
        private void Recall(int now)
        {
            target = null; Position = owner.Position;
            hopStart = hopEnd = Position.ToVector3Shifted();
            hopStartTick = hopEndTick = now; nextHopTick = now + 12; stuckSince = 0;
        }
        private bool ContactClear(IntVec3 end)
        {
            int dx = Math.Sign(end.x - Position.x), dz = Math.Sign(end.z - Position.z);
            return dx == 0 || dz == 0 || SummonerUtility.ClearCell(Map, Position + new IntVec3(dx, 0, 0)) &&
                SummonerUtility.ClearCell(Map, Position + new IntVec3(0, 0, dz));
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (owner?.Spawned != true || owner.Map != Map || Position.Fogged(Map)) return;
            int now = Find.TickManager.TicksGame;
            float phase = hopEndTick > hopStartTick ? Mathf.Clamp01((now - hopStartTick) / (float)(hopEndTick - hopStartTick)) : 1f;
            float stretch = Mathf.Sin(phase * Mathf.PI) * .16f;
            float land = phase > .82f ? Mathf.Sin((phase - .82f) / .18f * Mathf.PI) * .13f : 0f;
            Vector2 size = def.graphicData.drawSize;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(DrawPos, Quaternion.identity,
                new Vector3(size.x * (1f - stretch + land), 1f, size.y * (1f + stretch - land))), Graphic.MatSingle, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "summonOwner"); Scribe_References.Look(ref target, "summonTarget");
            Scribe_References.Look(ref unreachableTarget, "unreachableTarget"); Scribe_Values.Look(ref unreachableUntil, "unreachableUntil");
            Scribe_Values.Look(ref slotId, "summonSlotId");
            Scribe_Values.Look(ref hopStart, "hopStart"); Scribe_Values.Look(ref hopEnd, "hopEnd");
            Scribe_Values.Look(ref hopStartTick, "hopStartTick"); Scribe_Values.Look(ref hopEndTick, "hopEndTick");
            Scribe_Values.Look(ref nextHopTick, "nextHopTick"); Scribe_Values.Look(ref stuckSince, "stuckSince");
        }
    }
    [StaticConstructorOnStartup]
    internal static class SummonerCommands
    {
        static SummonerCommands()
        {
            new Harmony("cross.rimcalamity.summoner.commands").Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.GetGizmos)),
                postfix: new HarmonyMethod(typeof(SummonerCommands), nameof(AfterGizmos)));
        }
        private static void AfterGizmos(Pawn __instance, ref IEnumerable<Gizmo> __result) => __result = Append(__instance, __result);
        private static IEnumerable<Gizmo> Append(Pawn pawn, IEnumerable<Gizmo> original)
        {
            foreach (Gizmo gizmo in original) yield return gizmo;
            if (pawn.Faction != Faction.OfPlayer || !pawn.RaceProps.Humanlike) yield break;
            ThingWithComps staff = pawn.equipment?.Primary;
            SummonStaffSettings props = staff?.def.GetModExtension<SummonStaffSettings>();
            int count = SummonerUtility.Count(pawn);
            if (props?.minion != null)
            {
                var summon = new Command_Action
                {
                    defaultLabel = "RC_SummonCompanionLabel".Translate(props.minion.label, count, SummonerUtility.Capacity(pawn)),
                    defaultDesc = "RC_SummonCompanionDescription".Translate(),
                    icon = staff.def.uiIcon, groupable = false,
                    action = () => SummonerUtility.World?.TrySummon(pawn, staff.def)
                };
                if (!SummonerUtility.CanCommand(pawn)) summon.Disable("RC_SummonUnavailable".Translate());
                else if (count >= SummonerUtility.Capacity(pawn)) summon.Disable("RC_SummonNoFreeSlot".Translate());
                else if (Find.TickManager.TicksGame < (SummonerUtility.World?.BondFor(pawn)?.nextSummonTick ?? 0))
                    summon.Disable("RC_SummonCoolingDown".Translate());
                yield return summon;
            }
            if (count > 0)
                yield return new Command_Action
                {
                    defaultLabel = "RC_DismissSummons".Translate(count),
                    defaultDesc = "RC_DismissSummonsDescription".Translate(),
                    icon = DefDatabase<ThingDef>.GetNamed("RC_SlimeStaff").uiIcon,
                    groupable = false, action = () => SummonerUtility.World?.Dismiss(pawn)
                };
        }
    }
}
