using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed partial class HiveMind
    {
        private enum RootMove { Idle, Forming, Volley, Pause, CloudWarning, Hidden }

        private sealed class ToxicCloud : IExposable
        {
            public IntVec3 cell = IntVec3.Invalid;
            public float radius = RainRadius;
            public int warnTicks = CloudWarningTicks;
            public int startsAt;
            public int duration = RainDuration;
            public int nextPulseAt;
            public int pulseInterval = RainPulseInterval;
            public float damage = 4f;

            public void ExposeData()
            {
                Scribe_Values.Look(ref cell, "cell", IntVec3.Invalid);
                Scribe_Values.Look(ref radius, "radius", RainRadius);
                Scribe_Values.Look(ref warnTicks, "warnTicks", CloudWarningTicks);
                Scribe_Values.Look(ref startsAt, "startsAt");
                Scribe_Values.Look(ref duration, "duration", RainDuration);
                Scribe_Values.Look(ref nextPulseAt, "nextPulseAt");
                Scribe_Values.Look(ref pulseInterval, "pulseInterval", RainPulseInterval);
                Scribe_Values.Look(ref damage, "damage", 4f);
            }
        }

        private const int BroodLimit = 14;
        private const float OrbitRadius = 4.8f;
        private const float OrbitStep = .016f;
        private const float PursuitSpeed = .088f;
        private const float PursuitDistance = 3.75f;
        private const int OrbitWindup = 132;
        private const int VolleySpacing = 3;
        private const int AfterVolleyPause = 42;
        private const int CloudWarningTicks = 48;
        private const int HideTicks = 132;
        private const int RainDuration = 168;
        private const int FirstRainPulse = 18;
        private const int RainPulseInterval = 54;
        private const float RainRadius = 2.7f;
        private const int MaxActiveClouds = 6;
        internal const string BroodClotDef = "RC_HiveMindBroodClot";

        private RootMove rootMove;
        private int rootStartedAt, rootEndsAt, orbitBeganAt, nextBroodShot;
        private int p1SporeNextAt, p1SporeStartedAt, p1SporeEndsAt;
        private Vector3 p1SporeDirection;
        private Pawn phaseOneFocus;
        private List<HiveMindBrood> brood = new(BroodLimit);
        private List<ToxicCloud> toxicClouds = new();
        private IntVec3 legacyRainCell = IntVec3.Invalid;
        private int legacyRainStartsAt, legacyNextRainPulseAt;
        private readonly List<Pawn> rainVictims = new();

        internal bool PhaseOneHidden => !secondPhase && rootMove == RootMove.Hidden;
        internal bool KeepsBrood => Spawned && !Dead && CurrentBossHealth > 0f && !secondPhase && !PhaseOneHidden;
        internal bool HasActiveClouds => Spawned && !Dead && toxicClouds.Count > 0;
        internal bool PhaseOneTelegraphingVolley => !secondPhase && !PhaseOneHidden && p1SporeEndsAt > 0;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (HasActiveClouds) map.GetComponent<HiveMindRainOnMap>()?.Track(this);
        }

        public override float ReceiveBossDamage(float amount) =>
            PhaseOneHidden ? 0f : base.ReceiveBossDamage(amount);

        public override void DrawGUIOverlay()
        {
            if (!PhaseOneHidden) base.DrawGUIOverlay();
        }

        private void TickPhaseOne()
        {
            if (!Spawned || Dead || CurrentBossHealth <= 0f) return;
            if (!PhaseOneHidden)
            {
                PursueNearestColonist();
                TickPhaseOneSporeVolley();
            }

            switch (rootMove)
            {
                case RootMove.Idle when Now >= rootEndsAt:
                    if (!ValidThreat(phaseOneFocus))
                    {
                        rootEndsAt = Now + 25;
                        break;
                    }
                    BeginOrbit();
                    break;
                case RootMove.Forming when Now >= rootEndsAt:
                    nextBroodShot = 0;
                    EnterRoot(RootMove.Volley, (BroodLimit - 1) * VolleySpacing);
                    FireReadyBroodShots();
                    break;
                case RootMove.Volley:
                    FireReadyBroodShots();
                    if (nextBroodShot == BroodLimit) EnterRoot(RootMove.Pause, AfterVolleyPause);
                    break;
                case RootMove.Pause when Now >= rootEndsAt:
                    // 普通难度一阶段不释放毒云，直接进入隐匿现身循环；复仇与死亡难度间歇释放毒云
                    if (EncounterDifficulty != RCBossDifficulty.Normal && WarnRain())
                        EnterRoot(RootMove.CloudWarning, CloudWarningTicks);
                    else
                        HideForRain();
                    break;
                case RootMove.CloudWarning when Now >= rootEndsAt:
                    HideForRain();
                    break;
                case RootMove.Hidden when Now >= rootEndsAt:
                    phaseOneFocus = ReappearNearColonist();
                    HiveMindPresentation.Burst(Map, FlightPosition, 2.35f);
                    p1SporeNextAt = Now + Rand.RangeInclusive(110, 170);
                    if (ValidThreat(phaseOneFocus)) BeginOrbit();
                    else EnterRoot(RootMove.Idle, 25);
                    break;
            }
        }

        // 死亡难度一阶段：本体时不时进行毒孢喷射（命中附加诅咒焰）
        private void TickPhaseOneSporeVolley()
        {
            if (EncounterDifficulty != RCBossDifficulty.Death) return;
            if (p1SporeEndsAt > 0)
            {
                if (Now >= p1SporeEndsAt)
                {
                    FireSporeVolley(p1SporeDirection);
                    p1SporeEndsAt = 0;
                    p1SporeNextAt = Now + Rand.RangeInclusive(210, 270);
                }
                return;
            }
            if (p1SporeNextAt <= 0)
            {
                p1SporeNextAt = Now + Rand.RangeInclusive(120, 180);
                return;
            }
            if (Now < p1SporeNextAt) return;
            if (rootMove != RootMove.Forming && rootMove != RootMove.Volley && rootMove != RootMove.Pause) return;
            Pawn target = ValidThreat(phaseOneFocus) ? phaseOneFocus : NearestColonist();
            if (target == null)
            {
                p1SporeNextAt = Now + 30;
                return;
            }
            Vector3 toTarget = Flat(target.DrawPos) - FlightPosition;
            float distance = toTarget.magnitude;
            if (distance < .05f || distance > VolleyRange + 2f || !GenSight.LineOfSight(Position, target.Position, Map, true))
            {
                p1SporeNextAt = Now + 25;
                return;
            }
            p1SporeDirection = toTarget / distance;
            p1SporeStartedAt = Now;
            p1SporeEndsAt = Now + VolleyTell;
            HiveMindPresentation.Burst(Map, FlightPosition, .9f);
        }

        private void CancelPhaseOneSporeVolley()
        {
            p1SporeEndsAt = 0;
        }

        private void PursueNearestColonist()
        {
            if (!ValidThreat(phaseOneFocus) || this.IsHashIntervalTick(15))
                phaseOneFocus = NearestColonist();
            if (!ValidThreat(phaseOneFocus)) return;
            Vector3 destination = Flat(phaseOneFocus.DrawPos);
            if ((destination - FlightPosition).sqrMagnitude > PursuitDistance * PursuitDistance)
                Advance(destination, PursuitSpeed);
        }

        private Pawn NearestColonist()
        {
            Pawn closest = null;
            float bestDistance = float.MaxValue;
            foreach (Pawn colonist in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (!ValidThreat(colonist)) continue;
                float distance = (Flat(colonist.DrawPos) - FlightPosition).sqrMagnitude;
                if (distance >= bestDistance) continue;
                closest = colonist;
                bestDistance = distance;
            }
            return closest ?? FindThreat(85f);
        }

        private Pawn ReappearNearColonist()
        {
            var candidates = new List<Pawn>();
            foreach (Pawn colonist in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                if (ValidThreat(colonist) && colonist != phaseOneFocus) candidates.Add(colonist);
            candidates.Shuffle();
            if (ValidThreat(phaseOneFocus)) candidates.Add(phaseOneFocus);
            if (candidates.Count == 0 && FindThreat(85f) is Pawn fallback)
                candidates.Add(fallback);

            foreach (Pawn colonist in candidates)
            {
                IntVec3 cell = FindRevealCell(colonist, 6f, 9.5f, requireSight: true);
                if (!cell.IsValid) cell = FindRevealCell(colonist, 4f, 13f, requireSight: false);
                if (!cell.IsValid) cell = FindRevealCell(colonist, 2.5f, 17f, requireSight: false, clearance: 2.5f);
                if (!cell.IsValid) continue;
                Vector3 point = Flat(cell.ToVector3Shifted());
                heading = (Flat(colonist.DrawPos) - point).normalized;
                MoveTo(point);
                return colonist;
            }
            return NearestColonist();
        }

        private IntVec3 FindRevealCell(Pawn colonist, float minRange, float maxRange, bool requireSight, float clearance = 4f)
        {
            Map map = Map;
            IntVec3 best = IntVec3.Invalid;
            int matches = 0;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(colonist.Position, maxRange, false))
            {
                if (cell.DistanceToSquared(colonist.Position) < minRange * minRange ||
                    cell.DistanceToSquared(Position) < clearance * clearance ||
                    !Open(cell, map) || cell.Fogged(map) || cell.GetFirstPawn(map) != null)
                    continue;
                if (!GenSight.LineOfSight(cell, colonist.Position, map, true) &&
                    (requireSight || !map.reachability.CanReach(colonist.Position, cell, PathEndMode.OnCell,
                        TraverseParms.For(TraverseMode.PassDoors)))) continue;
                bool crowded = false;
                foreach (Pawn other in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                {
                    if (!ValidThreat(other) || cell.DistanceToSquared(other.Position) >= clearance * clearance) continue;
                    crowded = true;
                    break;
                }
                if (!crowded && Rand.Range(0, ++matches) == 0) best = cell;
            }
            return best;
        }

        private void EnterRoot(RootMove state, int duration)
        {
            rootMove = state;
            rootStartedAt = Now;
            rootEndsAt = Now + duration;
        }

        private void BeginOrbit()
        {
            ClearBrood();
            EnterRoot(RootMove.Forming, OrbitWindup);
            orbitBeganAt = Now;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("RC_HiveMindBroodKind");
            if (kind == null) return;
            for (int slot = 0; slot < BroodLimit; slot++)
            {
                Vector3 point = TryOrbitPosition(slot, out Vector3 position) ? position : FlightPosition;
                var add = (HiveMindBrood)PawnGenerator.GeneratePawn(kind, Faction);
                add.Bind(this, slot);
                add.SetEncounterDifficulty(EncounterDifficulty);
                GenSpawn.Spawn(add, point.ToIntVec3(), Map);
                add.OrbitNow();
                brood.Add(add);
            }
        }

        internal Vector3 OrbitDirection(int slot)
        {
            float angle = slot * (2f * Mathf.PI / BroodLimit) + (Now - orbitBeganAt) * OrbitStep;
            return new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
        }

        internal bool TryOrbitPosition(int slot, out Vector3 point)
        {
            Vector3 direction = OrbitDirection(slot);
            for (float radius = OrbitRadius; radius >= 1.35f; radius -= .42f)
            {
                point = FlightPosition + direction * radius;
                IntVec3 cell = point.ToIntVec3();
                if (Open(cell, Map) && GenSight.LineOfSight(Position, cell, Map, true)) return true;
            }
            point = FlightPosition;
            return false;
        }

        private void FireReadyBroodShots()
        {
            // Each slot shoots once; killed servants leave a gap in this round.
            while (nextBroodShot < BroodLimit && Now >= rootStartedAt + nextBroodShot * VolleySpacing)
            {
                int slot = nextBroodShot++;
                foreach (HiveMindBrood add in brood)
                {
                    if (add is not { Spawned: true, Dead: false, Downed: false } || add.CurrentBossHealth <= 0f ||
                        add.OrbitSlot != slot || add.Map != Map) continue;
                    FireBroodClot(add);
                    break;
                }
            }
        }

        private void FireBroodClot(HiveMindBrood add)
        {
            ThingDef projectile = DefDatabase<ThingDef>.GetNamedSilentFail(BroodClotDef);
            if (projectile == null) return;
            add.OrbitNow();
            Vector3 direction = OrbitDirection(add.OrbitSlot);
            Vector3 mouth = add.FlightPosition + direction * .42f;
            IntVec3 cell = mouth.ToIntVec3();
            if (!HiveMindClot.Open(cell, Map) || !GenSight.LineOfSight(add.Position, cell, Map, true)) return;
            var clot = (HiveMindClot)GenSpawn.Spawn(projectile, cell, Map);
            // Launch from the servant, but keep the boss as the projectile owner so
            // the slow shot can finish flying after the orbit vanishes.
            clot.LaunchClot(this, mouth, direction, 21f);
            HiveMindSporeVisuals.Flash(Map, mouth, .56f);
        }

        private bool WarnRain()
        {
            Pawn chosen = null;
            int choices = 0;
            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (!ValidThreat(pawn) || Rand.Range(0, ++choices) != 0) continue;
                chosen = pawn;
            }
            if (chosen == null) return false;
            SpawnToxicCloud(chosen.Position, RainRadius, CloudWarningTicks, RainDuration, RainPulseInterval, 4f);
            return true;
        }

        internal void SpawnToxicCloud(IntVec3 cell, float radius, int warnTicks, int duration, int pulseInterval, float damage)
        {
            if (Map == null || !cell.InBounds(Map)) return;
            while (toxicClouds.Count >= MaxActiveClouds) toxicClouds.RemoveAt(0);
            int startsAt = Now + warnTicks;
            toxicClouds.Add(new ToxicCloud
            {
                cell = cell,
                radius = radius,
                warnTicks = warnTicks,
                startsAt = startsAt,
                duration = duration,
                nextPulseAt = startsAt + FirstRainPulse,
                pulseInterval = pulseInterval,
                damage = damage
            });
            Map.GetComponent<HiveMindRainOnMap>()?.Track(this);
        }

        private void HideForRain()
        {
            CancelPhaseOneSporeVolley();
            EnterRoot(RootMove.Hidden, HideTicks);
            ClearBrood();
            HiveMindPresentation.Burst(Map, FlightPosition, 2.35f);
            HiveMindConcealment.ReleaseAims(this);
        }

        private void TickRain()
        {
            if (toxicClouds.Count == 0) return;
            Map map = Map;
            for (int i = toxicClouds.Count - 1; i >= 0; i--)
            {
                ToxicCloud cloud = toxicClouds[i];
                if (!cloud.cell.IsValid || !cloud.cell.InBounds(map) || Now >= cloud.startsAt + cloud.duration)
                {
                    toxicClouds.RemoveAt(i);
                    continue;
                }
                if (Now < cloud.nextPulseAt) continue;
                cloud.nextPulseAt += cloud.pulseInterval;

                Vector3 center = cloud.cell.ToVector3Shifted().Yto0();
                float r2 = cloud.radius * cloud.radius;
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                {
                    if (ValidThreat(pawn) && (Flat(pawn.DrawPos) - center).sqrMagnitude <= r2 &&
                        GenSight.LineOfSight(cloud.cell, pawn.Position, map, true))
                        rainVictims.Add(pawn);
                }
                foreach (Pawn pawn in rainVictims)
                {
                    if (!Spawned || Dead || CurrentBossHealth <= 0f) break;
                    if (ValidThreat(pawn)) pawn.TakeDamage(new DamageInfo(DamageDefOf.Burn, cloud.damage, 0f, -1f, this));
                }
                rainVictims.Clear();
            }
            if (toxicClouds.Count == 0)
                map?.GetComponent<HiveMindRainOnMap>()?.Untrack(this);
        }

        internal void DrawActiveClouds()
        {
            if (!HasActiveClouds) return;
            for (int i = 0; i < toxicClouds.Count; i++)
            {
                ToxicCloud cloud = toxicClouds[i];
                if (!cloud.cell.IsValid || !cloud.cell.InBounds(Map) || cloud.cell.Fogged(Map)) continue;
                bool warning = Now < cloud.startsAt;
                int age = warning ? Now - (cloud.startsAt - cloud.warnTicks) : Now - cloud.startsAt;
                HiveMindRainVisual.Draw(cloud.cell.ToVector3Shifted(), cloud.radius, age,
                    warning ? cloud.warnTicks : cloud.duration, warning);
            }
        }

        private void ClearClouds()
        {
            if (toxicClouds.Count == 0) return;
            toxicClouds.Clear();
            Map?.GetComponent<HiveMindRainOnMap>()?.Untrack(this);
        }

        private void ClearBrood()
        {
            foreach (HiveMindBrood add in brood)
                if (add is { Destroyed: false, Spawned: true }) add.Destroy();
            brood.Clear();
        }

        private void ExposePhaseOne()
        {
            Scribe_Values.Look(ref rootMove, "hiveMindRootMove");
            Scribe_Values.Look(ref rootStartedAt, "hiveMindRootStartedAt");
            Scribe_Values.Look(ref rootEndsAt, "hiveMindRootEndsAt");
            Scribe_Values.Look(ref orbitBeganAt, "hiveMindOrbitBeganAt");
            Scribe_Values.Look(ref nextBroodShot, "hiveMindNextBroodShot");
            Scribe_Values.Look(ref p1SporeNextAt, "hiveMindP1SporeNextAt");
            Scribe_Values.Look(ref p1SporeStartedAt, "hiveMindP1SporeStartedAt");
            Scribe_Values.Look(ref p1SporeEndsAt, "hiveMindP1SporeEndsAt");
            Scribe_Values.Look(ref p1SporeDirection, "hiveMindP1SporeDirection");
            Scribe_Collections.Look(ref toxicClouds, "hiveMindToxicClouds", LookMode.Deep);
            Scribe_Values.Look(ref legacyRainCell, "hiveMindRainCell", IntVec3.Invalid);
            Scribe_Values.Look(ref legacyRainStartsAt, "hiveMindRainStartsAt");
            Scribe_Values.Look(ref legacyNextRainPulseAt, "hiveMindNextRainPulseAt");
            Scribe_References.Look(ref phaseOneFocus, "hiveMindPhaseOneFocus");
            Scribe_Collections.Look(ref brood, "hiveMindBrood", LookMode.Reference);
            brood ??= new List<HiveMindBrood>(BroodLimit);
            toxicClouds ??= new List<ToxicCloud>();
            if (Scribe.mode == LoadSaveMode.PostLoadInit && toxicClouds.Count == 0 && legacyRainCell.IsValid)
            {
                toxicClouds.Add(new ToxicCloud
                {
                    cell = legacyRainCell,
                    radius = RainRadius,
                    warnTicks = CloudWarningTicks,
                    startsAt = legacyRainStartsAt,
                    duration = RainDuration,
                    nextPulseAt = legacyNextRainPulseAt,
                    pulseInterval = RainPulseInterval,
                    damage = 4f
                });
                legacyRainCell = IntVec3.Invalid;
            }
        }
    }

    // The targeted colonist can be off-screen from the boss; draw active clouds with the
    // map so they remain visible when the camera is centered on the danger zone.
    public sealed class HiveMindRainOnMap : MapComponent
    {
        private readonly List<HiveMind> active = new();

        public HiveMindRainOnMap(Map map) : base(map) { }
        internal void Track(HiveMind boss) { if (!active.Contains(boss)) active.Add(boss); }
        internal void Untrack(HiveMind boss) => active.Remove(boss);

        public override void FinalizeInit()
        {
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (pawn is HiveMind { HasActiveClouds: true } boss) Track(boss);
        }

        public override void MapComponentDraw()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                HiveMind boss = active[i];
                if (!boss.HasActiveClouds) active.RemoveAt(i);
                else boss.DrawActiveClouds();
            }
        }
    }
}
