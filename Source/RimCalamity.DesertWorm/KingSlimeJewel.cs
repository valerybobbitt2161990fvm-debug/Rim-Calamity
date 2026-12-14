using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public enum SlimeJewelAction { Orbit, Charge, Ram, Recover }

    public sealed partial class SlimeJewel : RoyalSlimePawn
    {
        private KingSlime owner;
        private bool ownerAssigned;
        private int modeStarted;
        private bool ramMode;
        private int nextAttack;
        private SlimeJewelAction action;
        private int actionStarted;
        private Vector3 floatPosition;
        private Vector3 ramOrigin;
        private Vector3 ramEnd;
        private int previousTargetId = -1;
        private List<int> hitPawnIds = new List<int>();
        protected override float BaseBossHealth => 100f;
        public KingSlime Owner => owner;
        public bool RamMode => ramMode;
        public SlimeJewelAction CurrentAction => action;
        private const int ModeTicks = 360;
        private const int ChargeTicks = 45;
        private const int RamTicks = 30;

        public void SetOwner(KingSlime king)
        {
            owner = king;
            ownerAssigned = king != null;
            if (king != null) SetEncounterDifficulty(king.EncounterDifficulty);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad)
            {
                floatPosition = Position.ToVector3Shifted();
                modeStarted = Now;
                nextAttack = Now + 75;
            }
            if (!Enum.IsDefined(action) || !float.IsFinite(floatPosition.x) ||
                !floatPosition.ToIntVec3().InBounds(map))
            { action = SlimeJewelAction.Orbit; floatPosition = Position.ToVector3Shifted(); }
        }

        protected override void Tick()
        {
            base.Tick();
            TickCombat();
        }

        private void TickCombat()
        {
            if (!Spawned || Dead) return;
            if (ownerAssigned && (owner == null || owner.Dead || owner.Destroyed || !owner.Spawned || owner.Map != Map))
            { Destroy(DestroyMode.Vanish); return; }
            if (CurrentBossHealth <= 0) { Kill(null); return; }
            pather?.StopDead();
            if (action == SlimeJewelAction.Charge)
            {
                if (Now - actionStarted < ChargeTicks) return;
                action = SlimeJewelAction.Ram;
                actionStarted = Now;
                hitPawnIds.Clear();
                return;
            }
            if (action == SlimeJewelAction.Ram)
            {
                float t = Mathf.Clamp01((Now - actionStarted + 1f) / RamTicks);
                Vector3 next = Vector3.Lerp(ramOrigin, ramEnd, t);
                if (!ClearRoute(floatPosition, next, Map, .4f)) { Recover(); return; }
                // Substeps make collision damage reliable even for a fast dash.
                int steps = Math.Max(1, Mathf.CeilToInt((next - floatPosition).magnitude * 3));
                var hit = new HashSet<int>(hitPawnIds);
                for (int i = 1; i <= steps; i++)
                    ImpactPawns(Vector3.Lerp(floatPosition, next, i / (float)steps), .85f, 10f, hit);
                hitPawnIds.Clear(); hitPawnIds.AddRange(hit);
                floatPosition = next;
                MoveGround(next);
                if (t >= 1) Recover();
                return;
            }
            if (action == SlimeJewelAction.Recover)
            {
                if (Now < nextAttack) return;
                action = SlimeJewelAction.Orbit;
            }
            if (Now - modeStarted >= ModeTicks)
            {
                ramMode = !ramMode;
                modeStarted = Now;
                nextAttack = Math.Max(nextAttack, Now + 30);
            }
            Orbit();
            if (Now < nextAttack) return;
            Pawn target = SelectColonist(45f, previousTargetId);
            nextAttack = Now + 90;
            if (target == null) return;
            previousTargetId = target.thingIDNumber;
            if (ramMode) BeginRam(target); else FireVolley(target);
        }

        private void Orbit()
        {
            Vector3 center = owner != null && owner.Spawned ? owner.Position.ToVector3Shifted() : Position.ToVector3Shifted();
            float angle = (Now + thingIDNumber * 13) * .012f;
            Vector3 desired = center + new Vector3(Mathf.Cos(angle) * 5f, 0, Mathf.Sin(angle) * 5f);
            Vector3 direction = desired - floatPosition;
            Vector3 step = direction.normalized * Math.Min(.065f, direction.magnitude);
            Vector3 next = floatPosition + step;
            if (!ClearCell(next.ToIntVec3(), Map, .4f))
            {
                next = floatPosition + new Vector3(-step.z, 0, step.x);
                if (!ClearCell(next.ToIntVec3(), Map, .4f)) return;
            }
            floatPosition = next;
            MoveGround(next);
        }

        private void BeginRam(Pawn target)
        {
            Vector3 direction = (target.Position.ToVector3Shifted() - floatPosition).normalized;
            float distance = Math.Min(18f, (target.Position.ToVector3Shifted() - floatPosition).magnitude + 3f);
            ramOrigin = floatPosition;
            ramEnd = ramOrigin;
            for (float d = .4f; d <= distance; d += .4f)
            {
                Vector3 candidate = ramOrigin + direction * d;
                if (!ClearCell(candidate.ToIntVec3(), Map, .4f)) break;
                ramEnd = candidate;
            }
            if ((ramEnd - ramOrigin).magnitude < 2f) return;
            action = SlimeJewelAction.Charge;
            actionStarted = Now;
            jobs?.StopAll();
        }

        private void Recover()
        {
            action = SlimeJewelAction.Recover;
            actionStarted = Now;
            nextAttack = Now + 60;
        }

        private void FireVolley(Pawn target)
        {
            if (!GenSight.LineOfSight(Position, target.Position, Map, true)) return;
            ThingDef bolt = DefDatabase<ThingDef>.GetNamedSilentFail("RC_SlimeJewelBolt");
            if (bolt == null) return;
            Vector3 direction = (target.Position.ToVector3Shifted() - floatPosition).normalized;
            Vector3 end = floatPosition;
            for (float d = 1; d <= 43f; d += 1)
            {
                Vector3 probe = floatPosition + direction * d;
                if (!probe.ToIntVec3().InBounds(Map)) break;
                end = probe;
            }
            var projectile = (Projectile)ThingMaker.MakeThing(bolt);
            GenSpawn.Spawn(projectile, Position, Map);
            projectile.Launch(this, floatPosition, new LocalTargetInfo(end.ToIntVec3()),
                new LocalTargetInfo(target), ProjectileHitFlags.All, true);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "slimeJewelOwner");
            Scribe_Values.Look(ref ownerAssigned, "slimeJewelOwnerAssigned");
            Scribe_Values.Look(ref modeStarted, "slimeJewelModeStarted");
            Scribe_Values.Look(ref ramMode, "slimeJewelRamMode");
            Scribe_Values.Look(ref nextAttack, "slimeJewelNextAttack");
            Scribe_Values.Look(ref action, "slimeJewelAction");
            Scribe_Values.Look(ref actionStarted, "slimeJewelActionStarted");
            Scribe_Values.Look(ref floatPosition, "slimeJewelFloatPosition");
            Scribe_Values.Look(ref ramOrigin, "slimeJewelRamOrigin");
            Scribe_Values.Look(ref ramEnd, "slimeJewelRamEnd");
            Scribe_Values.Look(ref previousTargetId, "slimeJewelPreviousTarget", -1);
            Scribe_Collections.Look(ref hitPawnIds, "slimeJewelHitPawns", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitPawnIds ??= new List<int>();
        }
    }
}
