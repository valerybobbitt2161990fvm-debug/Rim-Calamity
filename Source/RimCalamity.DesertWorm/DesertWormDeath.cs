using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class DesertWorm
    {
        private int deathStart = -1;
        private int shatteredSegments;
        private bool deathFinished;
        private List<Vector3> deathCenters;
        private List<Vector3> deathDirections;
        private Thing deathInstigator;
        internal bool Dying => deathStart >= 0 && !deathFinished;
        private int ShakeTicks => IsMinion ? 60 : 120;
        private int ShardTicks => IsMinion ? 60 : 90;
        private int BreakDelay => IsMinion ? 2 : 3;

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            if (Dead) return;
            if (!Spawned || deathFinished) { base.Kill(dinfo, exactCulprit); return; }
            if (Dying) return;
            deathInstigator = dinfo?.Instigator;
            // Freeze the current displayed chain, including a possible developer kill mid-leap.
            UpdateSegmentPoses();
            deathCenters = new List<Vector3>(SegmentCount);
            deathDirections = new List<Vector3>(SegmentCount);
            if (leapState == 1) UpdateSegmentPoses(RunupPoint(Find.TickManager.TicksGame));
            if (leapState == 2) EnsureLeapPath();
            for (int segment = 0; segment < SegmentCount; ++segment)
            {
                Vector3 point = segmentCenters[segment], direction = segmentDirections[segment];
                if (leapState == 2)
                {
                    float distance = LeapHeadDistance(Find.TickManager.TicksGame) - segment * SegmentSpacing;
                    point = distance < 0 ? PointOnOldTrail(-distance) : leapPath.Point(distance);
                    direction = distance < 0
                        ? (PointOnOldTrail(Mathf.Max(0, -distance - .1f)) - PointOnOldTrail(-distance + .1f)).normalized
                        : leapPath.Direction(distance);
                }
                deathCenters.Add(point);
                deathDirections.Add(direction);
            }
            bossHealth = 0;
            deathStart = Find.TickManager.TicksGame;
            CancelLeap();
            jobs?.StopAll();
            pather?.StopDead();
            ReleaseAttackers();
            foreach (DesertWormHitbox part in hitboxes)
                if (part?.Spawned == true) part.Destroy();
            hitboxes.Clear();
            // No leftover outgoing shots may keep hurting colonists during the death presentation.
            foreach (Thing thing in new List<Thing>(Map.listerThings.AllThings))
                if (thing is DesertSandMissile shot && shot.Spawned && shot.Launcher == this)
                    shot.Destroy(DestroyMode.Vanish);
        }

        private void TickDeath()
        {
            if (!Spawned || Dead) return;
            int age = Find.TickManager.TicksGame - deathStart;
            while (shatteredSegments < SegmentCount && age >= ShakeTicks + shatteredSegments * BreakDelay)
            {
                Vector3 point = deathCenters[shatteredSegments++];
                if (point.ToIntVec3().InBounds(Map))
                    FleckMaker.ThrowDustPuffThick(point, Map, 1.8f * VisualScale, new Color(.65f, .45f, .25f));
            }
            if (age < ShakeTicks + (SegmentCount - 1) * BreakDelay + ShardTicks) return;
            Map map = Map;
            IntVec3 cell = Position;
            deathFinished = true;
            base.Kill(deathInstigator == null ? null : new DamageInfo(DamageDefOf.Blunt, 0, instigator: deathInstigator));
            if (!Dead) { deathFinished = false; return; }
            Corpse?.Destroy(DestroyMode.Vanish);
            if (!IsMinion) DropDefeatRewards(map, cell);
        }

        private void ExposeDeath()
        {
            Scribe_Values.Look(ref deathStart, "desertWormDeathStart", -1);
            Scribe_Values.Look(ref shatteredSegments, "desertWormShatteredSegments");
            Scribe_Values.Look(ref deathFinished, "desertWormDeathFinished");
            Scribe_Collections.Look(ref deathCenters, "desertWormDeathCenters", LookMode.Value);
            Scribe_Collections.Look(ref deathDirections, "desertWormDeathDirections", LookMode.Value);
            Scribe_References.Look(ref deathInstigator, "desertWormDeathInstigator");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && Dying &&
                (deathCenters?.Count != SegmentCount || deathDirections?.Count != SegmentCount))
            {
                UpdateSegmentPoses();
                deathCenters = new List<Vector3>(segmentCenters);
                deathDirections = new List<Vector3>(segmentDirections);
            }
        }

        private void DrawDeath(Material headMaterial, Material bodyMaterial, Material tailMaterial)
        {
            if (deathCenters?.Count != SegmentCount) return;
            float age = Find.TickManager.TicksGame - deathStart;
            for (int segment = 0; segment < SegmentCount; ++segment)
            {
                Material material = segment == 0 ? headMaterial : segment == SegmentCount - 1 ? tailMaterial : bodyMaterial;
                float breakAge = age - ShakeTicks - segment * BreakDelay;
                Vector3 center = deathCenters[segment];
                Vector3 forward = deathDirections[segment];
                Vector2 size = SizeOf(segment);
                float amplitude = (.035f + .25f * Mathf.Clamp01(age / ShakeTicks)) * VisualScale;
                Vector3 shake = new Vector3(Mathf.Sin(age * 2.5f + segment * 1.7f), 0,
                    Mathf.Cos(age * 1.9f + segment * 2.3f)) * amplitude;
                if (breakAge < 0)
                    DrawPiece(center + shake, Quaternion.Euler(0, Mathf.Sin(age * 1.3f + segment) * 7f, 0) * forward,
                        segment, material, size);
                else if (breakAge < ShardTicks)
                    WormShellShards.Draw(center, forward, size, material, segment, thingIDNumber,
                        breakAge / ShardTicks, ShardTicks / 60f, VisualScale);
            }
        }
    }

    // Four UV-clipped pieces of the original shell; no duplicate whole-segment sprites.
    [StaticConstructorOnStartup]
    internal static class WormShellShards
    {
        private static readonly Mesh[] meshes = new Mesh[4];
        private static readonly Vector2[] centers = new Vector2[4];
        private static readonly Dictionary<Material, Material> transparent = new();
        private static readonly MaterialPropertyBlock properties = new();

        static WormShellShards()
        {
            Vector2 middle = new Vector2(.47f, .54f);
            Vector2[] edges = { new(.51f, 0), new(1, .59f), new(.43f, 1), new(0, .44f) };
            Vector2[] corners = { new(1, 0), new(1, 1), new(0, 1), new(0, 0) };
            for (int i = 0; i < 4; i++)
            {
                Vector2[] uv = { middle, edges[i], corners[i], edges[(i + 1) % 4] };
                Vector2 center = (uv[0] + uv[1] + uv[2] + uv[3]) / 4f;
                centers[i] = center;
                var vertices = new Vector3[4];
                for (int v = 0; v < 4; v++) vertices[v] = new Vector3(uv[v].x - center.x, 0, uv[v].y - center.y);
                meshes[i] = new Mesh { name = "Desert worm shell shard " + i, vertices = vertices, uv = uv,
                    triangles = new[] { 0, 2, 1, 0, 3, 2 } };
                meshes[i].RecalculateNormals();
                meshes[i].RecalculateBounds();
            }
        }

        internal static void Draw(Vector3 origin, Vector3 forward, Vector2 size, Material source,
            int segment, int id, float progress, float duration, float scale)
        {
            if (!transparent.TryGetValue(source, out Material material))
                transparent[source] = material = MaterialPool.MatFrom((Texture2D)source.mainTexture, ShaderDatabase.Transparent, Color.white);
            Quaternion rotation = Quaternion.Euler(0, Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, 0);
            float seconds = progress * duration;
            properties.SetColor("_Color", new Color(1, 1, 1, 1 - Mathf.InverseLerp(.55f, 1f, progress)));
            for (int i = 0; i < 4; i++)
            {
                Vector2 c = centers[i];
                Vector3 outward = rotation * new Vector3(c.x - .5f, 0, c.y - .5f).normalized;
                float seed = Mathf.Abs(Mathf.Sin(id * .17f + segment * 12.31f + i * 7.73f));
                float speed = (3.5f + seed * 3.5f) * scale;
                Vector3 point = origin + rotation * new Vector3((c.x - .5f) * size.x, 0, (c.y - .5f) * size.y)
                    + outward * (speed * seconds * (1 - progress * .3f));
                point.z += Mathf.Sin(progress * Mathf.PI) * (1.3f + seed) * scale;
                point.y = AltitudeLayer.Pawn.AltitudeFor() + .04f + i * .001f;
                float spin = seconds * (100f + seed * 200f) * (i % 2 == 0 ? 1 : -1);
                Matrix4x4 matrix = Matrix4x4.TRS(point, rotation * Quaternion.Euler(0, spin, 0), new Vector3(size.x, 1, size.y));
                Graphics.DrawMesh(meshes[i], matrix, material, 0, null, 0, properties);
            }
        }
    }
}
