using System.Collections.Generic;
using RimCalamity;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    public sealed partial class DesertWorm : Pawn, IBossHealthPool, IBossDifficultyEncounter
    {
        private const int SegmentCount = 10;
        private const float WorldScale = 2.7f;
        private const float SegmentSpacing = 1.17f * WorldScale;
        private const float SampleSpacing = 0.20f;
        private const float TrailLength = SegmentSpacing * (SegmentCount - 1) + WorldScale;
        private const int MaxSamples = (int)(TrailLength / SampleSpacing) + 2;
        private const int ContactCooldown = 60;
        private const float HeadContactDamage = 15f;
        private const float BodyContactDamage = 10f;
        private static readonly Vector3 North = new Vector3(0, 0, 1);
        private static readonly Vector2 HeadSize = new Vector2(1.60f, 2.12f) * WorldScale;
        private static readonly Vector2 BodySegmentSize = new Vector2(1.43f, 1.61f) * WorldScale;
        private static readonly Vector2 TailSize = new Vector2(1.25f, 1.64f) * WorldScale;
        private readonly Vector3[] segmentCenters = new Vector3[SegmentCount];
        private readonly Vector3[] segmentDirections = new Vector3[SegmentCount];
        private List<DesertWormHitbox> hitboxes = new List<DesertWormHitbox>();
        private static ThingDef hitboxDef;
        private readonly List<(Pawn pawn, float amount)> contacts = new List<(Pawn, float)>();
        private readonly List<int> expiredContacts = new List<int>();
        private Dictionary<int, int> nextContactByPawn = new Dictionary<int, int>();
        private List<Vector3> trail = new List<Vector3>(MaxSamples);
        private Vector3 facing = North;
        private int nextAttackTick;
        private float bossHealth = -1f;
        private float savedBossHealthMaximum;
        private RCBossDifficulty encounterDifficulty;
        private bool difficultyAssigned;

        internal Vector3 Facing => facing;
        internal static int SpawnTrailCells => Mathf.CeilToInt(TrailLength);
        internal bool IsMinion => kindDef?.defName == "HORG_DesertWormMinion";
        private float VisualScale => IsMinion ? 0.55f : 1f;
        public RCBossDifficulty EncounterDifficulty => difficultyAssigned ? encounterDifficulty : BossDifficultyRules.Current;
        public bool AppliesBossDifficultyScaling => true;
        internal bool CanSplitAtHalfHealth => !IsMinion && EncounterDifficulty != RCBossDifficulty.Normal;
        internal bool CanPatrolSpit => EncounterDifficulty switch
        {
            RCBossDifficulty.Revengeance => !IsMinion,
            RCBossDifficulty.Death => true,
            _ => false
        };
        public float MaxBossHealth => BossDifficultyRules.ScaleHealth(IsMinion ? 100f : 300f, EncounterDifficulty);
        public float CurrentBossHealth => bossHealth < 0f ? MaxBossHealth : bossHealth;
        internal void SetEncounterDifficulty(RCBossDifficulty mode) { encounterDifficulty = mode; difficultyAssigned = true; }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            if (!difficultyAssigned)
            {
                encounterDifficulty = respawningAfterLoad ? RCBossDifficulty.Normal : BossDifficultyRules.Current;
                difficultyAssigned = true;
            }
            if (!respawningAfterLoad)
                nextAttackTick = Find.TickManager.TicksGame + Rand.RangeInclusive(360, 540);
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad)
                facing = Rotation.FacingCell.ToVector3();
            if (bossHealth < 0f)
            {
                bossHealth = respawningAfterLoad
                    ? MaxBossHealth * Mathf.Clamp01(health.summaryHealth.SummaryHealthPercent)
                    : MaxBossHealth;
                if (respawningAfterLoad)
                {
                    foreach (Hediff hediff in new List<Hediff>(health.hediffSet.hediffs))
                        if (hediff is Hediff_Injury) health.RemoveHediff(hediff);
                }
            }

            if (!respawningAfterLoad || trail.Count == 0)
                ResetTrail(Flat(DrawPos));
            else if (trail.Count < MaxSamples)
                ExtendSavedTrail();
            if (!respawningAfterLoad && !Untargetable)
                SyncHitboxes();
        }

        protected override void Tick()
        {
            if (Dying) { TickDeath(); return; }
            base.Tick();
            if (!Spawned || Dead)
                return;
            if (CurrentBossHealth <= 0f)
            {
                Kill(null);
                return;
            }
            if (TickSplitPhase())
                return;
            if (TickLeap())
                return;
            AdvanceTrail(Flat(DrawPos));
            UpdateSegmentPoses();
            SyncHitboxes();
            if (this.IsHashIntervalTick(10))
                TickPatrolSpit();
            if (!Downed && this.IsHashIntervalTick(5))
                ApplyContactDamage();
        }

        public float ReceiveBossDamage(float amount)
        {
            if (!Spawned || Dead || Untargetable || !float.IsFinite(amount) || amount <= 0f)
                return 0f;
            float spent = Mathf.Min(CurrentBossHealth, amount);
            if (CanSplitAtHalfHealth && splitState == 0)
                spent = Mathf.Min(spent, Mathf.Max(0f, CurrentBossHealth - MaxBossHealth * 0.5f));
            bossHealth = CurrentBossHealth - spent;
            if (CanSplitAtHalfHealth && splitState == 0 && bossHealth <= MaxBossHealth * 0.5f)
                splitState = 1;
            return spent;
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Dead && Spawned && CurrentBossHealth <= 0f)
                Kill(dinfo);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            ExposeSplitPhase();
            ExposeLeap();
            ExposeDeath();
            Scribe_Values.Look(ref nextSandSpitTick, "desertWormNextSandSpit");
            Scribe_Values.Look(ref nextAttackTick, "desertWormNextAttack");
            Scribe_Values.Look(ref facing, "desertWormFacing", North);
            Scribe_Values.Look(ref encounterDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
            Scribe_Values.Look(ref difficultyAssigned, "rcBossDifficultyAssigned", false);
            Scribe_Values.Look(ref bossHealth, "desertWormBossHealth", -1f);
            if (Scribe.mode == LoadSaveMode.Saving) savedBossHealthMaximum = MaxBossHealth;
            Scribe_Values.Look(ref savedBossHealthMaximum, "desertWormBossHealthMaximum", 0f);
            Scribe_Collections.Look(ref trail, "desertWormTrail", LookMode.Value);
            Scribe_Collections.Look(ref hitboxes, "desertWormHitboxes", LookMode.Reference);
            Scribe_Collections.Look(ref nextContactByPawn, "desertWormContactCooldowns", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                trail ??= new List<Vector3>(MaxSamples);
                hitboxes ??= new List<DesertWormHitbox>();
                nextContactByPawn ??= new Dictionary<int, int>();
                float oldMaximum = savedBossHealthMaximum > 0f ? savedBossHealthMaximum : (IsMinion ? 350f : 1000f);
                bossHealth = MigrateHealth(bossHealth, oldMaximum, MaxBossHealth);
                savedBossHealthMaximum = MaxBossHealth;
            }
        }

        internal static float MigrateHealth(float current, float previousMaximum, float maximum)
        {
            if (!float.IsFinite(current) || current < 0f) return -1f;
            return Mathf.Clamp01(current / previousMaximum) * maximum;
        }

        internal bool TryBeginAttack()
        {
            int now = Find.TickManager.TicksGame;
            if (now < nextAttackTick)
                return false;
            nextAttackTick = now + Rand.RangeInclusive(480, 720);
            return true;
        }

        // The map component draws the whole chain even when the head is outside the viewport.
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned)
                base.DynamicDrawPhaseAt(phase, drawLoc, flip);
        }

        public override void DrawGUIOverlay()
        {
            if (!Untargetable) base.DrawGUIOverlay();
        }

        private void ResetTrail(Vector3 head)
        {
            trail.Clear();
            for (int index = MaxSamples - 1; index >= 0; --index)
                trail.Add(head - facing * (index * SampleSpacing));
        }

        private void ExtendSavedTrail()
        {
            Vector3 oldest = trail[0];
            Vector3 direction = trail.Count > 1 ? (trail[1] - oldest).normalized : facing;
            if (direction.sqrMagnitude < 0.001f)
                direction = facing;
            int missing = MaxSamples - trail.Count;
            var extended = new List<Vector3>(MaxSamples);
            for (int index = missing; index > 0; --index)
                extended.Add(oldest - direction * (index * SampleSpacing));
            extended.AddRange(trail);
            trail = extended;
        }

        private void AdvanceTrail(Vector3 head)
        {
            if (trail.Count == 0 || (head - trail[trail.Count - 1]).sqrMagnitude > 9f)
                ResetTrail(head);

            Vector3 last = trail[trail.Count - 1];
            Vector3 displacement = head - last;
            float distance = displacement.magnitude;
            if (distance < SampleSpacing)
                return;

            Vector3 direction = displacement / distance;
            facing = direction;
            int samples = (int)(distance / SampleSpacing);
            for (int index = 1; index <= samples; ++index)
                trail.Add(last + direction * (index * SampleSpacing));
            if (trail.Count > MaxSamples)
                trail.RemoveRange(0, trail.Count - MaxSamples);
        }

        private void UpdateSegmentPoses(Vector3? headPosition = null)
        {
            Vector3 start = headPosition ?? Flat(DrawPos);
            int trailIndex = trail.Count - 1;
            Vector3 forward = facing;
            segmentCenters[0] = start;
            segmentDirections[0] = forward;

            for (int segment = 1; segment < SegmentCount; ++segment)
            {
                float remaining = SegmentSpacing * VisualScale;
                while (trailIndex >= 0)
                {
                    Vector3 backward = trail[trailIndex] - start;
                    float distance = backward.magnitude;
                    if (distance >= remaining)
                    {
                        forward = -backward / distance;
                        break;
                    }

                    remaining -= distance;
                    start = trail[trailIndex--];
                }

                start -= forward * remaining;
                segmentCenters[segment] = start;
                segmentDirections[segment] = forward;
            }
        }

        internal void DrawChain(Material headMaterial, Material bodyMaterial, Material tailMaterial)
        {
            if (Dying)
            {
                DrawDeath(headMaterial, bodyMaterial, tailMaterial);
                return;
            }
            if (Hidden)
                return;
            if (leapState != 0)
            {
                DrawLeap(headMaterial, bodyMaterial, tailMaterial);
                return;
            }
            UpdateSegmentPoses();
            for (int segment = 0; segment < SegmentCount; ++segment)
            {
                Material material = segment == 0 ? headMaterial : segment == SegmentCount - 1 ? tailMaterial : bodyMaterial;
                DrawPiece(segmentCenters[segment], segmentDirections[segment], segment, material, SizeOf(segment));
            }
        }

        private Vector2 SizeOf(int segment) =>
            (segment == 0 ? HeadSize : segment == SegmentCount - 1 ? TailSize : BodySegmentSize) * VisualScale;

        private void SyncHitboxes()
        {
            // The head remains the original pawn. The other nine targets track the same poses as the art.
            if (hitboxes.Count == 0)
                UpdateSegmentPoses();
            Map map = Map;
            for (int i = hitboxes.Count - 1; i >= 0; --i)
                if (hitboxes[i] == null || hitboxes[i].Destroyed || hitboxes[i].Map != map)
                    hitboxes.RemoveAt(i);

            for (int segment = 1; segment < SegmentCount; ++segment)
            {
                IntVec3 cell = segmentCenters[segment].ToIntVec3();
                DesertWormHitbox hitbox = null;
                foreach (DesertWormHitbox existing in hitboxes)
                {
                    if (existing.Segment == segment)
                    {
                        hitbox = existing;
                        break;
                    }
                }

                if (!cell.InBounds(map) || cell.Fogged(map))
                {
                    if (hitbox != null)
                    {
                        hitboxes.Remove(hitbox);
                        hitbox.Destroy();
                    }
                    continue;
                }

                // Keep the 3x3 grid footprint in bounds even if the sprite brushes the map edge.
                cell.x = Mathf.Clamp(cell.x, 1, map.Size.x - 2);
                cell.z = Mathf.Clamp(cell.z, 1, map.Size.z - 2);
                if (hitbox != null)
                {
                    if (hitbox.Position != cell) hitbox.Position = cell;
                    continue;
                }

                hitboxDef ??= DefDatabase<ThingDef>.GetNamed("HORG_DesertWormHitbox");
                ThingDef targetDef = IsMinion ? DefDatabase<ThingDef>.GetNamed("HORG_DesertWormMinionHitbox") : hitboxDef;
                hitbox = (DesertWormHitbox)ThingMaker.MakeThing(targetDef);
                hitbox.Initialize(this, segment, segment == SegmentCount - 1);
                // Moving targets may overlap each other on turns. Direct SpawnSetup avoids GenSpawn wiping them.
                hitbox.Rotation = Rot4.North;
                hitbox.Position = cell;
                hitbox.SpawnSetup(map, false);
                hitboxes.Add(hitbox);
            }
        }

        private void ApplyContactDamage()
        {
            int now = Find.TickManager.TicksGame;
            if (this.IsHashIntervalTick(300))
            {
                foreach (var entry in nextContactByPawn)
                    if (entry.Value <= now) expiredContacts.Add(entry.Key);
                foreach (int pawnId in expiredContacts)
                    nextContactByPawn.Remove(pawnId);
                expiredContacts.Clear();
            }

            Map map = Map;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn == this || pawn.Downed || pawn.Dead || !this.HostileTo(pawn) ||
                    (nextContactByPawn.TryGetValue(pawn.thingIDNumber, out int next) && now < next))
                    continue;

                Vector3 target = Flat(pawn.DrawPos);
                for (int segment = 0; segment < SegmentCount; ++segment)
                {
                    Vector3 offset = target - segmentCenters[segment];
                    if (offset.sqrMagnitude > 9f)
                        continue;
                    IntVec3 cell = segmentCenters[segment].ToIntVec3();
                    if (!cell.InBounds(map) || cell.Fogged(map))
                        continue;
                    Vector2 size = SizeOf(segment);
                    Vector3 forward = segmentDirections[segment];
                    float length = Vector3.Dot(offset, forward) / (size.y * 0.48f);
                    float width = (offset.x * forward.z - offset.z * forward.x) / (size.x * 0.45f);
                    if (length * length + width * width > 1f)
                        continue;
                    contacts.Add((pawn, segment == 0 ? HeadContactDamage : BodyContactDamage));
                    break;
                }
            }

            foreach (var hit in contacts)
            {
                if (Dead || !Spawned)
                    break;
                if (hit.pawn.Dead || hit.pawn.Map != map)
                    continue;
                nextContactByPawn[hit.pawn.thingIDNumber] = now + ContactCooldown;
                hit.pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, hit.amount, 0f, -1f, this));
            }
            contacts.Clear();
        }

        private void DrawPiece(Vector3 position, Vector3 forward, int segment, Material material, Vector2 size)
        {
            IntVec3 cell = position.ToIntVec3();
            if (leapState != 2 && (!cell.InBounds(Map) || cell.Fogged(Map)))
                return;
            position.y = AltitudeLayer.Pawn.AltitudeFor() + (SegmentCount - segment) * 0.002f;
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            Matrix4x4 matrix = Matrix4x4.TRS(position, Quaternion.Euler(0, yaw, 0),
                new Vector3(size.x, 1, size.y));
            Graphics.DrawMesh(MeshPool.plane10, matrix, material, 0, null, 0);
        }

        private static Vector3 Flat(Vector3 point) => new Vector3(point.x, 0, point.z);
    }

    public sealed class JobGiver_DesertWorm : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            var worm = (DesertWorm)pawn;
            if (worm.Untargetable)
                return JobMaker.MakeJob(JobDefOf.Wait, 60);
            if (worm.TryBeginAttack())
            {
                Pawn target = null;
                float nearest = 26f * 26f;
                foreach (Pawn colonist in pawn.Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                {
                    float distance = (colonist.Position - pawn.Position).LengthHorizontalSquared;
                    if (colonist.Downed || distance >= nearest || !pawn.HostileTo(colonist) ||
                        !pawn.CanReach(colonist, PathEndMode.Touch, Danger.Deadly))
                        continue;
                    target = colonist;
                    nearest = distance;
                }

                if (target != null)
                {
                    Job bite = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
                    bite.maxNumMeleeAttacks = 1;
                    bite.expiryInterval = 270;
                    bite.locomotionUrgency = LocomotionUrgency.Sprint;
                    return bite;
                }
            }

            Map map = pawn.Map;
            Vector3 origin = pawn.Position.ToVector3Shifted();
            for (int attempt = 0; attempt < 10; ++attempt)
            {
                Vector3 direction = Quaternion.Euler(0, Rand.Range(-75f, 75f), 0) * worm.Facing;
                IntVec3 waypoint = (origin + direction * Rand.Range(10f, 18f)).ToIntVec3();
                if (!waypoint.InBounds(map) || waypoint.CloseToEdge(map, 5) ||
                    !waypoint.Standable(map) || !pawn.CanReach(waypoint, PathEndMode.OnCell, Danger.Deadly))
                    continue;
                return PatrolTo(waypoint);
            }

            IntVec3 fallback = CellFinder.RandomClosewalkCellNear(map.Center, map, 12);
            return pawn.CanReach(fallback, PathEndMode.OnCell, Danger.Deadly) ? PatrolTo(fallback) : null;
        }

        private static Job PatrolTo(IntVec3 waypoint)
        {
            Job patrol = JobMaker.MakeJob(JobDefOf.Goto, waypoint);
            patrol.expiryInterval = 450;
            patrol.locomotionUrgency = LocomotionUrgency.Jog;
            return patrol;
        }
    }

    [StaticConstructorOnStartup]
    public sealed class DesertWormDrawer : MapComponent
    {
        private const string TextureRoot = "Things/Pawn/DesertWorm/";
        private static Material head;
        private static Material body;
        private static Material tail;
        private static ThingDef race;

        public DesertWormDrawer(Map map) : base(map) { }

        public override void MapComponentUpdate()
        {
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap != map ||
                map.Disposed || !WorldRendererUtility.DrawingMap)
                return;
            race ??= DefDatabase<ThingDef>.GetNamed("HORG_DesertWormRace");
            List<Thing> worms = map.listerThings.ThingsOfDef(race);
            if (worms.Count == 0)
                return;
            head ??= MaterialPool.MatFrom(TextureRoot + "Head", ShaderDatabase.Cutout);
            body ??= MaterialPool.MatFrom(TextureRoot + "Body", ShaderDatabase.Cutout);
            tail ??= MaterialPool.MatFrom(TextureRoot + "Tail", ShaderDatabase.Cutout);
            foreach (Thing thing in worms)
                ((DesertWorm)thing).DrawChain(head, body, tail);
        }
    }
}
