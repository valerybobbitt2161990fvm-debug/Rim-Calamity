using System.Linq;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class GroundCompanionSettings : SummonedMinionSettings
    {
        public bool leaps;
        public float speed = 4.5f, acceleration = .15f, leapSpeed = 9f, leapRange = 3.5f;
        public int windupTicks = 16, leapTicks = 20;
    }

    // Ground followers remain lightweight Things: no pawn jobs, health, needs or reservations.
    public sealed class SummonedGroundCompanion : SummonedSlime
    {
        private Vector3 position;
        private bool initialized, moving;
        private Thing target, unreachableTarget;
        private int nextSearch, commandVersion = -1, unreachableUntil, stuckSince;
        private int windupAt, leapStarted, leapUntil, lastStrike = -1000, nextPathTick;
        private float runSpeed;
        private IntVec3 waypoint = IntVec3.Invalid;
        public GroundCompanionSettings Config => def.GetModExtension<GroundCompanionSettings>();
        public override Thing CombatTarget => target;
        private SummonSlot ActiveSlot => SummonerUtility.World?.BondFor(Owner)?.slots
            .FirstOrDefault(s => s.id == SlotId && s.visual == this);

        public override void SpawnSetup(Map map, bool respawningAfterLoad = false)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad || !initialized)
            { position = Position.ToVector3Shifted(); initialized = true; }
            nextSearch = Find.TickManager.TicksGame + SlotId % 12;
            commandVersion = -1;
            waypoint = IntVec3.Invalid;
        }

        public override Vector3 DrawPos
        {
            get
            {
                Vector3 result = initialized ? position : Position.ToVector3Shifted();
                int now = Find.TickManager.TicksGame;
                if (Config.leaps && now < leapUntil)
                    result.z += Mathf.Sin(Mathf.Clamp01((now - leapStarted) / (float)Config.leapTicks) * Mathf.PI) * .5f;
                else if (moving)
                    result.z += Config.leaps ? Mathf.Sin(Mathf.Min((now + SlotId * 7) % 24 / 18f, 1f) * Mathf.PI) * .18f
                        : Mathf.Abs(Mathf.Sin((now + SlotId * 7) * .55f)) * .035f;
                result.y = def.Altitude;
                return result;
            }
        }

        protected override void Tick()
        {
            SummonSlot slot = ActiveSlot;
            if (slot == null || !SummonerUtility.CanCommand(Owner) || Owner.Map != Map)
            { Destroy(DestroyMode.Vanish); return; }
            SynchronizeAccessoryLight();
            int now = Find.TickManager.TicksGame;
            moving = false;
            if ((position - Owner.DrawPos).Yto0().sqrMagnitude > Config.recallRange * Config.recallRange)
                Recall();

            // Invalid targets are discarded immediately; a failed search waits for the next budgeted search.
            if (!SummonerControl.CanEngage(Owner, target, Config.controlRange)) SetTarget(null);
            int version = SummonerControl.CommandVersion(Owner);
            if (now >= nextSearch || version != commandVersion)
            {
                if (version != commandVersion) { unreachableTarget = null; unreachableUntil = 0; }
                commandVersion = version;
                nextSearch = now + 12;
                SetTarget(SummonerUtility.PickTarget(Owner, position, Config, target,
                    now < unreachableUntil ? unreachableTarget : null));
            }

            if (target == null)
            {
                CancelAttack();
                IntVec3 follow = Owner.Position + GenAdj.AdjacentCells[Mathf.Abs(SlotId) % GenAdj.AdjacentCells.Length];
                if (!SummonerUtility.ClearCell(Map, follow)) follow = Owner.Position;
                MoveToward(follow, Config.speed, now);
                return;
            }

            SummonCombat.Face(this, target.DrawPos);
            bool contact = CanTouch(target);
            if (!Config.leaps)
            {
                if (contact)
                {
                    runSpeed = 0f;
                    if (now >= slot.nextAttackTick) Strike(slot, now);
                }
                else
                {
                    runSpeed = Mathf.MoveTowards(runSpeed, Config.speed, Config.acceleration);
                    MoveToward(target.Position, runSpeed, now);
                }
                return;
            }

            // Puff warriors crouch, then make one short committed leap. They never hit once per animation frame.
            if (leapUntil > 0)
            {
                if (now >= leapUntil)
                { CancelAttack(); slot.nextAttackTick = Mathf.Max(slot.nextAttackTick, now + 20); }
                else
                {
                    if (contact) { Strike(slot, now); CancelAttack(); }
                    else MoveToward(target.Position, Config.leapSpeed, now);
                    return;
                }
            }
            if (windupAt > 0)
            {
                if (now >= windupAt)
                { windupAt = 0; leapStarted = now; leapUntil = now + Config.leapTicks; }
                return;
            }
            float distance = (target.DrawPos - position).Yto0().sqrMagnitude;
            if (now >= slot.nextAttackTick && distance <= Config.leapRange * Config.leapRange &&
                GenSight.LineOfSight(Position, target.Position, Map, true))
            { windupAt = now + Config.windupTicks; return; }
            if (!contact && (now + SlotId * 7) % 24 < 18) MoveToward(target.Position, Config.speed, now);
        }

        private void SetTarget(Thing next)
        {
            if (target == next) return;
            target = next;
            CancelAttack();
            waypoint = IntVec3.Invalid;
            nextPathTick = 0;
            stuckSince = 0;
        }

        private void CancelAttack() { windupAt = leapUntil = 0; }

        private bool CanTouch(Thing victim)
        {
            if (!SummonerControl.CanEngage(Owner, victim, Config.controlRange) ||
                (victim.DrawPos - position).Yto0().sqrMagnitude > Config.contactRange * Config.contactRange ||
                !GenSight.LineOfSight(Position, victim.Position, Map, true)) return false;
            int dx = victim.Position.x - Position.x, dz = victim.Position.z - Position.z;
            return dx == 0 || dz == 0 || (Mathf.Abs(dx) == 1 && Mathf.Abs(dz) == 1 &&
                SummonerUtility.ClearCell(Map, Position + new IntVec3(dx, 0, 0)) &&
                SummonerUtility.ClearCell(Map, Position + new IntVec3(0, 0, dz)));
        }

        private void Strike(SummonSlot slot, int now)
        {
            slot.nextAttackTick = now + Config.attackCooldownTicks;
            lastStrike = now;
            SummonCombat.ContactHit(Owner, this, WeaponDef, target, Config.damageDef,
                Config.damage * SummonerUtility.DamageFactor(Owner), Config.armorPenetration);
        }

        private void MoveToward(IntVec3 goal, float speed, int now)
        {
            if (!goal.InBounds(Map)) return;
            Vector3 goalCenter = goal.ToVector3Shifted();
            if ((goalCenter - position).Yto0().sqrMagnitude < .025f)
            { waypoint = IntVec3.Invalid; runSpeed = 0f; stuckSince = 0; return; }
            // A closed door may separate an idle companion from its owner without exceeding recallRange.
            // Only following can use this recovery; a blocked combat target must still be abandoned normally.
            if (target == null && stuckSince != 0 && now - stuckSince >= 90)
            { Recall(); return; }
            if (!waypoint.IsValid || (waypoint.ToVector3Shifted() - position).Yto0().sqrMagnitude < .015f ||
                !SummonerUtility.ClearCell(Map, waypoint))
            {
                if (now < nextPathTick) return;
                // Bounded local navigation is requested at cell boundaries, never every movement tick.
                nextPathTick = now + 8;
                waypoint = SummonerUtility.NextStep(Map, Position, goal);
                if (waypoint == Position && Position != goal)
                {
                    waypoint = IntVec3.Invalid;
                    nextPathTick = now + 24;
                    if (stuckSince == 0) stuckSince = now;
                    if (target != null)
                    {
                        // Abandon a blocked target after one second instead of two, and
                        // retry it after the shorter unreachable window.
                        if (now - stuckSince >= 60)
                        { unreachableTarget = target; unreachableUntil = now + 120; SetTarget(null); }
                    }
                    return;
                }
            }
            Vector3 destination = waypoint.ToVector3Shifted();
            Vector3 next = Vector3.MoveTowards(position, destination, Mathf.Max(.1f, speed) / 60f);
            IntVec3 nextCell = next.ToIntVec3();
            if (!SummonerUtility.ClearCell(Map, nextCell) || nextCell != Position &&
                !SummonerUtility.StepAllowed(Map, Position, nextCell))
            { waypoint = IntVec3.Invalid; nextPathTick = now + 16; return; }
            Vector3 direction = next - position;
            if (direction.sqrMagnitude > .00001f)
            { SummonCombat.Face(this, Position.ToVector3Shifted() + direction.normalized); moving = true; stuckSince = 0; }
            position = next;
            Position = nextCell;
        }

        private void Recall()
        {
            IntVec3 destination = Owner.Position;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Owner.Position, 2f, true))
                if (SummonerUtility.ClearCell(Map, cell)) { destination = cell; break; }
            Position = destination;
            position = destination.ToVector3Shifted();
            SetTarget(null);
            waypoint = IntVec3.Invalid;
            nextPathTick = stuckSince = 0;
            unreachableTarget = null;
            unreachableUntil = 0;
            CancelAttack();
            runSpeed = 0f;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Owner?.Spawned != true || Position.Fogged(Map)) return;
            int now = Find.TickManager.TicksGame;
            Vector2 size = def.graphicData.drawSize;
            float angle = 0f;
            if (windupAt > now)
            { size.x *= 1.12f; size.y *= .85f; }
            else if (Config.leaps && now < leapUntil)
                angle = 360f * (now - leapStarted) / Config.leapTicks * (Rotation == Rot4.West ? 1f : -1f);
            else if (!Config.leaps && moving) angle = Mathf.Sin(now * .55f) * 3f;
            if (now - lastStrike < 8)
            { size.x *= 1.08f; size.y *= .93f; }
            bool mirror = Rotation == Rot4.West && Graphic.WestFlipped;
            Graphics.DrawMesh(mirror ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(DrawPos, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(size.x, 1f, size.y)),
                Graphic.MatAt(Rotation, this), 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref position, "rcGroundPosition");
            Scribe_Values.Look(ref initialized, "rcGroundInitialized");
            Scribe_References.Look(ref target, "rcGroundTarget");
            Scribe_References.Look(ref unreachableTarget, "rcGroundUnreachable");
            Scribe_Values.Look(ref unreachableUntil, "rcGroundUnreachableUntil");
            Scribe_Values.Look(ref windupAt, "rcGroundWindupAt");
            Scribe_Values.Look(ref leapStarted, "rcGroundLeapStarted");
            Scribe_Values.Look(ref leapUntil, "rcGroundLeapUntil");
            Scribe_Values.Look(ref lastStrike, "rcGroundLastStrike", -1000);
            Scribe_Values.Look(ref runSpeed, "rcGroundRunSpeed");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { waypoint = IntVec3.Invalid; commandVersion = -1; nextSearch = 0; }
        }
    }
}
