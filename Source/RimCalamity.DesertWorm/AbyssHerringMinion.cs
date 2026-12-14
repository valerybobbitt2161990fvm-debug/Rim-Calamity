using System;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // A school has one persistent slot, one position and one damage calculation.
    // The two trailing fish are drawing only, never extra combat entities.
    public sealed class SummonedHerringSchool : SummonedSlime
    {
        private Vector3 point, dashDirection;
        private bool initialized, hitThisDash;
        private Thing target;
        private int dashUntil, nextSearch, lastStrike;
        private int lastCommandVersion = -1;
        private SummonedMinionSettings Config => def.GetModExtension<SummonedMinionSettings>();
        private SummonSlot SchoolSlot => SummonerUtility.World?.BondFor(Owner)?.slots.FirstOrDefault(s => s.id == SlotId && s.visual == this);
        public override Thing CombatTarget => target;
        public bool Dashing => Find.TickManager.TicksGame < dashUntil;
        public bool HitThisDash => hitThisDash;

        public override void SpawnSetup(Map map, bool respawningAfterLoad = false)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!initialized)
            {
                point = Position.ToVector3Shifted(); initialized = true;
                nextSearch = Find.TickManager.TicksGame + SlotId % 15;
            }
        }

        public override Vector3 DrawPos => point.Yto0() + Vector3.up * def.Altitude;

        protected override void Tick()
        {
            SummonSlot slot = SchoolSlot;
            if (slot == null || !SummonerUtility.CanCommand(Owner) || Owner.Map != Map) { Destroy(); return; }
            SynchronizeAccessoryLight();
            int now = Find.TickManager.TicksGame;
            int commandVersion = SummonerControl.CommandVersion(Owner);
            if (commandVersion != lastCommandVersion)
            { lastCommandVersion = commandVersion; target = null; dashUntil = 0; nextSearch = now; }
            if (!SummonerControl.CanEngage(Owner, target, Config.controlRange)) { target = null; dashUntil = 0; }
            if ((Position - Owner.Position).LengthHorizontalSquared > Config.recallRange * Config.recallRange)
            {
                point = Owner.Position.ToVector3Shifted(); Position = Owner.Position;
                target = null; dashUntil = 0;
            }

            if (Dashing)
            {
                Vector3 next = point + dashDirection * (16f / 60f);
                if (!SegmentClear(point, next)) { dashUntil = now; return; }
                point = next; Position = point.ToIntVec3();
                if (!hitThisDash && SummonerUtility.ValidEnemy(Owner, target) &&
                    (target.DrawPos - point).Yto0().sqrMagnitude <= Config.contactRange * Config.contactRange &&
                    GenSight.LineOfSight(Position, target.Position, Map, true))
                {
                    hitThisDash = true; lastStrike = now;
                    SummonCombat.ContactHit(Owner, this, WeaponDef, target, Config.damageDef,
                        Config.damage * SummonerUtility.DamageFactor(Owner), Config.armorPenetration);
                }
                return;
            }

            // Search only every quarter-second or once for a new command. All of an
            // owner's minions share the same bounded hostile-candidate cache.
            if (now >= nextSearch)
            {
                nextSearch = now + 15;
                target = SummonerUtility.PickTarget(Owner, point, Config, target);
            }
            if (!SummonerControl.CanEngage(Owner, target, Config.controlRange))
            {
                target = null;
                float angle = (now * .55f + SlotId * 137f) * Mathf.Deg2Rad;
                Vector3 goal = Owner.Position.ToVector3Shifted() + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * 1.35f;
                Move(goal, 5.5f, true);
                return;
            }
            SummonCombat.Face(this, target.DrawPos);
            float distance = (target.DrawPos - point).Yto0().magnitude;
            if (distance <= 5f && now >= slot.nextAttackTick && GenSight.LineOfSight(Position, target.Position, Map, true))
            {
                dashDirection = (target.DrawPos.Yto0() - point).normalized;
                dashUntil = now + Mathf.Clamp(Mathf.CeilToInt((distance + 1.2f) / (16f / 60f)), 8, 26);
                hitThisDash = false;
                slot.nextAttackTick = now + Config.attackCooldownTicks;
                return;
            }
            if (distance > 3.5f) Move(target.DrawPos.Yto0(), 6.5f, false);
            else if (now - lastStrike < 25)
                Move(point - (target.DrawPos.Yto0() - point).normalized * 1.5f, 4f, false);
        }

        public bool SegmentClear(Vector3 start, Vector3 end)
        {
            int steps = Math.Max(1, Mathf.CeilToInt((end - start).magnitude / .12f));
            IntVec3 previous = start.ToIntVec3();
            for (int i = 1; i <= steps; i++)
            {
                IntVec3 cell = Vector3.Lerp(start, end, i / (float)steps).ToIntVec3();
                if (!AbyssWeaponCombat.Open(Map, cell)) return false;
                if (cell.x != previous.x && cell.z != previous.z &&
                    (!AbyssWeaponCombat.Open(Map, new IntVec3(cell.x, 0, previous.z)) ||
                     !AbyssWeaponCombat.Open(Map, new IntVec3(previous.x, 0, cell.z)))) return false;
                previous = cell;
            }
            return true;
        }

        private void Move(Vector3 destination, float speed, bool following)
        {
            Vector3 next = Vector3.MoveTowards(point.Yto0(), destination.Yto0(), speed / 60f);
            IntVec3 cell = next.ToIntVec3();
            if (!cell.InBounds(Map) || (!following && !SegmentClear(point, next))) return;
            // Returning to the owner may phase through a wall. Attacking never does.
            if (following) SummonCombat.Face(this, destination);
            point = next; if (cell != Position) Position = cell;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Owner?.Spawned != true || Position.Fogged(Map)) return;
            int now = Find.TickManager.TicksGame;
            Vector3 facing = Dashing ? dashDirection : Rotation.FacingCell.ToVector3();
            Vector3 side = new Vector3(facing.z, 0, -facing.x);
            bool mirror = Rotation == Rot4.West && Graphic.WestFlipped;
            for (int i = 0; i < 3; i++)
            {
                Vector3 offset = i == 0 ? Vector3.zero : -facing * .3f + side * (i == 1 ? .22f : -.22f);
                offset.z += Mathf.Sin((now + i * 11) * .12f) * .035f;
                Vector2 size = def.graphicData.drawSize * (i == 0 ? 1f : .8f);
                Graphics.DrawMesh(mirror ? MeshPool.plane10Flip : MeshPool.plane10, Matrix4x4.TRS(DrawPos + offset,
                    Quaternion.identity, new Vector3(size.x, 1f, size.y)), Graphic.MatAt(Rotation, this), 0);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref point, "herringPoint"); Scribe_Values.Look(ref initialized, "herringInitialized");
            Scribe_References.Look(ref target, "herringTarget"); Scribe_Values.Look(ref dashDirection, "herringDashDirection");
            Scribe_Values.Look(ref dashUntil, "herringDashUntil"); Scribe_Values.Look(ref nextSearch, "herringNextSearch");
            Scribe_Values.Look(ref lastStrike, "herringLastStrike"); Scribe_Values.Look(ref hitThisDash, "herringHitThisDash");
        }
    }
}
