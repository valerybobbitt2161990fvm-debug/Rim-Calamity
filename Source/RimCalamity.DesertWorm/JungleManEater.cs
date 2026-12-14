using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class JungleManEater : Pawn
    {
        private const float Reach = 10f;
        private const float DriftSpeed = 1.8f;
        private const float ProbeSpeed = 3.0f;
        private const int WindupTicks = 30;
        private const int BiteCooldownTicks = 150;
        // Keep these names so older saves can still read their attack phase.
        private enum AttackPhase { Resting, Windup, Extending, Retracting }

        private Thing anchorBlock;
        private bool anchorEstablished;
        private IntVec3 rootCell = IntVec3.Invalid;
        private Vector3 headPosition;
        private Vector3 strikePoint;
        private Vector3 wanderPoint;
        private Vector3 velocity;
        private Vector3 facing = Vector3.right;
        private AttackPhase attackPhase;
        private int phaseTicks;
        private int cooldown;
        private int biteCooldown;
        private int wanderTicks;
        private bool initialized;

        public override Vector3 DrawPos => Spawned && !Dead && initialized
            ? new Vector3(headPosition.x, AltitudeLayer.Pawn.AltitudeFor(), headPosition.z)
            : base.DrawPos;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!rootCell.InBounds(map)) rootCell = Position;
            if (!initialized || !IsFinite(headPosition) || !headPosition.ToIntVec3().InBounds(map))
                headPosition = Position.ToVector3Shifted().Yto0();
            if (!IsFinite(velocity)) velocity = Vector3.zero;
            if (!IsFinite(facing) || facing.sqrMagnitude < .001f) facing = Vector3.right;
            initialized = true;
            pather?.StopDead();
            // Loaded Thing references are not checked here: cross-reference resolution
            // can still be pending. Fresh map generation supplies its block after Spawn.
        }

        internal void InitializeAnchor(Thing anchor, IntVec3 firstHeadCell)
        {
            if (anchor == null || anchor.Destroyed || !anchor.Spawned || anchor.Map != Map ||
                anchor.def.building?.isNaturalRock != true) return;

            anchorBlock = anchor;
            anchorEstablished = true;
            rootCell = anchor.Position;
            headPosition = Constrain(firstHeadCell.ToVector3Shifted().Yto0());
            velocity = Vector3.zero;
            facing = headPosition - rootCell.ToVector3Shifted().Yto0();
            facing = facing.sqrMagnitude > .001f ? facing.normalized : Vector3.right;
            initialized = true;
            cooldown = Rand.RangeInclusive(300, 480);
            biteCooldown = 60;
            BeginPhase(AttackPhase.Resting);
            ChooseWanderPoint();
            UpdateHeadCell();
        }

        private bool EnsureAnchor()
        {
            if (anchorEstablished)
            {
                if (anchorBlock != null && !anchorBlock.Destroyed && anchorBlock.Spawned &&
                    anchorBlock.Map == Map && anchorBlock.Position == rootCell) return true;
                // Mining its supporting block removes the plant; never attach it to a
                // replacement block or a different wall after that block has gone.
                Destroy(DestroyMode.Vanish);
                return false;
            }

            IntVec3 near = rootCell.InBounds(Map) ? rootCell : Position;
            if (!JungleUndergroundFauna.TryFindManEaterAnchor(Map, near, 18f, false,
                    out Thing anchor, out IntVec3 firstHeadCell) &&
                !JungleUndergroundFauna.TryFindManEaterAnchor(Map, near, 32f, false,
                    out anchor, out firstHeadCell))
            {
                Destroy(DestroyMode.Vanish);
                return false;
            }

            Vector3 previousHead = headPosition;
            InitializeAnchor(anchor, firstHeadCell);
            // Upgrade existing plants without moving an already valid head. A plant
            // too far from solid rock starts beside its newly identified support.
            if (IsFinite(previousHead) && previousHead.ToIntVec3().InBounds(Map) &&
                (previousHead - rootCell.ToVector3Shifted().Yto0()).sqrMagnitude <= Reach * Reach)
            {
                headPosition = previousHead.Yto0();
                UpdateHeadCell();
                ChooseWanderPoint();
            }
            return anchorEstablished;
        }

        protected override void Tick()
        {
            if (Spawned && !Dead && !EnsureAnchor()) return;
            pather?.StopDead();
            base.Tick();
            if (!Spawned || Dead || Downed) return;
            pather?.StopDead();
            if (cooldown > 0) cooldown--;
            if (biteCooldown > 0) biteCooldown--;
            phaseTicks++;

            switch (attackPhase)
            {
                case AttackPhase.Resting:
                case AttackPhase.Retracting:
                    Wander();
                    if (cooldown == 0) TryBeginProbe();
                    break;
                case AttackPhase.Windup:
                    // A brief slower approach gives the probe a readable start.
                    Steer(strikePoint, .55f, 3f);
                    if (phaseTicks >= WindupTicks) BeginPhase(AttackPhase.Extending);
                    break;
                case AttackPhase.Extending:
                    Steer(strikePoint, ProbeSpeed, 5f);
                    if ((headPosition - strikePoint).sqrMagnitude < .30f || phaseTicks >= 240)
                        ResumeWandering();
                    break;
            }

            if (biteCooldown == 0 && TryBite())
            {
                biteCooldown = BiteCooldownTicks;
                if (attackPhase == AttackPhase.Windup || attackPhase == AttackPhase.Extending)
                    ResumeWandering();
            }
        }

        private void Wander()
        {
            if (--wanderTicks <= 0 || !IsFinite(wanderPoint) ||
                (headPosition - wanderPoint).sqrMagnitude < .64f)
                ChooseWanderPoint();
            Steer(wanderPoint, DriftSpeed, 2.8f);
        }

        private void ChooseWanderPoint()
        {
            Vector3 root = rootCell.ToVector3Shifted().Yto0();
            Vector3 offset = headPosition - root;
            float currentAngle = offset.sqrMagnitude > .25f ? offset.AngleFlat() : Rand.Range(0f, 360f);
            float turn = Rand.Range(65f, 150f) * (Rand.Bool ? 1f : -1f);
            Vector3 direction = Quaternion.Euler(0f, currentAngle + turn, 0f) * Vector3.forward;
            wanderPoint = Constrain(root + direction * Rand.Range(3f, 9.2f));
            wanderTicks = Rand.RangeInclusive(150, 260);
        }

        private void TryBeginProbe()
        {
            cooldown = Rand.RangeInclusive(300, 480);
            // Wandering is its default behavior, even when colonists remain nearby.
            if (!Rand.Chance(.55f)) return;
            Pawn selected = null;
            int count = 0;
            Vector3 root = rootCell.ToVector3Shifted().Yto0();
            foreach (Pawn candidate in Map.mapPawns.AllPawnsSpawned)
            {
                if (!IsTarget(candidate) ||
                    (candidate.DrawPos.Yto0() - root).sqrMagnitude > Reach * Reach) continue;
                if (Rand.Range(0, ++count) == 0) selected = candidate;
            }
            if (selected == null) return;
            // Lock the location once. The head does not chase a dodging target.
            strikePoint = Constrain(selected.DrawPos.Yto0());
            BeginPhase(AttackPhase.Windup);
        }

        private bool IsTarget(Pawn pawn) => pawn != this && !pawn.Dead && !pawn.Downed &&
            pawn.Faction == Faction.OfPlayer && this.HostileTo(pawn);

        private bool TryBite()
        {
            foreach (Pawn target in Map.mapPawns.AllPawnsSpawned)
            {
                if (!IsTarget(target) || (target.DrawPos.Yto0() - headPosition).sqrMagnitude > .64f) continue;
                target.TakeDamage(new DamageInfo(DamageDefOf.Bite, 7f, .05f, facing.AngleFlat(), this));
                return true;
            }
            return false;
        }

        private void ResumeWandering()
        {
            cooldown = Rand.RangeInclusive(300, 480);
            BeginPhase(AttackPhase.Resting);
            ChooseWanderPoint();
        }

        private void Steer(Vector3 goal, float speed, float acceleration)
        {
            Vector3 delta = goal - headPosition;
            Vector3 desiredVelocity = delta.sqrMagnitude > .0001f ? delta.normalized * speed : Vector3.zero;
            velocity = Vector3.MoveTowards(velocity, desiredVelocity, acceleration / 60f);
            Vector3 next = Constrain(headPosition + velocity / 60f);
            Vector3 displacement = next - headPosition;
            headPosition = next;
            // Actual Pawn.Position follows the visible head, so damage and targeting
            // never remain back at the root. No terrain/LOS/path checks: it phases.
            UpdateHeadCell();
            if (displacement.sqrMagnitude > .000001f)
            {
                facing = Vector3.Lerp(facing, displacement.normalized, .16f).normalized;
                velocity = displacement * 60f;
            }
            else
            {
                velocity = Vector3.zero;
                if (attackPhase == AttackPhase.Resting || attackPhase == AttackPhase.Retracting)
                    wanderTicks = 0;
            }
        }

        private Vector3 Constrain(Vector3 point)
        {
            Vector3 root = rootCell.ToVector3Shifted().Yto0();
            point.y = 0f;
            Vector3 offset = point - root;
            if (offset.sqrMagnitude > Reach * Reach) point = root + offset.normalized * Reach;
            // Root is already inside these bounds, so clipping cannot increase reach.
            point.x = Mathf.Clamp(point.x, .05f, Map.Size.x - .05f);
            point.z = Mathf.Clamp(point.z, .05f, Map.Size.z - .05f);
            return point;
        }

        private void UpdateHeadCell()
        {
            IntVec3 cell = headPosition.ToIntVec3();
            if (Position != cell) Position = cell;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private void BeginPhase(AttackPhase phase)
        {
            attackPhase = phase;
            phaseTicks = 0;
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead || Downed)
            {
                base.DynamicDrawPhaseAt(phase, drawLoc, flip);
                return;
            }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;

            Vector3 root = rootCell.ToVector3Shifted();
            root.y = AltitudeLayer.Pawn.AltitudeFor() - .015f;
            Vector3 head = DrawPos;
            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            Quaternion rotation = Quaternion.Euler(0f, facing.AngleFlat() - 90f, 0f);
            // ManEater.png faces right. Its rear green joint is at pixel (26, 130)
            // in the 256x256 texture; rotate the scaled socket with the head sprite.
            Vector3 joint = head + rotation * new Vector3(
                -.3984375f * graphic.drawSize.x, 0f, -.0078125f * graphic.drawSize.y);
            joint.y = root.y;
            if (anchorEstablished)
                JungleManEaterDrawing.DrawStem(root, joint, rotation * Vector3.right, thingIDNumber);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(head,
                rotation,
                new Vector3(graphic.drawSize.x, 1f, graphic.drawSize.y)), graphic.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref anchorBlock, "manEaterAnchorBlock");
            Scribe_Values.Look(ref anchorEstablished, "manEaterAnchorEstablished");
            Scribe_Values.Look(ref rootCell, "manEaterRoot", IntVec3.Invalid);
            Scribe_Values.Look(ref headPosition, "manEaterHeadPosition");
            Scribe_Values.Look(ref strikePoint, "manEaterStrikePoint");
            Scribe_Values.Look(ref wanderPoint, "manEaterWanderPoint");
            Scribe_Values.Look(ref velocity, "manEaterVelocity");
            Scribe_Values.Look(ref facing, "manEaterFacing", Vector3.right);
            Scribe_Values.Look(ref attackPhase, "manEaterAttackPhase");
            Scribe_Values.Look(ref phaseTicks, "manEaterPhaseTicks");
            Scribe_Values.Look(ref cooldown, "manEaterCooldown");
            Scribe_Values.Look(ref biteCooldown, "manEaterBiteCooldown");
            Scribe_Values.Look(ref wanderTicks, "manEaterWanderTicks");
            Scribe_Values.Look(ref initialized, "manEaterInitialized");
        }
    }

    [StaticConstructorOnStartup]
    internal static class JungleManEaterDrawing
    {
        private static readonly Material StemOutline = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.08f, .20f, .055f));
        private static readonly Material Stem = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.27f, .60f, .12f));
        private static readonly Material Highlight = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.52f, .76f, .23f));

        internal static void DrawStem(Vector3 root, Vector3 joint, Vector3 headForward, int seed)
        {
            // Clasping roots sit on the supporting rock rather than on a ground tile.
            for (int i = 0; i < 5; i++)
            {
                Vector3 direction = Quaternion.Euler(0f, i * 72f + seed % 30, 0f) * Vector3.forward;
                Vector3 end = root + direction * .48f;
                DrawSegment(root, end, StemOutline, .24f);
                DrawSegment(root + Vector3.up * .002f, end + Vector3.up * .002f, Stem, .17f);
            }

            Vector3 delta = joint - root;
            Vector3 normal = new Vector3(-delta.z, 0f, delta.x).normalized;
            float time = (Find.TickManager?.TicksGame ?? 0) * .025f + seed % 37;
            float bend = Mathf.Min(delta.magnitude * .10f, .55f);
            Vector3 controlA = root + delta / 3f + normal * bend;
            // Approach the socket from behind the jaws, following their rotation.
            Vector3 controlB = joint - headForward * Mathf.Min(delta.magnitude * .2f, 1.25f);
            Vector3 previous = root;
            for (int i = 1; i <= 18; i++)
            {
                float t = i / 18f;
                float u = 1f - t;
                float envelope = Mathf.Sin(t * Mathf.PI);
                float sway = envelope * envelope * Mathf.Sin(t * Mathf.PI * 2f + time) * .11f;
                Vector3 next = root * (u * u * u) + controlA * (3f * u * u * t)
                    + controlB * (3f * u * t * t) + joint * (t * t * t) + normal * sway;
                float taper = Mathf.Lerp(1f, .65f, Mathf.InverseLerp(.80f, 1f, t));
                DrawSegment(previous, next, StemOutline, .24f * taper);
                DrawSegment(previous + Vector3.up * .002f, next + Vector3.up * .002f, Stem, .18f * taper);
                DrawSegment(previous + Vector3.up * .004f + normal * .035f,
                    next + Vector3.up * .004f + normal * .035f, Highlight, .045f * taper);
                previous = next;
            }
        }

        private static void DrawSegment(Vector3 start, Vector3 end, Material material, float width)
        {
            Vector3 delta = end - start;
            if (delta.sqrMagnitude < .0001f) return;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS((start + end) * .5f,
                Quaternion.Euler(0f, delta.AngleFlat(), 0f), new Vector3(width, 1f, delta.magnitude + .04f)), material, 0);
        }
    }
}
