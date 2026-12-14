using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class QueenBeePawn : EvilBossPawn
    {
        private enum Move { Recover, AimDash, Dash, AimStingers, CallWorkers, SpreadStingers, RapidStingers }

        private const float ArenaRadius = 26f;
        private const float DashRange = 18f;
        private const float DashWidth = 1.15f;
        private const int SpreadBursts = 3;
        private const int RapidShots = 12;
        private static readonly float[] Steering = { 0f, 33f, -33f, 68f, -68f, 105f, -105f };

        private IntVec3 hiveCenter = IntVec3.Invalid;
        private Move move;
        private int startedAt;
        private int endsAt = -1;
        private int dashStep;
        private int stingerStep;
        private int workersCalledThisCycle;
        private bool chainRapid;
        private Vector3 dashStart;
        private Vector3 dashEnd;
        private Pawn target;
        private List<int> dashVictims = new();
        private List<QueenBeeWorkerPawn> workers = new();
        private readonly List<Pawn> hitBuffer = new();

        private int DashLimit => EncounterDifficulty == RCBossDifficulty.Death && Angry ? 5 : 3;
        private int WorkerCap => EncounterDifficulty == RCBossDifficulty.Normal ? 0 : 2;
        private int MaxWorkersPerCycle => EncounterDifficulty == RCBossDifficulty.Normal ? 0 : 2;
        private float DashSpeed => EncounterDifficulty switch
        {
            RCBossDifficulty.Normal => Angry ? .42f : .35f,
            RCBossDifficulty.Revengeance => Angry ? .45f : .38f,
            _ => Angry ? .51f : .43f,
        };

        protected override float BaseBossHealth => 600f;
        public override bool ShowBossBar => true;
        public override string BattleStatus => move switch
        {
            Move.AimDash or Move.Dash => "RC_QueenBee_StatusDash".Translate(),
            Move.SpreadStingers or Move.RapidStingers => "RC_QueenBee_StatusStingers".Translate(),
            Move.CallWorkers => "RC_QueenBee_StatusBrood".Translate(),
            _ => string.Empty,
        };

        public void SetHiveCenter(IntVec3 cell)
        {
            if (Spawned && cell.InBounds(Map)) hiveCenter = cell;
        }

        protected override void TickEncounter()
        {
            if (!hiveCenter.IsValid) hiveCenter = Position;
            if (endsAt < 0) Enter(Move.Recover, 75);
            if (Now % 17 == thingIDNumber % 17 || target != null && !CanTarget(target)) target = PickTarget();

            switch (move)
            {
                case Move.Recover:
                    Hover();
                    if (Now >= endsAt)
                    {
                        dashStep = 0;
                        if (!CanTarget(target) || !TryAimDash(false))
                            Enter(Move.Recover, 26);
                    }
                    break;
                case Move.AimDash when Now >= endsAt:
                    dashVictims.Clear();
                    Enter(Move.Dash, Mathf.Max(1, Mathf.CeilToInt((dashEnd - dashStart).magnitude / DashSpeed)));
                    break;
                case Move.Dash:
                    TickDash();
                    break;
                case Move.CallWorkers when Now >= endsAt:
                    BeginStingerPhase();
                    break;
                case Move.SpreadStingers when Now >= endsAt:
                    FireSpread();
                    break;
                case Move.RapidStingers when Now >= endsAt:
                    FireRapid();
                    break;
            }
        }

        private bool Angry => CurrentBossHealth <= MaxBossHealth * .45f;
        private float Progress => Mathf.Clamp01((Now - startedAt) / (float)Mathf.Max(1, endsAt - startedAt));

        private bool CanTarget(Pawn pawn) => pawn is { Spawned: true, Dead: false, Downed: false } &&
            pawn != this && pawn.Map == Map && this.HostileTo(pawn) &&
            pawn.Position.DistanceToSquared(hiveCenter) <= (ArenaRadius + 1f) * (ArenaRadius + 1f);

        private Pawn PickTarget()
        {
            Pawn best = null;
            float score = float.PositiveInfinity;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (!CanTarget(pawn)) continue;
                float current = pawn.Position.DistanceToSquared(Position) + (pawn.IsColonist ? 0f : 160f);
                if (current >= score) continue;
                best = pawn;
                score = current;
            }
            return best;
        }

        private void Hover()
        {
            Vector3 destination = Flat(hiveCenter.ToVector3Shifted());
            if (CanTarget(target))
            {
                Vector3 offset = Flat(target.Position.ToVector3Shifted()) - FlightPosition;
                if (offset.sqrMagnitude < .01f) return;
                Face(offset);
                float distance = offset.magnitude;
                if (distance >= 7f && distance <= 12f) return;
                destination = FlightPosition + heading * (distance < 7f ? -2f : 3f);
            }

            Vector3 difference = destination - FlightPosition;
            if (difference.sqrMagnitude < .01f) return;
            float step = Mathf.Min(difference.magnitude, Angry ? .082f : .063f);
            foreach (float angle in Steering)
            {
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * difference.normalized;
                Vector3 next = FlightPosition + direction * step;
                if ((Trace(FlightPosition, next) - next).sqrMagnitude > .00001f) continue;
                if (!CanTarget(target)) Face(direction);
                MoveTo(next);
                return;
            }
        }

        private bool TryAimDash(bool reDash)
        {
            if (!CanTarget(target)) target = PickTarget();
            FaceTarget();
            foreach (float angle in Steering)
            {
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * heading;
                Vector3 end = Trace(FlightPosition, FlightPosition + direction * DashRange);
                if ((end - FlightPosition).sqrMagnitude < 3.5f * 3.5f) continue;
                Face(direction);
                dashStart = FlightPosition;
                dashEnd = end;
                int aimTicks = reDash ? (Angry ? 32 : 40) : (Angry ? 48 : 56);
                Enter(Move.AimDash, aimTicks);
                return true;
            }
            return false;
        }

        private void TickDash()
        {
            Vector3 from = FlightPosition;
            Vector3 intended = Vector3.Lerp(dashStart, dashEnd, Progress);
            Vector3 to = Trace(from, intended);
            if ((to - from).sqrMagnitude > .001f)
            {
                MoveTo(to);
                DamageDashVictims(from, to);
            }

            if (Now < endsAt && (to - intended).sqrMagnitude < .001f) return;
            dashStep++;
            if (dashStep < DashLimit && TryAimDash(true)) return;
            dashStep = 0;
            BeginStingerPhase();
        }

        private void BeginStingerPhase()
        {
            stingerStep = 0;
            workersCalledThisCycle = 0;
            int delay = Angry ? 28 : 36;
            switch (EncounterDifficulty)
            {
                case RCBossDifficulty.Normal:
                    chainRapid = false;
                    Enter(Move.SpreadStingers, delay);
                    break;
                case RCBossDifficulty.Revengeance:
                    chainRapid = false;
                    Enter(Rand.Bool ? Move.SpreadStingers : Move.RapidStingers, delay);
                    break;
                default:
                    // 死亡难度固定连续三次扇形攻击后衔接一次高速连射
                    chainRapid = true;
                    Enter(Move.SpreadStingers, delay);
                    break;
            }
        }

        private void DamageDashVictims(Vector3 from, Vector3 to)
        {
            hitBuffer.Clear();
            Vector3 delta = to - from;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (!CanTarget(pawn) || dashVictims.Contains(pawn.thingIDNumber)) continue;
                Vector3 point = Flat(pawn.Position.ToVector3Shifted());
                float t = Mathf.Clamp01(Vector3.Dot(point - from, delta) / delta.sqrMagnitude);
                Vector3 lane = from + delta * t;
                if ((point - lane).sqrMagnitude > DashWidth * DashWidth ||
                    !GenSight.LineOfSight(lane.ToIntVec3(), pawn.Position, Map, true)) continue;
                hitBuffer.Add(pawn);
            }
            foreach (Pawn pawn in hitBuffer)
            {
                if (!CanTarget(pawn)) continue;
                dashVictims.Add(pawn.thingIDNumber);
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 15f, 0f, heading.AngleFlat(), this));
            }
            hitBuffer.Clear();
        }

        private void FireSpread()
        {
            FaceTarget();
            if (stingerStep == 0 || stingerStep == 2) TryCallWorkerDuringStingers();
            float arcStep = EncounterDifficulty == RCBossDifficulty.Death ? 13f : 12f;
            for (int i = -1; i <= 1; i++)
                LaunchStinger(Quaternion.AngleAxis(i * arcStep, Vector3.up) * heading);
            stingerStep++;
            if (stingerStep >= SpreadBursts)
            {
                if (chainRapid)
                {
                    chainRapid = false;
                    stingerStep = 0;
                    Enter(Move.RapidStingers, Angry ? 18 : 22);
                }
                else
                {
                    Enter(Move.Recover, 52);
                }
            }
            else
            {
                endsAt = Now + (EncounterDifficulty == RCBossDifficulty.Death
                    ? (Angry ? 24 : 32)
                    : (Angry ? 28 : 36));
            }
        }

        private void FireRapid()
        {
            FaceTarget();
            if (stingerStep == 0 || stingerStep == 6) TryCallWorkerDuringStingers();
            LaunchStinger(heading);
            stingerStep++;
            if (stingerStep >= RapidShots)
                Enter(Move.Recover, 52);
            else
                endsAt = Now + 8;
        }

        private void TryCallWorkerDuringStingers()
        {
            if (MaxWorkersPerCycle <= 0 || workersCalledThisCycle >= MaxWorkersPerCycle) return;
            if (CallWorker()) workersCalledThisCycle++;
        }

        private void FaceTarget()
        {
            if (!CanTarget(target)) return;
            Vector3 direction = Flat(target.Position.ToVector3Shifted()) - FlightPosition;
            if (direction.sqrMagnitude > .05f) Face(direction);
        }

        private void LaunchStinger(Vector3 direction)
        {
            ThingDef projectile = DefDatabase<ThingDef>.GetNamed("RC_QueenBeeStinger");
            var shot = (QueenBeeStinger)GenSpawn.Spawn(projectile, Position, Map);
            shot.LaunchAlongRay(this, FlightPosition, direction);
        }

        private bool CallWorker()
        {
            int cap = WorkerCap;
            if (cap <= 0) return false;
            workers.RemoveAll(worker => worker == null || !worker.Spawned || worker.Dead || worker.Map != Map);
            if (workers.Count >= cap) return false;
            if (!CellFinder.TryFindRandomCellNear(Position, Map, 4, cell =>
                cell != Position && OpenArena(cell) && cell.GetFirstPawn(Map) == null &&
                GenSight.LineOfSight(Position, cell, Map, true), out IntVec3 position)) return false;

            var kind = DefDatabase<PawnKindDef>.GetNamed("RC_QueenBeeWorkerKind");
            var worker = (QueenBeeWorkerPawn)PawnGenerator.GeneratePawn(kind, Faction);
            worker.SetQueen(this, Now + 13 * 60);
            worker.SetEncounterDifficulty(EncounterDifficulty);
            GenSpawn.Spawn(worker, position, Map);
            if (Map.flecks != null && !position.Fogged(Map))
                FleckMaker.ThrowDustPuffThick(position.ToVector3Shifted(), Map, 1.1f, new Color(1f, .78f, .24f));
            workers.Add(worker);
            return true;
        }

        internal bool OpenArena(IntVec3 cell) => Open(cell, Map) && cell.DistanceToSquared(hiveCenter) <= ArenaRadius * ArenaRadius;

        internal Vector3 Trace(Vector3 start, Vector3 end)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt((end - start).magnitude / .24f));
            Vector3 clear = start;
            for (int i = 1; i <= steps; i++)
            {
                Vector3 point = Vector3.Lerp(start, end, i / (float)steps);
                IntVec3 previous = clear.ToIntVec3();
                IntVec3 cell = point.ToIntVec3();
                if (!OpenArena(cell) || previous.x != cell.x && previous.z != cell.z &&
                    (!OpenArena(new IntVec3(previous.x, 0, cell.z)) || !OpenArena(new IntVec3(cell.x, 0, previous.z)))) break;
                clear = point;
            }
            return clear;
        }

        private void Face(Vector3 direction)
        {
            heading = direction.normalized;
            Rotation = Rot4.FromAngleFlat(heading.AngleFlat());
        }

        private void Enter(Move next, int duration)
        {
            move = next;
            startedAt = Now;
            endsAt = Now + duration;
        }

        protected override void SettleDefeatReward(Map map, IntVec3 cell) => QueenBeeProgression.RecordDefeat(this, map);

        protected override void CleanupEncounter()
        {
            foreach (QueenBeeWorkerPawn worker in workers)
                if (worker is { Spawned: true, Dead: false }) worker.Destroy(DestroyMode.Vanish);
            workers.Clear();
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;

            float hover = move == Move.Dash ? .26f : .41f + Mathf.Sin((Now + thingIDNumber) * .12f) * .12f;
            QueenBeePresentation.DrawQueen(this, heading, hover, move == Move.Dash);
            if (move == Move.AimDash) QueenBeePresentation.DrawDashWarning(dashStart, dashEnd, DashWidth, Progress);
            if (move == Move.CallWorkers) QueenBeePresentation.DrawBroodWarning(FlightPosition, Progress);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref hiveCenter, "queenHiveCenter", IntVec3.Invalid);
            Scribe_Values.Look(ref move, "queenMove");
            Scribe_Values.Look(ref startedAt, "queenStartedAt");
            Scribe_Values.Look(ref endsAt, "queenEndsAt", -1);
            Scribe_Values.Look(ref dashStep, "queenDashStep");
            Scribe_Values.Look(ref stingerStep, "queenStingerStep");
            Scribe_Values.Look(ref workersCalledThisCycle, "queenWorkersCalled");
            Scribe_Values.Look(ref chainRapid, "queenChainRapid");
            Scribe_Values.Look(ref dashStart, "queenDashStart");
            Scribe_Values.Look(ref dashEnd, "queenDashEnd");
            Scribe_Collections.Look(ref dashVictims, "queenDashVictims", LookMode.Value);
            Scribe_Collections.Look(ref workers, "queenWorkers", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                dashVictims ??= new List<int>();
                workers ??= new List<QueenBeeWorkerPawn>();
                // Older saves can be paused in the removed aiming phase.
                if (move == Move.AimStingers)
                {
                    move = Move.Recover;
                    endsAt = -1;
                }
            }
        }
    }

    public sealed class QueenBeeWorkerPawn : EvilBossPawn
    {
        private QueenBeePawn queen;
        private Pawn target;
        private int expiresAt;
        private int nextStingAt;
        protected override float BaseBossHealth => 34f;

        internal void SetQueen(QueenBeePawn owner, int expiration)
        {
            queen = owner;
            expiresAt = expiration;
            nextStingAt = Find.TickManager.TicksGame + 65;
        }

        protected override void TickEncounter()
        {
            if (Now >= expiresAt || queen is not { Spawned: true, Dead: false } || queen.Map != Map)
            {
                Destroy(DestroyMode.Vanish);
                return;
            }

            if (Now % 19 == thingIDNumber % 19 || target != null && !CanAttack(target))
            {
                Pawn closest = Target(16f);
                target = CanAttack(closest) ? closest : null;
            }
            if (!CanAttack(target))
            {
                Steer(queen.FlightPosition, .049f);
                return;
            }

            Vector3 goal = Flat(target.Position.ToVector3Shifted());
            if ((goal - FlightPosition).sqrMagnitude > 1.12f * 1.12f)
            {
                Steer(goal, .061f);
                return;
            }

            if (Now < nextStingAt || !GenSight.LineOfSight(Position, target.Position, Map, true)) return;
            nextStingAt = Now + 85;
            target.TakeDamage(new DamageInfo(DamageDefOf.Stab, 4f, 0f, heading.AngleFlat(), this));
        }

        private bool CanAttack(Pawn pawn) => pawn is { Spawned: true, Dead: false, Downed: false } &&
            pawn.Map == Map && this.HostileTo(pawn) && queen.OpenArena(pawn.Position);

        private void Steer(Vector3 goal, float speed)
        {
            Vector3 difference = goal - FlightPosition;
            if (difference.sqrMagnitude < .02f) return;
            Vector3 next = FlightPosition + difference.normalized * Mathf.Min(speed, difference.magnitude);
            if ((queen.Trace(FlightPosition, next) - next).sqrMagnitude > .00001f) return;
            heading = difference.normalized;
            MoveTo(next);
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase == DrawPhase.Draw && !Position.Fogged(Map))
                QueenBeePresentation.DrawHover(this, heading, .28f + Mathf.Sin((Now + thingIDNumber) * .15f) * .07f, .38f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref queen, "workerQueen");
            Scribe_Values.Look(ref expiresAt, "workerExpiresAt");
            Scribe_Values.Look(ref nextStingAt, "workerStingAt");
        }
    }

    public sealed class QueenBeeStinger : AstralShieldBullet
    {
        private readonly List<Pawn> contacts = new();
        private List<int> hitPawns = new();
        private Faction sourceFaction;
        private bool runsToWall;

        public override int UpdateRateTicks => 1;

        internal void LaunchAlongRay(Pawn owner, Vector3 start, Vector3 direction)
        {
            direction = direction.Yto0().normalized;
            sourceFaction = owner.Faction;
            runsToWall = true;
            var startCell = new LocalTargetInfo(start.ToIntVec3());
            // Keep native flight, rendering and shield interception. The ray handles its own
            // contacts so low cover and pawns don't terminate the underlying projectile.
            Launch(owner, start, startCell, startCell, ProjectileHitFlags.None, preventFriendlyFire: true);
            float distance = Mathf.Min(
                DistanceToEdge(start.x, direction.x, Map.Size.x),
                DistanceToEdge(start.z, direction.z, Map.Size.z));
            destination = start.Yto0() + direction * distance;
            ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(StartingTicksToImpact));
            lifetime = ticksToImpact;
        }

        private static float DistanceToEdge(float origin, float direction, int limit)
        {
            if (direction > .0001f) return (limit - .05f - origin) / direction;
            if (direction < -.0001f) return (.05f - origin) / direction;
            return float.PositiveInfinity;
        }

        protected override void TickInterval(int delta)
        {
            // Stingers saved before this change can finish their original flight.
            if (!runsToWall)
            {
                base.TickInterval(delta);
                return;
            }

            for (int tick = 0; tick < delta && Spawned; tick++)
            {
                Vector3 from = ExactPosition;
                base.TickInterval(1);
                if (Spawned) SweepContacts(from, ExactPosition);
            }
        }

        private void SweepContacts(Vector3 from, Vector3 to)
        {
            IntVec3 start = from.ToIntVec3();
            IntVec3 end = to.ToIntVec3();
            if (HitCell(start) || start == end) return;

            // Travel per tick is less than a cell. For a diagonal crossing, visit
            // the intermediate cell before the destination so nearby corners stop the ray.
            if (start.x != end.x && start.z != end.z)
            {
                float xBoundary = Mathf.Max(start.x, end.x);
                float zBoundary = Mathf.Max(start.z, end.z);
                float crossX = (xBoundary - from.x) / (to.x - from.x);
                float crossZ = (zBoundary - from.z) / (to.z - from.z);
                if (crossX <= crossZ && HitCell(new IntVec3(end.x, 0, start.z))) return;
                if (crossZ <= crossX && HitCell(new IntVec3(start.x, 0, end.z))) return;
            }
            HitCell(end);
        }

        private bool HitCell(IntVec3 cell)
        {
            Map map = Map;
            if (!cell.InBounds(map))
            {
                Destroy();
                return true;
            }
            Building wall = cell.GetEdifice(map);
            if (wall != null && wall.def.Fillage == FillCategory.Full && wall is not Building_Door { Open: true })
            {
                Position = cell;
                base.Impact(wall);
                return true;
            }

            if (sourceFaction == null) return false;
            contacts.Clear();
            foreach (Thing thing in cell.GetThingList(map))
                if (thing is Pawn { Dead: false } pawn && pawn.HostileTo(sourceFaction) &&
                    !hitPawns.Contains(pawn.thingIDNumber)) contacts.Add(pawn);
            foreach (Pawn pawn in contacts)
            {
                if (!pawn.Spawned || pawn.Dead || pawn.Map != map || pawn.Position != cell) continue;
                hitPawns.Add(pawn.thingIDNumber);
                var log = new BattleLogEntry_RangedImpact(launcher, pawn,
                    intendedTarget.Thing, equipmentDef, def, targetCoverDef);
                Find.BattleLog.Add(log);
                var damage = new DamageInfo(DamageDef, DamageAmount, ArmorPenetration,
                    ExactRotation.eulerAngles.y, launcher, weapon: equipmentDef,
                    intendedTarget: intendedTarget.Thing);
                damage.SetWeaponQuality(equipmentQuality);
                DamageWorker.DamageResult result = pawn.TakeDamage(damage);
                result.AssociateWithLog(log);
                pawn.stances?.stagger.Notify_BulletImpact(this);
                if (result.totalDamageDealt > 0f && !pawn.Dead && pawn.RaceProps.IsFlesh)
                    ApplyVenom(pawn);
            }
            contacts.Clear();
            return false;
        }

        protected override void ImpactSomething()
        {
            if (!runsToWall)
            {
                base.ImpactSomething();
                return;
            }
            if (!HitCell(DestinationCell)) Destroy();
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            var pawn = hitThing as Pawn;
            bool apply = !blockedByShield && pawn != null && pawn.RaceProps.IsFlesh &&
                launcher != null && launcher.HostileTo(pawn) && !EvilBrainIchor.HasActiveShield(pawn);
            base.Impact(hitThing, blockedByShield);
            if (!apply || pawn.Dead) return;
            ApplyVenom(pawn);
        }

        private static void ApplyVenom(Pawn pawn)
        {
            HediffDef definition = DefDatabase<HediffDef>.GetNamed("RC_QueenBeeVenom");
            Hediff venom = pawn.health.hediffSet.GetFirstHediffOfDef(definition);
            if (venom == null)
            {
                venom = HediffMaker.MakeHediff(definition, pawn);
                pawn.health.AddHediff(venom);
            }
            var expiry = venom.TryGetComp<HediffComp_Disappears>();
            if (expiry != null) expiry.ticksToDisappear = 540;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref runsToWall, "queenStingerRunsToWall");
            Scribe_References.Look(ref sourceFaction, "queenStingerFaction");
            Scribe_Collections.Look(ref hitPawns, "queenStingerHitPawns", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitPawns ??= new List<int>();
        }
    }

    [StaticConstructorOnStartup]
    internal static class QueenBeePresentation
    {
        private const string TexturePath = "RimCalamity/QueenBee/";
        private const float WingRootU = .055f;
        private const float WingRootV = .88f;
        private static readonly Material QueenNorth = LoadSprite("Queen_north");
        private static readonly Material QueenSouth = LoadSprite("Queen_south");
        private static readonly Material QueenEast = LoadSprite("Queen_east");
        private static readonly Material QueenWing = LoadSprite("Queen_Wing");
        private static readonly Material BroodGlow = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .77f, .23f, .28f));
        private static readonly Material DashFill = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.95f, .025f, .065f, .33f));
        private static readonly Material DashLine = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .24f, .28f, .94f));

        private static Material LoadSprite(string name)
        {
            Texture2D texture = ContentFinder<Texture2D>.Get(TexturePath + name, false);
            return texture == null ? null : MaterialPool.MatFrom(texture, ShaderDatabase.Cutout, Color.white);
        }

        internal static void DrawQueen(QueenBeePawn bee, Vector3 heading, float height, bool charging)
        {
            Rot4 facing = Rot4.FromAngleFlat(heading.AngleFlat());
            bool side = facing.IsHorizontal;
            bool west = facing == Rot4.West;
            Material material = side ? QueenEast : facing == Rot4.North ? QueenNorth : QueenSouth;
            if (material == null || QueenWing == null)
            {
                DrawHover(bee, heading, height, 1.4f);
                return;
            }

            DrawShadow(bee, 1.4f);
            Vector3 center = bee.DrawPos + new Vector3(0f, .055f, height);
            Vector2 drawSize = bee.kindDef.lifeStages[0].bodyGraphicData.drawSize;
            Quaternion wingDirection = Quaternion.Euler(0f, facing.AsAngle - Rot4.South.AsAngle, 0f);
            int ticks = (Find.TickManager.TicksGame + bee.thingIDNumber) % 40;
            float frequency = charging ? 7f : 6f;
            float spread = .5f + .5f * Mathf.Sin(ticks * (Mathf.PI * 2f / 40f) * frequency);
            float anchorX = side ? .24f : .47f;
            float anchorZ = side ? -.10f : facing == Rot4.North ? -.37f : -.43f;

            DrawWing(center, wingDirection, new Vector3(-anchorX, 0f, anchorZ), -1, spread, side && west);
            DrawWing(center, wingDirection, new Vector3(anchorX, 0f, anchorZ), 1, spread, side && !west);
            Graphics.DrawMesh(west ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(center, Quaternion.identity, new Vector3(drawSize.x, 1f, drawSize.y)), material, 0, null, 0);
        }

        private static void DrawWing(Vector3 body, Quaternion facing, Vector3 anchor, int side, float spread, bool far)
        {
            float scale = far ? .86f : 1f;
            float width = Mathf.Lerp(1.12f, 2.22f, spread) * scale;
            float height = Mathf.Lerp(1.04f, 1.67f, spread) * scale;
            Quaternion wingRotation = facing * Quaternion.Euler(0f, side * Mathf.Lerp(-22f, 12f, spread), 0f);
            anchor.y = far ? -.018f : -.012f;
            Vector3 hinge = body + facing * anchor;
            // Project the painted root onto the same hinge throughout the wingbeat.
            Vector3 localRoot = new Vector3((WingRootU - .5f) * width * side, 0f, (.5f - WingRootV) * height);
            Vector3 point = hinge - wingRotation * localRoot;
            Graphics.DrawMesh(side < 0 ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(point, wingRotation, new Vector3(width, 1f, height)), QueenWing, 0, null, 0);
        }

        internal static void DrawHover(EvilBossPawn bee, Vector3 heading, float height, float shadow)
        {
            DrawShadow(bee, shadow);
            Graphic graphic = bee.kindDef.lifeStages[0].bodyGraphicData.Graphic;
            Vector3 body = bee.DrawPos + new Vector3(0f, .055f, height);
            float angle = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
            EyeDrawing.Draw(body, graphic.MatSingle, graphic.drawSize.x, graphic.drawSize.y, angle);
        }

        private static void DrawShadow(EvilBossPawn bee, float radius)
        {
            Vector3 ground = bee.FlightPosition;
            ground.y = AltitudeLayer.Shadows.AltitudeFor() + .02f;
            EyeDrawing.Disc(ground, radius, radius * .57f, EyeDrawing.Shadow);
        }

        internal static void DrawDashWarning(Vector3 start, Vector3 end, float halfWidth, float progress)
        {
            start.y = end.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            EyeDrawing.Strip(start, end, halfWidth * 2f, DashFill);
            EyeDrawing.Disc(end, halfWidth, halfWidth, DashFill);
            start.y += .006f;
            end.y += .006f;
            Vector3 side = Vector3.Cross((end - start).normalized, Vector3.up) * halfWidth;
            EyeDrawing.Strip(start + side, end + side, .08f, DashLine);
            EyeDrawing.Strip(start - side, end - side, .08f, DashLine);
            EyeDrawing.Strip(start, Vector3.Lerp(start, end, Mathf.Max(.01f, progress)), .13f, DashLine);
        }

        internal static void DrawBroodWarning(Vector3 center, float progress)
        {
            center.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            float radius = Mathf.Lerp(.7f, 1.95f, progress);
            EyeDrawing.Disc(center, radius, radius, BroodGlow);
        }
    }
}
