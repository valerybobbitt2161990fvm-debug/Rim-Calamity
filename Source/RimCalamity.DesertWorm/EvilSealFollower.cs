using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Apparel_EvilSealLight : Apparel_GiantPearl
    {
        private Pawn followerWearer;
        private Map followerMap;
        private EvilSealFollowerVisuals visuals;
        private Vector3 groundPosition;
        private Vector3 previousWearerPosition;
        private Vector3 forward;
        private float lastUpdateTime;
        private float animationPhase;

        private bool Crimson => def.defName == "RC_CrimsonHeartCharm";

        internal override float WornLightRadius => 3.5f;
        internal override ColorInt WornLightColor => Crimson
            ? new ColorInt(245, 132, 146, 0)
            : new ColorInt(171, 146, 243, 0);

        public override void Notify_Unequipped(Pawn pawn)
        {
            ResetFollower();
            base.Notify_Unequipped(pawn);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            ResetFollower();
            base.Destroy(mode);
        }

        internal override IntVec3 WornLightPosition(Pawn wearer, Map map)
        {
            Follow(wearer, map);
            return groundPosition.ToIntVec3();
        }

        internal bool IsFollowing(Map map) =>
            !Destroyed && followerMap == map && Wearer == followerWearer &&
            followerWearer is { Spawned: true, Dead: false } && followerWearer.Map == map;

        internal void DrawFollower(Map map)
        {
            // The same motion state drives the sprite and its native ground glower.
            SynchronizeLight();
            IntVec3 cell = groundPosition.ToIntVec3();
            if (!cell.InBounds(map) || cell.Fogged(map)) return;

            Vector3 point = groundPosition;
            point.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float angle;
            float size;
            if (Crimson)
            {
                float t = animationPhase;
                float height = followerWearer.pather?.Moving == true ? .49f : .18f;
                point.z += .07f + 4f * t * (1f - t) * height;
                angle = Mathf.Sin(t * 2f * Mathf.PI) * 10f;
                size = .57f;
            }
            else
            {
                float wave = Mathf.Sin(animationPhase * 2f * Mathf.PI);
                point.z += .53f + .12f * wave;
                angle = 0f;
                size = .50f;
            }

            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point,
                Quaternion.Euler(0f, angle, 0f), new Vector3(size, 1f, size)), Graphic.MatSingle, 0);
        }

        private void Follow(Pawn wearer, Map map)
        {
            Vector3 wearerPosition = wearer.DrawPos.Yto0();
            if (!wearerPosition.ToIntVec3().InBounds(map))
                wearerPosition = wearer.Position.ToVector3Shifted().Yto0();

            float now = Time.realtimeSinceStartup;
            float elapsed = now - lastUpdateTime;
            Vector3 step = wearerPosition - previousWearerPosition;
            bool changedWearerOrMap = followerWearer != wearer || followerMap != map;
            bool resetPosition = changedWearerOrMap || elapsed > .5f || elapsed < 0f || step.sqrMagnitude > 2.25f;
            if (changedWearerOrMap)
            {
                ResetFollower();
                followerWearer = wearer;
                followerMap = map;
                animationPhase = (thingIDNumber % 17) / 17f;
            }
            if (visuals == null)
            {
                visuals = map.GetComponent<EvilSealFollowerVisuals>();
                visuals?.Track(this);
            }
            if (resetPosition)
                forward = wearer.Rotation.FacingCell.ToVector3();
            else if (step.sqrMagnitude > .0001f && wearer.pather?.Moving == true)
                forward = step.normalized;

            int slot = FollowerSlot(wearer);
            float side = (slot & 1) == 0 ? -1f : 1f;
            Vector3 sideways = new Vector3(forward.z, 0f, -forward.x) * side;
            Vector3 goal = wearerPosition - forward * (.53f + .29f * (slot / 2)) + sideways * .66f;
            if (!CanPlace(goal, wearer, map)) goal = wearerPosition + sideways * .31f;
            if (!CanPlace(goal, wearer, map)) goal = wearer.Position.ToVector3Shifted().Yto0();

            previousWearerPosition = wearerPosition;
            lastUpdateTime = now;
            if (resetPosition || !CanPlace(groundPosition, wearer, map) ||
                (groundPosition - wearerPosition).sqrMagnitude > 3.24f)
            {
                groundPosition = goal;
                return;
            }
            if (Find.TickManager?.Paused == true || elapsed <= 0f) return;

            groundPosition = Vector3.Lerp(groundPosition, goal, 1f - Mathf.Exp(-elapsed * (Crimson ? 9f : 7f)));
            if (!CanPlace(groundPosition, wearer, map)) groundPosition = goal;
            animationPhase = Mathf.Repeat(animationPhase + elapsed * (Crimson ? 2.1f : .85f), 1f);
        }

        private int FollowerSlot(Pawn wearer)
        {
            int slot = 0;
            var worn = wearer.apparel.WornApparel;
            for (int i = 0; i < worn.Count && worn[i] != this; i++)
                if (worn[i] is Apparel_EvilSealLight { Destroyed: false }) slot++;
            return slot;
        }

        private static bool CanPlace(Vector3 position, Pawn wearer, Map map)
        {
            IntVec3 cell = position.ToIntVec3();
            return cell.InBounds(map) && (cell == wearer.Position ||
                (cell.Walkable(map) && GenSight.LineOfSight(wearer.Position, cell, map)));
        }

        private void ResetFollower()
        {
            EvilSealFollowerVisuals previous = visuals;
            previous?.Forget(this);
            ForgetFollowerVisuals(previous);
        }

        internal void ForgetFollowerVisuals(EvilSealFollowerVisuals source)
        {
            if (visuals != source) return;
            visuals = null;
            followerWearer = null;
            followerMap = null;
        }
    }

    public sealed class EvilSealFollowerVisuals : MapComponent
    {
        private readonly HashSet<Apparel_EvilSealLight> charms = new();
        private readonly List<Apparel_EvilSealLight> inactive = new();

        public EvilSealFollowerVisuals(Map map) : base(map) { }

        internal void Track(Apparel_EvilSealLight charm) => charms.Add(charm);
        internal void Forget(Apparel_EvilSealLight charm) => charms.Remove(charm);

        public override void MapComponentUpdate()
        {
            if (Find.CurrentMap != map || !WorldRendererUtility.DrawingMap || Find.CameraDriver == null) return;
            CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(3);
            foreach (Apparel_EvilSealLight charm in charms)
            {
                if (!charm.IsFollowing(map))
                {
                    inactive.Add(charm);
                    continue;
                }
                Pawn wearer = charm.Wearer;
                if (view.Contains(wearer.Position) && !wearer.Position.Fogged(map) &&
                    !wearer.IsPsychologicallyInvisible())
                    charm.DrawFollower(map);
            }
            foreach (Apparel_EvilSealLight charm in inactive)
            {
                charms.Remove(charm);
                charm.ForgetFollowerVisuals(this);
            }
            inactive.Clear();
        }

        public override void MapRemoved()
        {
            foreach (Apparel_EvilSealLight charm in charms) charm.ForgetFollowerVisuals(this);
            charms.Clear();
            inactive.Clear();
            base.MapRemoved();
        }
    }
}
