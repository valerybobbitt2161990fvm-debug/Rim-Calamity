using System;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // A slow straight projectile. It passes through masonry; native shields still intercept it.
    [StaticConstructorOnStartup]
    public sealed class DungeonWaterSphere : AstralShieldBullet
    {
        private static readonly Material Rim = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.04f,.18f,.30f));
        private static readonly Material Water = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.12f,.63f,.86f));
        private static readonly Material Light = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.58f,.91f,1f));
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public void Fire(DungeonMonster caster, Pawn target)
        {
            Vector3 start = caster.DrawPos.Yto0();
            Vector3 ray = (target.DrawPos.Yto0() - start).normalized;
            float range = 26f;
            if (ray.x > .001f) range = Math.Min(range,(Map.Size.x-.3f-start.x)/ray.x);
            if (ray.x < -.001f) range = Math.Min(range,(.3f-start.x)/ray.x);
            if (ray.z > .001f) range = Math.Min(range,(Map.Size.z-.3f-start.z)/ray.z);
            if (ray.z < -.001f) range = Math.Min(range,(.3f-start.z)/ray.z);
            Vector3 end = start + ray * range;
            Launch(caster,start,end.ToIntVec3(),target,ProjectileHitFlags.None,preventFriendlyFire:true);
            origin=start; destination=end; lifetime=ticksToImpact=Mathf.Max(1,Mathf.CeilToInt(StartingTicksToImpact));
        }
        protected override void TickInterval(int delta)
        {
            for(int i=0;i<delta && Spawned;i++)
            {
                Vector3 from=ExactPosition;
                base.TickInterval(1);
                if (!Spawned) return;
                Vector3 end=ExactPosition;
                int samples=Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(from,end)/.25f));
                for(int j=0;j<=samples && Spawned;j++)
                {
                    IntVec3 cell=Vector3.Lerp(from,end,j/(float)samples).ToIntVec3();
                    if(!cell.InBounds(Map)){Destroy();return;}
                    foreach(Pawn pawn in cell.GetThingList(Map).OfType<Pawn>().ToArray())
                        if(!pawn.Dead && !pawn.Downed && launcher!=null && launcher.HostileTo(pawn))
                        { Position=cell; base.Impact(pawn); return; }
                }
            }
        }
        protected override void ImpactSomething() => base.Impact(null);
        protected override void DrawAt(Vector3 drawLoc, bool flip=false)
        {
            Vector3 at=ExactPosition;
            EyeDrawing.Disc(at,.27f,.27f,Rim);
            EyeDrawing.Disc(at+Vector3.up*.002f,.22f,.22f,Water);
            EyeDrawing.Disc(at+new Vector3(-.06f,.004f,.07f),.06f,.08f,Light);
        }
    }
}
