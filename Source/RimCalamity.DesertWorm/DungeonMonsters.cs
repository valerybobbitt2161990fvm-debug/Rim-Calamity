using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class DungeonMonsterProperties : DefModExtension
    {
        public string role = "Bones";
        public float detectionRadius = 18f, territoryRadius = 30f, drawSize = 1.45f;
        public int boneMin = 4, boneMax = 8;
        public float goldKeyChance = .04f;
        public int necrosteocyteStaffDropDenominator;
        public int shotWarmupTicks = 48, shotIntervalTicks = 75, shotsPerCycle = 3, teleportWindupTicks = 60;
        public float teleportRadius = 11f, teleportTargetClearance = 4f;
        public int contactCooldownTicks = 120, curseTicks = 240;
        public float contactDamage = 7f, flightSpeed = 2.5f;
        public ThingDef projectile;
    }

    // Native pawn health and combat: these ordinary monsters do not use a boss pool.
    public sealed class DungeonMonster : Pawn
    {
        private IntVec3 home = IntVec3.Invalid, teleportCell = IntVec3.Invalid;
        private Vector3 flightPosition;
        private bool flightInitialized, rewardsGiven, facesWest;
        private Pawn prey;
        private int nextActionTick, shotsFired, teleportAt, nextContactTick, rememberUntil;
        public DungeonMonsterProperties Config => def.GetModExtension<DungeonMonsterProperties>();
        public bool IsSkull => Config.role == "Skull";
        public bool IsCaster => Config.role == "Caster";
        public IntVec3 Home => home.IsValid ? home : Position;
        public bool Teleporting => teleportAt > 0;
        public IntVec3 TeleportDestination => teleportCell;
        public override Vector3 DrawPos => Spawned && !Dead && IsSkull && flightInitialized
            ? new Vector3(flightPosition.x, AltitudeLayer.Pawn.AltitudeFor(), flightPosition.z) : base.DrawPos;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!home.InBounds(map)) home = Position;
            if (!flightInitialized || !flightPosition.ToIntVec3().InBounds(map))
            { flightPosition = Position.ToVector3Shifted().Yto0(); flightInitialized = true; }
            if (!respawningAfterLoad) nextActionTick = Find.TickManager.TicksGame + Config.shotWarmupTicks;
        }
        private bool Valid(Pawn p) => p is { Spawned:true, Dead:false, Downed:false } && p.Map == Map &&
            p.Faction != null && this.HostileTo(p) && p.Position.DistanceToSquared(Home) <= Config.territoryRadius * Config.territoryRadius;

        public Pawn FindPrey()
        {
            if (!Spawned || Dead) return null;
            int now = Find.TickManager.TicksGame;
            if (Valid(prey) && prey.Position.InHorDistOf(Position, Config.detectionRadius) &&
                (IsSkull || GenSight.LineOfSight(Position, prey.Position, Map, true)))
            { rememberUntil = now + 300; return prey; }
            if (IsCaster && Valid(prey) && now < rememberUntil && prey.Position.InHorDistOf(Position, Config.detectionRadius)) return prey;
            prey = Map.mapPawns.AllPawnsSpawned.Where(p => Valid(p) && p.Position.InHorDistOf(Position, Config.detectionRadius) &&
                (IsSkull || GenSight.LineOfSight(Position, p.Position, Map, true)))
                .OrderBy(p => RogueStealthUtility.EffectiveDistSq(p, p.Position.DistanceToSquared(Position))).FirstOrDefault();
            if (prey != null) rememberUntil = now + 300;
            return prey;
        }
        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead) return;
            if (Downed) { Kill(null); return; }
            if (Rotation == Rot4.West) facesWest = true;
            else if (Rotation == Rot4.East) facesWest = false;
            if (!IsSkull && !IsCaster) return;
            pather?.StopDead();
            if (this.IsHashIntervalTick(15) || !Valid(prey)) FindPrey();
            if (IsSkull) TickSkull(); else TickCaster();
        }
        private void TickSkull()
        {
            if ((flightPosition - Position.ToVector3Shifted().Yto0()).sqrMagnitude > 9f)
                flightPosition = Position.ToVector3Shifted().Yto0();
            Vector3 goal = Valid(prey) ? prey.DrawPos.Yto0() : Home.ToVector3Shifted().Yto0();
            Vector3 next = Vector3.MoveTowards(flightPosition, goal, Config.flightSpeed / 60f);
            if (next.ToIntVec3().InBounds(Map))
            {
                FaceDirection(goal - flightPosition);
                flightPosition = next;
                if (Position != next.ToIntVec3()) Position = next.ToIntVec3();
            }
            int now = Find.TickManager.TicksGame;
            if (!Valid(prey) || now < nextContactTick || (prey.DrawPos.Yto0() - flightPosition).sqrMagnitude > .85f * .85f) return;
            nextContactTick = now + Config.contactCooldownTicks;
            var hit = prey.TakeDamage(new DamageInfo(DamageDefOf.Blunt, Config.contactDamage, .05f, -1f, this));
            if (hit.totalDamageDealt > 0 && !prey.Dead) ApplyCurse(prey, Config.curseTicks);
        }
        // Walking bones use native pathing rotation. Flying skulls and stationary casters face their actual travel/target vector.
        private void FaceDirection(Vector3 direction)
        {
            if (direction.sqrMagnitude < .0001f) return;
            Rotation = Mathf.Abs(direction.z) > Mathf.Abs(direction.x)
                ? (direction.z > 0f ? Rot4.North : Rot4.South)
                : (direction.x > 0f ? Rot4.East : Rot4.West);
        }
        public static void ApplyCurse(Pawn victim, int ticks)
        {
            var def = DefDatabase<HediffDef>.GetNamed("RC_DungeonWeaponCurse");
            var hediff = victim.health.hediffSet.GetFirstHediffOfDef(def);
            if (hediff == null) hediff = victim.health.AddHediff(def);
            hediff.TryGetComp<HediffComp_Disappears>().ticksToDisappear = ticks;
        }
        private void TickCaster()
        {
            if (Valid(prey)) FaceDirection(prey.DrawPos.Yto0() - DrawPos.Yto0());
            int now = Find.TickManager.TicksGame;
            if (teleportAt > 0)
            {
                if (now < teleportAt) return;
                if (ValidTeleportCell(teleportCell))
                {
                    FleckMaker.ThrowDustPuff(DrawPos, Map, .6f);
                    Position = teleportCell; Notify_Teleported();
                    FleckMaker.ThrowDustPuff(DrawPos, Map, .6f);
                }
                teleportAt = 0; teleportCell = IntVec3.Invalid; shotsFired = 0;
                nextActionTick = now + Config.shotWarmupTicks;
                return;
            }
            if (!Valid(prey)) { shotsFired = 0; nextActionTick = now + Config.shotWarmupTicks; return; }
            if (now < nextActionTick) return;
            var orb = (DungeonWaterSphere)GenSpawn.Spawn(Config.projectile, Position, Map);
            orb.Fire(this, prey);
            nextActionTick = now + Config.shotIntervalTicks;
            if (++shotsFired < Config.shotsPerCycle) return;
            teleportCell = GenRadial.RadialCellsAround(Position, Config.teleportRadius, false)
                .Where(ValidTeleportCell).InRandomOrder().FirstOrDefault(IntVec3.Invalid);
            teleportAt = now + Config.teleportWindupTicks;
        }
        private bool ValidTeleportCell(IntVec3 c) => DungeonPopulation.IsInterior(Map, c) &&
            c.DistanceToSquared(Home) <= Config.territoryRadius * Config.territoryRadius &&
            c.GetThingList(Map).All(t => t is not Pawn && t is not Building && t.def.category != ThingCategory.Item) &&
            Map.mapPawns.AllPawnsSpawned.All(p => !Valid(p) || !p.Position.InHorDistOf(c, Config.teleportTargetClearance));

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            if (Dead || Destroyed) return;
            Map map = Map; IntVec3 cell = Position;
            base.Kill(dinfo, exactCulprit);
            if (!Dead || rewardsGiven || map == null) return;
            rewardsGiven = true;
            if (Config.boneMax > 0) Drop(map, cell, "RC_DungeonBone", Rand.RangeInclusive(Config.boneMin, Config.boneMax));
            if (Rand.Chance(Config.goldKeyChance)) Drop(map, cell, "RC_DungeonGoldKey", 1);
            // This guarded death path runs once. Corpse destruction/butchery never rerolls the staff.
            if (Config.necrosteocyteStaffDropDenominator > 0 && Rand.Range(0, Config.necrosteocyteStaffDropDenominator) == 0)
                Drop(map, cell, "RC_StaffOfNecrosteocytes", 1);
            Corpse?.Destroy(DestroyMode.Vanish);
        }
        private static void Drop(Map map, IntVec3 cell, string defName, int count)
        {
            if (count <= 0) return;
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(defName)); item.stackCount = count;
            if (GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near)) item.SetForbidden(false, false);
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            Vector3 point = IsSkull ? DrawPos : drawLoc;
            float now = Find.TickManager.TicksGame + thingIDNumber * 11;
            if (IsSkull) point.z += .12f + Mathf.Sin(now * .07f) * .06f;
            else if (pather.Moving) point.z += Config.role == "Slime" ? Mathf.Abs(Mathf.Sin(now * .14f)) * .20f : Mathf.Sin(now * .22f) * .025f;
            point.y += .02f;
            // Graphic_Multi supplies north/south/east textures and mirrors east for west. Keep the slime's existing single-sprite behavior.
            bool directional = graphic is Graphic_Multi;
            bool mirrored = directional
                ? (Rotation == Rot4.West && graphic.WestFlipped || Rotation == Rot4.East && graphic.EastFlipped)
                : facesWest;
            Material material = directional ? graphic.MatAt(Rotation, this) : graphic.MatSingle;
            Graphics.DrawMesh(mirrored ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(point, Quaternion.identity, new Vector3(Config.drawSize, 1, Config.drawSize)), material, 0);
            if (Teleporting)
            {
                GenDraw.DrawRadiusRing(Position, .7f, Color.cyan);
                if (teleportCell.IsValid) GenDraw.DrawRadiusRing(teleportCell, .7f, Color.cyan);
            }
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref home, "rcDungeonMonsterHome", IntVec3.Invalid);
            Scribe_Values.Look(ref flightPosition, "rcDungeonMonsterFlight");
            Scribe_Values.Look(ref flightInitialized, "rcDungeonMonsterFlightInitialized");
            Scribe_Values.Look(ref rewardsGiven, "rcDungeonMonsterRewardsGiven");
            Scribe_Values.Look(ref facesWest, "rcDungeonMonsterFacesWest");
            Scribe_References.Look(ref prey, "rcDungeonMonsterPrey");
            Scribe_Values.Look(ref nextActionTick, "rcDungeonMonsterNextAction");
            Scribe_Values.Look(ref shotsFired, "rcDungeonMonsterShotsFired");
            Scribe_Values.Look(ref teleportAt, "rcDungeonMonsterTeleportAt");
            Scribe_Values.Look(ref teleportCell, "rcDungeonMonsterTeleportCell", IntVec3.Invalid);
            Scribe_Values.Look(ref nextContactTick, "rcDungeonMonsterNextContact");
            Scribe_Values.Look(ref rememberUntil, "rcDungeonMonsterRememberUntil");
        }
    }
    public sealed class JobGiver_DungeonMonster : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            if (pawn is not DungeonMonster monster || !pawn.Spawned) return null;
            if (monster.IsSkull || monster.IsCaster) return JobMaker.MakeJob(JobDefOf.Wait, 60);
            Pawn target = monster.FindPrey();
            if (target != null && pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly))
            {
                Job attack = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
                attack.maxNumMeleeAttacks = 1; attack.expiryInterval = 120; attack.checkOverrideOnExpire = true; return attack;
            }
            IntVec3 goal = CellFinder.RandomClosewalkCellNear(monster.Home, pawn.Map, 4);
            if (goal.IsValid && goal != pawn.Position && pawn.CanReach(goal, PathEndMode.OnCell, Danger.Deadly))
            { Job wander = JobMaker.MakeJob(JobDefOf.Goto, goal); wander.expiryInterval = 120; wander.checkOverrideOnExpire = true; return wander; }
            return JobMaker.MakeJob(JobDefOf.Wait, 90);
        }
    }
    [StaticConstructorOnStartup]
    internal static class DungeonMonsterCombat
    {
        static DungeonMonsterCombat() => new Harmony("cross.rimcalamity.dungeonmonsters").Patch(
            AccessTools.Method(typeof(JobDriver_Wait), "CheckForAutoAttack"), prefix:new HarmonyMethod(typeof(DungeonMonsterCombat),nameof(NoExtraAttack)));
        private static bool NoExtraAttack(JobDriver_Wait __instance) => __instance.pawn is not DungeonMonster m || !m.IsSkull && !m.IsCaster;
    }
}
