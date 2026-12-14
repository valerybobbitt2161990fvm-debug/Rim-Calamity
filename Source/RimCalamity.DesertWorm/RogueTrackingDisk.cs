using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    // P-LSR：空域侦击器 发射壳弹幕 —— 首帧读取 RC 盗贼框架的潜伏标记后生成悬空激光侦击器
    public sealed class TrackingDiskProjectile : Projectile, IRogueStealthProjectile
    {
        private bool stealthStrike;
        private bool deployed;
        public bool StealthStrike { get => stealthStrike; set => stealthStrike = value; }

        public override int UpdateRateTicks => 1;

        protected override void TickInterval(int delta)
        {
            if (Spawned && !deployed)
            {
                DeployDrones();
                return;
            }
            base.TickInterval(delta);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false) { }

        private void DeployDrones()
        {
            deployed = true;
            Map map = Map;
            if (map == null) { Destroy(DestroyMode.Vanish); return; }
            ThingDef droneDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_TrackingDiskDrone");
            if (droneDef == null) { Destroy(DestroyMode.Vanish); return; }

            Vector3 start = origin.Yto0();
            Vector3 aim = (intendedTarget.HasThing ? intendedTarget.Thing.DrawPos : destination).Yto0();
            Pawn primaryTarget = intendedTarget.Thing as Pawn;
            float dmg = DamageAmount;
            float ap = ArmorPenetration;
            IntVec3 spawnCell = start.ToIntVec3().InBounds(map) ? start.ToIntVec3() : Position;

            if (stealthStrike)
            {
                // 潜伏攻击：交替抛出两枚空域侦击器（左右反相弧线，间隔 12 tick 错峰发射，各自最多锁定 5 名敌人）
                SpawnDrone(droneDef, map, spawnCell, start, aim, primaryTarget, dmg, ap, true, 0, 1f);
                SpawnDrone(droneDef, map, spawnCell, start, aim, primaryTarget, dmg, ap, true, 12, -1f);
            }
            else
            {
                // 常态投掷：抛出 1 枚空域侦击器，红光激光持续锁定 1 名敌人
                SpawnDrone(droneDef, map, spawnCell, start, aim, primaryTarget, dmg, ap, false, 0, 0f);
            }

            Destroy(DestroyMode.Vanish);
        }

        private void SpawnDrone(ThingDef droneDef, Map map, IntVec3 cell, Vector3 start, Vector3 aim,
            Pawn primaryTarget, float dmg, float ap, bool isStealth, int delayTicks, float weaveSign)
        {
            var drone = (TrackingDiskDrone)ThingMaker.MakeThing(droneDef);
            GenSpawn.Spawn(drone, cell, map);
            drone.Initialize(launcher as Pawn, equipmentDef, equipmentQuality, start, aim, primaryTarget,
                dmg, ap, isStealth, delayTicks, weaveSign);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stealthStrike, "rcTrackDiskStealth");
            Scribe_Values.Look(ref deployed, "rcTrackDiskDeployed");
        }
    }

    // 悬空旋转侦击器：抛射减速悬停，持续发射红色激光锁定敌人，每约 1 秒（60 tick）结算一次激光伤害
    public sealed class TrackingDiskDrone : Thing
    {
        private const int LockDurationTicks = 42;
        private const int MaxStrikes = 2;
        private const int MaxActiveTicks = 115;
        private const float NormalLockRange = 11.5f;
        private const float StealthLockRange = 13.0f;

        private Pawn owner;
        private ThingDef weaponDef;
        private QualityCategory quality = QualityCategory.Normal;
        private bool stealthStrike;
        private float baseDamage = 11f;
        private float armorPen = .16f;

        private Vector3 exactPos;
        private Vector3 targetPos;
        private Vector3 flightDir = Vector3.forward;
        private float cruiseDistance = 10f;
        private int delayTicks;
        private int age;
        private float weaveSign;
        private float spinAngle;

        private int lockTicks;
        private int strikesDone;
        private int flashTicks;
        private List<Pawn> lockedTargets = new();
        private List<Vector3> flashPoints = new();

        public override Vector3 DrawPos => new Vector3(exactPos.x, AltitudeLayer.Projectile.AltitudeFor(), exactPos.z);

        public void Initialize(Pawn caster, ThingDef weapon, QualityCategory weaponQuality, Vector3 start, Vector3 aim,
            Pawn preferred, float dmg, float ap, bool isStealth, int launchDelay, float weave)
        {
            owner = caster;
            weaponDef = weapon;
            quality = weaponQuality;
            stealthStrike = isStealth;
            baseDamage = dmg;
            armorPen = ap;
            delayTicks = Math.Max(0, launchDelay);
            weaveSign = weave;
            exactPos = start.Yto0();

            Vector3 delta = (aim - start).Yto0();
            float dist = delta.magnitude;
            flightDir = dist > .05f ? delta / dist : Vector3.forward;
            // 侦击器飞向目标前方略偏近处悬停（若目标很近则停在 3.5~6 格处，最远不超过 17 格）
            cruiseDistance = Mathf.Clamp(dist * .78f, 3.2f, 17f);
            targetPos = ClampInMap(start.Yto0() + flightDir * cruiseDistance);

            if (preferred != null && ValidTarget(preferred))
                lockedTargets.Add(preferred);
        }

        private int MaxTargets => stealthStrike ? 5 : 1;
        private float LockRange => stealthStrike ? StealthLockRange : NormalLockRange;

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;

            if (delayTicks > 0)
            {
                delayTicks--;
                // 延迟发射的第二枚交替侦击器贴随投掷者位置起飞
                if (owner != null && owner.Spawned && !owner.Dead && owner.Map == Map)
                {
                    exactPos = owner.DrawPos.Yto0();
                    IntVec3 c = exactPos.ToIntVec3();
                    if (c.InBounds(Map)) Position = c;
                }
                return;
            }

            age++;
            spinAngle = (spinAngle + (stealthStrike ? 20f : 16f)) % 360f;
            if (flashTicks > 0) flashTicks--;

            UpdateMotion();
            UpdateLocks();

            if (lockedTargets.Count > 0)
            {
                lockTicks++;
                if (lockTicks >= LockDurationTicks)
                {
                    FireLaserStrike();
                    lockTicks = 0;
                    strikesDone++;
                }
            }
            else if (lockTicks > 0)
            {
                lockTicks = Math.Max(0, lockTicks - 2);
            }

            if (strikesDone >= MaxStrikes && flashTicks <= 0 || age >= MaxActiveTicks)
            {
                if (!Position.Fogged(Map))
                    FleckMaker.ThrowMicroSparks(DrawPos, Map);
                Destroy(DestroyMode.Vanish);
            }
        }

        private void UpdateMotion()
        {
            // 前 24 tick 快速抛出并平滑减速，之后在悬停点小幅盘旋；潜伏双盘呈左右反相交替弧线
            Vector3 desired = targetPos;
            Vector3 right = new Vector3(-flightDir.z, 0f, flightDir.x);
            if (weaveSign != 0f)
            {
                float arc = Mathf.Sin(Mathf.Min(1f, age / 24f) * Mathf.PI) * 1.85f * weaveSign;
                float hoverWeave = Mathf.Sin(age * .13f) * .85f * weaveSign;
                desired += right * (arc + hoverWeave);
            }
            else
            {
                desired += right * (Mathf.Sin(age * .09f) * .45f);
            }
            desired = ClampInMap(desired);

            Vector3 toGoal = desired - exactPos;
            float dist = toGoal.magnitude;
            float step = age <= 24 ? Mathf.Min(dist, .48f) : Mathf.Min(dist, .085f);
            if (step > .001f)
            {
                Vector3 next = ClampInMap(exactPos + toGoal.normalized * step);
                IntVec3 nextCell = next.ToIntVec3();
                Building wall = nextCell.InBounds(Map) ? nextCell.GetEdifice(Map) : null;
                if (wall == null || wall.def.Fillage != FillCategory.Full || wall is Building_Door { Open: true })
                {
                    exactPos = next;
                    if (nextCell.InBounds(Map)) Position = nextCell;
                }
                else
                {
                    // 遇实墙即刻就地悬停锁定
                    targetPos = exactPos;
                }
            }
        }

        private void UpdateLocks()
        {
            float rangeSq = LockRange * LockRange;
            IntVec3 originCell = Position;
            for (int i = lockedTargets.Count - 1; i >= 0; i--)
            {
                Pawn p = lockedTargets[i];
                if (!ValidTarget(p) || (p.DrawPos.Yto0() - exactPos).sqrMagnitude > rangeSq ||
                    !GenSight.LineOfSight(originCell, p.Position, Map, true))
                {
                    lockedTargets.RemoveAt(i);
                }
            }

            int cap = MaxTargets;
            if (lockedTargets.Count >= cap) return;

            // 补足空余锁定槽位（常态最多 1 名，潜伏最多 5 名）
            IReadOnlyList<Pawn> all = Map.mapPawns.AllPawnsSpawned;
            while (lockedTargets.Count < cap)
            {
                Pawn best = null;
                float bestSq = rangeSq;
                for (int i = 0; i < all.Count; i++)
                {
                    Pawn p = all[i];
                    if (!ValidTarget(p) || lockedTargets.Contains(p)) continue;
                    float sq = (p.DrawPos.Yto0() - exactPos).sqrMagnitude;
                    if (sq > bestSq) continue;
                    if (!GenSight.LineOfSight(originCell, p.Position, Map, true)) continue;
                    bestSq = sq;
                    best = p;
                }
                if (best == null) break;
                lockedTargets.Add(best);
            }
        }

        private void FireLaserStrike()
        {
            flashPoints.Clear();
            bool hitAny = false;
            var snapshot = new List<Pawn>(lockedTargets);
            for (int i = 0; i < snapshot.Count; i++)
            {
                Pawn victim = snapshot[i];
                if (!ValidTarget(victim)) continue;
                Vector3 hitPos = victim.DrawPos.Yto0();
                flashPoints.Add(hitPos);
                var dinfo = new DamageInfo(DamageDefOf.Burn, baseDamage, armorPen,
                    (hitPos - exactPos).AngleFlat(), owner, weapon: weaponDef);
                dinfo.SetWeaponQuality(quality);
                victim.TakeDamage(dinfo);
                if (!victim.Position.Fogged(Map))
                    FleckMaker.ThrowMicroSparks(victim.DrawPos, Map);
                hitAny = true;
            }
            if (hitAny)
            {
                flashTicks = 9;
                SoundDef zap = DefDatabase<SoundDef>.GetNamedSilentFail("Shot_ChargeBlaster")
                    ?? DefDatabase<SoundDef>.GetNamedSilentFail("BulletImpact_Metal");
                zap?.PlayOneShot(new TargetInfo(Position, Map));
            }
        }

        private bool ValidTarget(Pawn p)
        {
            if (p == null || !p.Spawned || p.Dead || p.Downed || p.Map != Map || p == owner) return false;
            return owner == null || p.HostileTo(owner);
        }

        private Vector3 ClampInMap(Vector3 p) => new Vector3(
            Mathf.Clamp(p.x, .5f, Map.Size.x - .5f), 0f,
            Mathf.Clamp(p.z, .5f, Map.Size.z - .5f));

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || delayTicks > 0 || Map == null || Position.Fogged(Map)) return;

            Vector3 diskPos = DrawPos;
            diskPos.y = AltitudeLayer.Projectile.AltitudeFor() + .02f;

            // 1. 持续红色锁定激光（随 1 秒蓄能进度逐渐收束变亮；触发伤害瞬间爆闪加粗）
            float charge = Mathf.Clamp01(lockTicks / (float)LockDurationTicks);
            if (flashTicks > 0 && flashPoints.Count > 0)
            {
                float f = flashTicks / 9f;
                for (int i = 0; i < flashPoints.Count; i++)
                    TrackingDiskVisuals.DrawLaserBeam(diskPos, flashPoints[i], .24f * f + .08f, .11f * f + .03f, true);
            }
            if (lockedTargets.Count > 0)
            {
                float outerW = Mathf.Lerp(.07f, .15f, charge);
                float coreW = Mathf.Lerp(.025f, .06f, charge);
                for (int i = 0; i < lockedTargets.Count; i++)
                {
                    Pawn t = lockedTargets[i];
                    if (t == null || !t.Spawned || t.Dead || t.Map != Map) continue;
                    Vector3 end = t.DrawPos.Yto0();
                    TrackingDiskVisuals.DrawLaserBeam(diskPos, end, outerW, coreW, false);
                    TrackingDiskVisuals.DrawTargetPulse(end, Mathf.Lerp(.28f, .16f, charge), charge);
                }
            }

            // 2. 旋转中的侦击器本体与核心红点微光
            float drawScale = stealthStrike ? 1.18f : 1.05f;
            TrackingDiskVisuals.DrawDisk(diskPos, drawScale, spinAngle, stealthStrike);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcTdOwner");
            Scribe_Defs.Look(ref weaponDef, "rcTdWeapon");
            Scribe_Values.Look(ref quality, "rcTdQuality", QualityCategory.Normal);
            Scribe_Values.Look(ref stealthStrike, "rcTdStealth");
            Scribe_Values.Look(ref baseDamage, "rcTdDamage", 11f);
            Scribe_Values.Look(ref armorPen, "rcTdAp", .16f);
            Scribe_Values.Look(ref exactPos, "rcTdPos");
            Scribe_Values.Look(ref targetPos, "rcTdTargetPos");
            Scribe_Values.Look(ref flightDir, "rcTdDir", Vector3.forward);
            Scribe_Values.Look(ref cruiseDistance, "rcTdDist", 10f);
            Scribe_Values.Look(ref delayTicks, "rcTdDelay");
            Scribe_Values.Look(ref age, "rcTdAge");
            Scribe_Values.Look(ref weaveSign, "rcTdWeave");
            Scribe_Values.Look(ref spinAngle, "rcTdSpin");
            Scribe_Values.Look(ref lockTicks, "rcTdLockTicks");
            Scribe_Values.Look(ref strikesDone, "rcTdStrikes");
            Scribe_Values.Look(ref flashTicks, "rcTdFlash");
            Scribe_Collections.Look(ref lockedTargets, "rcTdLocked", LookMode.Reference);
            Scribe_Collections.Look(ref flashPoints, "rcTdFlashPts", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                lockedTargets ??= new List<Pawn>();
                flashPoints ??= new List<Vector3>();
            }
        }
    }

    [StaticConstructorOnStartup]
    internal static class TrackingDiskVisuals
    {
        private static readonly Material DiskMat =
            MaterialPool.MatFrom("RimCalamity/RogueWeapons/TrackingDisk", ShaderDatabase.Cutout);
        private static readonly Material BeamOuter =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .10f, .08f, .72f), true);
        private static readonly Material BeamCore =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .92f, .88f, .95f), true);
        private static readonly Material BeamFlashOuter =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .24f, .14f, .95f), true);
        private static readonly Material LockDot =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .18f, .12f, .65f), true);
        private static readonly Material StealthAura =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .42f, .12f, .24f), true);

        internal static void DrawDisk(Vector3 pos, float size, float angle, bool stealth)
        {
            if (stealth)
            {
                Vector3 auraPos = pos;
                auraPos.y -= .006f;
                EyeDrawing.Disc(auraPos, size * .52f, size * .52f, StealthAura);
            }
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(pos, Quaternion.Euler(0f, angle, 0f), new Vector3(size, 1f, size)),
                DiskMat, 0, null, 0);
        }

        internal static void DrawLaserBeam(Vector3 start, Vector3 end, float outerWidth, float coreWidth, bool flash)
        {
            Vector3 s = start.Yto0();
            Vector3 e = end.Yto0();
            Vector3 delta = e - s;
            float len = delta.magnitude;
            if (len < .05f) return;
            float ang = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            Vector3 mid = (s + e) * .5f;
            float y = AltitudeLayer.MoteOverhead.AltitudeFor();
            mid.y = y;
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(mid, Quaternion.Euler(0f, ang, 0f), new Vector3(outerWidth, 1f, len)),
                flash ? BeamFlashOuter : BeamOuter, 0, null, 0);
            mid.y = y + .004f;
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(mid, Quaternion.Euler(0f, ang, 0f), new Vector3(coreWidth, 1f, len)),
                BeamCore, 0, null, 0);
        }

        internal static void DrawTargetPulse(Vector3 targetPos, float radius, float charge)
        {
            Vector3 p = targetPos.Yto0();
            p.y = AltitudeLayer.MoteOverhead.AltitudeFor() + .006f;
            EyeDrawing.Disc(p, radius, radius, LockDot);
            if (charge > .65f)
            {
                p.y += .003f;
                EyeDrawing.Disc(p, radius * .45f, radius * .45f, BeamCore);
            }
        }
    }
}
