using UnityEngine;
using Verse;

namespace RimCalamity
{
    // A selectable phantom with no offensive logic, shared health damage or reward.
    public sealed class EvilBrainDecoy : EvilBossPawn
    {
        private BrainOfCthulhu owner;
        private int slot;
        private Vector3 routeStart, routeEnd;
        public BrainOfCthulhu Owner => owner;
        public int Slot => slot;
        public bool IsRevealed => owner != null && owner.IsRevealed;
        protected override bool ScaleBossDifficulty => false;
        protected override float BaseBossHealth => 1f;
        public override float ReceiveBossDamage(float amount) => 0f;
        public void SetOwner(BrainOfCthulhu brain, int index) { owner = brain; slot = index; }
        public void SetRoute(Vector3 start, Vector3 end)
        {
            routeStart = Flat(start); routeEnd = Flat(end);
            MoveTo(routeStart);
        }
        public void UpdateRoute(float progress)
        {
            Vector3 next = Vector3.Lerp(routeStart, routeEnd, progress);
            int steps = System.Math.Max(1, Mathf.CeilToInt((next - flightPosition).magnitude * 4f));
            for (int i = 0; i <= steps; i++)
                if (!Open(Vector3.Lerp(flightPosition, next, i / (float)steps).ToIntVec3(), Map))
                {
                    // Match the real body's stop if a door or wall closes after telegraphing.
                    routeStart = routeEnd = flightPosition;
                    return;
                }
            MoveTo(next);
        }
        protected override void TickEncounter()
        {
            if (owner == null || owner.Destroyed || !owner.Spawned || owner.Dead || owner.Map != Map || !owner.SecondPhase)
            { Destroy(DestroyMode.Vanish); return; }
            UpdateRoute(owner.ChargeProgress);
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || !IsRevealed || Position.Fogged(Map)) return;
            Vector3 point = DrawPos; point.z += .3f + Mathf.Sin(Now * .045f) * .08f;
            float pulse = owner.IllusionAction == BrainIllusionAction.Windup ? 1f + .05f * Mathf.Sin(Now * .3f) : 1f;
            EvilBossDrawing.Sprite(point, "RimCalamity/EvilCaverns/BrainDecoy", 4.6f * pulse, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "evilBrainDecoyOwner");
            Scribe_Values.Look(ref slot, "evilBrainDecoySlot");
            Scribe_Values.Look(ref routeStart, "evilBrainDecoyStart");
            Scribe_Values.Look(ref routeEnd, "evilBrainDecoyEnd");
        }
    }
}
