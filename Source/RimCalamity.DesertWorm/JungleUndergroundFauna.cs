using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    internal static class JungleUndergroundFauna
    {
        internal static void Place(Map map, IntVec3 batCell, IntVec3 hornetCell, IntVec3 slimeCell)
        {
            SpawnNear(map, batCell, "RC_JungleBatKind");
            SpawnNear(map, hornetCell, "RC_JungleHornetKind");
            SpawnNear(map, slimeCell, "RC_SpikedJungleSlimeKind");
        }

        internal static bool SpawnNear(Map map, IntVec3 center, string kindName)
        {
            if (kindName == "RC_JungleManEaterKind")
            {
                if (!TryFindManEaterAnchor(map, center, 12f, true, out Thing anchor, out IntVec3 headCell))
                    return false;

                PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed(kindName);
                var plant = (JungleManEater)PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
                GenSpawn.Spawn(plant, headCell, map);
                plant.InitializeAnchor(anchor, headCell);
                return true;
            }

            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 4f, true))
            {
                if (!cell.InBounds(map) || !cell.Standable(map) || cell.GetTerrain(map).IsWater ||
                    cell.GetEdifice(map) != null || cell.GetFirstPawn(map) != null) continue;

                PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed(kindName);
                Pawn pawn = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
                GenSpawn.Spawn(pawn, cell, map);
                return true;
            }
            return false;
        }

        internal static bool TryFindManEaterAnchor(Map map, IntVec3 near, float radius, bool avoidColony,
            out Thing anchor, out IntVec3 headCell)
        {
            anchor = null;
            headCell = IntVec3.Invalid;
            if (map == null || !near.InBounds(map)) return false;

            // During generation the return exit has not been placed yet.
            IntVec3 entry = new IntVec3(map.Center.x, 0, 9);
            if (avoidColony)
            {
                ThingDef exitDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_JungleUndergroundExit");
                if (exitDef != null)
                {
                    var exits = map.listerThings.ThingsOfDef(exitDef);
                    if (exits.Count > 0) entry = exits[0].Position;
                }
            }

            foreach (IntVec3 rockCell in GenRadial.RadialCellsAround(near, radius, true))
            {
                if (!rockCell.InBounds(map) ||
                    rockCell.GetEdifice(map) is not Building rock || rock.def.building?.isNaturalRock != true)
                    continue;

                foreach (IntVec3 offset in GenAdj.CardinalDirections)
                {
                    IntVec3 cell = rockCell + offset;
                    if (!cell.InBounds(map) || !cell.Standable(map) || cell.GetTerrain(map).IsWater ||
                        cell.GetEdifice(map) != null ||
                        ((avoidColony || cell != near) && cell.GetFirstPawn(map) != null)) continue;

                    if (avoidColony && !SafeManEaterSpawn(map, cell, entry)) continue;

                    anchor = rock;
                    headCell = cell;
                    return true;
                }
            }
            return false;
        }

        private static bool SafeManEaterSpawn(Map map, IntVec3 cell, IntVec3 entry)
        {
            if (cell.DistanceToSquared(entry) < 400 || cell.GetZone(map) != null || map.areaManager.Home[cell])
                return false;

            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                int separation = pawn.Faction == Faction.OfPlayer ? 225 : 49;
                if (pawn.Position.DistanceToSquared(cell) < separation) return false;
            }
            return true;
        }
    }

    public sealed class JobGiver_JungleUndergroundFauna : ThinkNode_JobGiver
    {
        private const float HomeRadius = 16f;
        private const float DetectionRadius = 13f;

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (pawn is not JungleCaveAnimal animal || !pawn.Spawned) return null;
            Map map = pawn.Map;
            IntVec3 home = animal.HomeCell;
            if (pawn.Position.DistanceToSquared(home) <= HomeRadius * HomeRadius)
            {
                Pawn target = FindTarget(pawn, home);
                if (target != null)
                {
                    Verb rangedAttack = pawn.verbTracker.PrimaryVerb;
                    if (rangedAttack != null && !rangedAttack.IsMeleeAttack)
                    {
                        if (rangedAttack.CanHitTarget(target))
                        {
                            Job shoot = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_JungleFaunaShoot"), target);
                            shoot.verbToUse = rangedAttack;
                            shoot.preventFriendlyFire = true;
                            return shoot;
                        }

                        Job moveToRange = ApproachShootingRange(pawn, home, target, rangedAttack);
                        if (moveToRange != null) return moveToRange;
                    }

                    if (pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly))
                    {
                        Job melee = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
                        melee.maxNumMeleeAttacks = 1;
                        melee.expiryInterval = 120;
                        melee.checkOverrideOnExpire = true;
                        return melee;
                    }
                }
            }

            IntVec3 rest = CellFinder.RandomClosewalkCellNear(home, map, 6);
            if (rest != pawn.Position && pawn.CanReach(rest, PathEndMode.OnCell, Danger.Deadly))
            {
                Job wander = JobMaker.MakeJob(JobDefOf.Goto, rest);
                wander.expiryInterval = 150;
                wander.checkOverrideOnExpire = true;
                return wander;
            }
            return JobMaker.MakeJob(JobDefOf.Wait, 60);
        }

        private static Job ApproachShootingRange(Pawn pawn, IntVec3 home, Pawn target, Verb verb)
        {
            Map map = pawn.Map;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(pawn.Position, 8f, false))
            {
                if (!cell.InBounds(map) || !cell.Standable(map) || cell.DistanceToSquared(home) > HomeRadius * HomeRadius ||
                    cell.DistanceToSquared(target.Position) < 4 || !verb.CanHitTargetFrom(cell, target) ||
                    !pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly)) continue;

                Job move = JobMaker.MakeJob(JobDefOf.Goto, cell);
                move.expiryInterval = 180;
                move.checkOverrideOnExpire = true;
                return move;
            }
            return null;
        }

        private static Pawn FindTarget(Pawn hunter, IntVec3 home)
        {
            Pawn closest = null;
            float bestDistance = DetectionRadius * DetectionRadius;
            foreach (Pawn candidate in hunter.Map.mapPawns.AllPawnsSpawned)
            {
                if (candidate.Downed || candidate.Dead || candidate.Faction != Faction.OfPlayer || !hunter.HostileTo(candidate) ||
                    candidate.Position.DistanceToSquared(home) > HomeRadius * HomeRadius) continue;

                float distance = candidate.Position.DistanceToSquared(hunter.Position);
                if (distance >= bestDistance || !GenSight.LineOfSight(hunter.Position, candidate.Position, hunter.Map, true)) continue;
                closest = candidate;
                bestDistance = distance;
            }
            return closest;
        }
    }

    public sealed class JobDriver_JungleFaunaShoot : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override System.Collections.Generic.IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            // The stock AttackStatic driver only selects equipment or melee verbs.
            // Cast the race's ranged verb explicitly and let the native warmup/cooldown run.
            yield return Toils_Combat.CastVerb(TargetIndex.A, canHitNonTargetPawns: true);
        }
    }

    public sealed class JungleCaveAnimal : Pawn
    {
        private IntVec3 homeCell = IntVec3.Invalid;
        private bool facesWest;

        internal IntVec3 HomeCell => homeCell.IsValid ? homeCell : Position;
        private bool IsSlime => def.defName == "RC_SpikedJungleSlime";

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!homeCell.InBounds(map)) homeCell = Position;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned) return;
            if (Rotation == Rot4.West) facesWest = true;
            else if (Rotation == Rot4.East) facesWest = false;
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead || Downed)
            {
                base.DynamicDrawPhaseAt(phase, drawLoc, flip);
                return;
            }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;

            Graphic body = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            float phaseTime = Find.TickManager.TicksGame + thingIDNumber % 71;
            Vector3 point = drawLoc;
            point.y += .02f;
            if (IsSlime)
            {
                if (pather.Moving) point.z += Mathf.Abs(Mathf.Sin(phaseTime * .083f)) * .34f;
            }
            else
            {
                point.z += .15f + Mathf.Sin(phaseTime * .14f) * .08f;
            }
            Mesh mesh = IsSlime
                ? (facesWest ? MeshPool.plane10Flip : MeshPool.plane10)
                : JungleFaunaWings.MeshFor(def.defName == "RC_JungleHornet",
                    Find.TickManager.TicksGame, thingIDNumber, facesWest);
            Vector3 scale = new Vector3(body.drawSize.x, 1, body.drawSize.y);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(point, Quaternion.identity, scale), body.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref homeCell, "jungleFaunaHomeCell", IntVec3.Invalid);
            Scribe_Values.Look(ref facesWest, "jungleFaunaFacesWest");
        }
    }

    public sealed class Verb_JungleSlimeSpikes : Verb_Shoot
    {
        protected override bool TryCastShot()
        {
            if (!base.TryCastShot()) return false;

            Vector3 origin = caster.DrawPos.Yto0();
            Vector3 direction = (currentTarget.Cell.ToVector3Shifted() - origin).Yto0().normalized;
            LaunchSideSpike(origin, direction, -24f);
            LaunchSideSpike(origin, direction, 24f);
            return true;
        }

        private void LaunchSideSpike(Vector3 origin, Vector3 direction, float angle)
        {
            if (direction.sqrMagnitude < .01f) return;
            Map map = caster.Map;
            IntVec3 end = (origin + Quaternion.AngleAxis(angle, Vector3.up) * direction * verbProps.range).ToIntVec3();
            end.x = Mathf.Clamp(end.x, 0, map.Size.x - 1);
            end.z = Mathf.Clamp(end.z, 0, map.Size.z - 1);
            if (end == caster.Position) return;

            var spike = (Projectile)GenSpawn.Spawn(verbProps.defaultProjectile, caster.Position, map);
            var targetCell = new LocalTargetInfo(end);
            spike.Launch(caster, origin, targetCell, targetCell,
                ProjectileHitFlags.NonTargetPawns | ProjectileHitFlags.NonTargetWorld, preventFriendlyFire: true);
        }
    }

    public sealed class JungleVenomProjectile : AstralShieldBullet
    {
        private const int VenomDuration = 360;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Pawn victim = hitThing as Pawn;
            bool apply = !blockedByShield && victim != null && victim.RaceProps.IsFlesh &&
                launcher != null && launcher.HostileTo(victim) && !EvilBrainIchor.HasActiveShield(victim);
            base.Impact(hitThing, blockedByShield);
            if (!apply || victim.Dead) return;

            HediffDef venom = DefDatabase<HediffDef>.GetNamed("RC_JungleVenom");
            Hediff existing = victim.health.hediffSet.GetFirstHediffOfDef(venom);
            if (existing == null) victim.health.AddHediff(venom);
            else if (existing.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears expiry)
                expiry.ticksToDisappear = VenomDuration;
        }
    }
}
