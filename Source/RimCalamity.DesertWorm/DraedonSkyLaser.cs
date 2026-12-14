using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Bullet_DraedonSkyLaser : Bullet
    {
        // The projectile resolves collisions in the normal tick path. Only the beam is rendered.
        protected override void DrawAt(Vector3 drawLoc, bool flip = false) { }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (Spawned && def.projectile.beamMoteDef is ThingDef beam)
            {
                Vector3 start = origin.Yto0();
                Vector3 end = (hitThing?.DrawPos ?? ExactPosition).Yto0();
                if (blockedByShield)
                    end = Vector3.Lerp(start, end, 0.5f);

                Vector3 direction = end - start;
                if (direction.sqrMagnitude > 0.01f)
                {
                    start += direction.normalized * Mathf.Min(def.projectile.beamStartOffset, direction.magnitude * 0.45f);
                    IntVec3 startCell = start.ToIntVec3();
                    IntVec3 endCell = end.ToIntVec3();
                    if (startCell.InBounds(Map) && endCell.InBounds(Map))
                    {
                        MoteMaker.MakeInteractionOverlay(beam, new TargetInfo(startCell, Map), new TargetInfo(endCell, Map),
                            start - startCell.ToVector3Shifted().Yto0(), end - endCell.ToVector3Shifted().Yto0());
                    }
                }
            }

            base.Impact(hitThing, blockedByShield);
        }
    }
}
