using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class WallOfFleshMinion : EvilBossPawn
    {
        private WallOfFleshMouth owner;
        private Pawn prey;
        private bool detached;
        private int slot, age;
        private Vector3 velocity;
        private Vector3 lastAnchor;
        private bool anchorInitialized;
        private Dictionary<int,int> hits = new();
        private Mesh jawMesh;
        // Keep the old Def identity loadable, but remove its instances before any AI or damage.
        private bool IsRetiredLeech => def.defName == "RC_WofLeech";
        public bool Detached => detached;
        public WallOfFleshMouth Owner => owner;
        protected override float BaseBossHealth => owner == null ? 40f : owner.Settings.hungryHealth;
        internal void Bind(WallOfFleshMouth wall, int number) { owner = wall; slot = number; }
        protected override void Tick()
        {
            if (IsRetiredLeech) { Destroy(); return; }
            base.Tick();
        }
        private Vector3 Anchor => owner.FeatureRoot.Yto0() + new Vector3(owner.Direction * 2f, 0f, (slot - (owner.Settings.hungryCount - 1) * .5f) * 4.7f);
        protected override void TickEncounter()
        {
            if (owner is not { Spawned:true, Dead:false } || owner.Map != Map) { Destroy(); return; }
            age++;
            if (CurrentBossHealth < MaxBossHealth * .5f) detached = true;
            if (!detached)
            {
                Vector3 anchor=Anchor;
                if(anchorInitialized)MoveTo(owner.ClampPosition(FlightPosition+anchor-lastAnchor));
                lastAnchor=anchor;anchorInitialized=true;
            }
            if (age % 45 == 1 || prey is not { Spawned:true, Dead:false, Downed:false } || prey.Map != Map)
                prey = owner.PickTarget(FlightPosition, false, slot);
            Vector3 goal;
            if (detached)
            {
                goal = prey != null ? prey.DrawPos.Yto0() : owner.FlightPosition;
            }
            else
            {
                Vector3 offset = prey != null ? prey.DrawPos.Yto0() - Anchor : Vector3.right * owner.Direction * 7f;
                if (offset.sqrMagnitude > 80f) offset = offset.normalized * 8.8f;
                float reach = .52f + .48f * Mathf.Sin((age + slot * 39) * .025f);
                goal = Anchor + offset * (.45f + .55f * reach) + new Vector3(0f,0f,Mathf.Sin(age * .038f + slot) * 1.1f);
            }
            Vector3 deltaMove = owner.ClampPosition(goal) - FlightPosition;
            float speed = detached ? .115f : .11f;
            Vector3 desired = deltaMove.sqrMagnitude > .001f ? deltaMove.normalized * Mathf.Min(speed,deltaMove.magnitude) : Vector3.zero;
            velocity = Vector3.MoveTowards(velocity, desired, .018f);
            Vector3 next = owner.ClampPosition(FlightPosition + velocity);
            if (!detached && (next - Anchor).sqrMagnitude > 100f) next = Anchor + (next - Anchor).normalized * 10f;
            heading = velocity.sqrMagnitude > .0001f ? velocity.normalized : Vector3.right * owner.Direction;
            MoveTo(next);
            if (age % 3 == 0) Contact(.85f, 6f, hits, 85);
        }
        protected override void SettleDefeatReward(Map map, IntVec3 cell) { }
        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        { if (!Destroyed && !Dead) base.Kill(dinfo,exactCulprit); }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish) { if (!Destroyed) base.Destroy(mode); }
        protected override void CleanupEncounter()
        { if (jawMesh != null) { UnityEngine.Object.Destroy(jawMesh); jawMesh = null; } }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip=false)
        {
            if (IsRetiredLeech || phase != DrawPhase.Draw || !Spawned || Dead || owner == null || Position.Fogged(Map)) return;
            int facing = heading.x >= 0f ? 1 : -1;
            if (!detached)
            {
                facing=owner.Direction;
                WallOfFleshDrawing.DrawTendon(Anchor,DrawPos-Vector3.right*(facing*.63f),age + slot * 31,Map);
            }
            WallOfFleshDrawing.DrawJaw(DrawPos + Vector3.up * .12f, facing, 1.65f,
                .35f + .3f * Mathf.Sin(age * .15f),ref jawMesh);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner,"wofMinionOwner"); Scribe_References.Look(ref prey,"wofMinionPrey");
            Scribe_Values.Look(ref detached,"wofDetached");
            Scribe_Values.Look(ref slot,"wofMinionSlot"); Scribe_Values.Look(ref age,"wofMinionAge"); Scribe_Values.Look(ref velocity,"wofMinionVelocity");
            Scribe_Values.Look(ref lastAnchor,"wofMinionAnchor");Scribe_Values.Look(ref anchorInitialized,"wofMinionAnchorInitialized");
            Scribe_Collections.Look(ref hits,"wofMinionHits",LookMode.Value,LookMode.Value);
            if (Scribe.mode==LoadSaveMode.PostLoadInit) { hits ??= new(); }
        }
    }
}
