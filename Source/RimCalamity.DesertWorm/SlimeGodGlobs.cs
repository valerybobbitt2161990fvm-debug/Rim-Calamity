using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public static class SlimeGodGlobs
    {
        public const int SlamRingCount = 8;
        public const int SplitRingCount = 4;
        public const int CoreVolleyCount = 3;
        public static void FireAimed(Thing source, Pawn target, bool red)
        {
            if (source?.Spawned != true || target?.Map != source.Map || target.Dead || target.Downed) return;
            Vector3 offset = (target.Position.ToVector3Shifted() - source.Position.ToVector3Shifted()).Yto0();
            Fire(source, red, offset.normalized, red ? Mathf.Clamp(offset.magnitude, 2f, 28f) : 30f);
        }

        internal static void Slam(Thing_SlimeGodPaladin owner, Vector3 forward)
        {
            int count = owner.IsSplit ? SplitRingCount : SlamRingCount;
            for (int i = 0; i < count; i++)
            {
                float angle = (i + (owner.IsRed ? 0f : .5f)) * 360f / count;
                float range = owner.IsRed ? (owner.IsSplit ? 6.5f : 9f) : (owner.IsSplit ? 17f : 22f);
                Fire(owner, owner.IsRed, forward.RotatedBy(angle), range);
            }
        }

        internal static void CoreVolley(Thing source, Pawn target)
        {
            if (source?.Spawned != true || target?.Map != source.Map || target.Dead || target.Downed) return;
            Vector3 delta = (target.Position.ToVector3Shifted() - source.Position.ToVector3Shifted()).Yto0();
            Vector3 forward = delta.sqrMagnitude > .01f ? delta.normalized : Vector3.forward;
            bool crimsonCenter = Rand.Bool;
            for (int i = 0; i < CoreVolleyCount; i++)
            {
                bool red = i == CoreVolleyCount / 2 ? crimsonCenter : !crimsonCenter;
                float angle = Mathf.Lerp(-20f, 20f, i / (CoreVolleyCount - 1f));
                Fire(source, red, forward.RotatedBy(angle), red ? Mathf.Clamp(delta.magnitude, 3f, 28f) : 30f);
            }
        }

        internal static void Shotgun(Thing_SlimeGodPaladin owner, Pawn target)
        {
            Vector3 aim = (target.DrawPos - owner.DrawPos).Yto0().normalized;
            int count = owner.IsSplit ? 2 : 4;
            for (int i = 0; i < count; i++)
                Fire(owner, false, aim.RotatedBy(Mathf.Lerp(-18, 18, i / (count - 1f))), 24f);
        }

        private static void Fire(Thing source, bool red, Vector3 direction, float range)
        {
            if (direction.sqrMagnitude < .1f) direction = Vector3.forward;
            Vector3 start = source.Position.ToVector3Shifted().Yto0();
            Vector3 end = start + direction * range;
            // Trim at the boundary without rotating the fan near the map edge.
            Map map = source.Map;
            float fraction = 1f;
            if (end.x < .5f || end.x > map.Size.x - .5f)
                fraction = (Mathf.Clamp(end.x, .5f, map.Size.x - .5f) - start.x) / (end.x - start.x);
            if (end.z < .5f || end.z > map.Size.z - .5f)
                fraction = Mathf.Min(fraction, (Mathf.Clamp(end.z, .5f, map.Size.z - .5f) - start.z) / (end.z - start.z));
            end = Vector3.Lerp(start, end, fraction);
            if ((end - start).sqrMagnitude < .5f) return;
            var def = DefDatabase<ThingDef>.GetNamed(red ? "RC_CrimulanGlob" : "RC_EbonianGlob");
            var glob = (SlimeGodGlob)GenSpawn.Spawn(def, start.ToIntVec3(), map);
            glob.LaunchGlob(source, start, end, red);
        }
    }

    public sealed class SlimeGodGlob : AstralShieldBullet
    {
        private bool red;
        private int flightTicks;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        private float Progress => flightTicks <= 0 ? 0 : Mathf.Clamp01(1f - ticksToImpact / (float)flightTicks);
        public override Vector3 ExactPosition
        {
            get
            {
                if (flightTicks <= 0) return base.ExactPosition;
                float t = Progress;
                // The purple glob starts slow and accelerates on its straight course.
                float p = red ? t : t * (.35f + .65f * t);
                return Vector3.Lerp(origin, destination, p) + Vector3.up * def.Altitude;
            }
        }

        internal void LaunchGlob(Thing source, Vector3 start, Vector3 end, bool crimson)
        {
            Launch(source, start, end.ToIntVec3(), end.ToIntVec3(), ProjectileHitFlags.None, true);
            red = crimson;
            origin = start;
            destination = end;
            flightTicks = Mathf.Max(red ? 34 : 1, Mathf.CeilToInt(StartingTicksToImpact));
            lifetime = ticksToImpact = flightTicks;
        }

        protected override void TickInterval(int delta)
        {
            if (launcher == null || launcher.Destroyed || launcher.Map != Map) { Destroy(); return; }
            for (int i = 0; i < delta && Spawned; i++)
            {
                Vector3 start = ExactPosition;
                base.TickInterval(1);
                if (!Spawned) return;
                if (red) continue;
                // Touch every crossed cell while accelerating. A shield is checked by the native flight first.
                Vector3 end = ExactPosition;
                int steps = Mathf.Max(1, Mathf.CeilToInt((end - start).magnitude * 4f));
                for (int j = 1; j <= steps; j++)
                    if (HitCell(Vector3.Lerp(start, end, j / (float)steps).ToIntVec3())) break;
            }
        }

        protected override void ImpactSomething()
        {
            if (!red)
            {
                if (!HitCell(destination.ToIntVec3())) base.Impact(null);
                return;
            }
            IntVec3 center = destination.ToIntVec3();
            FleckMaker.ThrowDustPuff(destination, Map, .7f);
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 1.4f, true))
            {
                if (!cell.InBounds(Map) || !GenSight.LineOfSight(center, cell, Map, true)) continue;
                Pawn pawn = HostileIn(cell);
                if (pawn == null) continue;
                base.Impact(pawn);
                return;
            }
            base.Impact(null);
        }

        private bool HitCell(IntVec3 cell)
        {
            if (!cell.InBounds(Map)) { Destroy(); return true; }
            if (!FungalSpores.Open(cell, Map)) { base.Impact(cell.GetEdifice(Map)); return true; }
            Pawn pawn = HostileIn(cell);
            if (pawn == null) return false;
            base.Impact(pawn);
            return true;
        }

        private Pawn HostileIn(IntVec3 cell)
        {
            var things = cell.GetThingList(Map);
            for (int i = 0; i < things.Count; i++)
                if (things[i] is Pawn { Dead: false, Downed: false } p && p.HostileTo(launcher.Faction ?? Faction.OfInsects)) return p;
            return null;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 pos = ExactPosition;
            if (red)
            {
                Vector3 shadow = pos;
                shadow.y = AltitudeLayer.Shadows.AltitudeFor() + .01f;
                SlimeDrawing.Draw(shadow, SlimeGodInk.SoftShadow, .55f, .25f);
                pos.z += 2.2f * 4f * Progress * (1f - Progress);
            }
            Vector2 size = def.graphicData.drawSize;
            SlimeDrawing.Draw(pos, Graphic.MatSingle, size.x, size.y);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref red, "slimeGodGlobRed");
            Scribe_Values.Look(ref flightTicks, "slimeGodGlobDuration");
        }
    }
}
