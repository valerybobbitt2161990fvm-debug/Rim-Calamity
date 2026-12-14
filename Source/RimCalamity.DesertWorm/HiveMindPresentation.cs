using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    internal static class HiveMindPresentation
    {
        private static readonly Material FanFill = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.48f, .70f, .17f, .19f));
        private static readonly Material FanEdge = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.78f, .95f, .29f, .85f));
        private static readonly Material FanPulse = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.64f, .86f, .18f, .56f));
        private static readonly Material ClotGlow = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.63f, .96f, .17f, .51f));
        private static readonly Material ClotBody = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.49f, .75f, .09f));
        private static readonly Material ClotCore = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.88f, 1f, .36f));
        private static readonly Material SweepFill = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.56f, .24f, .78f, .22f));
        private static readonly Material SweepEdge = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.64f, .96f, .28f, .86f));
        private static readonly Material SweepPulse = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.76f, .44f, .96f, .58f));
        private static readonly Mesh fan = MakeFan();

        internal static void DrawBody(HiveMind boss, float emergence, int tick)
        {
            Vector3 point = boss.DrawPos;
            float size = boss.kindDef.lifeStages[0].bodyGraphicData.drawSize.x;
            if (!boss.SecondPhase)
            {
                EvilBossDrawing.Sprite(point, "RimCalamity/HiveMind/HiveMindPhase1", size, 0f);
                return;
            }
            point.z += .17f + .10f * Mathf.Sin(tick * .10f);
            float scale = size * Mathf.Lerp(.78f, 1f, emergence);
            EvilBossDrawing.Sprite(point, "RimCalamity/HiveMind/HiveMindPhase2", scale, 0f);
        }

        internal static void DrawVolleyWarning(Vector3 start, Vector3 direction, float progress)
        {
            start.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            float range = HiveMind.VolleyRange + .55f;
            float angle = direction.AngleFlat();
            Graphics.DrawMesh(fan, Matrix4x4.TRS(start, Quaternion.Euler(0f, angle, 0f),
                new Vector3(range, 1f, range)), FanFill, 0, null, 0);
            start.y += .006f;
            Vector3 previous = Vector3.zero;
            const int steps = 10;
            for (int i = 0; i <= steps; i++)
            {
                float edgeAngle = Mathf.Lerp(-HiveMind.VolleyHalfAngle, HiveMind.VolleyHalfAngle, i / (float)steps);
                Vector3 edge = Quaternion.AngleAxis(edgeAngle, Vector3.up) * direction;
                Vector3 corner = start + edge * range;
                if (i == 0 || i == steps) SlimeDrawing.DrawStrip(start, corner, .075f, FanEdge);
                if (i != 0) SlimeDrawing.DrawStrip(previous, corner, .065f, FanEdge);
                previous = corner;
            }
            SlimeDrawing.DrawDisc(start + direction * Mathf.Lerp(1.5f, 4f, progress), .17f, FanPulse);
        }

        internal static void DrawSweepWarning(Vector3 start, Vector3 end, float radius, float progress)
        {
            Vector3 delta = end - start;
            delta.y = 0f;
            float length = delta.magnitude;
            if (length < .2f) return;
            Vector3 dir = delta / length;
            Vector3 side = new Vector3(dir.z, 0f, -dir.x) * radius;
            float y = AltitudeLayer.MetaOverlays.AltitudeFor();
            Vector3 a = new Vector3(start.x, y, start.z);
            Vector3 b = new Vector3(end.x, y, end.z);
            SlimeDrawing.DrawStrip(a, b, radius * 2f, SweepFill);
            a.y += .006f;
            b.y += .006f;
            SlimeDrawing.DrawStrip(a + side, b + side, .08f, SweepEdge);
            SlimeDrawing.DrawStrip(a - side, b - side, .08f, SweepEdge);
            SlimeDrawing.DrawStrip(a + side, a - side, .07f, SweepEdge);
            SlimeDrawing.DrawStrip(b + side, b - side, .07f, SweepEdge);
            SlimeDrawing.DrawDisc(Vector3.Lerp(a, b, progress), .26f, SweepPulse);
        }

        internal static void DrawClot(Vector3 point, Vector3 direction)
        {
            point.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            SlimeDrawing.DrawStrip(point - direction * .86f, point, .18f, ClotGlow);
            SlimeDrawing.DrawDisc(point, .33f, ClotGlow);
            point.y += .008f;
            SlimeDrawing.DrawDisc(point, .22f, ClotBody);
            SlimeDrawing.DrawDisc(point + direction * .055f + Vector3.up * .008f, .115f, ClotCore);
        }

        internal static void Burst(Map map, Vector3 point, float size)
        {
            if (map?.flecks == null || Find.CurrentMap != map || !point.ToIntVec3().InBounds(map)) return;
            using (new RandBlock(Gen.HashCombineInt(point.ToIntVec3().GetHashCode(), Find.TickManager.TicksGame)))
            {
                FleckMaker.ThrowDustPuffThick(point, map, size, new Color(.36f, .56f, .13f, .78f));
                if (size > 2f)
                    FleckMaker.ThrowDustPuffThick(point, map, size * 1.22f, new Color(.43f, .22f, .60f, .76f));
            }
        }

        private static Mesh MakeFan()
        {
            const int steps = 24;
            var vertices = new Vector3[steps + 2];
            var indices = new int[steps * 3];
            for (int i = 0; i <= steps; i++)
            {
                float angle = Mathf.Lerp(-HiveMind.VolleyHalfAngle, HiveMind.VolleyHalfAngle, i / (float)steps) * Mathf.Deg2Rad;
                vertices[i + 1] = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                if (i == steps) break;
                indices[i * 3] = 0;
                indices[i * 3 + 1] = i + 1;
                indices[i * 3 + 2] = i + 2;
            }
            var mesh = new Mesh { name = "Hive Mind warning fan", vertices = vertices, triangles = indices };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    public sealed class HiveMindClot : AstralShieldBullet
    {
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal static bool Open(IntVec3 cell, Map map) => cell.InBounds(map) && cell.CanBeSeenOverFast(map);

        internal void LaunchClot(HiveMind hiveMind, Vector3 mouth, Vector3 direction, float range)
        {
            Vector3 end = mouth;
            for (float step = .35f; step <= range; step += .35f)
            {
                Vector3 next = mouth + direction * step;
                if (!InsideMargin(next) || !Open(next.ToIntVec3(), Map) ||
                    !GenSight.LineOfSight(end.ToIntVec3(), next.ToIntVec3(), Map, true)) break;
                end = next;
            }
            if ((end - mouth).sqrMagnitude < .10f)
            {
                Destroy();
                return;
            }
            var target = new LocalTargetInfo(end.ToIntVec3());
            Launch(hiveMind, mouth, target, target, ProjectileHitFlags.All, preventFriendlyFire: true);
            destination = end;
            ticksToImpact = Mathf.CeilToInt(StartingTicksToImpact);
        }

        protected override void TickInterval(int delta)
        {
            if (launcher is not HiveMind { Spawned: true, Dead: false } boss ||
                boss.Map != Map || boss.CurrentBossHealth <= 0f ||
                (boss.SecondPhase && def.defName == HiveMind.BroodClotDef))
            {
                Destroy();
                return;
            }
            Vector3 from = ExactPosition;
            int remaining = ticksToImpact;
            Vector3 next;
            try
            {
                ticksToImpact = Mathf.Max(0, remaining - delta);
                next = ExactPosition;
            }
            finally { ticksToImpact = remaining; }
            // An inserted wall must stop the clot even inside the native near-muzzle
            // distance where free interception skips its usual cover check.
            if (!InsideMargin(next) || !Open(next.ToIntVec3(), Map) ||
                !GenSight.LineOfSight(from.ToIntVec3(), next.ToIntVec3(), Map, true))
            {
                Impact(null);
                return;
            }
            base.TickInterval(delta);
        }

        private bool InsideMargin(Vector3 point) => point.x >= .4f && point.z >= .4f &&
            point.x < Map.Size.x - .4f && point.z < Map.Size.z - .4f;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (hitThing is Pawn pawn && (launcher == null || !launcher.HostileTo(pawn))) hitThing = null;
            Pawn victim = !blockedByShield ? hitThing as Pawn : null;
            HiveMind boss = launcher as HiveMind;
            if (def.defName == HiveMind.BroodClotDef)
                HiveMindSporeVisuals.Flash(Map, ExactPosition, hitThing != null || blockedByShield ? .78f : .42f);
            base.Impact(hitThing, blockedByShield);
            if (victim != null && !victim.Dead && !victim.Destroyed &&
                boss is { EncounterDifficulty: RCBossDifficulty.Death } && boss.HostileTo(victim))
                CursedFlameBall.ApplyCursedInferno(victim, 240);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 position = ExactPosition;
            Vector3 direction = (destination - origin).Yto0().normalized;
            if (def.defName == HiveMind.BroodClotDef)
                HiveMindSporeVisuals.Draw(position, direction, (position - origin).Yto0().magnitude, Find.TickManager.TicksGame);
            else
                HiveMindPresentation.DrawClot(position, direction);
        }
    }
}
