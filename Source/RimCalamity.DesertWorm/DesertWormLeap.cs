using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    public sealed partial class DesertWorm
    {
        private const int RunupTicks = 24;
        private const int FlightTicks = 120;
        private const int LandingRadius = 3;
        private int leapState;
        private int leapStart;
        private int nextLeapTick;
        private Vector3 leapFrom;
        private Vector3 leapRunupFrom;
        private Vector3 leapTo;
        private bool leapLanded;
        private WormLeapPath leapPath;
        private List<IntVec3> warningCells;
        private static Material warningFill;
        private static Material leapShadow;
        internal bool Untargetable => Dying || Hidden || leapState != 0;

        private bool TickLeap()
        {
            int now = Find.TickManager.TicksGame;
            if (IsMinion)
                return false;
            if (nextLeapTick == 0)
                nextLeapTick = now + 600;
            if (leapState == 0)
            {
                if (now < nextLeapTick || Downed || !TryLeapLanding(out leapTo))
                    return false;
                leapRunupFrom = Flat(DrawPos);
                leapFrom = leapRunupFrom + (leapTo - leapRunupFrom).normalized * 6f;
                leapFrom.x = Mathf.Clamp(leapFrom.x, 4, Map.Size.x - 5);
                leapFrom.z = Mathf.Clamp(leapFrom.z, 4, Map.Size.z - 5);
                leapStart = now;
                leapState = 1;
                leapLanded = false;
                leapPath = new WormLeapPath(leapFrom, leapTo, new Vector2(Map.Size.x, Map.Size.z));
                warningCells = null;
                jobs.StopAll();
                pather.StopDead();
                ReleaseAttackers();
                foreach (DesertWormHitbox part in hitboxes)
                    if (part?.Spawned == true) part.Destroy();
                hitboxes.Clear();
                Find.Selector.Deselect(this);
                FleckMaker.ThrowDustPuffThick(leapFrom, Map, 4f, new Color(0.78f, 0.61f, 0.34f));
                return true;
            }

            int age = now - leapStart;
            EnsureLeapPath();
            if (leapState == 1)
            {
                Vector3 point = RunupPoint(now);
                IntVec3 cell = point.ToIntVec3();
                if (cell != Position && cell.Standable(Map))
                {
                    Position = cell;
                    Notify_Teleported(false, true);
                }
                AdvanceTrail(point);
                if (age < RunupTicks)
                    return true;
                leapState = 2;
                FleckMaker.ThrowDustPuffThick(leapFrom, Map, 5f, new Color(0.78f, 0.61f, 0.34f));
            }
            if (!leapLanded && age >= RunupTicks + FlightTicks)
            {
                if (!LandingOpen(leapTo.ToIntVec3()))
                {
                    CancelLeap();
                    ResetTrail(Flat(DrawPos));
                    UpdateSegmentPoses();
                    SyncHitboxes();
                    return true;
                }
                leapLanded = true;
                ResolveLeapImpact(now);
            }

            float headDistance = LeapHeadDistance(now);
            float finish = Mathf.Min(leapPath.Length, leapPath.AirLength + TrailLength + 2f);
            if (headDistance < finish)
                return true;
            Position = leapPath.Point(finish).ToIntVec3();
            Notify_Teleported(false, true);
            facing = leapPath.Direction(finish);
            leapState = 0;
            nextLeapTick = now + Rand.RangeInclusive(720, 1080);
            nextAttackTick = now + 120;
            warningCells = null;
            trail.Clear();
            for (int index = MaxSamples - 1; index >= 0; --index)
                trail.Add(leapPath.Point(finish - index * SampleSpacing));
            // Keep the visual history, including the turn after touchdown, for normal patrol.
            UpdateSegmentPoses();
            SyncHitboxes();
            jobs.StopAll();
            leapPath = null;
            return true;
        }

        private void ResolveLeapImpact(int now)
        {
            FleckMaker.ThrowDustPuffThick(leapTo, Map, 6f, new Color(0.78f, 0.61f, 0.34f));
            ThrowSandMissiles();
            DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb")?.PlayOneShot(new TargetInfo(leapTo.ToIntVec3(), Map));
            var victims = new List<Pawn>();
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
                if (pawn != this && !pawn.Dead && this.HostileTo(pawn) &&
                    Mathf.Abs(pawn.DrawPos.x - leapTo.x) <= LandingRadius + 0.5f &&
                    Mathf.Abs(pawn.DrawPos.z - leapTo.z) <= LandingRadius + 0.5f)
                    victims.Add(pawn);
            foreach (Pawn pawn in victims)
            {
                nextContactByPawn[pawn.thingIDNumber] = now + ContactCooldown;
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 15f, 0f, -1, this));
            }
        }

        private bool LandingOpen(IntVec3 cell) =>
            cell.InBounds(Map) && !cell.CloseToEdge(Map, 8) && cell.Standable(Map) && !cell.Roofed(Map);

        private bool TryLeapLanding(out Vector3 target)
        {
            var candidates = new List<Pawn>();
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                if (!pawn.Downed && !pawn.Dead && this.HostileTo(pawn))
                    candidates.Add(pawn);
            target = default;
            if (candidates.Count == 0)
            {
                nextLeapTick = Find.TickManager.TicksGame + 120;
                return false;
            }
            Vector3 origin = Flat(DrawPos);
            Vector3 desired = Flat(candidates.RandomElement().DrawPos);
            Vector3 delta = desired - origin;
            if (delta.sqrMagnitude < 144f)
                desired = origin + Quaternion.Euler(0, Rand.Range(0f, 360f), 0) * North * 18f;
            else if (delta.sqrMagnitude > 1296f)
                desired = origin + delta.normalized * 36f;
            IntVec3 cell = desired.ToIntVec3();
            cell.x = Mathf.Clamp(cell.x, 8, Map.Size.x - 9);
            cell.z = Mathf.Clamp(cell.z, 8, Map.Size.z - 9);
            for (int attempt = 0; attempt < 24; ++attempt)
            {
                IntVec3 candidate = attempt == 0 ? cell : CellFinder.RandomClosewalkCellNear(cell, Map, 4);
                if (!LandingOpen(candidate))
                    continue;
                target = candidate.ToVector3Shifted();
                return true;
            }
            nextLeapTick = Find.TickManager.TicksGame + 120;
            return false;
        }

        private void ThrowSandMissiles()
        {
            ThingDef projectile = DefDatabase<ThingDef>.GetNamed("HORG_DesertWormSandMissile");
            // 普通难度跃击坠落碎石减半（6 发），复仇与死亡保持 12 发
            int count = EncounterDifficulty == RCBossDifficulty.Normal ? 6 : 12;
            float step = 360f / count;
            float offset = Rand.Range(0f, step);
            for (int shot = 0; shot < count; ++shot)
            {
                var bullet = (DanmakuBullet)ThingMaker.MakeThing(projectile);
                GenSpawn.Spawn(bullet, leapTo.ToIntVec3(), Map);
                bullet.LaunchAtAngle(this, leapTo, offset + shot * step + Rand.Range(-5f, 5f),
                    36f, Rand.Range(0.16f, 0.20f), ProjectileHitFlags.All);
            }
        }

        private void DrawLeap(Material headMaterial, Material bodyMaterial, Material tailMaterial)
        {
            EnsureLeapPath();
            if (!leapLanded)
            {
                if (warningCells == null)
                {
                    warningCells = new List<IntVec3>();
                    foreach (IntVec3 cell in CellRect.CenteredOn(leapTo.ToIntVec3(), LandingRadius))
                        if (cell.InBounds(Map)) warningCells.Add(cell);
                }
                warningFill ??= MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent,
                    new Color(1f, 0.50f, 0.12f, 0.18f));
                Vector3 marker = leapTo;
                marker.y = AltitudeLayer.MetaOverlays.AltitudeFor();
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(marker, Quaternion.identity,
                    new Vector3(7, 1, 7)), warningFill, 0, null, 0);
                GenDraw.DrawFieldEdges(warningCells, new Color(1f, 0.55f, 0.15f));
            }
            int now = Find.TickManager.TicksGame;
            float headDistance = LeapHeadDistance(now);
            if (leapState == 1)
                UpdateSegmentPoses(RunupPoint(now));
            for (int segment = SegmentCount - 1; segment >= 0; --segment)
            {
                Vector3 point, tangent;
                if (leapState == 1)
                {
                    point = segmentCenters[segment];
                    tangent = segmentDirections[segment];
                }
                else
                {
                    float distance = headDistance - segment * SegmentSpacing;
                    if (distance < 0)
                    {
                        point = PointOnOldTrail(-distance);
                        tangent = PointOnOldTrail(Mathf.Max(0, -distance - 0.1f)) - PointOnOldTrail(-distance + 0.1f);
                    }
                    else
                    {
                        point = leapPath.Point(distance);
                        tangent = leapPath.Direction(distance);
                        if (distance < leapPath.AirLength)
                        {
                            leapShadow ??= MaterialPool.MatFrom("Things/Mote/DustPuff", ShaderDatabase.Transparent,
                                new Color(0.12f, 0.08f, 0.04f, 0.18f));
                            Vector3 ground = leapPath.GroundPoint(distance);
                            ground.y = AltitudeLayer.Shadows.AltitudeFor();
                            Vector2 size = SizeOf(segment);
                            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(ground, Quaternion.identity,
                                new Vector3(size.x * 0.8f, 1, size.y * 0.7f)), leapShadow, 0, null, 0);
                        }
                    }
                }
                Material material = segment == 0 ? headMaterial : segment == SegmentCount - 1 ? tailMaterial : bodyMaterial;
                DrawPiece(point, tangent.normalized, segment, material, SizeOf(segment));
            }
        }

        private Vector3 PointOnOldTrail(float behind)
        {
            Vector3 point = leapFrom;
            for (int index = trail.Count - 1; index >= 0; --index)
            {
                float length = Vector3.Distance(point, trail[index]);
                if (length < 0.0001f)
                    continue;
                if (length >= behind)
                    return Vector3.Lerp(point, trail[index], behind / length);
                behind -= length;
                point = trail[index];
            }
            return point - facing * behind;
        }

        private void EnsureLeapPath()
        {
            leapPath ??= new WormLeapPath(leapFrom, leapTo, new Vector2(Map.Size.x, Map.Size.z));
        }

        private float LeapHeadDistance(int now) =>
            Mathf.Max(0, now - leapStart - RunupTicks) * leapPath.AirLength / FlightTicks;

        private Vector3 RunupPoint(int now)
        {
            float progress = Mathf.Clamp01((now - leapStart) / (float)RunupTicks);
            return Vector3.Lerp(leapRunupFrom, leapFrom, progress * progress);
        }

        private void CancelLeap()
        {
            leapState = 0;
            leapPath = null;
            leapLanded = false;
            warningCells = null;
            nextLeapTick = (Find.TickManager?.TicksGame ?? 0) + 360;
        }

        private void ExposeLeap()
        {
            Scribe_Values.Look(ref leapState, "desertWormLeapState");
            Scribe_Values.Look(ref leapStart, "desertWormLeapStart");
            Scribe_Values.Look(ref nextLeapTick, "desertWormNextLeap");
            Scribe_Values.Look(ref leapFrom, "desertWormLeapFrom");
            Scribe_Values.Look(ref leapRunupFrom, "desertWormRunupFrom", leapFrom);
            Scribe_Values.Look(ref leapTo, "desertWormLeapTo");
            Scribe_Values.Look(ref leapLanded, "desertWormLeapLanded");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                leapPath = null;
        }
    }

    public sealed class DesertSandMissile : DanmakuBullet
    {
        protected override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            if (Spawned && this.IsHashIntervalTick(5))
                FleckMaker.ThrowDustPuff(ExactPosition, Map, 0.6f);
        }
    }
}
