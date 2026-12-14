using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class DesertWorm
    {
        private const float SpitRange = 32f;
        private int nextSandSpitTick;

        private void TickPatrolSpit()
        {
            if (!CanPatrolSpit)
                return;
            int now = Find.TickManager.TicksGame;
            if (nextSandSpitTick == 0)
                nextSandSpitTick = now + Rand.RangeInclusive(180, 300);
            if (now < nextSandSpitTick || Downed || Untargetable ||
                CurJob?.def != JobDefOf.Goto || !pather.Moving)
                return;

            Vector3 mouth = Flat(DrawPos) + facing * (HeadSize.y * VisualScale * 0.36f);
            IntVec3 mouthCell = mouth.ToIntVec3();
            if (!mouthCell.InBounds(Map) || !mouthCell.Standable(Map) ||
                !GenSight.LineOfSight(Position, mouthCell, Map))
            {
                nextSandSpitTick = now + 30;
                return;
            }

            bool enemyNearby = false;
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn) ||
                    (Flat(pawn.DrawPos) - mouth).sqrMagnitude > SpitRange * SpitRange ||
                    !GenSight.LineOfSight(mouthCell, pawn.Position, Map))
                    continue;
                enemyNearby = true;
                break;
            }
            if (!enemyNearby)
            {
                nextSandSpitTick = now + 30;
                return;
            }

            float forwardAngle = Mathf.Atan2(facing.z, facing.x) * Mathf.Rad2Deg;
            int count = IsMinion ? 5 : 9;
            ThingDef projectile = DefDatabase<ThingDef>.GetNamed("HORG_DesertWormSandMissile");
            for (int shot = 0; shot < count; ++shot)
            {
                float angle = forwardAngle - 90f + shot * 180f / (count - 1);
                var bullet = (DanmakuBullet)ThingMaker.MakeThing(projectile);
                GenSpawn.Spawn(bullet, mouthCell, Map);
                bullet.LaunchAtAngle(this, mouth, angle, SpitRange, 0.18f, ProjectileHitFlags.All);
            }
            FleckMaker.ThrowDustPuff(mouth, Map, 0.65f);
            nextSandSpitTick = now + Rand.RangeInclusive(180, 300);
        }
    }
}
