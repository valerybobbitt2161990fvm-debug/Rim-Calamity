using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    internal static class SkeletronSkullVolley
    {
        internal const int ShotCount = 3;
        internal const float AngleStep = 14f;
        internal const float Range = 30f;
        private static ThingDef NormalSkullDef => DefDatabase<ThingDef>.GetNamed("RC_SkeletronSkullBolt");
        private static ThingDef DeathSkullDef => DefDatabase<ThingDef>.GetNamedSilentFail("RC_SkeletronSkullBolt_Death") ?? NormalSkullDef;

        private static ThingDef DefFor(SkeletronHead caster) =>
            caster.EncounterDifficulty == RCBossDifficulty.Death ? DeathSkullDef : NormalSkullDef;

        internal static void Fire(SkeletronHead caster, Pawn target) => FireFan(caster, target, ShotCount, AngleStep);

        internal static void FireSingle(SkeletronHead caster, Pawn target) => FireFan(caster, target, 1, 0f);

        internal static void FireFan(SkeletronHead caster, Pawn target, int count, float angleStep)
        {
            Map map = caster.Map;
            if (map == null || count <= 0 || target is not { Spawned: true, Dead: false, Downed: false } || target.Map != map) return;
            // The skull is front-facing in hover. Start the volley at the lower jaw.
            Vector3 mouth = caster.SkullCenter.Yto0() + Vector3.back * .82f;
            if (!FungalSpores.InsideMargin(mouth, map) || !FungalSpores.Open(mouth.ToIntVec3(), map) ||
                !GenSight.LineOfSight(caster.Position, mouth.ToIntVec3(), map, true))
                mouth = caster.FlightPosition.Yto0();
            Vector3 aim = (target.DrawPos - mouth).Yto0().normalized;
            if (aim.sqrMagnitude < .01f || !FungalSpores.InsideMargin(mouth, map) ||
                !FungalSpores.Open(mouth.ToIntVec3(), map)) return;

            ThingDef def = DefFor(caster);
            for (int i = 0; i < count; i++)
            {
                float angle = (i - (count - 1) * .5f) * angleStep;
                Vector3 ray = Quaternion.AngleAxis(angle, Vector3.up) * aim;
                float distance = Mathf.Min(Range, DistanceToEdge(mouth.x, ray.x, map.Size.x),
                    DistanceToEdge(mouth.z, ray.z, map.Size.z));
                if (distance < .05f) continue;
                var bolt = (SkeletronSkullBolt)GenSpawn.Spawn(def, mouth.ToIntVec3(), map);
                bolt.LaunchSkull(caster, target, mouth, mouth + ray * distance);
            }
        }

        private static float DistanceToEdge(float start, float direction, int size)
        {
            if (direction > .0001f) return (size - .36f - start) / direction;
            if (direction < -.0001f) return (.36f - start) / direction;
            return float.PositiveInfinity;
        }

        internal static void Clear(SkeletronHead owner)
        {
            if (owner.Map == null) return;
            ClearDef(owner, NormalSkullDef);
            ThingDef deathDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_SkeletronSkullBolt_Death");
            if (deathDef != null && deathDef != NormalSkullDef) ClearDef(owner, deathDef);
        }

        private static void ClearDef(SkeletronHead owner, ThingDef def)
        {
            var bolts = owner.Map.listerThings.ThingsOfDef(def);
            for (int i = bolts.Count - 1; i >= 0; i--)
                if (bolts[i] is SkeletronSkullBolt bolt && bolt.Launcher == owner)
                    bolt.Destroy();
        }
    }

    public sealed class SkeletronSkullBolt : AstralShieldBullet
    {
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        private Vector3 stepStart;

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            // A cell-wide kill can still hold a bolt that its owner's death already cleared.
            if (!Destroyed) base.Kill(dinfo, exactCulprit);
        }

        internal void LaunchSkull(SkeletronHead owner, Pawn target, Vector3 mouth, Vector3 end)
        {
            Launch(owner, mouth, end.ToIntVec3(), target, ProjectileHitFlags.None, preventFriendlyFire: true);
            origin = mouth;
            destination = end;
            lifetime = ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(StartingTicksToImpact));
        }

        protected override void TickInterval(int delta)
        {
            if (launcher is not SkeletronHead { Spawned: true, Dead: false } head || head.Map != Map)
            {
                Destroy();
                return;
            }
            for (int i = 0; i < delta && Spawned; i++)
            {
                stepStart = ExactPosition;
                // Give shield interception its normal priority. Native projectile flight and its timer are saved.
                base.TickInterval(1);
                if (Spawned) SweepTo(ExactPosition);
            }
        }

        protected override void ImpactSomething()
        {
            if (!SweepTo(destination)) base.Impact(null);
        }

        private bool SweepTo(Vector3 end)
        {
            IntVec3 from = stepStart.ToIntVec3(), to = end.ToIntVec3();
            if (HitCell(from)) return true;
            if (from == to) return false;
            if (from.x != to.x && from.z != to.z)
            {
                float tx = (Mathf.Max(from.x, to.x) - stepStart.x) / (end.x - stepStart.x);
                float tz = (Mathf.Max(from.z, to.z) - stepStart.z) / (end.z - stepStart.z);
                if (tx <= tz && HitCell(new IntVec3(to.x, 0, from.z))) return true;
                if (tz <= tx && HitCell(new IntVec3(from.x, 0, to.z))) return true;
            }
            return HitCell(to);
        }

        private bool HitCell(IntVec3 cell)
        {
            if (!cell.InBounds(Map))
            {
                Destroy();
                return true;
            }
            Building wall = cell.GetEdifice(Map);
            if (wall?.def.Fillage == FillCategory.Full && wall is not Building_Door { Open: true })
            {
                Position = cell;
                base.Impact(wall);
                return true;
            }
            foreach (Thing thing in cell.GetThingList(Map))
                if (thing is Pawn { Dead: false, Downed: false } pawn && launcher.HostileTo(pawn))
                {
                    Position = cell;
                    base.Impact(pawn);
                    return true;
                }
            return false;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 head = ExactPosition;
            SkeletronSkullTrail.Draw(origin, head);
            Vector2 size = def.graphicData.drawSize;
            float tilt = Mathf.Sin((Find.TickManager.TicksGame + thingIDNumber) * .12f) * 9f;
            EyeDrawing.Draw(head, Graphic.MatSingle, size.x, size.y, tilt);
        }
    }

    [StaticConstructorOnStartup]
    internal static class SkeletronSkullTrail
    {
        private const string SoftGlow = "Developer/danmaku_trail_soft";
        private const float MaxLength = 1.45f;
        private static readonly Material Blue = MaterialPool.MatFrom(SoftGlow, ShaderDatabase.Transparent, new Color(.28f, .63f, 1f, .72f));
        private static readonly Material Frost = MaterialPool.MatFrom(SoftGlow, ShaderDatabase.Transparent, new Color(.85f, .96f, 1f, .82f));
        private static readonly Mesh Ribbon = MakeRibbon();

        internal static void Draw(Vector3 origin, Vector3 head)
        {
            Vector3 flight = (head - origin).Yto0();
            float length = Mathf.Min(flight.magnitude, MaxLength);
            if (length < .03f) return;
            Quaternion facing = Quaternion.LookRotation(flight);
            head.y -= .04f;
            Graphics.DrawMesh(Ribbon, Matrix4x4.TRS(head, facing, new Vector3(.58f, 1f, length)), Blue, 0, null, 0);
            head.y += .01f;
            Graphics.DrawMesh(Ribbon, Matrix4x4.TRS(head, facing, new Vector3(.23f, 1f, length * .72f)), Frost, 0, null, 0);
        }

        private static Mesh MakeRibbon()
        {
            // The skull meets the bright middle of the glow. Its tail samples the transparent rim.
            var mesh = new Mesh
            {
                name = "Skeletron skull wisp",
                vertices = new[] { new Vector3(-.12f, 0, -1), new Vector3(-.5f, 0, 0),
                    new Vector3(.5f, 0, 0), new Vector3(.12f, 0, -1) },
                uv = new[] { new Vector2(0, 0), new Vector2(0, .5f), new Vector2(1, .5f), new Vector2(1, 0) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
