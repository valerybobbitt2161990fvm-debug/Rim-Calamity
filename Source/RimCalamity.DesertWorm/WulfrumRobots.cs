using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class WulfrumRobotProperties : DefModExtension
    {
        public string role = "Rover";
        public float detectionRadius = 13f;
        public float territoryRadius = 23f;
        public int scrapMin = 1;
        public int scrapMax = 2;
        public float chargeRadius = 11f;
        public int chargeDuration = 1200;
        public int chargeCheckTicks = 30;
        public float chargeRingWidth = .07f;
        public float chargeGlowStrength = .85f;
        public int rangedCooldownTicks = 240;
        public int windupTicks = 35;
        public int pursuitTicks = 120;
        public float orbitRadius = 4f;
        public int hoverMeleeStunTicks = 55;
        public float drawSize = 1.25f;
        public float drawHeight = 0.14f;
        public string superchargeDescription;
        public string amplifierDescription;
    }

    public sealed class WulfrumPopulationDef : Def
    {
        public int maximumRobots = 10;
        public int initialCount = 8;
        public int replenishCount = 5;
        public int initialDelayTicks = 1200;
        public int replenishIntervalTicks = 60000;
        public int retryTicks = 2500;
        public float minimumPawnDistance = 28f;
        public float minimumHomeDistance = 12f;
        public float daytimeGlow = 0.5f;
        public List<PawnKindDef> robotKinds;
    }

    // Surface salvage encounters are renewable, capped, and independent of ordinary wildlife density.
    public sealed class WulfrumPopulation : MapComponent
    {
        private int nextSpawnTick = -1;
        private bool initialized;
        public WulfrumPopulation(Map map) : base(map) { }
        public static WulfrumPopulationDef Settings => DefDatabase<WulfrumPopulationDef>.GetNamed("RC_WulfrumSurfacePopulation");
        public static bool EligibleMap(Map map) => map != null && map.Size.x >= 40 && map.Size.z >= 40 && map.IsPlayerHome &&
            map.Biome != null && !map.Biome.defName.StartsWith("RC_", StringComparison.Ordinal) &&
            map.Parent != null && !map.Parent.def.defName.StartsWith("RC_", StringComparison.Ordinal);

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (nextSpawnTick < 0 && EligibleMap(map)) nextSpawnTick = Find.TickManager.TicksGame + Settings.initialDelayTicks;
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nextSpawnTick, "rcWulfrumNextSpawn", -1);
            Scribe_Values.Look(ref initialized, "rcWulfrumSeeded");
        }
        public override void MapComponentTick()
        {
            if (nextSpawnTick < 0 || Find.TickManager.TicksGame < nextSpawnTick) return;
            if (!EligibleMap(map)) { nextSpawnTick = -1; return; }
            WulfrumPopulationDef cfg = Settings;
            nextSpawnTick = Find.TickManager.TicksGame + cfg.retryTicks;
            if (map.skyManager.CurSkyGlow < cfg.daytimeGlow || map.mapPawns.FreeColonistsSpawned.Count == 0) return;
            int added = TrySpawnPack(map, !initialized);
            if (added > 0) initialized = true;
            if (added > 0 || Count(map) >= cfg.maximumRobots)
                nextSpawnTick = Find.TickManager.TicksGame + cfg.replenishIntervalTicks;
        }
        public static int Count(Map map) => map.mapPawns.AllPawnsSpawned.Count(p => p is WulfrumRobot && !p.Dead);

        public static int TrySpawnPack(Map map, bool initial = false)
        {
            if (!EligibleMap(map)) return 0;
            WulfrumPopulationDef cfg = Settings;
            int wanted = Math.Min(initial ? cfg.initialCount : cfg.replenishCount, cfg.maximumRobots - Count(map));
            if (wanted <= 0 || cfg.robotKinds == null || cfg.robotKinds.Count == 0) return 0;
            var sites = new List<IntVec3>();
            for (int i = 0; i < 600; i++)
            {
                IntVec3 candidate = new IntVec3(Rand.Range(5, map.Size.x - 5), 0, Rand.Range(5, map.Size.z - 5));
                if (SafeSpawn(map, candidate, cfg)) sites.Add(candidate);
            }
            if (sites.Count == 0) return 0;
            PawnKindDef amplifierKind = cfg.robotKinds.FirstOrDefault(k => k.race.GetModExtension<WulfrumRobotProperties>().role == "Amplifier");
            var mobileKinds = cfg.robotKinds.Where(k => k != amplifierKind).ToList();
            if (mobileKinds.Count == 0) return 0;
            int placed = 0;
            int mobileSpawned = 0;
            // An amplifier is only spawned with at least one escort; the last free slot never becomes a lone commander.
            while (placed < wanted && sites.Count > 0)
            {
                IntVec3 anchor = sites.Pop();
                if (!SafeSpawn(map, anchor, cfg)) continue;
                int remaining = wanted - placed;
                if (remaining == 1)
                {
                    PawnKindDef lone = initial ? mobileKinds[mobileSpawned % mobileKinds.Count] : mobileKinds.RandomElement();
                    Pawn pawn = PawnGenerator.GeneratePawn(lone, Faction.OfAncients);
                    GenSpawn.Spawn(pawn, anchor, map, Rot4.South);
                    placed++;
                    mobileSpawned++;
                    continue;
                }
                var escortCells = GenRadial.RadialCellsAround(anchor, 5f, false)
                    .Where(c => SafeSpawn(map, c, cfg) && c.GetFirstPawn(map) == null)
                    .InRandomOrder()
                    .Take(Math.Min(3, remaining - 1))
                    .ToList();
                if (escortCells.Count == 0 || amplifierKind == null) continue;
                Pawn amplifier = PawnGenerator.GeneratePawn(amplifierKind, Faction.OfAncients);
                GenSpawn.Spawn(amplifier, anchor, map, Rot4.South);
                placed++;
                foreach (IntVec3 cell in escortCells)
                {
                    if (placed >= wanted) break;
                    PawnKindDef kind = initial ? mobileKinds[mobileSpawned % mobileKinds.Count] : mobileKinds.RandomElement();
                    Pawn pawn = PawnGenerator.GeneratePawn(kind, Faction.OfAncients);
                    GenSpawn.Spawn(pawn, cell, map, Rot4.South);
                    placed++;
                    mobileSpawned++;
                }
            }
            return placed;
        }
        private static bool SafeSpawn(Map map, IntVec3 c, WulfrumPopulationDef cfg)
        {
            if (!c.InBounds(map) || c.CloseToEdge(map, 4) || !c.Standable(map) || c.Roofed(map) || c.Fogged(map) ||
                c.GetTerrain(map).IsWater || c.GetEdifice(map) != null || c.GetFirstPawn(map) != null ||
                c.GetZone(map) != null || map.areaManager.Home[c]) return false;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (pawn.Faction == Faction.OfPlayer && pawn.Position.DistanceToSquared(c) < cfg.minimumPawnDistance * cfg.minimumPawnDistance) return false;
            foreach (IntVec3 near in GenRadial.RadialCellsAround(c, cfg.minimumHomeDistance, true))
                if (near.InBounds(map) && map.areaManager.Home[near]) return false;
            return true;
        }
    }

    public sealed class WulfrumRobot : Pawn
    {
        private IntVec3 home = IntVec3.Invalid;
        private bool rewardGiven;
        private bool neutralFactionInitialized;
        private int superchargeUntil;
        private int activeUntil;
        private int nextLaserTick;
        private int stunUntil;
        private int combatPhase;
        private bool facesWest;
        private Pawn provoker;
        private Thing alarmSource;
        private Thing downingInstigator;
        public WulfrumRobotProperties Config => def.GetModExtension<WulfrumRobotProperties>();
        public IntVec3 Home => home.IsValid ? home : Position;
        public bool IsSupercharged => Find.TickManager.TicksGame < superchargeUntil;
        public bool IsAmplifier => Config.role == "Amplifier";
        public bool IsAmplifierActive => IsAmplifier && Find.TickManager.TicksGame < activeUntil;
        public bool IsFlying => Config.role == "Drone" || Config.role == "Hovercraft";
        public bool IsStunned => Find.TickManager.TicksGame < stunUntil;
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!home.InBounds(map)) home = Position;
            // Old saves used the mechanoid faction for passive surface salvage groups.
            // Migrate once; preserve player ownership and a new robot's provoked hostility.
            if (!neutralFactionInitialized)
            {
                neutralFactionInitialized = true;
                if (Faction == Faction.OfMechanoids || Faction == null)
                {
                    SetFaction(Faction.OfAncients);
                    provoker = null;
                    activeUntil = superchargeUntil = 0;
                    jobs?.StopAll();
                }
            }
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref home, "wulfrumHome", IntVec3.Invalid);
            Scribe_Values.Look(ref rewardGiven, "wulfrumRewardGiven");
            Scribe_Values.Look(ref neutralFactionInitialized, "wulfrumNeutralFactionInitialized");
            Scribe_Values.Look(ref superchargeUntil, "wulfrumSuperchargeUntil");
            Scribe_Values.Look(ref activeUntil, "wulfrumActiveUntil");
            Scribe_Values.Look(ref nextLaserTick, "wulfrumNextLaser");
            Scribe_Values.Look(ref stunUntil, "wulfrumStunUntil");
            Scribe_Values.Look(ref combatPhase, "wulfrumCombatPhase");
            Scribe_Values.Look(ref facesWest, "wulfrumFacesWest");
            Scribe_References.Look(ref provoker, "wulfrumProvoker");
            Scribe_References.Look(ref alarmSource, "wulfrumAlarmSource");
            Scribe_References.Look(ref downingInstigator, "wulfrumDowningInstigator");
        }
        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead) return;
            if (Downed)
            {
                Kill(downingInstigator == null ? null : new DamageInfo(DamageDefOf.Blunt, 0, instigator: downingInstigator));
                return;
            }
            downingInstigator = null;
            if (Rotation == Rot4.West) facesWest = true;
            else if (Rotation == Rot4.East) facesWest = false;
            if (!this.IsHashIntervalTick(Config.chargeCheckTicks)) return;
            if (IsAmplifierActive) ChargeNearbyRobots();
            RefreshChargeHediff();
        }
        private void ChargeNearbyRobots()
        {
            if (!Spawned) return;
            foreach (WulfrumRobot other in Map.mapPawns.AllPawnsSpawned.OfType<WulfrumRobot>().ToArray())
                if (other != this && !other.Dead && !other.Downed &&
                    other.Position.DistanceToSquared(Position) <= Config.chargeRadius * Config.chargeRadius &&
                    (other.Faction == Faction.OfAncients || other.Faction == Faction.OfAncientsHostile) &&
                    GenSight.LineOfSight(Position, other.Position, Map, true))
                {
                    other.Supercharge(Config.chargeDuration);
                    other.Provoke(alarmSource ?? provoker);
                }
        }
        public void Supercharge(int ticks)
        {
            if (IsAmplifier || Dead) return;
            superchargeUntil = Math.Max(superchargeUntil, Find.TickManager.TicksGame + ticks);
            RefreshChargeHediff();
        }
        private void RefreshChargeHediff()
        {
            string name = Config.role == "Rover" ? "RC_WulfrumRoverShield" : "RC_WulfrumSupercharge";
            HediffDef hd = DefDatabase<HediffDef>.GetNamed(name);
            Hediff current = health.hediffSet.GetFirstHediffOfDef(hd);
            if (IsSupercharged && current == null) health.AddHediff(hd);
            else if (!IsSupercharged && current != null) health.RemoveHediff(current);
        }
        public Pawn FindThreat()
        {
            if (!Spawned) return null;
            float best = Config.detectionRadius * Config.detectionRadius;
            Pawn target = null;
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                bool isProvoker = pawn == provoker;
                if (pawn.Dead || pawn.Downed || pawn == this || (!isProvoker && !this.HostileTo(pawn)) ||
                    (pawn.Faction != Faction.OfPlayer && !isProvoker) || pawn.Position.DistanceToSquared(Home) > Config.territoryRadius * Config.territoryRadius ||
                    !GenSight.LineOfSight(Position, pawn.Position, Map, true)) continue;
                float distance = Position.DistanceToSquared(pawn.Position);
                if (distance < best) { best = distance; target = pawn; }
            }
            return target;
        }
        private void Provoke(Thing attacker)
        {
            if (Dead || Destroyed || attacker is not Pawn pawn) return;
            // Any attacker becomes this robot's personal provoker; only player attacks escalate the whole group.
            provoker = pawn;
            if (pawn.Faction != Faction.OfPlayer ||
                (Faction != Faction.OfAncients && Faction != Faction.OfAncientsHostile)) return;
            bool newlyHostile = Faction == Faction.OfAncients;
            neutralFactionInitialized = true;
            if (newlyHostile) SetFaction(Faction.OfAncientsHostile);
            if (newlyHostile) jobs?.StopAll();
        }
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            base.PreApplyDamage(ref dinfo, out absorbed);
            if (!Spawned || Dead || dinfo.Amount <= 0 || !dinfo.Def.ExternalViolenceFor(this) ||
                dinfo.Instigator == null || dinfo.Instigator == this) return;
            // Raise the alarm before the disabling hit destroys the amplifier/map reference.
            // Ordinary robots still retaliate individually; only the amplifier rallies its field.
            Provoke(dinfo.Instigator);
            if (IsAmplifier && (Faction == Faction.OfAncients || Faction == Faction.OfAncientsHostile))
            {
                if (dinfo.Instigator.Faction == Faction.OfPlayer) alarmSource = dinfo.Instigator;
                activeUntil = Find.TickManager.TicksGame + Config.chargeDuration;
                ChargeNearbyRobots();
            }
        }
        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            // Mechanical wildlife self-destructs on the next tick after being downed.
            // Preserve only that disabling hit's owner, not an unrelated old provoker.
            if (!Dead && Downed && totalDamageDealt > 0f) downingInstigator = dinfo.Instigator;
            if (dinfo.Instigator is Pawn attacker && attacker.Map == Map) provoker = attacker;
            if (Config.role == "Hovercraft" && dinfo.Weapon != null && dinfo.Weapon.IsMeleeWeapon)
            {
                stunUntil = Find.TickManager.TicksGame + Config.hoverMeleeStunTicks;
                pather?.StopDead();
            }
        }
        public Job CombatJob(Pawn target)
        {
            if (IsStunned) return JobMaker.MakeJob(JobDefOf.Wait, Math.Max(1, stunUntil - Find.TickManager.TicksGame));
            if (IsAmplifier) return JobMaker.MakeJob(JobDefOf.Wait, 90);
            if (Config.role == "Drone" && IsSupercharged && Find.TickManager.TicksGame >= nextLaserTick)
            {
                Verb laser = verbTracker.PrimaryVerb;
                if (laser != null && laser.CanHitTarget(target))
                {
                    nextLaserTick = Find.TickManager.TicksGame + Config.rangedCooldownTicks;
                    Job shoot = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_WulfrumShoot"), target);
                    shoot.verbToUse = laser;
                    return shoot;
                }
            }
            if (IsFlying)
            {
                combatPhase = (combatPhase + 1) % 3;
                if (combatPhase == 0) return JobMaker.MakeJob(JobDefOf.Wait, Config.windupTicks);
                if (combatPhase == 1)
                {
                    float angle = (thingIDNumber * 37 + Find.TickManager.TicksGame * .12f) * Mathf.Deg2Rad;
                    IntVec3 orbit = target.Position + new IntVec3((int)(Mathf.Cos(angle) * Config.orbitRadius), 0, (int)(Mathf.Sin(angle) * Config.orbitRadius));
                    if (orbit.InBounds(Map) && orbit.Standable(Map) && orbit.DistanceToSquared(Home) <= Config.territoryRadius * Config.territoryRadius &&
                        this.CanReach(orbit, PathEndMode.OnCell, Danger.Deadly))
                    {
                        Job move = JobMaker.MakeJob(JobDefOf.Goto, orbit);
                        move.expiryInterval = Config.pursuitTicks;
                        move.checkOverrideOnExpire = true;
                        return move;
                    }
                }
            }
            if (!this.CanReach(target, PathEndMode.Touch, Danger.Deadly)) return JobMaker.MakeJob(JobDefOf.Wait, 60);
            Job melee = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
            melee.maxNumMeleeAttacks = 1;
            melee.expiryInterval = Config.pursuitTicks;
            melee.checkOverrideOnExpire = true;
            return melee;
        }
        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Dead || Destroyed) return;
            Map map = Map;
            IntVec3 cell = Position;
            if (!rewardGiven && map != null)
            {
                rewardGiven = true;
                Drop(map, cell, "RC_WulfrumMetalScrap", Rand.RangeInclusive(Config.scrapMin, Config.scrapMax));
                if (IsAmplifier || IsSupercharged) Drop(map, cell, "RC_EnergyCore", 1);
                SummonerAccessoryLoot.DropWulfrumExtras(map, cell, dinfo);
            }
            base.Kill(dinfo, exactCulprit);
            Corpse?.Destroy(DestroyMode.Vanish);
        }
        private static void Drop(Map map, IntVec3 cell, string name, int count)
        {
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(name));
            item.stackCount = count;
            GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near);
            item.SetForbidden(false, false);
        }
        public override string GetInspectString()
        {
            string text = base.GetInspectString();
            if (IsSupercharged) text += "\n" + Config.superchargeDescription;
            else if (IsAmplifier) text += "\n" + Config.amplifierDescription;
            return text.Trim();
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            Vector3 point = drawLoc;
            point.y += .02f;
            float ticks = Find.TickManager.TicksGame + thingIDNumber * 13;
            float angle = 0;
            if (IsFlying) point.z += Config.drawHeight + Mathf.Sin(ticks * .12f) * .055f;
            else if (Config.role == "Gyrator" && pather.Moving)
            { point.z += Mathf.Abs(Mathf.Sin(ticks * .10f)) * .20f; angle = ticks * (facesWest ? -5f : 5f); }
            else if (pather.Moving) point.z += Mathf.Sin(ticks * .22f) * .018f;
            Vector3 scale = new Vector3(Config.drawSize, 1, Config.drawSize);
            Graphics.DrawMesh(facesWest ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(point, Quaternion.AngleAxis(angle, Vector3.up), scale), graphic.MatSingle, 0);
            if (IsSupercharged || IsAmplifierActive)
                WulfrumChargeEffect.DrawLights(graphic.MatSingle.mainTexture, point, scale, angle, facesWest, ticks / 60f, Config.chargeGlowStrength);
            if (IsAmplifierActive)
                WulfrumChargeEffect.DrawRange(drawLoc, Config.chargeRadius, Config.chargeRingWidth, Find.TickManager.TicksGame / 60f);
        }
    }

    public sealed class JobGiver_WulfrumRobot : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            if (pawn is not WulfrumRobot robot || !pawn.Spawned) return null;
            if (robot.IsAmplifier) return JobMaker.MakeJob(JobDefOf.Wait, 90);
            if (robot.IsStunned) return JobMaker.MakeJob(JobDefOf.Wait, robot.Config.hoverMeleeStunTicks);
            Pawn target = robot.FindThreat();
            if (target != null) return robot.CombatJob(target);
            if (robot.Position.DistanceToSquared(robot.Home) > 36)
            {
                if (robot.CanReach(robot.Home, PathEndMode.OnCell, Danger.Deadly)) return JobMaker.MakeJob(JobDefOf.Goto, robot.Home);
            }
            if (Rand.Chance(.60f)) return JobMaker.MakeJob(JobDefOf.Wait, Rand.RangeInclusive(90, 210));
            IntVec3 cell = CellFinder.RandomClosewalkCellNear(robot.Home, pawn.Map, 5);
            if (cell.IsValid && cell != pawn.Position && pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly))
            {
                Job wander = JobMaker.MakeJob(JobDefOf.Goto, cell);
                wander.expiryInterval = 120;
                wander.checkOverrideOnExpire = true;
                return wander;
            }
            return JobMaker.MakeJob(JobDefOf.Wait, 90);
        }
    }
    public sealed class JobDriver_WulfrumShoot : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Combat.CastVerb(TargetIndex.A, canHitNonTargetPawns: true);
        }
    }
}
