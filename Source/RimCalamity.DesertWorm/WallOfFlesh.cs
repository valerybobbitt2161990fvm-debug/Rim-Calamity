using System;
using System.Collections.Generic;
using System.Linq;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class WallOfFleshSettings : DefModExtension
    {
        public float health = 1450f, entrySpeed = .18f, hoverSpeed = .055f;
        public float bodyWidth = 9f, bodyHeight = 32f, hoverAmplitude = 9f;
        public float eyeOffset = 10f, eyeSize = 4.8f, mouthSize = 6f;
        public int hoverPeriod = 720, laserCycle = 340, laserWindup = 65, laserLock = 25;
        public int laserBurst = 3, laserBurstSpacing = 14, hungryCount = 6;
        public int abandonTicks = 600;
        public float hungryHealth = 40f, contactDamage = 10f;
        public float laserRange = 58f;
        public int pullScanInterval = 15, pullExtendTicks = 12, pullTravelTicks = 30;
        public float pullBehindMargin = .5f, pullFrontDistance = 14f;
    }

    public sealed partial class WallOfFleshMouth : EvilBossPawn
    {
        private const int LasersPerMegaBeam = 14;
        private const float DeathDetachHealthFraction = .25f;

        private bool begun, settled, cleaning, victory, eyesDetached;
        private int direction = 1, age, idleTicks, hoverClock;
        private int totalLasersFired, nextMegaBeamSlot = 1;
        private float rootX, rootZ, featureZ, approachStart;
        private List<WallOfFleshEye> eyes = new();
        private List<WallOfFleshMinion> minions = new();
        private Dictionary<int, int> contactHits = new();
        private Mesh bodyMesh, jawMesh;
        public WallOfFleshSettings Settings => def.GetModExtension<WallOfFleshSettings>();
        protected override float BaseBossHealth => Settings.health;
        public override bool ShowBossBar => true;
        public int Direction => direction;
        public bool Settled => settled;
        public int Age => age;
        public bool EyesDetached => eyesDetached;
        public Vector3 Root => new(rootX, AltitudeLayer.Pawn.AltitudeFor(), rootZ);
        public Vector3 FeatureRoot => new(rootX, AltitudeLayer.Pawn.AltitudeFor(), featureZ);
        public float BodySpan => Map == null ? Settings.bodyHeight : Map.Size.z;

        public override string BattleStatus
        {
            get
            {
                if (eyesDetached) return "双眼脱体（眼部减伤50%）";
                if (eyes.Any(e => e is { Spawned: true, Dead: false, MegaFiring: true })) return "深红巨束";
                if (eyes.Any(e => e is { Spawned: true, Dead: false, MegaWindup: true })) return "巨束蓄力";
                return (settled ? "RC_Wof_Hover" : "RC_Wof_Entry").Translate();
            }
        }

        public override string GetInspectString() => "RC_Wof_Health".Translate(CurrentBossHealth.ToString("F0"), MaxBossHealth.ToString("F0")) + "\n" + BattleStatus;

        public static bool IsActiveOn(Map map) =>
            map != null && map.mapPawns.AllPawnsSpawned.Any(p => p is WallOfFleshMouth { Dead: false });

        public static WallOfFleshMouth TrySummon(Map map, bool fromLeft)
        {
            if (map == null || IsActiveOn(map)) return null;
            var boss = (WallOfFleshMouth)PawnGenerator.GeneratePawn(DefDatabase<PawnKindDef>.GetNamed("RC_WallOfFleshKind"), Faction.OfInsects);
            boss.direction = fromLeft ? 1 : -1;
            boss.rootX = boss.approachStart = fromLeft ? 7f : map.Size.x - 7f;
            boss.rootZ = boss.featureZ = map.Size.z / 2f;
            boss.begun = true;
            try
            {
                GenSpawn.Spawn(boss, new IntVec3((int)boss.rootX, 0, (int)boss.rootZ), map);
                UnderworldPopulation.ClearHostilesForWallOfFlesh(map);
                boss.PositionMouth();
                boss.EnsureEyes();
                for (int i = 0; i < boss.Settings.hungryCount; i++) boss.SpawnHungry(i);
                Messages.Message("RC_Wof_Arrival".Translate(), boss, MessageTypeDefOf.ThreatBig);
                return boss;
            }
            catch { if (boss.Spawned) boss.Destroy(); throw; }
        }

        internal Vector3 PartPosition(int slot)
        {
            float z = slot * Settings.eyeOffset + Mathf.Sin((age + slot * 61) * .022f) * .5f;
            return FeatureRoot.Yto0() + new Vector3(direction * 2.7f, 0f, z);
        }

        private void PositionMouth() => MoveTo(FeatureRoot.Yto0() + new Vector3(direction * 3f, 0f, 0f));

        private void EnsureEyes()
        {
            eyes.RemoveAll(e => e == null || e.Destroyed || !e.Spawned);
            foreach (int slot in new[] { -1, 1 })
                if (!eyes.Any(e => e.Slot == slot))
                {
                    var eye = (WallOfFleshEye)PawnGenerator.GeneratePawn(DefDatabase<PawnKindDef>.GetNamed("RC_WallOfFleshEyeKind"), Faction);
                    eye.Bind(this, slot);
                    eye.SetEncounterDifficulty(EncounterDifficulty);
                    eyes.Add(eye);
                    GenSpawn.Spawn(eye, PartPosition(slot).ToIntVec3(), Map);
                }
        }

        internal WallOfFleshMinion SpawnHungry(int slot)
        {
            var p = (WallOfFleshMinion)PawnGenerator.GeneratePawn(DefDatabase<PawnKindDef>.GetNamed("RC_WofHungryKind"), Faction);
            Vector3 position = FeatureRoot.Yto0() + new Vector3(direction * 6f, 0f, (slot - (Settings.hungryCount - 1) * .5f) * 4.7f);
            position = ClampPosition(position);
            p.Bind(this, slot);
            p.SetEncounterDifficulty(EncounterDifficulty);
            minions.Add(p);
            GenSpawn.Spawn(p, position.ToIntVec3(), Map);
            return p;
        }

        internal Vector3 ClampPosition(Vector3 point)
        {
            point.x = Mathf.Clamp(point.x, 1.5f, Map.Size.x - 1.5f);
            point.z = Mathf.Clamp(point.z, 1.5f, Map.Size.z - 1.5f);
            return point.Yto0();
        }

        internal Pawn PickTarget(Vector3 position, bool frontOnly, int variant = 0)
        {
            // A handful of combatants, sampled only when starting a new attack.
            // 脱体追击（frontOnly=false）覆盖全图，避免大地图上超出100格导致眼球停滞
            var candidates = Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => !p.Dead && !p.Downed && this.HostileTo(p) &&
                (!frontOnly || (p.DrawPos.x - rootX) * direction > 3f) &&
                (!frontOnly || (p.DrawPos.Yto0() - position.Yto0()).sqrMagnitude < 10000f))
                .OrderBy(p => (p.DrawPos - position).sqrMagnitude).Take(4).ToList();
            if (candidates.Count == 0 && !frontOnly)
            {
                Pawn fallback = Target(float.MaxValue);
                if (fallback != null) return fallback;
            }
            return candidates.Count == 0 ? null : candidates[Math.Abs(variant) % candidates.Count];
        }

        // 复仇与死亡（脱体前）：双眼累计发射 14 次激光后，轮替由一只眼睛释放贯穿全图的大型激光
        internal void NotifyLaserFired()
        {
            if (EncounterDifficulty == RCBossDifficulty.Normal || eyesDetached) return;
            totalLasersFired++;
            if (totalLasersFired < LasersPerMegaBeam) return;
            if (eyes.Any(e => e is { Spawned: true, Dead: false, HasActiveMegaBeam: true })) return;

            WallOfFleshEye chosen = eyes.FirstOrDefault(e => e is { Spawned: true, Dead: false } && e.Slot == nextMegaBeamSlot)
                ?? eyes.FirstOrDefault(e => e is { Spawned: true, Dead: false });
            if (chosen == null) return;
            totalLasersFired = 0;
            nextMegaBeamSlot = -chosen.Slot;
            chosen.BeginMegaBeam();
        }

        private void TriggerEyesDetach()
        {
            eyesDetached = true;
            foreach (WallOfFleshEye eye in eyes)
            {
                if (eye is not { Spawned: true, Dead: false }) continue;
                eye.EnterDetachedMode();
                if (Map?.flecks != null && Find.CurrentMap == Map)
                    FleckMaker.ThrowDustPuffThick(eye.FlightPosition, Map, 2.2f, new Color(.84f, .10f, .22f, .92f));
            }
            Messages.Message("血肉之墙的双眼挣脱墙体而出！游离眼部获得 50% 减伤，攻击嘴部可造成全额伤害", this, MessageTypeDefOf.ThreatBig);
        }

        protected override void TickEncounter()
        {
            if (!begun) { Destroy(); return; }
            age++;
            if (age % 30 == 1)
            {
                minions.RemoveAll(p => p == null || p.Destroyed || p.Dead || !p.Spawned);
                EnsureEyes();
            }
            bool combatants = Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Any(p => !p.Dead && !p.Downed);
            idleTicks = combatants ? 0 : idleTicks + 1;
            if (idleTicks >= Settings.abandonTicks) { Destroy(); return; }

            // 死亡难度：血量降至 25% 时，双眼脱离本体自由索敌射击并停止释放大激光
            if (EncounterDifficulty == RCBossDifficulty.Death && !eyesDetached &&
                CurrentBossHealth <= MaxBossHealth * DeathDetachHealthFraction && CurrentBossHealth > 0f)
                TriggerEyesDetach();

            float center = Map.Size.x / 2f;
            if (!settled)
            {
                float distance = Mathf.Abs(rootX - center);
                float speed = Settings.entrySpeed * Mathf.Lerp(.22f, 1f, Mathf.Clamp01(distance / 24f));
                rootX = Mathf.MoveTowards(rootX, center, speed);
                if (Mathf.Abs(rootX - center) < .001f) { settled = true; rootX = center; }
            }
            else
            {
                // Never resume horizontal travel, including at low health or after save/load.
                rootX = center;
            }
            rootZ = Map.Size.z * .5f;
            if (settled)
            {
                bool megaActive = !eyesDetached && eyes.Any(e => e is { Spawned: true, Dead: false, HasActiveMegaBeam: true });
                bool charging = !eyesDetached && eyes.Any(e => e.Charging);
                if (!charging && !megaActive) hoverClock++;
                float period = Settings.hoverPeriod * Mathf.Lerp(.72f, 1f, CurrentBossHealth / MaxBossHealth);
                float limit = Mathf.Max(0f, Map.Size.z * .5f - Settings.eyeOffset - 3f);
                float amplitude = Mathf.Min(Settings.hoverAmplitude, limit);
                float targetZ = rootZ + Mathf.Sin(hoverClock * Mathf.PI * 2f / period) * amplitude;
                // 巨束蓄力与持续期间锁住墙体纵移，保证预警带与全图光束位置完全一致
                if (!megaActive)
                    featureZ = Mathf.MoveTowards(featureZ, targetZ, Settings.hoverSpeed * (charging ? .22f : 1f));
            }
            else featureZ = rootZ;
            PositionMouth();
            TickTongues();
            if (age % 6 == 0) ContactWall();
        }

        private void ContactWall()
        {
            foreach (Pawn p in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToArray())
            {
                if (p.Dead || p.Downed || Mathf.Abs(p.DrawPos.x - rootX) > Settings.bodyWidth * .31f ||
                    Mathf.Abs(p.DrawPos.z - rootZ) > BodySpan * .5f ||
                    contactHits.TryGetValue(p.thingIDNumber, out int next) && age < next) continue;
                contactHits[p.thingIDNumber] = age + 100;
                p.TakeDamage(new DamageInfo(DamageDefOf.Blunt, Settings.contactDamage, 0f, -1f, this));
            }
        }

        protected override void SettleDefeatReward(Map map, IntVec3 cell)
        {
            if (victory) return;
            victory = true;
            WallOfFleshDeath.Begin(this);
            JungleProgression.NotifyWallOfFleshDefeated();
            Messages.Message("RC_Wof_Victory".Translate(), new TargetInfo(cell, map), MessageTypeDefOf.PositiveEvent);
            WallOfFleshLetters.Queue(map, cell);
            JungleProgression.TryAwardWallTales(map, thingIDNumber, cell);
            DefDatabase<BossRewardTableDef>.GetNamed("RC_Reward_WallOfFleshEquipment").TryAward(map, thingIDNumber, cell);
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        { if (!Destroyed && !Dead) base.Kill(dinfo, exactCulprit); }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        { if (!Destroyed) base.Destroy(mode); }

        protected override void CleanupEncounter()
        {
            if (cleaning) return;
            cleaning = true;
            ReleaseTongues();
            foreach (var p in eyes.ToArray()) if (p is { Spawned: true, Destroyed: false }) p.Destroy();
            foreach (var p in minions.ToArray()) if (p is { Spawned: true, Destroyed: false }) p.Destroy();
            if (Map != null)
            {
                CleanupLaserDef(DefDatabase<ThingDef>.GetNamed("RC_WofLaser"));
                ThingDef deathLaser = DefDatabase<ThingDef>.GetNamedSilentFail("RC_WofLaser_Death");
                if (deathLaser != null) CleanupLaserDef(deathLaser);
            }
            eyes.Clear(); minions.Clear();
            if (bodyMesh != null) UnityEngine.Object.Destroy(bodyMesh);
            if (jawMesh != null) UnityEngine.Object.Destroy(jawMesh);
        }

        private void CleanupLaserDef(ThingDef def)
        {
            foreach (var bolt in Map.listerThings.ThingsOfDef(def).OfType<WallOfFleshLaser>().ToArray())
                if (bolt.Owner == this && !bolt.Destroyed) bolt.Destroy();
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead || phase != DrawPhase.Draw) return;
            WallOfFleshDrawing.DrawBody(this, ref bodyMesh);
            DrawTongues();
            if (!Position.Fogged(Map))
            {
                float opening = .2f + .14f * Mathf.Sin(age * .035f);
                WallOfFleshDrawing.DrawJaw(DrawPos + Vector3.up * .08f, direction, Settings.mouthSize, opening, ref jawMesh);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            ExposeTongues();
            Scribe_Values.Look(ref begun, "wofBegun"); Scribe_Values.Look(ref settled, "wofSettled");
            Scribe_Values.Look(ref direction, "wofDirection", 1); Scribe_Values.Look(ref age, "wofAge");
            Scribe_Values.Look(ref rootX, "wofRootX"); Scribe_Values.Look(ref rootZ, "wofRootZ");
            Scribe_Values.Look(ref featureZ, "wofFeatureZ", rootZ);
            Scribe_Values.Look(ref approachStart, "wofApproachStart"); Scribe_Values.Look(ref idleTicks, "wofIdleTicks");
            Scribe_Values.Look(ref hoverClock, "wofHoverClock");
            Scribe_Values.Look(ref victory, "wofVictory");
            Scribe_Values.Look(ref eyesDetached, "wofEyesDetached");
            Scribe_Values.Look(ref totalLasersFired, "wofTotalLasersFired");
            Scribe_Values.Look(ref nextMegaBeamSlot, "wofNextMegaBeamSlot", 1);
            Scribe_Collections.Look(ref eyes, "wofEyes", LookMode.Reference);
            Scribe_Collections.Look(ref minions, "wofMinions", LookMode.Reference);
            Scribe_Collections.Look(ref contactHits, "wofContacts", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { eyes ??= new(); minions ??= new(); contactHits ??= new(); }
        }
    }

    public sealed class WallOfFleshEye : EvilBossPawn
    {
        private enum MegaPhase { None, Windup, Firing }

        private const int MegaWindupTicks = 130;
        private const int MegaLockTicks = 65;
        private const int MegaFireTicks = 300;
        private const int MegaDamageInterval = 15;
        private const float MegaHalfWidth = 1.50f;
        private const float MegaTickDamage = 7f;
        private const float DetachedSpeed = .185f;
        private const int DetachedWindupTicks = 50;
        private const int DetachedLockTicks = 20;

        private WallOfFleshMouth owner;
        private Pawn target;
        private int slot, cycle, burst, burstTimer;
        private Vector3 aim;
        private MegaPhase megaPhase;
        private int megaTicks, megaNextHitAt;
        private Vector3 megaDirection = Vector3.right;
        private Vector3 detachedAimDir = Vector3.right;
        private int detachedNextShotAt;

        public int Slot => slot;
        public WallOfFleshMouth Owner => owner;
        public bool Detached => owner != null && owner.EyesDetached;
        internal bool MegaWindup => megaPhase == MegaPhase.Windup;
        internal bool MegaFiring => megaPhase == MegaPhase.Firing;
        internal bool HasActiveMegaBeam => megaPhase != MegaPhase.None;

        public bool Charging => owner != null && (Detached
            ? (cycle > 0 && cycle <= DetachedWindupTicks)
            : (megaPhase == MegaPhase.Windup || (megaPhase == MegaPhase.None && cycle > 0 && cycle <= owner.Settings.laserWindup)));

        internal float VisualCharge
        {
            get
            {
                if (owner == null) return 0f;
                if (megaPhase == MegaPhase.Windup) return Mathf.Clamp01(megaTicks / (float)MegaWindupTicks);
                if (megaPhase == MegaPhase.Firing) return 1f;
                if (Detached) return cycle > 0 && cycle <= DetachedWindupTicks ? cycle / (float)DetachedWindupTicks : 0f;
                return cycle > 0 && cycle <= owner.Settings.laserWindup ? cycle / (float)owner.Settings.laserWindup : 0f;
            }
        }

        public override RCBossDifficulty EncounterDifficulty => owner?.EncounterDifficulty ?? base.EncounterDifficulty;
        public override float MaxBossHealth => owner?.MaxBossHealth ?? 1f;
        public override float CurrentBossHealth => owner?.CurrentBossHealth ?? 0f;

        public override float ReceiveBossDamage(float amount)
        {
            if (owner == null) return 0f;
            // 死亡难度 25% 血脱体后，两只眼睛享有 50% 减伤，仅嘴部承受全额伤害
            if (Detached) amount *= .50f;
            return owner.ReceiveBossDamage(amount);
        }

        internal void Bind(WallOfFleshMouth wall, int offset)
        {
            owner = wall;
            slot = offset;
            cycle = offset < 0 ? -70 : -210;
            detachedAimDir = new Vector3(wall.Direction, 0f, 0f);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (HasActiveMegaBeam) map.GetComponent<WallOfFleshMegaBeamRenderer>()?.Track(this);
        }

        internal void BeginMegaBeam()
        {
            if (Detached || owner == null || Map == null) return;
            burst = 0;
            burstTimer = 0;
            cycle = -40;
            megaPhase = MegaPhase.Windup;
            megaTicks = 0;
            target = owner.PickTarget(FlightPosition, true, slot < 0 ? 0 : 1) ?? owner.PickTarget(FlightPosition, false, slot < 0 ? 0 : 1);
            Vector3 initial = target != null ? (target.DrawPos.Yto0() - Muzzle).Yto0() : new Vector3(owner.Direction, 0f, 0f);
            megaDirection = initial.sqrMagnitude > .01f ? initial.normalized : new Vector3(owner.Direction, 0f, 0f);
            Map.GetComponent<WallOfFleshMegaBeamRenderer>()?.Track(this);
        }

        internal void EnterDetachedMode()
        {
            CancelMegaBeam();
            burst = 0;
            burstTimer = 0;
            cycle = 0;
            detachedNextShotAt = Now + (slot < 0 ? 55 : 105);
            detachedAimDir = new Vector3(owner != null ? owner.Direction : 1f, 0f, 0f);
            target = null;
        }

        private void CancelMegaBeam()
        {
            if (megaPhase == MegaPhase.None) return;
            megaPhase = MegaPhase.None;
            megaTicks = 0;
            Map?.GetComponent<WallOfFleshMegaBeamRenderer>()?.Untrack(this);
        }

        public override string GetInspectString() => owner?.GetInspectString() ?? "";

        protected override void TickEncounter()
        {
            if (owner is not { Spawned: true, Dead: false } || owner.Map != Map) { Destroy(); return; }
            if (Detached)
            {
                TickDetached();
                return;
            }

            MoveTo(owner.PartPosition(slot));
            if (megaPhase != MegaPhase.None)
            {
                TickMegaBeam();
                return;
            }

            var cfg = owner.Settings;
            cycle++;
            if (cycle == 1)
            {
                target = owner.PickTarget(FlightPosition, true, slot < 0 ? 0 : 1);
                if (target == null) { cycle = -45; return; }
                aim = target.DrawPos.Yto0();
            }
            if (cycle > 0 && cycle < cfg.laserWindup - cfg.laserLock && target is { Spawned: true, Dead: false } && target.Map == Map)
                aim = target.DrawPos.Yto0();
            if (cycle == cfg.laserWindup) { burst = cfg.laserBurst; burstTimer = 0; }
            if (burst > 0 && --burstTimer <= 0)
            {
                // Aim was frozen before the burst; do not rotate the whole volley after the warning.
                WallOfFleshLaser.Fire(this, owner, Muzzle, aim, cfg.laserRange);
                burst--;
                burstTimer = cfg.laserBurstSpacing;
                owner.NotifyLaserFired();
                if (megaPhase != MegaPhase.None) return;
            }
            if (cycle >= cfg.laserCycle * Mathf.Lerp(.72f, 1f, CurrentBossHealth / MaxBossHealth)) cycle = 0;
        }

        private void TickMegaBeam()
        {
            megaTicks++;
            if (megaPhase == MegaPhase.Windup)
            {
                // 前半段追踪目标方向，后半段彻底锁定方向方便玩家躲避
                if (megaTicks <= MegaWindupTicks - MegaLockTicks)
                {
                    if (target is not { Spawned: true, Dead: false, Downed: false } || target.Map != Map)
                        target = owner.PickTarget(FlightPosition, true, slot < 0 ? 0 : 1) ?? owner.PickTarget(FlightPosition, false, slot < 0 ? 0 : 1);
                    if (target != null)
                    {
                        Vector3 desired = (target.DrawPos.Yto0() - Muzzle).Yto0();
                        if (desired.sqrMagnitude > .01f)
                            megaDirection = Vector3.RotateTowards(megaDirection, desired.normalized, .04f, 0f).normalized;
                    }
                }
                if (megaTicks >= MegaWindupTicks)
                {
                    megaPhase = MegaPhase.Firing;
                    megaTicks = 0;
                    megaNextHitAt = 0;
                    if (Map?.flecks != null && Find.CurrentMap == Map)
                        FleckMaker.ThrowDustPuffThick(Muzzle, Map, 2.4f, new Color(1f, .24f, .28f, .92f));
                }
                return;
            }

            if (megaTicks >= megaNextHitAt)
            {
                megaNextHitAt = megaTicks + MegaDamageInterval;
                ApplyMegaBeamDamage();
            }
            if (megaTicks >= MegaFireTicks)
            {
                CancelMegaBeam();
                cycle = -65;
            }
        }

        private void ApplyMegaBeamDamage()
        {
            Vector3 start = Muzzle;
            Vector3 end = MegaBeamEnd(start, megaDirection);
            Vector3 seg = (end - start).Yto0();
            float lenSq = seg.sqrMagnitude;
            if (lenSq < .01f) return;
            float r2 = MegaHalfWidth * MegaHalfWidth;

            foreach (Pawn pawn in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToArray())
            {
                if (pawn.Dead || pawn.Downed || !this.HostileTo(pawn)) continue;
                Vector3 rel = Flat(pawn.DrawPos) - start.Yto0();
                float proj = Vector3.Dot(rel, seg) / lenSq;
                if (proj < 0f || proj > 1f) continue;
                Vector3 closest = start.Yto0() + seg * proj;
                if ((Flat(pawn.DrawPos) - closest).sqrMagnitude > r2) continue;
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Burn, MegaTickDamage, 0f, megaDirection.AngleFlat(), this));
                if (Map?.flecks != null && Find.CurrentMap == Map && !pawn.Position.Fogged(Map))
                    FleckMaker.ThrowMicroSparks(pawn.DrawPos, Map);
            }
        }

        private Vector3 MegaBeamEnd(Vector3 start, Vector3 dir)
        {
            dir = dir.Yto0();
            if (dir.sqrMagnitude < .0001f) dir = new Vector3(owner?.Direction ?? 1f, 0f, 0f);
            else dir.Normalize();
            float limit = 400f;
            if (Mathf.Abs(dir.x) > .0001f)
                limit = Mathf.Min(limit, ((dir.x > 0f ? Map.Size.x - .4f : .4f) - start.x) / dir.x);
            if (Mathf.Abs(dir.z) > .0001f)
                limit = Mathf.Min(limit, ((dir.z > 0f ? Map.Size.z - .4f : .4f) - start.z) / dir.z);
            return start + dir * Mathf.Max(.5f, limit);
        }

        // 死亡难度 25% 血后：两只眼睛脱离墙体，各自独立索敌并游走间歇性射击（不放全图大激光）
        private void TickDetached()
        {
            if (megaPhase != MegaPhase.None) CancelMegaBeam();
            if (target is not { Spawned: true, Dead: false, Downed: false } || target.Map != Map || this.IsHashIntervalTick(30))
                target = owner.PickTarget(FlightPosition, false, slot < 0 ? 0 : 1);

            if (target != null)
            {
                Vector3 toTarget = Flat(target.DrawPos) - FlightPosition;
                float distance = toTarget.magnitude;
                if (distance > .05f)
                {
                    Vector3 direct = toTarget / distance;
                    detachedAimDir = Vector3.RotateTowards(detachedAimDir, direct, .14f, 0f).normalized;
                    bool hasLos = distance <= 38f && GenSight.LineOfSight(Position, target.Position, Map, true);
                    float orbitSign = slot < 0 ? -1f : 1f;
                    Vector3 tangent = new Vector3(direct.z, 0f, -direct.x) * orbitSign;
                    float radialBias = Mathf.Clamp((distance - 10.5f) / 4.5f, -1f, 1f);
                    Vector3 steer = (!hasLos || distance > 16f) ? direct : (tangent * .88f + direct * radialBias).normalized;
                    float moveSpeed = DetachedSpeed * (cycle > 0 ? .30f : 1f);
                    Vector3 next = owner.ClampPosition(FlightPosition + steer * moveSpeed);
                    MoveTo(next);
                }
            }
            else
            {
                // 场上暂时无可攻击目标时，在墙体前方巡航盘旋，绝不原地僵直
                float patrolAngle = Now * .032f + (slot < 0 ? 0f : Mathf.PI);
                Vector3 patrolGoal = owner.ClampPosition(owner.FeatureRoot.Yto0() +
                    new Vector3(owner.Direction * 11f + Mathf.Cos(patrolAngle) * 3.5f, 0f, slot * 7f + Mathf.Sin(patrolAngle) * 3.5f));
                Vector3 toGoal = patrolGoal - FlightPosition;
                if (toGoal.sqrMagnitude > .05f)
                {
                    Vector3 dir = toGoal.normalized;
                    detachedAimDir = Vector3.RotateTowards(detachedAimDir, dir, .10f, 0f).normalized;
                    MoveTo(owner.ClampPosition(FlightPosition + dir * Mathf.Min(DetachedSpeed * .85f, toGoal.magnitude)));
                }
            }

            if (burst > 0)
            {
                if (--burstTimer <= 0)
                {
                    WallOfFleshLaser.Fire(this, owner, Muzzle, aim, owner.Settings.laserRange);
                    burst--;
                    burstTimer = 12;
                }
                return;
            }

            if (cycle > 0)
            {
                cycle++;
                if (cycle < DetachedWindupTicks - DetachedLockTicks && target is { Spawned: true, Dead: false } && target.Map == Map)
                    aim = target.DrawPos.Yto0();
                if (cycle >= DetachedWindupTicks)
                {
                    burst = 3;
                    burstTimer = 0;
                    cycle = 0;
                    detachedNextShotAt = Now + Rand.RangeInclusive(120, 155);
                }
                return;
            }

            if (target != null && Now >= detachedNextShotAt &&
                (Flat(target.DrawPos) - FlightPosition).sqrMagnitude <= 42f * 42f &&
                GenSight.LineOfSight(Position, target.Position, Map, true))
            {
                aim = target.DrawPos.Yto0();
                cycle = 1;
            }
        }

        internal Vector3 Muzzle
        {
            get
            {
                if (Detached)
                {
                    Vector3 dir = detachedAimDir.sqrMagnitude > .001f ? detachedAimDir.normalized : Vector3.right * owner.Direction;
                    return owner.ClampPosition(FlightPosition + dir * (owner.Settings.eyeSize * .40f));
                }
                return FlightPosition + Vector3.right * (owner.Direction * owner.Settings.eyeSize * .43f);
            }
        }

        internal void DrawMegaBeamOverlay()
        {
            if (owner == null || Map == null || megaPhase == MegaPhase.None) return;
            Vector3 start = Muzzle;
            Vector3 end = MegaBeamEnd(start, megaDirection);
            if (megaPhase == MegaPhase.Windup)
            {
                float progress = Mathf.Clamp01(megaTicks / (float)MegaWindupTicks);
                bool locked = megaTicks > MegaWindupTicks - MegaLockTicks;
                WallOfFleshDrawing.DrawMegaWarning(start, end, MegaHalfWidth, progress, locked, Now);
            }
            else if (megaPhase == MegaPhase.Firing)
            {
                WallOfFleshDrawing.DrawMegaBeam(start, end, MegaHalfWidth, megaTicks, MegaFireTicks);
            }
        }

        protected override void SettleDefeatReward(Map map, IntVec3 cell) { }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            // An eye is an aimable part of the shared pool, never a separate victory.
            if (owner is { Spawned: true, Dead: false } && owner.CurrentBossHealth > 0f) owner.ReceiveBossDamage(owner.CurrentBossHealth);
            CancelMegaBeam();
            if (!Destroyed) Destroy();
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            CancelMegaBeam();
            if (!Destroyed) base.Destroy(mode);
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead || owner == null || phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            float charge = VisualCharge;
            if (Detached)
            {
                WallOfFleshDrawing.DrawDetachedEye(DrawPos + Vector3.up * .1f, detachedAimDir, owner.Settings.eyeSize * .88f, charge, owner.Age + slot * 37);
                if (charge > 0f) WallOfFleshDrawing.DrawCharge(Muzzle, aim, charge);
                return;
            }
            WallOfFleshDrawing.DrawEye(DrawPos + Vector3.up * .1f, owner.Direction, owner.Settings.eyeSize, charge, owner.Age + slot * 37);
            if (megaPhase == MegaPhase.None && charge > 0f) WallOfFleshDrawing.DrawCharge(Muzzle, aim, charge);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "wofEyeOwner");
            Scribe_References.Look(ref target, "wofEyeTarget");
            Scribe_Values.Look(ref slot, "wofEyeSlot");
            Scribe_Values.Look(ref cycle, "wofEyeCycle");
            Scribe_Values.Look(ref burst, "wofEyeBurst");
            Scribe_Values.Look(ref burstTimer, "wofEyeBurstTimer");
            Scribe_Values.Look(ref aim, "wofEyeAim");
            Scribe_Values.Look(ref megaPhase, "wofEyeMegaPhase", MegaPhase.None);
            Scribe_Values.Look(ref megaTicks, "wofEyeMegaTicks");
            Scribe_Values.Look(ref megaNextHitAt, "wofEyeMegaNextHitAt");
            Scribe_Values.Look(ref megaDirection, "wofEyeMegaDir", Vector3.right);
            Scribe_Values.Look(ref detachedAimDir, "wofEyeDetachedAimDir", Vector3.right);
            Scribe_Values.Look(ref detachedNextShotAt, "wofEyeDetachedNextShotAt");
        }
    }

    public static class WallOfFleshDebug
    {
        [DebugAction("Rim Calamity", "Wall of Flesh: enter from LEFT", actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void FromLeft() => WallOfFleshMouth.TrySummon(Find.CurrentMap, true);
        [DebugAction("Rim Calamity", "Wall of Flesh: enter from RIGHT", actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void FromRight() => WallOfFleshMouth.TrySummon(Find.CurrentMap, false);
        [DebugAction("Rim Calamity", "Wall of Flesh: remove encounter (no victory)", actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void Clear()
        { foreach (var boss in Find.CurrentMap.mapPawns.AllPawnsSpawned.OfType<WallOfFleshMouth>().ToArray()) boss.Destroy(); }
    }
}
