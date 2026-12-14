using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public class AstralShieldBullet : Bullet
    {
        protected override void TickInterval(int delta)
        {
            if(Spawned && !landed && RaceBossIntegration.HasShields?.Invoke(Map) == true)
            {
                Vector3 from=ExactPosition,to;int saved=ticksToImpact;
                // Use the actual native trajectory, including overhead shell arcs, then restore its clock.
                try{ticksToImpact-=delta;to=ExactPosition;}finally{ticksToImpact=saved;}
                if(RaceBossIntegration.Intercept(this,from,to))return;
            }
            base.TickInterval(delta);
        }
    }

    public class AstralShieldExplosive : Projectile_Explosive
    {
        protected override void TickInterval(int delta)
        {
            if(Spawned && !landed && RaceBossIntegration.HasShields?.Invoke(Map) == true)
            {
                Vector3 from=ExactPosition,to;int saved=ticksToImpact;
                // Use the actual native trajectory, including overhead shell arcs, then restore its clock.
                try{ticksToImpact-=delta;to=ExactPosition;}finally{ticksToImpact=saved;}
                if(RaceBossIntegration.Intercept(this,from,to))return;
            }
            base.TickInterval(delta);
        }
    }

    public class AstralShieldDoomsday : Projectile_DoomsdayRocket
    {
        protected override void TickInterval(int delta)
        {
            if(Spawned && !landed && RaceBossIntegration.HasShields?.Invoke(Map) == true)
            {
                Vector3 from=ExactPosition,to;int saved=ticksToImpact;
                // Use the actual native trajectory, including overhead shell arcs, then restore its clock.
                try{ticksToImpact-=delta;to=ExactPosition;}finally{ticksToImpact=saved;}
                if(RaceBossIntegration.Intercept(this,from,to))return;
            }
            base.TickInterval(delta);
        }
    }

    public class AstralShieldHellsphere : Projectile_HellsphereCannon
    {
        protected override void TickInterval(int delta)
        {
            if(Spawned && !landed && RaceBossIntegration.HasShields?.Invoke(Map) == true)
            {
                Vector3 from=ExactPosition,to;int saved=ticksToImpact;
                // Use the actual native trajectory, including overhead shell arcs, then restore its clock.
                try{ticksToImpact-=delta;to=ExactPosition;}finally{ticksToImpact=saved;}
                if(RaceBossIntegration.Intercept(this,from,to))return;
            }
            base.TickInterval(delta);
        }
    }

    public class AstralShieldLiquid : Projectile_Liquid
    {
        protected override void TickInterval(int delta)
        {
            if(Spawned && !landed && RaceBossIntegration.HasShields?.Invoke(Map) == true)
            {
                Vector3 from=ExactPosition,to;int saved=ticksToImpact;
                // Use the actual native trajectory, including overhead shell arcs, then restore its clock.
                try{ticksToImpact-=delta;to=ExactPosition;}finally{ticksToImpact=saved;}
                if(RaceBossIntegration.Intercept(this,from,to))return;
            }
            base.TickInterval(delta);
        }
    }

    public class AstralShieldSpawnsThing : Projectile_SpawnsThing
    {
        protected override void TickInterval(int delta)
        {
            if(Spawned && !landed && RaceBossIntegration.HasShields?.Invoke(Map) == true)
            {
                Vector3 from=ExactPosition,to;int saved=ticksToImpact;
                // Use the actual native trajectory, including overhead shell arcs, then restore its clock.
                try{ticksToImpact-=delta;to=ExactPosition;}finally{ticksToImpact=saved;}
                if(RaceBossIntegration.Intercept(this,from,to))return;
            }
            base.TickInterval(delta);
        }
    }
}
