using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace RimCalamity
{
    public sealed class BeenadeProjectile : AstralShieldExplosive
    {
        private Faction sourceFaction;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            sourceFaction = launcher?.Faction;
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
        }

        protected override void Explode()
        {
            Map map = Map;
            IntVec3 cell = Position;
            Destroy(DestroyMode.Vanish);
            if (map == null || !cell.InBounds(map)) return;

            FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), map, 1.3f, new Color(.98f, .67f, .21f));
            DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb")?.PlayOneShot(new TargetInfo(cell, map));
            map.GetComponent<BeenadeSwarm>().Queue(cell, sourceFaction);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref sourceFaction, "beenadeSourceFaction");
        }
    }

    public sealed class BeenadeSwarm : MapComponent
    {
        private const int BeeCount = 3;
        private List<Burst> pending = new();

        public BeenadeSwarm(Map map) : base(map) { }

        internal void Queue(IntVec3 cell, Faction sourceFaction)
        {
            // Give the burst effect a moment before the bees appear.
            pending.Add(new Burst { cell = cell, sourceFaction = sourceFaction, readyTick = Find.TickManager.TicksGame + 12 });
        }

        public override void MapComponentTick()
        {
            if (pending.Count == 0) return;
            int now = Find.TickManager.TicksGame;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Burst burst = pending[i];
                if (burst.readyTick > now) continue;
                if (!burst.cell.InBounds(map)) { pending.RemoveAt(i); continue; }
                pending.RemoveAt(i);
                SpawnBees(burst, now);
            }
        }

        private void SpawnBees(Burst burst, int now)
        {
            var cells = new List<IntVec3>(BeeCount);
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(burst.cell, 5f, true))
            {
                if (!EvilBossPawn.Open(cell, map) || cell.GetFirstPawn(map) != null ||
                    !GenSight.LineOfSight(burst.cell, cell, map, true)) continue;
                cells.Add(cell);
                if (cells.Count == BeeCount) break;
            }
            if (cells.Count == 0)
            {
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(burst.cell, 8f, true))
                {
                    if (!EvilBossPawn.Open(cell, map)) continue;
                    cells.Add(cell);
                    break;
                }
            }
            if (cells.Count == 0) return;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_BeenadeBeeKind");
            for (int i = 0; i < BeeCount; i++)
            {
                var bee = (BeenadeBeePawn)PawnGenerator.GeneratePawn(kind, burst.sourceFaction);
                bee.SetLifetime(now + 480);
                GenSpawn.Spawn(bee, cells[i % cells.Count], map);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref pending, "beenadeBursts", LookMode.Deep);
            pending ??= new List<Burst>();
        }

        public sealed class Burst : IExposable
        {
            public IntVec3 cell;
            public Faction sourceFaction;
            public int readyTick;

            public void ExposeData()
            {
                Scribe_Values.Look(ref cell, "cell");
                Scribe_References.Look(ref sourceFaction, "sourceFaction");
                Scribe_Values.Look(ref readyTick, "readyTick");
            }
        }
    }

    public sealed class BeenadeBeePawn : EvilBossPawn
    {
        private const float SearchRange = 13f;
        private const float StingRange = 1.16f;
        private Thing target;
        private int expiresAt;
        private int nextStingAt;
        protected override bool ScaleBossDifficulty => false;
        protected override float BaseBossHealth => 7f;

        internal void SetLifetime(int expiration) => expiresAt = expiration;

        protected override void TickEncounter()
        {
            if (Now >= expiresAt)
            {
                Destroy(DestroyMode.Vanish);
                return;
            }

            if (Now % 13 == thingIDNumber % 13) target = FindTarget();
            if (!CanAttack(target)) return;

            // The closest footprint cell also lets bees sting a multi-cell hostile turret.
            IntVec3 targetCell = target.OccupiedRect().ClosestCellTo(Position);
            Vector3 goal = Flat(targetCell.ToVector3Shifted());
            if ((goal - FlightPosition).sqrMagnitude > StingRange * StingRange)
            {
                Advance(goal, .09f);
                return;
            }
            if (Now < nextStingAt || !GenSight.LineOfSight(Position, targetCell, Map, true)) return;
            nextStingAt = Now + 75;
            target.TakeDamage(new DamageInfo(DamageDefOf.Stab, 2f, 0f, heading.AngleFlat(), this));
        }

        private Thing FindTarget()
        {
            if (Faction == null) return null;
            Thing closest = null;
            float bestDistance = SearchRange * SearchRange;
            foreach (IAttackTarget attackTarget in Map.attackTargetsCache.GetPotentialTargetsFor(this))
            {
                Thing candidate = attackTarget.Thing;
                if (!CanAttack(candidate)) continue;
                IntVec3 cell = candidate.OccupiedRect().ClosestCellTo(Position);
                float distance = (Flat(cell.ToVector3Shifted()) - FlightPosition).sqrMagnitude;
                if (distance >= bestDistance || !GenSight.LineOfSight(Position, cell, Map, true)) continue;
                bestDistance = distance;
                closest = candidate;
            }
            return closest;
        }

        private bool CanAttack(Thing candidate) => Faction != null && candidate is { Spawned: true } &&
            candidate.Map == Map && candidate.HostileTo(Faction) &&
            (candidate is not Pawn pawn || !pawn.Dead && !pawn.Downed);

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase == DrawPhase.Draw && !Position.Fogged(Map))
                QueenBeePresentation.DrawHover(this, heading, .23f + Mathf.Sin((Now + thingIDNumber) * .18f) * .07f, .26f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref expiresAt, "beenadeBeeExpiresAt");
            Scribe_Values.Look(ref nextStingAt, "beenadeBeeNextStingAt");
        }
    }
}
