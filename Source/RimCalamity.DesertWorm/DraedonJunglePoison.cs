using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Projectile_DraedonJunglePoison : Projectile
    {
        private const float CloudRadius = 2.2f;
        private const int CenterDensity = 96;
        private const int EdgeDensity = 40;
        private const int TrailIntervalTicks = 4;
        private int nextTrailTicks;

        private static FleckDef mist;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags,
                preventFriendlyFire, equipment, targetCoverDef);
            nextTrailTicks = TrailIntervalTicks;
            ThrowMist(origin, 0.6f, Heading, 2.2f);
        }

        protected override void TickInterval(int delta)
        {
            if (launcher is not { Spawned: true } || launcher.Map != Map)
            {
                Destroy();
                return;
            }

            base.TickInterval(delta);
            if (!Spawned) return;
            nextTrailTicks -= delta;
            if (nextTrailTicks > 0) return;
            nextTrailTicks = TrailIntervalTicks;
            ThrowMist(ExactPosition, 0.85f, Heading, 1.5f);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            // The moving particles show the vented plume without a solid shell.
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            if (map != null && !blockedByShield)
            {
                IntVec3 center = ImpactCell(map);
                if (center.IsValid)
                {
                    if (ModsConfig.BiotechActive)
                    {
                        foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, CloudRadius, true))
                        {
                            if (!GasCanEnter(cell, map) ||
                                (cell != center && !GenSight.LineOfSight(center, cell, map, true))) continue;

                            float edge = center.DistanceTo(cell) / CloudRadius;
                            int density = Mathf.RoundToInt(Mathf.Lerp(CenterDensity, EdgeDensity, edge));
                            // Refresh the plume, but do not keep stacking gas from repeated hits.
                            int missing = density - map.gasGrid.DensityAt(cell, GasType.ToxGas);
                            if (missing > 0) map.gasGrid.AddGas(cell, GasType.ToxGas, missing, false);
                        }
                    }

                    Vector3 point = center.ToVector3Shifted();
                    ThrowMist(point, 1.75f, Heading, 0.55f);
                    ThrowMist(point + new Vector3(-0.35f, 0f, 0.3f), 1.2f, Vector3.left, 0.75f);
                    ThrowMist(point + new Vector3(0.35f, 0f, -0.3f), 1.2f, Vector3.right, 0.75f);
                }
            }
            base.Impact(hitThing, blockedByShield);
        }

        private Vector3 Heading => (destination - origin).Yto0().normalized;

        private IntVec3 ImpactCell(Map map)
        {
            Vector3 impact = ExactPosition.Yto0();
            Vector3 heading = Heading;
            // When cover intercepts the spray, leave the cloud on the near side.
            for (int i = 0; i <= 4; i++)
            {
                IntVec3 cell = (impact - heading * (0.5f * i)).ToIntVec3();
                if (GasCanEnter(cell, map)) return cell;
            }
            return IntVec3.Invalid;
        }

        private static bool GasCanEnter(IntVec3 cell, Map map)
        {
            if (!cell.InBounds(map)) return false;
            Building edifice = cell.GetEdifice(map);
            return edifice?.def.Fillage != FillCategory.Full || edifice is Building_Door { Open: true };
        }

        private void ThrowMist(Vector3 point, float size, Vector3 direction, float speed)
        {
            Map map = Map;
            if (map?.flecks == null || !point.ToIntVec3().InBounds(map) || !point.ShouldSpawnMotesAt(map)) return;
            mist ??= DefDatabase<FleckDef>.GetNamed("RC_Fleck_DraedonPoisonMist");
            FleckCreationData puff = FleckMaker.GetDataStatic(point.Yto0(), map, mist, size);
            puff.rotation = Rand.Range(0f, 360f);
            puff.rotationRate = Rand.Range(-45f, 45f);
            puff.velocity = direction * speed;
            map.flecks.CreateFleck(puff);
        }
    }
}
