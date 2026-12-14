using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class WallOfFleshLaser : AstralShieldBullet
    {
        private WallOfFleshMouth owner;
        private Vector3 stepStart;
        public WallOfFleshMouth Owner => owner;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal static void Fire(WallOfFleshEye eye, WallOfFleshMouth wall, Vector3 start, Vector3 aim, float range)
        {
            Map map = eye.Map;
            Vector3 direction = (aim - start).Yto0();
            if (direction.sqrMagnitude < .01f) return;
            direction.Normalize();
            float limit = range;
            if (Mathf.Abs(direction.x) > .0001f) limit = Mathf.Min(limit, ((direction.x > 0 ? map.Size.x - .5f : .5f) - start.x) / direction.x);
            if (Mathf.Abs(direction.z) > .0001f) limit = Mathf.Min(limit, ((direction.z > 0 ? map.Size.z - .5f : .5f) - start.z) / direction.z);
            if (limit < .1f || !start.ToIntVec3().InBounds(map)) return;
            Vector3 end = start + direction * limit;
            // 死亡难度采用更高速激光弹幕（24 -> 29）
            ThingDef laserDef = wall.EncounterDifficulty == RCBossDifficulty.Death
                ? (DefDatabase<ThingDef>.GetNamedSilentFail("RC_WofLaser_Death") ?? DefDatabase<ThingDef>.GetNamed("RC_WofLaser"))
                : DefDatabase<ThingDef>.GetNamed("RC_WofLaser");
            var bolt = (WallOfFleshLaser)GenSpawn.Spawn(laserDef, start.ToIntVec3(), map);
            bolt.owner = wall;
            bolt.Launch(eye, start, end.ToIntVec3(), end.ToIntVec3(), ProjectileHitFlags.None, true);
            bolt.origin = start;
            bolt.destination = end;
            bolt.lifetime = bolt.ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(bolt.StartingTicksToImpact));
        }

        protected override void TickInterval(int delta)
        {
            if (owner is not { Spawned: true, Dead: false } || owner.Map != Map) { Destroy(); return; }
            for (int i = 0; i < delta && Spawned; i++)
            {
                stepStart = ExactPosition;
                base.TickInterval(1); // Retains native and RC shield interception before contact sweeps.
                if (Spawned) Sweep(ExactPosition);
            }
        }

        private bool Sweep(Vector3 end)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt((end - stepStart).magnitude * 8f));
            for (int i = 0; i <= steps; i++)
            {
                IntVec3 cell = Vector3.Lerp(stepStart, end, i / (float)steps).ToIntVec3();
                if (!cell.InBounds(Map)) { Destroy(); return true; }
                Building wall = cell.GetEdifice(Map);
                if (wall?.def.Fillage == FillCategory.Full && wall is not Building_Door { Open: true })
                { Position = cell; base.Impact(wall); return true; }
                foreach (Thing thing in cell.GetThingList(Map))
                    if (thing is Pawn { Dead: false, Downed: false } pawn && launcher.HostileTo(pawn))
                    { Position = cell; base.Impact(pawn); return true; }
            }
            return false;
        }

        protected override void ImpactSomething() { if (!Sweep(destination)) base.Impact(null); }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 forward = (destination - origin).Yto0().normalized;
            Vector3 point = ExactPosition;
            float length = Mathf.Min(2.1f, (point - origin).Yto0().magnitude + .2f);
            WallOfFleshDrawing.DrawLaser(point - forward * length, point);
        }

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null) { if (!Destroyed) base.Kill(dinfo, exactCulprit); }
        public override void ExposeData() { base.ExposeData(); Scribe_References.Look(ref owner, "wofLaserOwner"); }
    }

    // 贯穿全图的大型激光需要不受眼球是否在屏幕视野内限制，统一在地图渲染层绘制
    public sealed class WallOfFleshMegaBeamRenderer : MapComponent
    {
        private readonly List<WallOfFleshEye> active = new();

        public WallOfFleshMegaBeamRenderer(Map map) : base(map) { }
        internal void Track(WallOfFleshEye eye) { if (eye != null && !active.Contains(eye)) active.Add(eye); }
        internal void Untrack(WallOfFleshEye eye) => active.Remove(eye);

        public override void FinalizeInit()
        {
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (pawn is WallOfFleshEye { HasActiveMegaBeam: true } eye) Track(eye);
        }

        public override void MapComponentDraw()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                WallOfFleshEye eye = active[i];
                if (eye is not { Spawned: true, Dead: false, HasActiveMegaBeam: true } || eye.Map != map)
                    active.RemoveAt(i);
                else
                    eye.DrawMegaBeamOverlay();
            }
        }
    }
}
