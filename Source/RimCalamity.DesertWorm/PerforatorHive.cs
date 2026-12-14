using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class PerforatorHive : EvilBossPawn
    {
        private const int SprayWindup = 69;
        private const int SprayCooldown = 175;
        private const int SprayCount = 10;
        private const float SprayTriggerRange = 13f;
        private const string IchorTexture = "RimCalamity/EvilCaverns/PerforatorIchorGlob";
        private static readonly float[] NormalWormThresholds = { .50f, .25f };
        private static readonly float[] WormThresholds = { .75f, .50f, .25f };
        private static Material guardRingFill, guardRingEdge;

        private List<PerforatorWorm> worms = new();
        private int wormsReleased;
        private int nextWormAt;
        private int nextSprayAt;
        private int sprayAt;
        private float sprayHeading;

        protected override float BaseBossHealth => 650f;
        public override bool ShowBossBar => true;
        private float[] ActiveWormThresholds => EncounterDifficulty == RCBossDifficulty.Normal ? NormalWormThresholds : WormThresholds;

        internal bool HasLivingWorm
        {
            get
            {
                for (int i = 0; i < worms.Count; i++)
                {
                    PerforatorWorm w = worms[i];
                    if (w is { Spawned: true, Dead: false, Destroyed: false } && w.Map == Map && w.CurrentBossHealth > 0f)
                        return true;
                }
                return false;
            }
        }

        private bool GuardShieldActive => EncounterDifficulty != RCBossDifficulty.Normal && HasLivingWorm;
        public override string BattleStatus => GuardShieldActive ? "护卫护佑（减伤90%）" : "";

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad) nextSprayAt = Now + 145;
        }

        public override float ReceiveBossDamage(float amount)
        {
            // 复仇与死亡难度：任意血肉护卫存活时，本体所受伤害减少 90%
            if (GuardShieldActive) amount *= .10f;
            return base.ReceiveBossDamage(amount);
        }

        protected override void TickEncounter()
        {
            Pawn target = Target();
            float[] thresholds = ActiveWormThresholds;
            if (wormsReleased < thresholds.Length && Now >= nextWormAt &&
                CurrentBossHealth <= MaxBossHealth * thresholds[wormsReleased])
            {
                if (TryReleaseWorm()) wormsReleased++;
                nextWormAt = Now + 85;
            }

            if (sprayAt > 0)
            {
                if (Now >= sprayAt) FinishSpray();
                return;
            }
            if (target == null) return;

            Vector3 toTarget = Flat(target.DrawPos) - FlightPosition;
            float distance = toTarget.magnitude;
            if (distance > .1f)
            {
                Vector3 direct = toTarget / distance;
                Vector3 orbit = new Vector3(direct.z, 0f, -direct.x);
                float bias = Mathf.Clamp((distance - 9f) / 6f, -1f, 1f);
                Vector3 direction = distance > 18f ? direct : (orbit + direct * bias).normalized;
                Advance(FlightPosition + direction, .087f);
            }
            if (Now >= nextSprayAt && distance <= SprayTriggerRange &&
                GenSight.LineOfSight(Position, target.Position, Map, true))
            {
                sprayHeading = (distance > .1f ? toTarget : heading).AngleFlat();
                sprayAt = Now + SprayWindup;
            }
        }

        private bool TryReleaseWorm()
        {
            IntVec3 spawn = IntVec3.Invalid;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Position, 6f, false))
            {
                if (cell.DistanceToSquared(Position) < 9 || !Open(cell, Map) || cell.GetFirstPawn(Map) != null) continue;
                spawn = cell;
                break;
            }
            if (!spawn.IsValid) return false;
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_PerforatorWormKind");
            var worm = (PerforatorWorm)PawnGenerator.GeneratePawn(kind, Faction);
            // 普通难度只释放小型护卫；复仇与死亡按 75%/50%/25% 依次释放小/中/大型护卫
            int size = EncounterDifficulty == RCBossDifficulty.Normal ? 0 : Mathf.Clamp(wormsReleased, 0, 2);
            worm.Bind(this, size);
            worm.SetEncounterDifficulty(EncounterDifficulty);
            GenSpawn.Spawn(worm, spawn, Map);
            worms.Add(worm);
            Puff(spawn.ToVector3Shifted(), 1.8f);
            return true;
        }

        private Vector3 SprayDirection(int index)
        {
            return Quaternion.Euler(0f, sprayHeading + index * (360f / SprayCount), 0f) * Vector3.forward;
        }

        private Vector3 BodyDrawPosition => DrawPos + Vector3.forward * (.19f + Mathf.Sin(Now * .09f) * .12f);

        private void FinishSpray()
        {
            sprayAt = 0;
            nextSprayAt = Now + SprayCooldown;
            ThingDef projectile = DefDatabase<ThingDef>.GetNamed("RC_PerforatorIchorGlob");

            Map map = Map;
            Vector3 origin = Flat(BodyDrawPosition);
            if (!Open(origin.ToIntVec3(), map)) origin = FlightPosition;
            IntVec3 originCell = origin.ToIntVec3();
            for (int i = 0; i < SprayCount; i++)
            {
                Vector3 direction = SprayDirection(i);
                float range = i % 2 == 0 ? 11f : 8f;
                IntVec3 end = originCell;
                for (float step = .5f; step <= range; step += .5f)
                {
                    IntVec3 cell = (origin + direction * step).ToIntVec3();
                    if (!Open(cell, map)) break;
                    end = cell;
                }
                if (end == originCell) continue;

                var shot = (PerforatorIchorGlob)GenSpawn.Spawn(projectile, originCell, map);
                shot.LaunchSpray(this, origin, end);
            }
        }

        private void Puff(Vector3 location, float size)
        {
            if (Map?.flecks != null && Find.CurrentMap == Map)
                FleckMaker.ThrowDustPuffThick(location, Map, size, new Color(.81f, .12f, .22f, .92f));
        }

        protected override void SettleDefeatReward(Map map, IntVec3 cell) =>
            map.GetComponent<EvilBossRewards>()?.QueuePerforatorHive(thingIDNumber, cell);

        protected override void CleanupEncounter()
        {
            foreach (PerforatorWorm worm in worms)
                if (worm is { Spawned: true, Destroyed: false }) worm.Destroy();
            worms.Clear();
            sprayAt = 0;
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Vector3 point = BodyDrawPosition;
            if (GuardShieldActive) DrawGuardBarrier(point);
            EvilBossDrawing.Sprite(point, "RimCalamity/EvilWorld/PerforatorHive", 5.4f, 0f);
            if (sprayAt == 0) return;
            float progress = Mathf.Clamp01(1f - (sprayAt - Now) / (float)SprayWindup);
            for (int i = 0; i < SprayCount; i++)
            {
                Vector3 direction = SprayDirection(i);
                Vector3 warning = point + direction * Mathf.Lerp(1.15f, 1.65f, progress);
                IntVec3 cell = warning.ToIntVec3();
                if (!Open(cell, Map) || cell.Fogged(Map)) continue;
                warning.y = AltitudeLayer.MoteOverhead.AltitudeFor();
                EvilBossDrawing.Sprite(warning, IchorTexture, Mathf.Lerp(.30f, .50f, progress), direction.AngleFlat());
            }
        }

        private void DrawGuardBarrier(Vector3 center)
        {
            guardRingFill ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.86f, .18f, .24f, .16f));
            guardRingEdge ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .78f, .26f, .62f));
            float pulse = 2.68f + Mathf.Sin(Now * .10f) * .12f;
            Vector3 ringCenter = new Vector3(center.x, AltitudeLayer.MetaOverlays.AltitudeFor() - .01f, center.z);
            SlimeDrawing.DrawDisc(ringCenter, pulse, guardRingFill);
            ringCenter.y += .004f;
            const int segments = 28;
            float spin = Now * .018f;
            Vector3 prev = Vector3.zero;
            for (int i = 0; i <= segments; i++)
            {
                float a = spin + i * (2f * Mathf.PI / segments);
                Vector3 next = ringCenter + new Vector3(Mathf.Cos(a) * pulse, 0f, Mathf.Sin(a) * pulse);
                if (i > 0) SlimeDrawing.DrawStrip(prev, next, .085f, guardRingEdge);
                prev = next;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref worms, "rcPerforatorWorms", LookMode.Reference);
            Scribe_Values.Look(ref wormsReleased, "rcPerforatorReleased");
            Scribe_Values.Look(ref nextWormAt, "rcPerforatorNextWorm");
            Scribe_Values.Look(ref sprayAt, "rcPerforatorRainAt");
            Scribe_Values.Look(ref nextSprayAt, "rcPerforatorNextRain");
            Scribe_Values.Look(ref sprayHeading, "rcPerforatorSprayHeading");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) worms ??= new();
        }
    }
}
