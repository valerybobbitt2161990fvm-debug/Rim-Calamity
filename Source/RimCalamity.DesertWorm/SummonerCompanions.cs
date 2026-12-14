using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using RimCalamity.Framework.Summoning;

namespace RimCalamity
{
    public sealed class CompanionSettings : SummonedMinionSettings
    {
        public string kind;
        public ThingDef projectile;
        public float speed = 4f, fireRange = 10f, preferredRange = 6f;
        public int warmupTicks = 18;
        public float supportRange = 3f, orbitRadius = 1.4f, dashSpeed = 14f;
        public int dashTicks = 20, shatterAfterHits = 4, regenerateTicks = 90;
        public float guardDamageFactor = 2f;
    }
    public sealed class CompanionWardSettings : DefModExtension
    {
        public string kind;
        public float armorPerUnit = .02f, armorLimit = .2f, healPerSecond = .15f, healingLimit = .6f;
    }
    public static class CompanionUtility
    {
        public static int ActiveSupport(Pawn owner, string kind)
        {
            if (!SummonerUtility.CanCommand(owner)) return 0;
            return SummonerUtility.World?.BondFor(owner)?.slots.Count(s => s.defensiveMode &&
                s.visual is SummonedCompanion c && c.Spawned && c.Map == owner.Map && c.Config.kind == kind &&
                c.RegeneratingUntil <= Find.TickManager.TicksGame &&
                (c.Position - owner.Position).LengthHorizontalSquared <= c.Config.supportRange * c.Config.supportRange &&
                GenSight.LineOfSight(c.Position, owner.Position, owner.Map, true)) ?? 0;
        }
        public static void RefreshSupport(Pawn owner)
        {
            if (owner?.health == null) return;
            foreach (string name in new[] { "RC_WulfrumSupport", "RC_BrittleStarGuard" })
            {
                var d = DefDatabase<HediffDef>.GetNamedSilentFail(name);
                if (d == null) continue;
                var h = owner.health.hediffSet.GetFirstHediffOfDef(d);
                int count = ActiveSupport(owner, d.GetModExtension<CompanionWardSettings>().kind);
                if (count > 0 && h == null) owner.health.AddHediff(d);
                else if (count == 0 && h != null) owner.health.RemoveHediff(h);
            }
        }
        public static void SetMode(Pawn owner, string kind, bool defensive)
        {
            var bond = SummonerUtility.World?.BondFor(owner);
            if (bond == null) return;
            foreach (var s in bond.slots)
                if (s.minionDef?.GetModExtension<CompanionSettings>()?.kind == kind)
                { s.defensiveMode = defensive; (s.visual as SummonedCompanion)?.CancelAttack(); }
            RefreshSupport(owner);
        }
    }
    public sealed class Hediff_CompanionWard : Hediff
    {
        private int nextHealTick;
        public override void PostAdd(DamageInfo? dinfo) { base.PostAdd(dinfo); nextHealTick = Find.TickManager.TicksGame + 60; }
        private CompanionWardSettings Config => def.GetModExtension<CompanionWardSettings>();
        public int ActiveCount => CompanionUtility.ActiveSupport(pawn, Config.kind);
        public override bool ShouldRemove => base.ShouldRemove || ActiveCount == 0;
        public override HediffStage CurStage => new HediffStage
        {
            statOffsets = new List<StatModifier>
            {
                new StatModifier { stat = StatDefOf.ArmorRating_Sharp, value = Math.Min(Config.armorLimit, ActiveCount * Config.armorPerUnit) },
                new StatModifier { stat = StatDefOf.ArmorRating_Blunt, value = Math.Min(Config.armorLimit, ActiveCount * Config.armorPerUnit) }
            }
        };
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextHealTick) return;
            nextHealTick = now + 60;
            float healing = Math.Min(Config.healingLimit, ActiveCount * Config.healPerSecond);
            if (healing <= 0 || !SummonerUtility.CanCommand(pawn)) return;
            var injury = pawn.health.hediffSet.hediffs.OfType<Hediff_Injury>()
                .Where(i => !i.IsPermanent() && i.Severity > 0).OrderByDescending(i => i.Severity).FirstOrDefault();
            injury?.Heal(Math.Min(injury.Severity, healing));
        }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref nextHealTick, "rcWardNextHealTick"); }
    }
    public sealed class SummonedCompanion : SummonedSlime
    {
        private Vector3 position, dashDirection;
        private bool initialized;
        private Thing target;
        private int shotAt, lastShot, dashUntil, regenerationUntil, hitsSinceRegeneration;
        private int nextSearch, lastCommandVersion = -1;
        private List<int> dashHits = new();
        private IntVec3 waypoint = IntVec3.Invalid;
        private int nextPathTick, blockedSince, unreachableUntil;
        private Thing unreachableTarget;
        public CompanionSettings Config => def.GetModExtension<CompanionSettings>();
        public int RegeneratingUntil => regenerationUntil;
        public override Thing CombatTarget => target;
        public bool Defensive => CompanionSlot?.defensiveMode == true;
        private SummonSlot CompanionSlot => SummonerUtility.World?.BondFor(Owner)?.slots.FirstOrDefault(s => s.id == SlotId && s.visual == this);
        public override void SpawnSetup(Map map, bool respawningAfterLoad = false)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad || !initialized) { position = Position.ToVector3Shifted(); initialized = true; }
        }
        public void CancelAttack() { target = null; shotAt = 0; dashUntil = 0; nextSearch = 0; dashHits.Clear(); waypoint = IntVec3.Invalid; nextPathTick = 0; blockedSince = 0; }
        public override Vector3 DrawPos
        {
            get
            {
                Vector3 p = position;
                p.y = def.Altitude;
                p.z += .14f + .06f * Mathf.Sin(((Find.TickManager?.TicksGame ?? 0) + SlotId * 9) * .09f);
                return p;
            }
        }
        protected override void Tick()
        {
            var slot = CompanionSlot;
            if (slot == null || !SummonerUtility.CanCommand(Owner) || Owner.Map != Map) { Destroy(); return; }
            SynchronizeAccessoryLight();
            int now = Find.TickManager.TicksGame;
            int commandVersion = SummonerControl.CommandVersion(Owner);
            if (commandVersion != lastCommandVersion)
            { lastCommandVersion = commandVersion; CancelAttack(); }
            if (target != null && !SummonerControl.CanEngage(Owner, target, Config.controlRange))
            { target = null; shotAt = 0; dashUntil = 0; }
            if ((Position - Owner.Position).LengthHorizontalSquared > Config.recallRange * Config.recallRange)
            { position = Owner.Position.ToVector3Shifted(); Position = Owner.Position; CancelAttack(); }
            if (now < regenerationUntil) { MoveFollow(Owner.Position.ToVector3Shifted(), Config.speed); return; }
            if (Defensive)
            {
                float angle = (now * (Config.kind == "Star" ? 2.8f : .7f) + SlotId * 137f) * Mathf.Deg2Rad;
                Vector3 desired = FreePointNear(
                    Owner.Position.ToVector3Shifted() + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * Config.orbitRadius,
                    Config.orbitRadius);
                MoveFollow(desired, Config.speed);
                if (Config.kind == "Star" && now >= slot.nextAttackTick && now >= nextSearch &&
                    SummonerControl.GetMode(Owner) != SummonControlMode.Passive)
                {
                    nextSearch = now + 12;
                    Thing victim = SummonCombat.Pick(Owner, position, Config.contactRange);
                    if (victim != null)
                    {
                        slot.nextAttackTick = now + Config.attackCooldownTicks;
                        Strike(victim, Config.guardDamageFactor); lastShot = now;
                    }
                }
                return;
            }
            if (Config.kind == "Star" && now < dashUntil) { Dash(now); return; }
            if (now >= nextSearch)
            {
                nextSearch = now + 12;
                Thing next = SummonerUtility.PickTarget(Owner, position, Config, target,
                    now < unreachableUntil ? unreachableTarget : null);
                if (next != target) { target = next; shotAt = 0; }
            }
            if (!SummonerControl.CanEngage(Owner, target, Config.controlRange))
            {
                shotAt = 0;
                Vector3 idle = FreePointNear(
                    Owner.Position.ToVector3Shifted() + new Vector3(Mathf.Cos(SlotId * 2.4f), 0, Mathf.Sin(SlotId * 2.4f)) * 1.4f,
                    1.4f);
                MoveFollow(idle, Config.speed);
                return;
            }
            float dist = (target.DrawPos - position).Yto0().magnitude;
            SummonCombat.Face(this, target.DrawPos);
            bool canAttack = dist <= Config.fireRange && GenSight.LineOfSight(Position, target.Position, Map, true);
            if (canAttack && now >= slot.nextAttackTick)
            {
                if (shotAt == 0) shotAt = now + Config.warmupTicks;
                if (now >= shotAt)
                {
                    shotAt = 0; lastShot = now; slot.nextAttackTick = now + Config.attackCooldownTicks;
                    if (Config.kind == "Star")
                    { dashDirection = (target.DrawPos - position).Yto0().normalized; dashUntil = now + Config.dashTicks; dashHits.Clear(); }
                    else SummonProjectile.Fire(this, Owner, slot.weaponDef, Config.projectile, target);
                }
                return;
            }
            if (!canAttack) shotAt = 0;
            if (dist > Config.preferredRange || !canAttack)
            {
                Vector3 away = (Owner.Position.ToVector3Shifted() - target.DrawPos).Yto0().normalized;
                Vector3 desired = target.Position.ToVector3Shifted() + away * Config.preferredRange;
                if (!canAttack) desired = target.Position.ToVector3Shifted();
                MoveToward(desired, Config.speed);
                // A target that stays blocked for a second is most likely behind a wall;
                // stop committing and retry after the unreachable window instead of grinding.
                if (blockedSince > 0 && now - blockedSince > 60)
                {
                    unreachableTarget = target; unreachableUntil = now + 180;
                    target = null; shotAt = 0; nextSearch = now + 90; blockedSince = 0;
                }
            }
        }
        private void MoveToward(Vector3 desired, float speed)
        {
            desired.y = 0;
            Vector3 next = Vector3.MoveTowards(position.Yto0(), desired, speed / 60f);
            IntVec3 cell = next.ToIntVec3();
            if (!cell.InBounds(Map)) return;
            if (!SummonerUtility.ClearCell(Map, cell) || cell != Position && !SummonerUtility.StepAllowed(Map, Position, cell))
            {
                // Cache the detour waypoint. Re-running the local search every tick was both
                // expensive and jittery; a waypoint is kept until reached, blocked or stale.
                int now = Find.TickManager.TicksGame;
                if (!waypoint.IsValid || (waypoint.ToVector3Shifted() - position).Yto0().sqrMagnitude < .02f ||
                    !SummonerUtility.ClearCell(Map, waypoint))
                {
                    if (now < nextPathTick) return;
                    IntVec3 goal = desired.ToIntVec3();
                    if (!goal.InBounds(Map)) return;
                    nextPathTick = now + 6;
                    waypoint = SummonerUtility.NextStep(Map, Position, goal);
                    if (waypoint == Position)
                    {
                        waypoint = IntVec3.Invalid; nextPathTick = now + 12;
                        if (blockedSince == 0) blockedSince = now;
                        return;
                    }
                }
                next = Vector3.MoveTowards(position.Yto0(), waypoint.ToVector3Shifted(), speed / 60f); cell = next.ToIntVec3();
                if (!cell.InBounds(Map) || !SummonerUtility.ClearCell(Map, cell) ||
                    cell != Position && !SummonerUtility.StepAllowed(Map, Position, cell))
                {
                    // The cached waypoint became a diagonal across a corner. Re-path instead
                    // of retrying the same illegal step forever at the wall.
                    waypoint = IntVec3.Invalid;
                    nextPathTick = now + 6;
                    if (blockedSince == 0) blockedSince = now;
                    return;
                }
            }
            if (target == null) SummonCombat.Face(this, desired);
            position = next; if (cell != Position) Position = cell;
            blockedSince = 0;
        }

        // Idle and guard points can land inside walls when the owner stands in a
        // doorway or a 1-wide corridor; pick a clear point around the owner instead.
        private Vector3 FreePointNear(Vector3 desired, float radius)
        {
            desired.y = 0;
            if (SummonerUtility.ClearCell(Map, desired.ToIntVec3())) return desired;
            radius = Mathf.Max(.5f, radius);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4f + SlotId;
                Vector3 candidate = Owner.Position.ToVector3Shifted() +
                    new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
                if (SummonerUtility.ClearCell(Map, candidate.ToIntVec3())) return candidate;
            }
            return Owner.Position.ToVector3Shifted();
        }

        // Follow and guard movement ignore wall collision: these are invulnerable
        // spirit companions and may phase through terrain to keep up with the owner.
        // Combat pursuit still uses MoveToward, and every strike checks line of sight,
        // so a wall never lets a summon damage someone on the other side.
        private void MoveFollow(Vector3 desired, float speed)
        {
            desired.y = 0;
            Vector3 next = Vector3.MoveTowards(position.Yto0(), desired, speed / 60f);
            IntVec3 cell = next.ToIntVec3();
            if (!cell.InBounds(Map)) return;
            position = next;
            // Publish only a cell the map accepts. While crossing a wall the visible
            // position moves ahead and the map cell catches up on the far side.
            if (SummonerUtility.ClearCell(Map, cell)) Position = cell;
            waypoint = IntVec3.Invalid;
            nextPathTick = 0;
            blockedSince = 0;
        }
        private void Dash(int now)
        {
            Vector3 start = position, end = position + dashDirection * (Config.dashSpeed / 60f);
            int samples = Math.Max(1, Mathf.CeilToInt((end - start).magnitude / .18f));
            for (int i = 1; i <= samples; i++)
            {
                Vector3 next = Vector3.Lerp(start, end, i / (float)samples); var cell = next.ToIntVec3();
                if (!cell.InBounds(Map) || !SummonerUtility.ClearCell(Map, cell) || cell != Position && !SummonerUtility.StepAllowed(Map, Position, cell))
                { dashUntil = now; break; }
                position = next; Position = cell;
                foreach (var victim in GenRadial.RadialDistinctThingsAround(cell, Map, Config.contactRange, true).ToArray())
                {
                    if (!SummonerControl.CanEngage(Owner, victim, Config.controlRange)) continue;
                    var identity = SummonerWhipWorld.Identity(victim);
                    if (identity == null || dashHits.Contains(identity.thingIDNumber)) continue;
                    dashHits.Add(identity.thingIDNumber);
                    if (Strike(victim, 1f) <= 0) continue;
                    if (++hitsSinceRegeneration >= Config.shatterAfterHits)
                    {
                        hitsSinceRegeneration = 0; regenerationUntil = now + Config.regenerateTicks; dashUntil = now;
                        FleckMaker.ThrowDustPuff(DrawPos, Map, .6f); return;
                    }
                }
            }
        }
        private float Strike(Thing victim, float factor) => SummonCombat.ContactHit(Owner, this, WeaponDef, victim,
            Config.damageDef, Config.damage * SummonerUtility.DamageFactor(Owner) * factor, Config.armorPenetration);
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Owner?.Spawned != true || Position.Fogged(Map)) return;
            int now = Find.TickManager.TicksGame;
            float sizeFactor = now < regenerationUntil ? .22f : 1f;
            float pulse = now - lastShot < 8 ? .08f * (1f - (now - lastShot) / 8f) : 0;
            Vector2 size = def.graphicData.drawSize * (sizeFactor + pulse);
            bool mirror = Rotation == Rot4.West && Graphic.WestFlipped;
            float angle = Config.kind == "Hawk" ? Rotation.AsAngle - 90f : Config.kind == "Star" ? (now * (Defensive ? 4f : 7f) + SlotId * 39f) % 360 : 0;
            Graphics.DrawMesh(mirror ? MeshPool.plane10Flip : MeshPool.plane10, Matrix4x4.TRS(DrawPos,
                Quaternion.AngleAxis(angle, Vector3.up), new Vector3(size.x, 1f, size.y)), Graphic.MatAt(Rotation, this), 0);
            if (Defensive && Config.kind == "Droid" && (Position - Owner.Position).LengthHorizontalSquared <= Config.supportRange * Config.supportRange)
                GenDraw.DrawLineBetween(DrawPos, Owner.DrawPos, SimpleColor.Green);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref position, "rcCompanionPosition"); Scribe_Values.Look(ref initialized, "rcCompanionInitialized");
            Scribe_References.Look(ref target, "rcCompanionTarget"); Scribe_Values.Look(ref shotAt, "rcCompanionShotAt");
            Scribe_Values.Look(ref lastShot, "rcCompanionLastShot"); Scribe_Values.Look(ref dashUntil, "rcCompanionDashUntil");
            Scribe_Values.Look(ref dashDirection, "rcCompanionDashDirection"); Scribe_Values.Look(ref regenerationUntil, "rcCompanionRegenerationUntil");
            Scribe_Values.Look(ref hitsSinceRegeneration, "rcCompanionHitsSinceRegeneration");
            Scribe_Values.Look(ref nextSearch, "rcCompanionNextSearch");
            Scribe_Collections.Look(ref dashHits, "rcCompanionDashHits", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) dashHits ??= new();
        }
    }
    public sealed class SquirrelSentrySettings : DefModExtension
    {
        public ThingDef projectile;
        public int attackCooldownTicks = 85, warmupTicks = 18;
    }
    public sealed class SummonedSquirrelSentry : Sentry
    {
        private Thing target;
        private int shotAt, lastShot;
        private int nextSearch, lastCommandVersion = -1;
        private SquirrelSentrySettings Config => def.GetModExtension<SquirrelSentrySettings>();
        public Thing CombatTarget => target;
        protected override void TickSentry(SentryRecord record)
        {
            int now = Find.TickManager.TicksGame;
            int commandVersion = SummonerControl.CommandVersion(Owner);
            if (commandVersion != lastCommandVersion)
            { lastCommandVersion = commandVersion; nextSearch = now; target = null; shotAt = 0; }
            if (!SummonerControl.CanEngageSentry(Owner, target)) { target = null; shotAt = 0; }
            if (now >= nextSearch)
            {
                nextSearch = now + 12;
                var next = SummonCombat.Pick(Owner, DrawPos, Definition.attackRange, target, sentry: true);
                if (next != target) { target = next; shotAt = 0; }
            }
            if (target == null) { shotAt = 0; return; }
            SummonCombat.Face(this, target.DrawPos);
            if (!GenSight.LineOfSight(Position, target.Position, Map, true) ||
                (target.DrawPos - DrawPos).Yto0().sqrMagnitude > Definition.attackRange * Definition.attackRange) { target = null; shotAt = 0; return; }
            if (now < record.nextAttackTick) return;
            if (shotAt == 0) shotAt = now + Config.warmupTicks;
            if (now < shotAt) return;
            SummonProjectile.Fire(this, Owner, WeaponDef, Config.projectile, target);
            lastShot = now; shotAt = 0; record.nextAttackTick = now + Config.attackCooldownTicks;
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            int now = Find.TickManager.TicksGame;
            float squash = now - lastShot < 10 ? .1f * (1f - (now - lastShot) / 10f) : 0;
            var size = def.graphicData.drawSize;
            Graphics.DrawMesh(Rotation == Rot4.West && Graphic.WestFlipped ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(DrawPos, Quaternion.identity, new Vector3(size.x * (1f + squash), 1, size.y * (1f - squash))), Graphic.MatAt(Rotation, this), 0);
        }
        public override void ExposeData()
        { base.ExposeData(); Scribe_References.Look(ref target, "rcSquirrelTarget"); Scribe_Values.Look(ref shotAt, "rcSquirrelShotAt"); Scribe_Values.Look(ref lastShot, "rcSquirrelLastShot"); Scribe_Values.Look(ref nextSearch, "rcSquirrelNextSearch"); }
    }
    [StaticConstructorOnStartup]
    internal static class CompanionCommands
    {
        static CompanionCommands() => new Harmony("cross.rimcalamity.companion.commands").Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.GetGizmos)),
            postfix: new HarmonyMethod(typeof(CompanionCommands), nameof(AfterGizmos)));
        private static void AfterGizmos(Pawn __instance, ref IEnumerable<Gizmo> __result) => __result = Append(__instance, __result);
        private static IEnumerable<Gizmo> Append(Pawn pawn, IEnumerable<Gizmo> original)
        {
            foreach (var g in original) yield return g;
            var bond = SummonerUtility.World?.BondFor(pawn);
            if (pawn.Faction != Faction.OfPlayer || bond == null) yield break;
            foreach (string kind in new[] { "Droid", "Star" })
            {
                var matching = bond.slots.Where(s => s.minionDef?.GetModExtension<CompanionSettings>()?.kind == kind).ToList();
                if (matching.Count == 0) continue;
                bool defensive = matching.All(s => s.defensiveMode);
                var cmd = new Command_Toggle
                {
                    defaultLabel = (kind == "Droid" ? "RC_DroidSupportMode" : "RC_StarGuardMode").Translate(),
                    defaultDesc = (kind == "Droid" ? "RC_DroidSupportModeDesc" : "RC_StarGuardModeDesc").Translate(),
                    icon = matching[0].weaponDef.uiIcon, isActive = () => defensive,
                    toggleAction = () => { if (SummonerUtility.CanCommand(pawn)) CompanionUtility.SetMode(pawn, kind, !defensive); }
                };
                if (!SummonerUtility.CanCommand(pawn)) cmd.Disable("RC_SummonUnavailable".Translate());
                yield return cmd;
            }
        }
    }
}
