using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class ShotgunPelletSpread : DefModExtension
    {
        public float angle = 4f;
        public float fourthPelletChance;
    }

    public sealed class BoomstickPellet : AstralShieldBullet
    {
        private const float SpreadAngle = 4f;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire,
                equipment, targetCoverDef);
            Vector3 shot = (destination - origin).Yto0();
            if (shot.sqrMagnitude < .01f) return;

            ShotgunPelletSpread spread = def.GetModExtension<ShotgunPelletSpread>();
            float angle = spread?.angle ?? SpreadAngle;
            LaunchSide(-angle);
            LaunchSide(angle);
            if (spread != null && Rand.Chance(spread.fourthPelletChance))
                LaunchSide((Rand.Bool ? angle : -angle) * 1.75f);

            void LaunchSide(float angle)
            {
                Vector3 offset = Quaternion.AngleAxis(angle, Vector3.up) * shot;
                IntVec3 cell = (origin + offset).ToIntVec3().ClampInsideMap(Map);
                if (cell == Position) return;

                // At point-blank range the spread can still land in the center pellet's cell.
                bool sharesTargetCell = cell == usedTarget.Cell;
                LocalTargetInfo target = sharesTargetCell ? usedTarget : new LocalTargetInfo(cell);
                ProjectileHitFlags flags = sharesTargetCell ? hitFlags :
                    ProjectileHitFlags.NonTargetPawns | ProjectileHitFlags.NonTargetWorld;
                var pellet = (BoomstickPellet)GenSpawn.Spawn(def, Position, Map);
                pellet.LaunchAsSidePellet(launcher, origin, target, intendedTarget, flags,
                    preventFriendlyFire, equipment, targetCoverDef);
            }
        }

        private void LaunchAsSidePellet(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire,
            Thing equipment, ThingDef targetCoverDef)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire,
                equipment, targetCoverDef);
        }
    }
}
