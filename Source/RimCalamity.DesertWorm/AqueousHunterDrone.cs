using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;
using RimCalamity.Framework.Summoning;

namespace RimCalamity
{
    // P-PMA：水下猎捕无人机 —— 消耗 3 个召唤栏位的嘉登机器虾随从
    // 常态：发射绿色追踪导弹并引发较大范围爆炸（无友伤）
    // 特殊主动（30 秒冷却）：向指定区域连射 6 枚较小爆炸范围的导弹，多只机器虾直接叠加齐射
    public sealed class AqueousHunterMinion : SummonedSlime
    {
        private const float MoveSpeed = 4.6f;
        private const float FireRange = 17f;
        private const float PreferredRange = 9.5f;
        private const float ControlRange = 22f;
        private const float RecallRange = 28f;
        private const int NormalCooldownTicks = 66;
        private const float NormalDamage = 24f;
        private const float NormalArmorPen = .14f;
        private const float NormalBlastRadius = 2.2f;

        internal const int BarrageCooldownTicks = 1800; // 30 秒
        internal const int BarrageMissilesPerDrone = 6;
        internal const float BarrageRange = 28f;
        internal const float BarrageAreaRadius = 4.6f;
        private const int BarrageShotIntervalTicks = 6;
        private const float BarrageDamage = 18f;
        private const float BarrageArmorPen = .14f;
        private const float BarrageBlastRadius = 1.35f;

        private Vector3 exactPos;
        private bool initialized;
        private bool facingLeft;
        private float recoil;
        private Thing target;
        private int nextSearch;
        private int lastCommandVersion = -1;

        // 特殊齐射状态（多只机器虾各自独立连射 6 枚，支持叠加覆盖整片区域）
        private int barrageRemaining;
        private int barrageShotIndex;
        private int nextBarrageShotTick;
        private IntVec3 barrageTargetCell = IntVec3.Invalid;

        private SummonSlot ActiveSlot =>
            SummonerUtility.World?.BondFor(Owner)?.slots.FirstOrDefault(s => s.id == SlotId && s.visual == this);

        public override Thing CombatTarget => target;

