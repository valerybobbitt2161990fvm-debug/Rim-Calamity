using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public static class SlimeGodEncounter
    {
        internal static ThingDef CoreDef => DefDatabase<ThingDef>.GetNamed("RC_SlimeGodCore");
        public static bool Active(Map map) => map != null && map.listerThings.ThingsOfDef(CoreDef).Count > 0;

        public static bool TrySummon(Pawn user)
        {
            if (user?.Map is not Map map || user.Dead || user.Downed || Active(map)) return false;
            bool Open(IntVec3 c) => c.InBounds(map) && c.Standable(map) &&
                c.GetEdifice(map) == null && c.GetFirstPawn(map) == null;

            // The Slime God enters from a reachable map edge instead of rising beside the colony.
            const int farSquared = 30 * 30;
            const int nearSquared = 15 * 15;
            if (!RCellFinder.TryFindRandomPawnEntryCell(out IntVec3 entry, map, 0f, false,
                    c => Open(c) && c.DistanceToSquared(user.Position) >= farSquared) &&
                !RCellFinder.TryFindRandomPawnEntryCell(out entry, map, 0f, true,
                    c => Open(c) && c.DistanceToSquared(user.Position) >= nearSquared) &&
                !CellFinder.TryFindRandomEdgeCellWith(c => Open(c) &&
                    c.DistanceToSquared(user.Position) >= nearSquared, map, 0f, out entry))
                return false;

            IntVec3 red = Thing_SlimeGodPaladin.FindLanding(entry, map, 6);
            if (!red.IsValid) red = Thing_SlimeGodPaladin.FindLanding(entry, map, 12);
            if (!red.IsValid) return false;

            IntVec3 purple = IntVec3.Invalid;
            foreach (IntVec3 dir in GenAdj.CardinalDirections)
            {
                IntVec3 candidate = Thing_SlimeGodPaladin.FindLanding(red + dir * 3, map, 5);
                if (!candidate.IsValid || candidate == red) continue;
                purple = candidate;
                break;
            }
            if (!purple.IsValid) purple = Thing_SlimeGodPaladin.FindLanding(red + IntVec3.North * 5, map, 10);
            if (!purple.IsValid || purple == red) return false;

            var core = (Thing_SlimeGodCore)GenSpawn.Spawn(CoreDef, red, map);
            core.LockDifficulty(BossDifficultyRules.Current);
            try
            {
                var crimson = Thing_SlimeGodPaladin.Spawn(core, red, true);
                var ebon = Thing_SlimeGodPaladin.Spawn(core, purple, false);
                core.Begin(crimson, ebon, user);
            }
            catch
            {
                core.Destroy();
                throw;
            }
            Find.LetterStack.ReceiveLetter("RC_SlimeGodArrived".Translate(), "RC_SlimeGodArrivalText".Translate(),
                LetterDefOf.ThreatBig, core);
            return true;
        }
    }

    public sealed partial class Thing_SlimeGodCore : ThingWithComps, IBossDifficultyEncounter
    {
        private const int RetreatTicks = 110;
        private const int NoTargetTimeout = 600;
        private static readonly MaterialPropertyBlock RetreatProps = new();
        private readonly List<Thing_SlimeGodPaladin> guards = new();
        private const int CoreVolleyInterval = 170;
        private Pawn target;
        private Vector3 ground;
        private int nextShot, retreatStarted = -1, noTargetTicks;
        private bool initialized;
        private float maximumHealth;
        private RCBossDifficulty encounterDifficulty;
        private bool difficultyAssigned;
        public RCBossDifficulty EncounterDifficulty => difficultyAssigned ? encounterDifficulty : BossDifficultyRules.Current;
        public bool AppliesBossDifficultyScaling => true;
        internal void LockDifficulty(RCBossDifficulty mode) { encounterDifficulty = mode; difficultyAssigned = true; }
        internal float MaximumHealth => maximumHealth;
        internal float RemainingHealth
        {
            get
            {
                float sum = 0f;
                foreach (var p in guards)
                    if (p.Spawned && !p.Dead) sum += p.CurrentBossHealth;
                return sum;
            }
        }

        internal void Begin(Thing_SlimeGodPaladin red, Thing_SlimeGodPaladin purple, Pawn user)
        {
            maximumHealth = red.MaxBossHealth + purple.MaxBossHealth;
            guards.Add(red);
            guards.Add(purple);
            target = user;
            int now = Find.TickManager.TicksGame;
            nextShot = now + 150;
            ground = Position.ToVector3Shifted();
            initialized = true;
        }

        private void UpdateGuards(int now)
        {
            guards.Clear();
            foreach (Pawn p in Map.mapPawns.AllPawnsSpawned)
            {
                if (p is not Thing_SlimeGodPaladin guard || guard.core != this || guard.IsMinion || guard.Dead) continue;
                guards.Add(guard);
            }
            if (guards.Count == 0) retreatStarted = now;
        }

        protected override void Tick()
        {
            base.Tick();
            int now = Find.TickManager.TicksGame;
            if (!initialized) { Destroy(); return; }
            if (retreatStarted >= 0)
            {
                int retreatAge = now - retreatStarted;
                if (retreatAge % 12 == 0 && !Position.Fogged(Map))
                {
                    float lift = Mathf.Pow(Mathf.Clamp01(retreatAge / (float)RetreatTicks), 1.35f) * 5.2f;
                    Vector3 puffPos = ground + new Vector3(Rand.Range(-.45f, .45f), 0f, .6f + lift);
                    Color puffCol = (retreatAge / 12) % 2 == 0 ? new Color(.64f, .28f, .96f, .6f) : new Color(.94f, .24f, .38f, .6f);
                    FleckMaker.ThrowDustPuffThick(puffPos, Map, .95f, puffCol);
                }
                if (retreatAge >= RetreatTicks)
                {
                    BossRewardQueue.RunWithDifficulty(EncounterDifficulty, () => BossRewardTableDefOf.RC_Reward_SlimeGod.TryAward(Map, thingIDNumber, Position, placeImmediately: true));
                    AbyssNetwork.Current?.NotifySlimeGodDefeated();
                    Messages.Message("RC_SlimeGodVictory".Translate(), new TargetInfo(Position, Map), MessageTypeDefOf.PositiveEvent);
                    Destroy();
                }
                return;
            }
            if (guards.Count == 0 || this.IsHashIntervalTick(12)) UpdateGuards(now);
            if (retreatStarted >= 0) return;
            if (target == null || !target.Spawned || target.Map != Map || target.Dead || target.Downed ||
                this.IsHashIntervalTick(90))
                target = ClosestColonist();
            if (target == null)
            {
                if (comboPhase != ComboPhase.None) FinishCombo();
                if (++noTargetTicks >= NoTargetTimeout)
                {
                    Messages.Message("RC_SlimeGodWithdraws".Translate(), new TargetInfo(Position, Map), MessageTypeDefOf.NeutralEvent);
                    Destroy();
                }
                return;
            }
            noTargetTicks = 0;
            if (TickCombo(now)) return;
            float angle = (now + thingIDNumber) * .016f;
            MoveTo(target.Position.ToVector3Shifted() + new Vector3(Mathf.Cos(angle) * 5f, 0, Mathf.Sin(angle) * 5f), .105f);
            if (EncounterDifficulty == RCBossDifficulty.Death && now >= nextShot)
            {
                SlimeGodGlobs.CoreVolley(this, target);
                nextShot = now + CoreVolleyInterval;
            }
        }

        private Pawn ClosestColonist()
        {
            Pawn closest = null;
            int distance = int.MaxValue;
            foreach (Pawn p in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                int d = p.Position.DistanceToSquared(Position);
                if (p.Dead || p.Downed || d >= distance) continue;
                closest = p; distance = d;
            }
            return closest;
        }

        private void MoveTo(Vector3 destination, float speed)
        {
            destination.x = Mathf.Clamp(destination.x, .5f, Map.Size.x - .5f);
            destination.z = Mathf.Clamp(destination.z, .5f, Map.Size.z - .5f);
            ground = Vector3.MoveTowards(ground, destination, speed);
            var cell = ground.ToIntVec3();
            if (Position != cell) Position = cell;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!initialized) return;
            int now = Find.TickManager.TicksGame;
            float fade = retreatStarted < 0 ? 0f : Mathf.Clamp01((now - retreatStarted) / (float)RetreatTicks);
            float lift = retreatStarted < 0 ? 0f : Mathf.Pow(fade, 1.35f) * 5.2f;
            Vector3 center = ground;
            center.y = AltitudeLayer.Pawn.AltitudeFor() + .18f;
            center.z += .6f + lift + .15f * Mathf.Sin(now * .07f);
            Vector2 scale = WarpScale(null, now);
            if (scale.x <= .002f) return;
            Vector2 size = def.graphicData.drawSize;
            float angle = CoreAngle(now);
            if (retreatStarted >= 0)
            {
                // 史莱姆之神本体逃离渐隐：轻盈抬升、微幅收缩并平滑淡出，不碎裂
                float alpha = 1f - Mathf.SmoothStep(0f, 1f, fade);
                if (alpha <= .01f) return;
                float shrink = 1f - fade * .30f;
                Material fadeMat = BossDeathArt.Transparent(def?.graphicData?.texPath ?? "RimCalamity/SlimeGod/SlimeGodCore");
                if (fadeMat == null) return;
                RetreatProps.SetColor(ShaderPropertyIDs.Color, new Color(1f, 1f, 1f, alpha));
                Graphics.DrawMesh(MeshPool.plane10,
                    Matrix4x4.TRS(center, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(size.x * scale.x * shrink, 1f, size.y * scale.y * shrink)),
                    fadeMat, 0, null, 0, RetreatProps);
                return;
            }
            SlimeGodWarpDrawing.DrawCoreWake(center, size.x * scale.x, angle);
            SlimeDrawing.Draw(center, Graphic.MatSingle, size.x * scale.x, size.y * scale.y, angle);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "aimTarget");
            Scribe_Values.Look(ref initialized, "started");
            Scribe_Values.Look(ref encounterDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
            Scribe_Values.Look(ref difficultyAssigned, "rcBossDifficultyAssigned", false);
            Scribe_Values.Look(ref maximumHealth, "maximumHealth");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && initialized)
                maximumHealth = BossDifficultyRules.ScaleHealth(
                    DefDatabase<ThingDef>.GetNamed("RC_CrimulanPaladin").GetModExtension<SlimeGodBodySettings>().health
                    + DefDatabase<ThingDef>.GetNamed("RC_EbonianPaladin").GetModExtension<SlimeGodBodySettings>().health,
                    EncounterDifficulty);
            ExposeCombo();
            Scribe_Values.Look(ref ground, "ground");
            Scribe_Values.Look(ref nextShot, "nextGlob");
            Scribe_Values.Look(ref noTargetTicks, "noTargetTicks");
            Scribe_Values.Look(ref retreatStarted, "retreatStarted", -1);
        }
    }
}
