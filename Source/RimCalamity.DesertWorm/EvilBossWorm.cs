using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class EaterOfWorlds : EvilBossPawn
    {
        public const int PartCount = 20;
        public const float EncounterMaxHealth = 600f;
        public const float SegmentHealth = EncounterMaxHealth / PartCount;
        private const float PartSpacing = 2.2f;
        private const int TrailLimit = 256;
        private const float CruiseSpeed = .13f;
        private const float ChargeSpeed = .17f;
        private const float ChargeRange = 26f;
        private const int ChargeTicks = 96;
        private const int MinCruiseTicks = 210;
        private const int MaxCruiseTicks = 340;
        private const int ChargeRetryTicks = 90;
        private List<EaterOfWorldsPart> parts = new List<EaterOfWorldsPart>();
        private List<Vector3> trail = new List<Vector3>();
        private bool partsCreated;
        private bool segmentHealthReady;
        private int encounterId;
        private Dictionary<int, int> hits = new Dictionary<int, int>();
        private Vector3 goal;
        private int nextGoal;
        private int nextCharge = -1;
        private int chargeUntil;
        private int nextCursedVolley = -1;
        private float DifficultySpeedFactor => EncounterDifficulty switch
        {
            RCBossDifficulty.Normal => .88f,
            RCBossDifficulty.Death => 1.08f,
            _ => 1f
        };
        public int EncounterId => encounterId == 0 ? thingIDNumber : encounterId;
        protected override float BaseBossHealth => SegmentHealth;
        public float EncounterMaxBossHealth => MaxBossHealth * PartCount;
        public override bool ShowBossBar => true;
        public override string BattleStatus => "各体节独立受伤";
        public float FragmentHealth
        {
            get
            {
                // Until the first tick migrates a legacy save, its stored HP is already the whole encounter's HP.
                if (!segmentHealthReady && partsCreated) return CurrentBossHealth;
                if (!partsCreated) return CurrentBossHealth + (PartCount - 1) * MaxBossHealth;
                float remaining = CurrentBossHealth;
                foreach (EaterOfWorldsPart part in parts)
                    if (part?.Spawned == true && !part.Dead && part.Map == Map) remaining += part.CurrentBossHealth;
                return remaining;
            }
        }

        public override float ReceiveBossDamage(float amount)
        {
            if (Spawned && !Dead && float.IsFinite(amount) && amount > 0f) EnsureSegments();
            return base.ReceiveBossDamage(amount);
        }

        protected override void TickEncounter()
        {
            EnsureSegments();
            UpdateSteering(Now);
            // Unlike the brain, this is a burrowing worm: cavern walls are not
            // navigation barriers. Only the map boundary constrains its path.
            Vector3 delta = Flat(goal) - flightPosition;
            if (delta.sqrMagnitude > .0001f)
            {
                Vector3 desiredDir = delta.normalized;
                float turnRate = chargeUntil > 0 ? .09f : .065f;
                heading = Vector3.RotateTowards(heading.sqrMagnitude > .001f ? heading.normalized : desiredDir, desiredDir, turnRate, 0f).normalized;
                float speed = (chargeUntil > 0 ? ChargeSpeed : CruiseSpeed) * DifficultySpeedFactor;
                MoveTo(BoundGoal(flightPosition + heading * speed));
            }
            if (trail.Count == 0 || (trail[0] - flightPosition).sqrMagnitude >= .035f)
            { trail.Insert(0, flightPosition); if (trail.Count > TrailLimit) trail.RemoveAt(trail.Count - 1); }
            foreach (EaterOfWorldsPart part in parts)
            {
                if (part == null || !part.Spawned || part.Dead || part.Map != Map) continue;
                Vector3 point = AtDistance(part.SegmentIndex * PartSpacing);
                Vector3 forward = AtDistance(Mathf.Max(0, part.SegmentIndex * PartSpacing - .35f)) - point;
                part.Follow(point, forward.sqrMagnitude > .001f ? forward.normalized : heading);
            }
            if (this.IsHashIntervalTick(5)) HitAt(flightPosition, 1.5f, 10f);
            TickCursedVolley();
        }

        // 复仇及以上难度：体节间歇向附近殖民者喷出绿色诅咒焰球，死亡难度弹速更快
        private void TickCursedVolley()
        {
            if (EncounterDifficulty == RCBossDifficulty.Normal) return;
            if (nextCursedVolley < 0) nextCursedVolley = Now + Rand.RangeInclusive(300, 420);
            if (Now < nextCursedVolley) return;
            nextCursedVolley = Now + Rand.RangeInclusive(300, 420);
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(EncounterDifficulty == RCBossDifficulty.Death ? "RC_CursedFlameBall_Death" : "RC_CursedFlameBall");
            if (def == null) return;
            var shooters = new List<EaterOfWorldsPart>();
            foreach (EaterOfWorldsPart part in parts)
                if (part != null && part.Spawned && !part.Dead && part.Map == Map && !part.Position.Fogged(Map)) shooters.Add(part);
            if (shooters.Count == 0) return;
            shooters.Shuffle();
            for (int i = 0; i < Mathf.Min(2, shooters.Count); i++)
            {
                EaterOfWorldsPart shooter = shooters[i];
                Pawn target = VolleyTarget(shooter, 30f);
                if (target == null) continue;
                Vector3 origin = Flat(shooter.DrawPos);
                if ((Flat(target.DrawPos) - origin).sqrMagnitude < .01f) continue;
                if (ThingMaker.MakeThing(def) is not CursedFlameBall ball) continue;
                GenSpawn.Spawn(ball, origin.ToIntVec3(), Map);
                ball.LaunchAt(this, origin, target);
            }
        }

        private Pawn VolleyTarget(Pawn shooter, float range)
        {
            var candidates = new List<Pawn>();
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn)) continue;
                if ((Flat(pawn.DrawPos) - Flat(shooter.DrawPos)).sqrMagnitude > range * range) continue;
                if (!GenSight.LineOfSight(shooter.Position, pawn.Position, Map, true)) continue;
                candidates.Add(pawn);
            }
            return candidates.Count == 0 ? null : candidates.RandomElement();
        }

        private void UpdateSteering(int now)
        {
            if (nextCharge < 0)
            {
                // New encounters and saves without cruise timers start by wandering.
                nextCharge = now + Rand.RangeInclusive(MinCruiseTicks, MaxCruiseTicks);
                nextGoal = now;
            }

            bool hasGoal = goal.ToIntVec3().InBounds(Map) && (goal - flightPosition).sqrMagnitude > 4f;
            Pawn anchor = Target(220f);
            if (chargeUntil > 0)
            {
                if (now < chargeUntil && hasGoal) return;
                chargeUntil = 0;
                nextCharge = now + Rand.RangeInclusive(MinCruiseTicks, MaxCruiseTicks);
                goal = ChooseCruiseGoal(anchor);
                nextGoal = now + 110;
                return;
            }

            if (now >= nextCharge)
            {
                nextCharge = now + ChargeRetryTicks;
                Pawn target = Target(ChargeRange);
                if (target != null)
                {
                    Vector3 direction = (Flat(target.DrawPos) - flightPosition).normalized;
                    if (direction.sqrMagnitude < .001f) direction = heading;
                    Vector3 destination = BoundGoal(Flat(target.DrawPos) + direction * 8.5f);
                    if ((destination - flightPosition).sqrMagnitude > 4f)
                    {
                        goal = destination;
                        chargeUntil = now + ChargeTicks;
                        return;
                    }
                }
            }

            // 若漂离殖民者过远，立即拉回殖民者周围的巡游环带，严禁游向地图边缘
            bool tooFar = anchor != null && (Flat(anchor.DrawPos) - flightPosition).sqrMagnitude > 22f * 22f;
            if (now < nextGoal && hasGoal && !tooFar) return;
            goal = ChooseCruiseGoal(anchor);
            nextGoal = now + (tooFar ? 75 : 115);
        }

        private Vector3 ChooseCruiseGoal(Pawn anchor)
        {
            if (anchor != null)
            {
                Vector3 center = Flat(anchor.DrawPos);
                Vector3 fromCenter = flightPosition - center;
                float dist = fromCenter.magnitude;
                float orbitDir = (thingIDNumber & 1) == 0 ? 1f : -1f;
                if (dist > 20f)
                {
                    // 从远处快速贴向殖民者周围 12~14 格巡游环
                    Vector3 inward = -fromCenter / dist;
                    Vector3 tangent = new Vector3(-inward.z, 0f, inward.x) * orbitDir;
                    return BoundGoal(center - inward * 12f + tangent * 6f);
                }
                float baseAngle = dist > .5f ? Mathf.Atan2(fromCenter.z, fromCenter.x) : Rand.Range(0f, Mathf.PI * 2f);
                float nextAngle = baseAngle + orbitDir * Rand.Range(.85f, 1.45f);
                float radius = Rand.Range(10.5f, 16.5f);
                return BoundGoal(center + new Vector3(Mathf.Cos(nextAngle) * radius, 0f, Mathf.Sin(nextAngle) * radius));
            }
            for (int attempt = 0; attempt < 5; attempt++)
            {
                Vector3 direction = Quaternion.AngleAxis(Rand.Range(-65f, 65f), Vector3.up) * heading;
                Vector3 candidate = BoundGoal(flightPosition + direction * Rand.Range(14f, 22f));
                if ((candidate - flightPosition).sqrMagnitude >= 64f) return candidate;
            }
            Vector3 backIn = (Flat(Map.Center.ToVector3Shifted()) - flightPosition).normalized;
            if (backIn.sqrMagnitude < .001f) backIn = -heading;
            return BoundGoal(flightPosition + backIn * 16f);
        }

        private Vector3 BoundGoal(Vector3 point) => new Vector3(
            Mathf.Clamp(point.x, 2.5f, Map.Size.x - 3.5f), 0,
            Mathf.Clamp(point.z, 2.5f, Map.Size.z - 3.5f));

        internal void EnsureSegments()
        {
            if (!segmentHealthReady)
            {
                segmentHealthReady = true;
                if (partsCreated)
                {
                    float migratedHealth = SegmentHealth * Mathf.Clamp01(CurrentBossHealth / EncounterMaxHealth);
                    SetBossHealth(migratedHealth);
                    parts.RemoveAll(part => part == null || part.Destroyed || part.Dead);
                    CreateParts();
                    for (int i = 0; i < parts.Count; i++)
                    {
                        parts[i].SetOwner(this, i + 1);
                        parts[i].SetSegmentHealth(migratedHealth);
                    }
                }
            }
            if (!partsCreated) CreateParts();
        }

        internal bool IsTail(EaterOfWorldsPart part) => parts.Count > 0 && parts[parts.Count - 1] == part;

        internal void BreakAt(EaterOfWorldsPart broken)
        {
            EnsureSegments();
            int cut = parts.IndexOf(broken);
            if (cut < 0) return;

            int rearLength = parts.Count - cut - 1;
            if (rearLength >= 2)
            {
                EaterOfWorlds rear = PromoteFragment(cut + 1);
                rear.SteerAway(38f);
                SteerAway(-38f);
            }
            else if (rearLength == 1)
            {
                parts[cut + 1].Destroy(DestroyMode.Vanish);
            }
            parts.RemoveRange(cut, rearLength + 1);

            // A severed singleton cannot survive as an independent worm.
            if (parts.Count == 0) base.Kill(null);
            if (broken.Map?.flecks != null)
                FleckMaker.ThrowDustPuff(broken.FlightPosition, broken.Map, 1.8f);
        }

        private EaterOfWorlds PromoteFragment(int start)
        {
            EaterOfWorldsPart promoted = parts[start];
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_EaterOfWorldsKind");
            var head = (EaterOfWorlds)PawnGenerator.GeneratePawn(kind, Faction);
            head.SetEncounterDifficulty(EncounterDifficulty);
            head.encounterId = EncounterId;
            head.partsCreated = true;
            head.segmentHealthReady = true;
            head.SetBossHealth(promoted.CurrentBossHealth);
            head.heading = promoted.Forward;
            head.hits = new Dictionary<int, int>(hits);

            Vector3 origin = promoted.FlightPosition;
            head.trail.Add(origin);
            // Seed the new path from the old one so the rear half keeps its shape on the split frame.
            float offset = promoted.SegmentIndex * PartSpacing;
            int followers = parts.Count - start - 1;
            for (int sample = 1; sample <= followers * 10; sample++)
                head.trail.Add(AtDistance(offset + sample * (PartSpacing / 10f)));

            GenSpawn.Spawn(head, promoted.Position, Map);
            head.MoveTo(origin);
            for (int i = start + 1; i < parts.Count; i++)
            {
                EaterOfWorldsPart follower = parts[i];
                follower.SetOwner(head, i - start);
                head.parts.Add(follower);
            }
            promoted.Destroy(DestroyMode.Vanish);
            return head;
        }

        private void SteerAway(float angle)
        {
            Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * heading;
            goal = BoundGoal(flightPosition + direction * 7f);
            int now = Now;
            nextGoal = now + 48;
            chargeUntil = 0;
            nextCharge = now + Rand.RangeInclusive(MinCruiseTicks, MaxCruiseTicks);
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Destroyed || Dead) return;
            if (Spawned)
            {
                EnsureSegments();
                if (parts.Count >= 2)
                {
                    EaterOfWorlds successor = PromoteFragment(0);
                    successor.SteerAway(0f);
                    parts.Clear();
                }
            }
            base.Kill(dinfo, exactCulprit);
        }

        protected override void SettleDefeatReward(Map map, IntVec3 cell)
        {
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (pawn is EaterOfWorlds other && other != this && !other.Dead && other.EncounterId == EncounterId) return;
            map.GetComponent<EvilBossRewards>().Queue(EncounterId, cell, false);
        }

        public override string GetInspectString() => base.GetInspectString() + $"\n头节生命值：{Mathf.CeilToInt(CurrentBossHealth)}/{MaxBossHealth:0}";
        private Vector3 AtDistance(float distance)
        {
            if (trail.Count == 0) return flightPosition;
            for (int i = 1; i < trail.Count; i++)
            {
                float span = (trail[i] - trail[i - 1]).magnitude;
                if (span >= distance && span > .0001f) return Vector3.Lerp(trail[i - 1], trail[i], distance / span);
                distance -= span;
            }
            return trail[trail.Count - 1];
        }
        private void CreateParts()
        {
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("RC_EaterOfWorldsPartKind");
            if (kind == null) return;
            if (trail.Count == 0) trail.Add(flightPosition);
            // Start inside the summon clearing and uncoil along the travelled
            // path. Every following section is an actual targetable Pawn.
            for (int i = parts.Count + 1; i < PartCount; i++)
            {
                var part = (EaterOfWorldsPart)PawnGenerator.GeneratePawn(kind, Faction);
                part.SetOwner(this, i);
                part.SetEncounterDifficulty(EncounterDifficulty);
                Vector3 point = AtDistance(i * PartSpacing);
                GenSpawn.Spawn(part, point.ToIntVec3(), Map);
                part.Follow(point, heading);
                parts.Add(part);
            }
            partsCreated = true;
        }
        internal void HitAt(Vector3 point, float radius, float damage)
        {
            foreach (Pawn pawn in new List<Pawn>(Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)))
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn) || (Flat(pawn.DrawPos) - Flat(point)).sqrMagnitude > radius * radius ||
                    hits.TryGetValue(pawn.thingIDNumber, out int next) && Now < next || !GenSight.LineOfSight(point.ToIntVec3(), pawn.Position, Map, true)) continue;
                hits[pawn.thingIDNumber] = Now + 60; // One worm contact, not ten overlapping hits.
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, damage, 0f, -1f, this));
            }
        }
        protected override void CleanupEncounter()
        {
            foreach (EaterOfWorldsPart part in parts) if (part != null && !part.Destroyed) part.Destroy(DestroyMode.Vanish);
            parts.Clear();
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase == DrawPhase.Draw && !Position.Fogged(Map)) EvilBossDrawing.Sprite(DrawPos, "RimCalamity/EvilCaverns/EaterHead", 3.5f, heading.AngleFlat());
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Collections.Look(ref parts, "evilWormParts", LookMode.Reference);
            Scribe_Collections.Look(ref trail, "evilWormTrail", LookMode.Value); Scribe_Values.Look(ref partsCreated, "evilWormPartsCreated");
            Scribe_Collections.Look(ref hits, "evilWormContacts", LookMode.Value, LookMode.Value);
            Scribe_Values.Look(ref goal, "evilWormGoal"); Scribe_Values.Look(ref nextGoal, "evilWormNextGoal");
            Scribe_Values.Look(ref nextCharge, "evilWormNextCharge", -1);
            Scribe_Values.Look(ref chargeUntil, "evilWormChargeUntil");
            Scribe_Values.Look(ref nextCursedVolley, "evilWormNextCursedVolley", -1);
            Scribe_Values.Look(ref encounterId, "evilWormEncounterId");
            Scribe_Values.Look(ref segmentHealthReady, "evilWormSegmentHealthReady");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { parts ??= new List<EaterOfWorldsPart>(); trail ??= new List<Vector3>(); hits ??= new Dictionary<int, int>(); }
        }
    }
    public sealed class EaterOfWorldsPart : EvilBossPawn
    {
        private EaterOfWorlds owner;
        private int index;
        internal int SegmentIndex => index;
        internal Vector3 Forward => heading;
        internal bool IsTail => owner?.IsTail(this) == true;
        protected override float BaseBossHealth => EaterOfWorlds.SegmentHealth;
        internal void SetSegmentHealth(float value) => SetBossHealth(value);
        public void SetOwner(EaterOfWorlds worm, int segment) { owner = worm; index = segment; }
        public override float ReceiveBossDamage(float amount)
        {
            if (owner?.Spawned != true || owner.Dead || owner.Map != Map) return 0;
            owner.EnsureSegments();
            return base.ReceiveBossDamage(amount);
        }
        internal void Follow(Vector3 point, Vector3 forward) { heading = forward; MoveTo(point); }
        protected override void TickEncounter()
        {
            if (owner == null || !owner.Spawned || owner.Dead || owner.Map != Map) { Destroy(); return; }
            owner.EnsureSegments();
            if (this.IsHashIntervalTick(5)) owner.HitAt(flightPosition, 1.25f, 6f);
        }
        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Destroyed || Dead) return;
            if (owner?.Spawned == true && !owner.Dead) owner.BreakAt(this);
            if (!Destroyed && !Dead) base.Kill(dinfo, exactCulprit);
        }
        public override string GetInspectString() => base.GetInspectString() + $"\n{(IsTail ? "尾节" : "体节")}生命值：{Mathf.CeilToInt(CurrentBossHealth)}/{MaxBossHealth:0}";
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase == DrawPhase.Draw && !Position.Fogged(Map)) EvilBossDrawing.Sprite(DrawPos, "RimCalamity/EvilCaverns/" + (IsTail ? "EaterTail" : "EaterBody"), 3.1f, heading.AngleFlat());
        }
        public override void ExposeData() { base.ExposeData(); Scribe_References.Look(ref owner, "evilWormOwner"); Scribe_Values.Look(ref index, "evilWormIndex"); }
    }
}