        public override Vector3 DrawPos
        {
            get
            {
                Vector3 p = exactPos;
                p.y = AltitudeLayer.PawnUnused.AltitudeFor() + .03f;
                p.z += .24f + .08f * Mathf.Sin(((Find.TickManager?.TicksGame ?? 0) + SlotId * 13) * .085f);
                return p;
            }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad = false)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad || !initialized)
            {
                exactPos = Position.ToVector3Shifted().Yto0();
                initialized = true;
            }
        }

        internal void QueueBarrage(IntVec3 cell)
        {
            if (!Spawned || Map == null || !cell.InBounds(Map)) return;
            barrageTargetCell = cell;
            barrageRemaining += BarrageMissilesPerDrone;
            int now = Find.TickManager.TicksGame;
            // 多只机器虾错开 2 tick 起射，听感和弹道层次更好
            nextBarrageShotTick = Math.Min(nextBarrageShotTick > now ? nextBarrageShotTick : now + (SlotId % 3) * 2, now + 4);
        }

        protected override void Tick()
        {
            SummonSlot slot = ActiveSlot;
            if (slot == null || !SummonerUtility.CanCommand(Owner) || Owner.Map != Map)
            {
                Destroy();
                return;
            }

            SynchronizeAccessoryLight();
            int now = Find.TickManager.TicksGame;
            if (recoil > 0f) recoil = Mathf.Max(0f, recoil - .14f);

            int cmdVersion = SummonerControl.CommandVersion(Owner);
            if (cmdVersion != lastCommandVersion)
            {
                lastCommandVersion = cmdVersion;
                target = null;
                nextSearch = 0;
            }

            if ((Position - Owner.Position).LengthHorizontalSquared > RecallRange * RecallRange)
            {
                exactPos = Owner.Position.ToVector3Shifted().Yto0();
                Position = Owner.Position;
                target = null;
            }

            // 1. 优先处理 30 秒主动技能：连射 6 枚导弹覆盖指定区域
            if (barrageRemaining > 0 && barrageTargetCell.InBounds(Map))
            {
                Vector3 aimPoint = barrageTargetCell.ToVector3Shifted().Yto0();
                UpdateFacing(aimPoint - exactPos);
                if (now >= nextBarrageShotTick)
                {
                    FireMissile(aimPoint, null, barrage: true, barrageSlotIndex: barrageShotIndex++);
                    barrageRemaining--;
                    nextBarrageShotTick = now + BarrageShotIntervalTicks;
                }
                OrbitHover(aimPoint, now, preferCombat: true);
                return;
            }

            // 2. 常态索敌与绿色追踪导弹发射
            if (target != null && (!SummonerControl.CanEngage(Owner, target, ControlRange) ||
                (target.DrawPos.Yto0() - exactPos).sqrMagnitude > (FireRange + 3f) * (FireRange + 3f)))
            {
                target = null;
            }

            if (now >= nextSearch && SummonerControl.GetMode(Owner) != SummonControlMode.Passive)
            {
                nextSearch = now + 14;
                target = SummonCombat.Pick(Owner, exactPos, FireRange, target);
            }

            if (target != null && SummonerControl.CanEngage(Owner, target, ControlRange))
            {
                Vector3 tPos = target.DrawPos.Yto0();
                UpdateFacing(tPos - exactPos);
                OrbitHover(tPos, now, preferCombat: true);
                if (now >= slot.nextAttackTick &&
                    (tPos - exactPos).sqrMagnitude <= FireRange * FireRange &&
                    GenSight.LineOfSight(Position, target.Position, Map, true))
                {
                    FireMissile(tPos, target, barrage: false);
                    slot.nextAttackTick = now + NormalCooldownTicks;
                }
            }
            else
            {
                Vector3 ownerPos = Owner.DrawPos.Yto0();
                OrbitHover(ownerPos, now, preferCombat: false);
            }
        }

        private void OrbitHover(Vector3 anchor, int now, bool preferCombat)
        {
            float angle = (now * .018f + SlotId * 2.15f);
            float radius = preferCombat ? PreferredRange : 2.35f;
            Vector3 desired;
            if (preferCombat)
            {
                Vector3 fromTarget = exactPos - anchor;
                float dist = fromTarget.magnitude;
                if (dist > radius + 2.5f)
                    desired = anchor + fromTarget.normalized * radius;
                else if (dist < 4.5f)
                    desired = anchor + (dist > .1f ? fromTarget.normalized : new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle))) * 6.5f;
                else
                    desired = anchor + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                // 避免漂离主人过远
                Vector3 ownerPos = Owner.DrawPos.Yto0();
                Vector3 fromOwner = desired - ownerPos;
                if (fromOwner.magnitude > ControlRange - 2f)
                    desired = ownerPos + fromOwner.normalized * (ControlRange - 2f);
            }
            else
            {
                desired = anchor + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
            }

            Vector3 stepVec = desired - exactPos;
            float stepDist = stepVec.magnitude;
            if (stepDist < .04f) return;
            float maxStep = MoveSpeed / 60f;
            Vector3 next = exactPos + stepVec.normalized * Mathf.Min(stepDist, maxStep);
            next.x = Mathf.Clamp(next.x, .5f, Map.Size.x - .5f);
            next.z = Mathf.Clamp(next.z, .5f, Map.Size.z - .5f);
            if (!preferCombat) UpdateFacing(stepVec);
            exactPos = next;
            IntVec3 cell = next.ToIntVec3();
            if (cell.InBounds(Map)) Position = cell;
        }

        private void UpdateFacing(Vector3 delta)
        {
            if (Mathf.Abs(delta.x) > .08f) facingLeft = delta.x < 0f;
        }

        private void FireMissile(Vector3 aimPos, Thing primaryTarget, bool barrage, int barrageSlotIndex = 0)
        {
            ThingDef missileDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_AqueousHomingMissile");
            if (missileDef == null || Map == null) return;

            // 从机器虾底部绿色尾炮口发射
            Vector3 muzzle = exactPos + new Vector3(facingLeft ? -.12f : .12f, 0f, -.22f);
            IntVec3 spawnCell = muzzle.ToIntVec3().InBounds(Map) ? muzzle.ToIntVec3() : Position;
            var missile = (AqueousHomingMissile)ThingMaker.MakeThing(missileDef);
            GenSpawn.Spawn(missile, spawnCell, Map);

            Vector3 targetPoint = aimPos;
            if (barrage)
            {
                // 按 6 扇区均匀铺开覆盖整片 4.6 格轰炸区，避免所有导弹挤在同一个点上
                float sectorBase = ((barrageSlotIndex + SlotId * 2) % BarrageMissilesPerDrone) * (360f / BarrageMissilesPerDrone);
                float scatterAngle = (sectorBase + Rand.Range(-24f, 24f)) * Mathf.Deg2Rad;
                float scatterDist = Mathf.Sqrt(Rand.Range(.10f, 1.0f)) * (BarrageAreaRadius - .2f);
                targetPoint += new Vector3(Mathf.Cos(scatterAngle) * scatterDist, 0f, Mathf.Sin(scatterAngle) * scatterDist);
                targetPoint.x = Mathf.Clamp(targetPoint.x, .5f, Map.Size.x - .5f);
                targetPoint.z = Mathf.Clamp(targetPoint.z, .5f, Map.Size.z - .5f);
            }

            float dmg = (barrage ? BarrageDamage : NormalDamage) * SummonerUtility.DamageFactor(Owner);
            float ap = barrage ? BarrageArmorPen : NormalArmorPen;
            float blastRadius = barrage ? BarrageBlastRadius : NormalBlastRadius;

            missile.Initialize(Owner, this, WeaponDef, muzzle, targetPoint, primaryTarget, dmg, ap, blastRadius, barrage);
            recoil = 1f;

            SoundDef launchSfx = DefDatabase<SoundDef>.GetNamedSilentFail("Mortar_LaunchA")
                ?? DefDatabase<SoundDef>.GetNamedSilentFail("Shot_ChargeRifle");
            launchSfx?.PlayOneShot(new TargetInfo(Position, Map));
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Map == null || Position.Fogged(Map)) return;
            Vector3 p = DrawPos;
            p.x += (facingLeft ? 1f : -1f) * recoil * .14f;
            float size = 1.45f;
            float tilt = (facingLeft ? 1f : -1f) * recoil * 8f;
            AqueousMissileShaderFx.DrawDrone(p, size, facingLeft, tilt);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref exactPos, "rcAqPos");
            Scribe_Values.Look(ref initialized, "rcAqInit");
            Scribe_Values.Look(ref facingLeft, "rcAqLeft");
            Scribe_References.Look(ref target, "rcAqTarget");
            Scribe_Values.Look(ref barrageRemaining, "rcAqBarrageRem");
            Scribe_Values.Look(ref barrageShotIndex, "rcAqBarrageIdx");
            Scribe_Values.Look(ref nextBarrageShotTick, "rcAqBarrageNext");
            Scribe_Values.Look(ref barrageTargetCell, "rcAqBarrageCell", IntVec3.Invalid);
        }
    }

    // 绿色追踪导弹：使用 1.7 原生 GLSL Shader 绘制，平滑转向追踪，命中触发无友伤绿色范围爆炸
    public sealed class AqueousHomingMissile : Thing, ISummonedSource
    {
        private Pawn owner;
        private Thing source;
        private ThingDef weaponDef;
        private Thing lockedTarget;
        private Vector3 exactPos;
        private Vector3 velocityDir = Vector3.forward;
        private Vector3 targetPoint;
        private float damage = 24f;
        private float armorPen = .14f;
        private float blastRadius = 2.2f;
        private bool isBarrage;
        private int age;
        private int maxAge = 150;

        public Pawn Owner => owner;
        public ThingDef WeaponDef => weaponDef;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        public override Vector3 DrawPos => new Vector3(exactPos.x, AltitudeLayer.Projectile.AltitudeFor() + .04f, exactPos.z);

        public void Initialize(Pawn caster, Thing shooter, ThingDef weapon, Vector3 start, Vector3 dest,
            Thing preferredTarget, float dmg, float ap, float radius, bool barrage)
        {
            owner = caster;
            source = shooter;
            weaponDef = weapon;
            exactPos = start.Yto0();
            targetPoint = dest.Yto0();
            lockedTarget = preferredTarget;
            damage = dmg;
            armorPen = ap;
            blastRadius = radius;
            isBarrage = barrage;

            Vector3 raw = (targetPoint - exactPos).Yto0();
            Vector3 baseDir = raw.sqrMagnitude > .01f ? raw.normalized : Vector3.forward;
            // 出膛略带左右仰角弧度，配合平滑追踪显得像真导弹
            float launchSpread = barrage ? Rand.Range(-34f, 34f) : Rand.Range(-14f, 14f);
            velocityDir = (Quaternion.AngleAxis(launchSpread, Vector3.up) * baseDir).Yto0().normalized;
            maxAge = barrage ? 140 : 165;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            age++;

            // 1. 常态导弹强追踪；齐射导弹保持整片区域分散覆盖，不聚拢到同一个点
            if (lockedTarget != null && !SummonCombat.CanHit(owner, source ?? this, lockedTarget))
                lockedTarget = null;

            if (!isBarrage)
            {
                if (lockedTarget == null && age % 6 == 0 && owner != null)
                    lockedTarget = FindHomingTarget(exactPos, 11f);
                if (lockedTarget != null)
                    targetPoint = lockedTarget.DrawPos.Yto0();
            }

            Vector3 steerGoal = !isBarrage && lockedTarget != null ? lockedTarget.DrawPos.Yto0() : targetPoint;
            Vector3 toGoal = (steerGoal - exactPos).Yto0();
            float dist = toGoal.magnitude;
            if (dist > .05f)
            {
                float maxTurnRad = (isBarrage ? 8.2f : 5.5f) * Mathf.Deg2Rad;
                velocityDir = Vector3.RotateTowards(velocityDir, toGoal / dist, maxTurnRad, 0f).Yto0().normalized;
            }

            float speed = isBarrage ? .35f : .29f;
            Vector3 next = exactPos + velocityDir * speed;
            IntVec3 nextCell = next.ToIntVec3();

            // 越界或撞实墙立即引爆
            if (!nextCell.InBounds(Map))
            {
                Detonate(exactPos);
                return;
            }
            Building wall = nextCell.GetEdifice(Map);
            if (wall != null && wall.def.Fillage == FillCategory.Full && wall is not Building_Door { Open: true })
            {
                Detonate(exactPos);
                return;
            }

            exactPos = next;
            Position = nextCell;

            // 翠绿尾焰尘粒
            if (age % 3 == 0 && !Position.Fogged(Map))
                FleckMaker.ThrowDustPuffThick(DrawPos, Map, isBarrage ? .34f : .42f, new Color(.28f, .92f, .36f, .55f));

            // 常态导弹触敌即爆；齐射导弹飞抵各自分散落点引爆（接近落点 1.8 格内路遇敌人亦可提前引爆）
            if (!isBarrage)
            {
                if (lockedTarget != null && (lockedTarget.DrawPos.Yto0() - exactPos).sqrMagnitude <= .85f * .85f)
                {
                    Detonate(lockedTarget.DrawPos.Yto0());
                    return;
                }
                if (CheckContactHit(exactPos) is Thing contact)
                {
                    Detonate(contact.DrawPos.Yto0());
                    return;
                }
            }
            else if ((targetPoint - exactPos).sqrMagnitude <= 1.8f * 1.8f && CheckContactHit(exactPos) is Thing nearContact)
            {
                Detonate(nearContact.DrawPos.Yto0());
                return;
            }
            if ((targetPoint - exactPos).sqrMagnitude <= (isBarrage ? .55f * .55f : .65f * .65f) || age >= maxAge)
            {
                Detonate(exactPos);
            }
        }

        private Thing FindHomingTarget(Vector3 center, float radius)
        {
            if (owner == null || Map == null) return null;
            Thing best = null;
            float bestSq = radius * radius;
            foreach (Thing candidate in GenRadial.RadialDistinctThingsAround(center.ToIntVec3(), Map, radius, true))
            {
                if (candidate is not Pawn && candidate is not DesertWormHitbox) continue;
                if (!SummonCombat.CanHit(owner, source ?? this, candidate)) continue;
                float sq = (candidate.DrawPos.Yto0() - center).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = candidate;
                }
            }
            return best;
        }

        private Thing CheckContactHit(Vector3 point)
        {
            if (owner == null || Map == null) return null;
            IntVec3 cell = point.ToIntVec3();
            if (!cell.InBounds(Map)) return null;
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(cell, Map, 1.1f, true))
            {
                if (t is not Pawn && t is not DesertWormHitbox) continue;
                if (!SummonCombat.CanHit(owner, source ?? this, t)) continue;
                if ((t.DrawPos.Yto0() - point).sqrMagnitude <= .72f * .72f) return t;
            }
            return null;
        }

        private void Detonate(Vector3 center)
        {
            Map map = Map;
            if (map != null)
            {
                IntVec3 centerCell = center.ToIntVec3();
                if (!centerCell.InBounds(map)) centerCell = Position;

                // 1. 生成 Shader 绿色等离子爆炸冲击波特效
                ThingDef blastDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_AqueousBlastFx");
                if (blastDef != null && centerCell.InBounds(map))
                {
                    var fx = (AqueousBlastFx)ThingMaker.MakeThing(blastDef);
                    GenSpawn.Spawn(fx, centerCell, map);
                    fx.Initialize(center, blastRadius, isBarrage);
                }

                // 2. 范围内全体有效敌对单位结算无友伤召唤爆炸伤害（含鞭子标记与饰品触发）
                if (owner != null && centerCell.InBounds(map))
                {
                    var hitIdentities = new HashSet<Thing>();
                    float rSq = blastRadius * blastRadius;
                    var candidates = GenRadial.RadialDistinctThingsAround(centerCell, map, blastRadius + .6f, true).ToList();
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        Thing victim = candidates[i];
                        if (victim == null || victim.Destroyed || !victim.Spawned) continue;
                        if (victim is not Pawn && victim is not DesertWormHitbox) continue;
                        if ((victim.DrawPos.Yto0() - center).sqrMagnitude > rSq) continue;
                        Thing identity = SummonerWhipWorld.Identity(victim);
                        if (identity == null || !hitIdentities.Add(identity)) continue;
                        if (!SummonCombat.CanHit(owner, source ?? this, victim)) continue;
                        SummonCombat.Hit(owner, source ?? this, weaponDef, victim, DamageDefOf.Burn, damage, armorPen);
                    }
                }

                SoundDef boom = DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb")
                    ?? DefDatabase<SoundDef>.GetNamedSilentFail("BulletImpact_Metal");
                boom?.PlayOneShot(new TargetInfo(centerCell, map));
            }
            Destroy(DestroyMode.Vanish);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Map == null || Position.Fogged(Map)) return;
            float angle = Mathf.Atan2(velocityDir.x, velocityDir.z) * Mathf.Rad2Deg;
            float scale = isBarrage ? 1.08f : 1.28f;
            AqueousMissileShaderFx.DrawMissile(DrawPos, scale, angle, isBarrage);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcAqmOwner");
            Scribe_References.Look(ref source, "rcAqmSource");
            Scribe_Defs.Look(ref weaponDef, "rcAqmWeapon");
            Scribe_References.Look(ref lockedTarget, "rcAqmTarget");
            Scribe_Values.Look(ref exactPos, "rcAqmPos");
            Scribe_Values.Look(ref velocityDir, "rcAqmDir", Vector3.forward);
            Scribe_Values.Look(ref targetPoint, "rcAqmDest");
            Scribe_Values.Look(ref damage, "rcAqmDmg", 24f);
            Scribe_Values.Look(ref armorPen, "rcAqmAp", .14f);
            Scribe_Values.Look(ref blastRadius, "rcAqmRad", 2.2f);
            Scribe_Values.Look(ref isBarrage, "rcAqmBarrage");
            Scribe_Values.Look(ref age, "rcAqmAge");
            Scribe_Values.Look(ref maxAge, "rcAqmMaxAge", 150);
        }
    }

    // 绿色等离子冲击波特效（1.7 GLSL Shader Mode 1）
    public sealed class AqueousBlastFx : Thing
    {
        private const int LifetimeTicks = 20;
        private Vector3 exactPos;
        private float radius = 2.2f;
        private bool isBarrage;
        private int age;

        public override Vector3 DrawPos => new Vector3(exactPos.x, AltitudeLayer.MoteOverhead.AltitudeFor(), exactPos.z);

        public void Initialize(Vector3 center, float blastRadius, bool barrage)
        {
            exactPos = center.Yto0();
            radius = blastRadius;
            isBarrage = barrage;
        }

        protected override void Tick()
        {
            base.Tick();
            age++;
            if (age >= LifetimeTicks) Destroy(DestroyMode.Vanish);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Map == null || Position.Fogged(Map)) return;
            float progress = Mathf.Clamp01(age / (float)LifetimeTicks);
            AqueousMissileShaderFx.DrawBlast(DrawPos, radius * 2.15f, progress, isBarrage);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref exactPos, "rcAqbPos");
            Scribe_Values.Look(ref radius, "rcAqbRad", 2.2f);
            Scribe_Values.Look(ref isBarrage, "rcAqbBarrage");
            Scribe_Values.Look(ref age, "rcAqbAge");
        }
    }

    [StaticConstructorOnStartup]
    internal static class AqueousMissileShaderFx
    {
        private static readonly MaterialPropertyBlock Properties = new();
        private static readonly Material ShaderMaterial = LoadMaterial();
        private static readonly Material DroneMat =
            MaterialPool.MatFrom("RimCalamity/Summoner/AqueousHunterDrone", ShaderDatabase.Cutout);
        private static readonly Material FallbackMissile =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(.32f, .96f, .34f, .92f));
        private static readonly Material FallbackBlast =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(.24f, .92f, .34f, .45f));

        private static Material LoadMaterial()
        {
            Shader shader = DefDatabase<ShaderDef>.GetNamedSilentFail("RC_AqueousMissileFx")?.Shader;
            return shader != null ? new Material(shader) { name = "RC_AqueousMissileFx" } : null;
        }

        internal static void DrawDrone(Vector3 pos, float size, bool flipX, float tiltDeg)
        {
            Mesh mesh = flipX ? MeshPool.plane10Flip : MeshPool.plane10;
            Graphics.DrawMesh(mesh,
                Matrix4x4.TRS(pos, Quaternion.Euler(0f, tiltDeg, 0f), new Vector3(size, 1f, size)),
                DroneMat, 0, null, 0);
        }

        internal static void DrawMissile(Vector3 pos, float size, float angleDeg, bool barrage)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(pos, Quaternion.Euler(0f, angleDeg, 0f), new Vector3(size, 1f, size));
            if (ShaderMaterial == null)
            {
                Graphics.DrawMesh(MeshPool.plane10, matrix, FallbackMissile, 0, null, 0);
                return;
            }
            Properties.Clear();
            Properties.SetColor("_Color", Color.white);
            Properties.SetVector("_MissileFx", new Vector4(Time.realtimeSinceStartup, 0f, 0f, barrage ? 1f : 0f));
            Graphics.DrawMesh(MeshPool.plane10, matrix, ShaderMaterial, 0, null, 0, Properties);
        }

        internal static void DrawBlast(Vector3 pos, float diameter, float progress, bool barrage)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(diameter, 1f, diameter));
            if (ShaderMaterial == null)
            {
                Graphics.DrawMesh(MeshPool.plane10, matrix, FallbackBlast, 0, null, 0);
                return;
            }
            Properties.Clear();
            Properties.SetColor("_Color", Color.white);
            Properties.SetVector("_MissileFx", new Vector4(Time.realtimeSinceStartup, 1f, progress, barrage ? 1f : 0f));
            Graphics.DrawMesh(MeshPool.plane10, matrix, ShaderMaterial, 0, null, 0, Properties);
        }
    }

    // 殖民者主动技能 Gizmo：每隔 30 秒令全部在场水下猎捕无人机向指定区域连射 6 枚导弹（多只直接叠加）
    [StaticConstructorOnStartup]
    internal static class AqueousHunterBarrageCommand
    {
        private static Texture2D iconTex;
        private static Texture2D Icon =>
            iconTex ??= ContentFinder<Texture2D>.Get("RimCalamity/Summoner/AqueousHunterDrone", false) ?? TexCommand.Attack;

        private static List<AqueousHunterMinion> ActiveDrones(Pawn owner)
        {
            var result = new List<AqueousHunterMinion>();
            SummonBond bond = SummonerUtility.World?.BondFor(owner);
            if (bond == null || owner == null) return result;
            for (int i = 0; i < bond.slots.Count; i++)
            {
                if (bond.slots[i].visual is AqueousHunterMinion drone && drone.Spawned && !drone.Destroyed && drone.Map == owner.Map)
                    result.Add(drone);
            }
            return result;
        }

        internal static bool CanShow(Pawn owner) =>
            SummonerUtility.CanCommand(owner) && ActiveDrones(owner).Count > 0;

        internal static Gizmo Create(Pawn owner)
        {
            List<AqueousHunterMinion> drones = ActiveDrones(owner);
            int count = drones.Count;
            int totalMissiles = count * AqueousHunterMinion.BarrageMissilesPerDrone;
            SummonBond bond = SummonerUtility.World?.BondFor(owner);
            int now = Find.TickManager.TicksGame;
            int remainTicks = Math.Max(0, (bond?.nextAqueousBarrageTick ?? 0) - now);

            var command = new Command_Action
            {
                defaultLabel = remainTicks > 0
                    ? $"导弹齐射 ({Mathf.CeilToInt(remainTicks / 60f)}s)"
                    : $"导弹齐射 ({totalMissiles}发)",
                defaultDesc = $"命令全部 {count} 只水下猎捕无人机向指定区域各连射 6 枚绿色导弹（合计 {totalMissiles} 枚），爆炸范围略小于常态追踪导弹，冷却 30 秒",
                icon = Icon,
                Order = -87f,
                action = () => BeginTargeting(owner)
            };

            if (remainTicks > 0)
                command.Disable($"冷却中：还需 {Mathf.CeilToInt(remainTicks / 60f)} 秒");

            return command;
        }

        private static void BeginTargeting(Pawn owner)
        {
            if (!SummonerUtility.CanCommand(owner)) return;
            var parms = new TargetingParameters
            {
                canTargetLocations = true,
                canTargetPawns = true,
                canTargetBuildings = true,
                canTargetSelf = false
            };

            Find.Targeter.BeginTargeting(
                parms,
                target => ExecuteBarrage(owner, target),
                caster: owner,
                highlightAction: target =>
                {
                    if (owner.Map != null && target.Cell.InBounds(owner.Map))
                    {
                        GenDraw.DrawRadiusRing(owner.Position, AqueousHunterMinion.BarrageRange, new Color(.25f, .95f, .45f, .45f));
                        GenDraw.DrawRadiusRing(target.Cell, AqueousHunterMinion.BarrageAreaRadius, new Color(.35f, 1f, .45f, .85f));
                    }
                },
                targetValidator: target =>
                    owner.Map != null && target.Cell.InBounds(owner.Map) &&
                    target.Cell.DistanceToSquared(owner.Position) <= AqueousHunterMinion.BarrageRange * AqueousHunterMinion.BarrageRange);
        }

        private static void ExecuteBarrage(Pawn owner, LocalTargetInfo target)
        {
            if (!SummonerUtility.CanCommand(owner) || owner.Map == null || !target.Cell.InBounds(owner.Map)) return;
            SummonBond bond = SummonerUtility.World?.BondFor(owner);
            if (bond == null) return;
            int now = Find.TickManager.TicksGame;
            if (now < bond.nextAqueousBarrageTick) return;

            List<AqueousHunterMinion> drones = ActiveDrones(owner);
            if (drones.Count == 0) return;

            for (int i = 0; i < drones.Count; i++)
                drones[i].QueueBarrage(target.Cell);

            bond.nextAqueousBarrageTick = now + AqueousHunterMinion.BarrageCooldownTicks;
            SoundDefOf.Click.PlayOneShotOnCamera();
        }
    }
}
