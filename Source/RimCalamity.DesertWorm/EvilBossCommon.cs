using System;
using System.Collections.Generic;
using HarmonyLib;
using RimCalamity;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public abstract class EvilBossPawn : Pawn, IBossHealthPool, IBossDifficultyEncounter
    {
        private float bossHealth = -1f;
        private bool deathSettled;
        private RCBossDifficulty encounterDifficulty;
        private bool difficultyAssigned;
        protected Vector3 flightPosition;
        protected Vector3 heading = Vector3.forward;
        private bool initialized;
        private int steerBias = 1;
        protected int Now => Find.TickManager.TicksGame;
        protected virtual bool ScaleBossDifficulty => true;
        public virtual RCBossDifficulty EncounterDifficulty => difficultyAssigned ? encounterDifficulty : BossDifficultyRules.Current;
        public bool AppliesBossDifficultyScaling => ScaleBossDifficulty;
        protected virtual float BaseBossHealth => 1f;
        public virtual float MaxBossHealth => ScaleBossDifficulty ? BossDifficultyRules.ScaleHealth(BaseBossHealth, EncounterDifficulty) : BaseBossHealth;
        public virtual float CurrentBossHealth => bossHealth < 0f ? MaxBossHealth : bossHealth;
        public virtual bool ShowBossBar => false;
        public virtual string BattleStatus => "";
        public Vector3 FlightPosition => initialized ? flightPosition : Position.ToVector3Shifted();
        public override Vector3 DrawPos => Spawned && !Dead && initialized ? new Vector3(flightPosition.x, AltitudeLayer.Pawn.AltitudeFor(), flightPosition.z) : base.DrawPos;
        internal void SetEncounterDifficulty(RCBossDifficulty mode) { encounterDifficulty = mode; difficultyAssigned = true; }
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!difficultyAssigned)
            {
                encounterDifficulty = respawningAfterLoad ? RCBossDifficulty.Normal : BossDifficultyRules.Current;
                difficultyAssigned = true;
            }
            if (!float.IsFinite(bossHealth) || bossHealth < 0) bossHealth = MaxBossHealth;
            if (!initialized || !float.IsFinite(flightPosition.x) || !float.IsFinite(flightPosition.z) || !flightPosition.ToIntVec3().InBounds(map)) flightPosition = Position.ToVector3Shifted();
            initialized = true;
            pather?.StopDead();
        }
        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead) return;
            if (CurrentBossHealth <= 0) { Kill(null); return; }
            pather?.StopDead();
            TickEncounter();
        }
        protected abstract void TickEncounter();
        public virtual float ReceiveBossDamage(float amount)
        {
            if (!Spawned || Dead || !float.IsFinite(amount) || amount <= 0) return 0;
            float spent = Math.Min(CurrentBossHealth, amount);
            bossHealth = CurrentBossHealth - spent;
            return spent;
        }
        protected void SetBossHealth(float value) => bossHealth = Mathf.Clamp(value, 0f, MaxBossHealth);
        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            Map map = Map; IntVec3 cell = Position;
            if (!deathSettled)
            {
                deathSettled = true;
                if (map != null) BossRewardQueue.RunWithDifficulty(EncounterDifficulty, () => SettleDefeatReward(map, cell));
            }
            CleanupEncounter();
            base.Kill(dinfo, exactCulprit);
            Corpse?.Destroy(DestroyMode.Vanish);
        }
        protected virtual void SettleDefeatReward(Map map, IntVec3 cell)
        {
            if (ShowBossBar) map.GetComponent<EvilBossRewards>().Queue(thingIDNumber, cell, this is BrainOfCthulhu);
        }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish) { CleanupEncounter(); base.Destroy(mode); }
        protected virtual void CleanupEncounter() { }
        protected static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);
        // 允许 Boss 正常越过石块堆、树木、灌木、沙袋、栅栏等可穿行障碍，只阻挡实心山体、不可通行墙体、深水与关闭的门
        internal static bool Open(IntVec3 cell, Map map)
        {
            if (map == null || !cell.InBounds(map) || cell.CloseToEdge(map, 2) || !cell.Walkable(map)) return false;
            Building edifice = cell.GetEdifice(map);
            return edifice == null || (edifice.def.passability != Traversability.Impassable && edifice is not Building_Door { Open: false });
        }
        protected void MoveTo(Vector3 point)
        {
            flightPosition = Flat(point);
            if (Position != flightPosition.ToIntVec3()) Position = flightPosition.ToIntVec3();
            if (heading.sqrMagnitude > .001f) Rotation = Rot4.FromAngleFlat(heading.AngleFlat());
        }
        protected void Advance(Vector3 goal, float speed)
        {
            Vector3 delta = Flat(goal) - flightPosition;
            if (delta.sqrMagnitude < .001f) return;
            Vector3 desired = delta.normalized;
            float step = Math.Min(delta.magnitude, speed);
            int bias = steerBias == 0 ? ((thingIDNumber & 1) == 0 ? 1 : -1) : steerBias;
            float[] angles = { 0f, bias * 32f, bias * 64f, bias * 98f, -bias * 32f, -bias * 64f, -bias * 98f };
            for (int i = 0; i < angles.Length; i++)
            {
                float angle = angles[i];
                Vector3 dir = angle == 0f ? desired : (Quaternion.AngleAxis(angle, Vector3.up) * desired).normalized;
                Vector3 next = flightPosition + dir * step;
                if (!Open(next.ToIntVec3(), Map)) continue;
                if (i >= 4) steerBias = -bias;
                else if (i >= 1) steerBias = bias;
                heading = heading.sqrMagnitude > .001f
                    ? Vector3.RotateTowards(heading.normalized, dir, .24f, 0f).normalized
                    : dir;
                MoveTo(next);
                return;
            }
        }
        protected Pawn Target(float range = 120f) => EvilCavernFauna.Target(this, range);
        protected void Contact(float radius, float damage, Dictionary<int, int> ledger, int cooldown = 90)
        {
            foreach (Pawn pawn in new List<Pawn>(Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)))
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn) || (Flat(pawn.DrawPos) - flightPosition).sqrMagnitude > radius * radius ||
                    ledger.TryGetValue(pawn.thingIDNumber, out int next) && Now < next || !GenSight.LineOfSight(Position, pawn.Position, Map, true)) continue;
                ledger[pawn.thingIDNumber] = Now + cooldown;
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, damage, 0f, -1f, this));
            }
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref bossHealth, "evilBossHealth", -1f);
            Scribe_Values.Look(ref deathSettled, "evilDeathSettled");
            Scribe_Values.Look(ref encounterDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
            Scribe_Values.Look(ref difficultyAssigned, "rcBossDifficultyAssigned", false);
            Scribe_Values.Look(ref flightPosition, "evilFlight");
            Scribe_Values.Look(ref heading, "evilHeading", Vector3.forward);
            Scribe_Values.Look(ref initialized, "evilFlightInitialized");
        }
    }
    public sealed class JobGiver_EvilBoss : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(JobDefOf.Wait, 120);
    }
    [StaticConstructorOnStartup]
    internal static class EvilBossNativeCombat
    {
        private static readonly Func<Pawn_PathFollower, bool> AtDestination = AccessTools.MethodDelegate<Func<Pawn_PathFollower, bool>>(AccessTools.Method(typeof(Pawn_PathFollower), "AtDestinationPosition"));
        private static readonly Action<Pawn_PathFollower> Arrived = AccessTools.MethodDelegate<Action<Pawn_PathFollower>>(AccessTools.Method(typeof(Pawn_PathFollower), "PatherArrived"));
        private static readonly Action<Pawn_PathFollower> RequestPath = AccessTools.MethodDelegate<Action<Pawn_PathFollower>>(AccessTools.Method(typeof(Pawn_PathFollower), "TrySetNewPathRequest"));
        private static readonly Action<Pawn_PathFollower> Failed = AccessTools.MethodDelegate<Action<Pawn_PathFollower>>(AccessTools.Method(typeof(Pawn_PathFollower), "PatherFailed"));
        static EvilBossNativeCombat()
        {
            var h = new Harmony("cross.rimcalamity.evilboss.nativecombat");
            h.Patch(AccessTools.Method(typeof(JobDriver_Wait), "CheckForAutoAttack"), prefix: new HarmonyMethod(typeof(EvilBossNativeCombat), nameof(NoAutoMelee)));
            h.Patch(AccessTools.Method(typeof(Pawn_MeleeVerbs), "TryMeleeAttack"), prefix: new HarmonyMethod(typeof(EvilBossNativeCombat), nameof(NoMelee)));
            h.Patch(AccessTools.Method(typeof(Pawn), "ThreatDisabled"), postfix: new HarmonyMethod(typeof(EvilBossNativeCombat), nameof(KeepThreat)));
            h.Patch(AccessTools.Method(typeof(GenHostility), "IsPotentialThreat"), prefix: new HarmonyMethod(typeof(EvilBossNativeCombat), nameof(KeepBurrowingThreat)));
            h.Patch(AccessTools.Method(typeof(Pawn_PathFollower), "SetupMoveIntoNextCell"), prefix: new HarmonyMethod(typeof(EvilBossNativeCombat), nameof(RefreshMovedTargetPath)));
        }
        private static bool NoAutoMelee(JobDriver_Wait __instance) => __instance.pawn is not EvilBossPawn;
        private static bool NoMelee(Pawn ___pawn, ref bool __result) { if (___pawn is not EvilBossPawn) return true; __result = false; return false; }
        private static void KeepThreat(Pawn __instance, ref bool __result) { if (__instance is EvilBossPawn p && p.Spawned && !p.Dead && p.CurrentBossHealth > 0) __result = false; }
        private static bool KeepBurrowingThreat(IAttackTarget __0, ref bool __result)
        {
            // A worm inside natural rock is still an ongoing encounter. Vanilla's
            // reachability-to-unfogged test must not announce a cleared map here.
            if (__0?.Thing is not EvilBossPawn p || !p.Spawned || p.Dead || p.CurrentBossHealth <= 0) return true;
            __result = true;
            return false;
        }
        private static bool RefreshMovedTargetPath(Pawn_PathFollower __instance, Pawn ___pawn, LocalTargetInfo ___destination, PawnPath ___curPath)
        {
            Thing target = ___destination.Thing;
            if (___curPath == null || ___curPath.NodesLeftCount > 1 ||
                target is not EvilBossPawn && target is not DesertWormHitbox) return true;
            if (!target.Spawned || target is Pawn { Dead: true } || target.Map != ___pawn.Map ||
                SegmentedBossMelee.IsBody(target) && !SegmentedBossMelee.ActiveBody(target)) Failed(__instance);
            else if (AtDestination(__instance)) Arrived(__instance);
            else RequestPath(__instance);
            return false;
        }
    }
    public static class EvilBossSummoning
    {
        public static bool TrySummon(Map map, bool crimson, IntVec3 near)
        {
            if (map == null) return false;
            bool otherEncounter = false;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.Dead || pawn is not EvilBossPawn p || !p.ShowBossBar) continue;
                // A third-core retry after a save/load must acknowledge an already
                // spawned encounter, rather than endlessly requesting another one.
                if (crimson ? pawn is BrainOfCthulhu : pawn is EaterOfWorlds) return true;
                otherEncounter = true;
            }
            if (otherEncounter) return false;
            if (!near.InBounds(map)) near = map.Center;
            IntVec3 arrival = IntVec3.Invalid; int matches = 0;
            foreach (IntVec3 cell in CellRect.CenteredOn(near, 24).ClipInsideMap(map))
            {
                if (cell.DistanceToSquared(near) < 36 || !EvilBossPawn.Open(cell, map) || cell.GetFirstPawn(map) != null) continue;
                bool clear = true;
                foreach (IntVec3 part in CellRect.CenteredOn(cell, 2)) if (!EvilBossPawn.Open(part, map)) { clear = false; break; }
                if (clear && Rand.Range(0, ++matches) == 0) arrival = cell;
            }
            if (!arrival.IsValid) return false;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail(crimson ? "RC_BrainOfCthulhuKind" : "RC_EaterOfWorldsKind");
            if (kind == null) return false;
            Pawn boss = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
            GenSpawn.Spawn(boss, arrival, map);
            if (map.flecks != null) FleckMaker.ThrowDustPuff(arrival.ToVector3Shifted(), map, 2f);
            return boss.Spawned;
        }
    }
}
