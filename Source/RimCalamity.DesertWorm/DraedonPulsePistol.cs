using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    // P-PLS：脉冲手枪 发射壳弹幕 —— 首帧切换为自追踪、命中分裂、击杀连环再分裂的紫色脉冲光球
    public sealed class PulsePistolProjectile : Projectile
    {
        private bool deployed;
        public override int UpdateRateTicks => 1;

        protected override void TickInterval(int delta)
        {
            if (Spawned && !deployed)
            {
                DeployOrb();
                return;
            }
            base.TickInterval(delta);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false) { }

        private void DeployOrb()
        {
            deployed = true;
            Map map = Map;
            if (map == null) { Destroy(DestroyMode.Vanish); return; }
            ThingDef orbDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_PulseOrb");
            if (orbDef == null) { Destroy(DestroyMode.Vanish); return; }

            Vector3 start = origin.Yto0();
            Vector3 aim = (intendedTarget.HasThing ? intendedTarget.Thing.DrawPos : destination).Yto0();
            Vector3 dir = (aim - start).Yto0();
            if (dir.sqrMagnitude < .01f) dir = Vector3.forward;
            else dir.Normalize();

            IntVec3 cell = start.ToIntVec3().InBounds(map) ? start.ToIntVec3() : Position;
            var orb = (PulseOrbThing)ThingMaker.MakeThing(orbDef);
            GenSpawn.Spawn(orb, cell, map);
            float scale = AbyssWeaponDamageClasses.Factor(launcher, equipmentDef);
            orb.Initialize(launcher as Pawn, equipmentDef, equipmentQuality, start, dir,
                intendedTarget.Thing as Pawn, DamageAmount * scale, ArmorPenetration, splitDepth: 0, ignoreId: -1);

            Destroy(DestroyMode.Vanish);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref deployed, "rcPulseDeployed");
        }
    }

    // 紫色脉冲光球：短距出膛后自动追踪附近敌人；主球命中分裂为 2 小球（伤害×0.65衰减）；
    // 分裂小球期间若击杀/放倒敌人，会再次分裂出 2 小球（上限 3 层防止无限卡顿）
    public sealed class PulseOrbThing : Thing
    {
        private const float SplitDamageDecay = .65f;
        private const int MaxSplitDepth = 3;
        private const float HomingRadius = 11f;

        private Pawn owner;
        private ThingDef weaponDef;
        private QualityCategory quality = QualityCategory.Normal;
        private Vector3 exactPos;
        private Vector3 velocityDir = Vector3.forward;
        private Pawn target;
        private float damage = 10f;
        private float armorPen = .16f;
        private int splitDepth;
        private int ignorePawnId = -1;
        private int ignoreUntilAge;
        private int age;
        private int maxAge = 88;
        private readonly List<Vector3> trail = new();

        public override Vector3 DrawPos => new Vector3(exactPos.x, AltitudeLayer.Projectile.AltitudeFor() + .03f, exactPos.z);

        public void Initialize(Pawn caster, ThingDef weapon, QualityCategory weaponQuality, Vector3 start, Vector3 dir,
            Pawn preferred, float dmg, float ap, int splitDepth, int ignoreId)
        {
            owner = caster;
            weaponDef = weapon;
            quality = weaponQuality;
            exactPos = start.Yto0();
            velocityDir = dir.sqrMagnitude > .001f ? dir.Yto0().normalized : Vector3.forward;
            target = preferred;
            damage = dmg;
            armorPen = ap;
            this.splitDepth = splitDepth;
            ignorePawnId = ignoreId;
            // 分裂小球先短暂展开 10 tick 再允许回锁原目标，多目标时优先扑向周围其他敌人
            ignoreUntilAge = splitDepth > 0 ? 11 : 0;
            maxAge = splitDepth == 0 ? 78 : Math.Max(46, 68 - splitDepth * 8);
            trail.Clear();
            trail.Add(exactPos);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            age++;

            // 1. 短距出膛（主球 6 tick / 分裂球 8 tick）后自动追踪最近可见敌人
            int homingStart = splitDepth == 0 ? 5 : 8;
            if (age >= homingStart)
            {
                bool skipIgnored = age < ignoreUntilAge;
                if (target != null && (!ValidHostile(target) || skipIgnored && target.thingIDNumber == ignorePawnId ||
                    (target.DrawPos.Yto0() - exactPos).sqrMagnitude > (HomingRadius + 3f) * (HomingRadius + 3f)))
                {
                    target = null;
                }
                if (target == null && (age == homingStart || age % 4 == 0))
                {
                    target = FindNearestTarget(skipIgnored ? ignorePawnId : -1);
                }
                if (target != null)
                {
                    Vector3 toTarget = (target.DrawPos.Yto0() - exactPos).Yto0();
                    if (toTarget.sqrMagnitude > .01f)
                    {
                        float turnDeg = splitDepth == 0 ? 10.5f : 12.5f;
                        velocityDir = Vector3.RotateTowards(velocityDir, toTarget.normalized, turnDeg * Mathf.Deg2Rad, 0f).Yto0().normalized;
                    }
                }
            }

            float speed = splitDepth == 0 ? .31f : .28f;
            Vector3 next = exactPos + velocityDir * speed;
            IntVec3 nextCell = next.ToIntVec3();

            // 越界或撞实墙消散
            if (!nextCell.InBounds(Map))
            {
                Destroy(DestroyMode.Vanish);
                return;
            }
            Building wall = nextCell.GetEdifice(Map);
            if (wall != null && wall.def.Fillage == FillCategory.Full && wall is not Building_Door { Open: true })
            {
                if (!Position.Fogged(Map)) FleckMaker.ThrowMicroSparks(DrawPos, Map);
                Destroy(DestroyMode.Vanish);
                return;
            }

            exactPos = next;
            Position = nextCell;
            trail.Add(exactPos);
            if (trail.Count > 7) trail.RemoveAt(0);

            // 2. 命中检测
            Pawn hit = FindContactHostile(age < ignoreUntilAge ? ignorePawnId : -1);
            if (hit != null)
            {
                OnHitEnemy(hit);
                return;
            }

            if (age >= maxAge)
                Destroy(DestroyMode.Vanish);
        }

        private void OnHitEnemy(Pawn victim)
        {
            Map map = Map;
            bool wasAliveAndUp = !victim.Dead && !victim.Downed;
            var dinfo = new DamageInfo(DamageDefOf.Burn, Math.Max(1f, damage), armorPen,
                velocityDir.AngleFlat(), owner, weapon: weaponDef);
            dinfo.SetWeaponQuality(quality);
            victim.TakeDamage(dinfo);

            if (map != null && !victim.Position.Fogged(map))
            {
                FleckMaker.ThrowMicroSparks(victim.DrawPos, map);
                FleckMaker.ThrowDustPuffThick(victim.DrawPos, map, .52f, new Color(.78f, .30f, 1f, .65f));
            }

            bool eliminated = wasAliveAndUp && (victim.Dead || victim.Downed || victim.Destroyed);

            // 主球命中必分裂为 2 枚衰减小球；分裂小球在击杀/放倒敌人时再次分裂（最多 3 层）
            bool shouldSplit = (splitDepth == 0) || (eliminated && splitDepth < MaxSplitDepth);
            if (shouldSplit && map != null)
            {
                SpawnSplitOrbs(map, victim.DrawPos.Yto0(), victim.thingIDNumber, eliminated && splitDepth == 0 ? 3 : 2);
            }

            Destroy(DestroyMode.Vanish);
        }

        private void SpawnSplitOrbs(Map map, Vector3 center, int hitId, int count)
        {
            ThingDef orbDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_PulseOrb");
            if (orbDef == null) return;
            IntVec3 cell = center.ToIntVec3().InBounds(map) ? center.ToIntVec3() : Position;
            float nextDmg = damage * SplitDamageDecay;
            if (nextDmg < 1.5f) return;

            float[] angles = count == 3 ? new[] { -62f, 0f, 62f } : new[] { -56f, 56f };
            for (int i = 0; i < angles.Length; i++)
            {
                Vector3 dir = (Quaternion.AngleAxis(angles[i] + Rand.Range(-10f, 10f), Vector3.up) * velocityDir).Yto0().normalized;
                var child = (PulseOrbThing)ThingMaker.MakeThing(orbDef);
                GenSpawn.Spawn(child, cell, map);
                child.Initialize(owner, weaponDef, quality, center, dir, null, nextDmg, armorPen, splitDepth + 1, hitId);
            }

            SoundDef pop = DefDatabase<SoundDef>.GetNamedSilentFail("Shot_ChargeBlaster")
                ?? DefDatabase<SoundDef>.GetNamedSilentFail("BulletImpact_Metal");
            pop?.PlayOneShot(new TargetInfo(cell, map));
        }

        private Pawn FindNearestTarget(int excludeId)
        {
            if (Map == null) return null;
            Pawn best = null;
            float bestSq = HomingRadius * HomingRadius;
            IntVec3 originCell = Position;
            IReadOnlyList<Pawn> all = Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (!ValidHostile(p) || p.thingIDNumber == excludeId) continue;
                float sq = (p.DrawPos.Yto0() - exactPos).sqrMagnitude;
                if (sq > bestSq) continue;
                if (originCell.InBounds(Map) && !GenSight.LineOfSight(originCell, p.Position, Map, true)) continue;
                bestSq = sq;
                best = p;
            }
            return best;
        }

        private Pawn FindContactHostile(int excludeId)
        {
            if (Map == null) return null;
            float hitRadSq = splitDepth == 0 ? .72f * .72f : .62f * .62f;
            IReadOnlyList<Pawn> all = Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (!ValidHostile(p) || p.thingIDNumber == excludeId) continue;
                if ((p.DrawPos.Yto0() - exactPos).sqrMagnitude <= hitRadSq) return p;
            }
            return null;
        }

        private bool ValidHostile(Pawn p)
        {
            if (p == null || !p.Spawned || p.Dead || p.Downed || p.Map != Map || p == owner) return false;
            return owner == null || p.HostileTo(owner);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Map == null || Position.Fogged(Map)) return;
            float size = splitDepth switch
            {
                0 => .96f,
                1 => .70f,
                2 => .54f,
                _ => .44f
            };
            float depthNorm = Mathf.Clamp01(splitDepth / (float)MaxSplitDepth);
            // 绘制柔和紫色拖尾与 1.7 GLSL 紫色光球本体
            PulseOrbShaderFx.DrawTrail(trail, size);
            PulseOrbShaderFx.DrawOrb(DrawPos, size, depthNorm);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "rcPoOwner");
            Scribe_Defs.Look(ref weaponDef, "rcPoWeapon");
            Scribe_Values.Look(ref quality, "rcPoQuality", QualityCategory.Normal);
            Scribe_Values.Look(ref exactPos, "rcPoPos");
            Scribe_Values.Look(ref velocityDir, "rcPoDir", Vector3.forward);
            Scribe_References.Look(ref target, "rcPoTarget");
            Scribe_Values.Look(ref damage, "rcPoDmg", 10f);
            Scribe_Values.Look(ref armorPen, "rcPoAp", .16f);
            Scribe_Values.Look(ref splitDepth, "rcPoDepth");
            Scribe_Values.Look(ref ignorePawnId, "rcPoIgnId", -1);
            Scribe_Values.Look(ref ignoreUntilAge, "rcPoIgnAge");
            Scribe_Values.Look(ref age, "rcPoAge");
            Scribe_Values.Look(ref maxAge, "rcPoMaxAge", 88);
        }
    }

    [StaticConstructorOnStartup]
    internal static class PulseOrbShaderFx
    {
        private static readonly MaterialPropertyBlock Properties = new();
        private static readonly Material ShaderMaterial = LoadMaterial();
        private static readonly Material TrailMat =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(.76f, .24f, 1f, .34f));
        private static readonly Material FallbackOrb =
            SolidColorMaterials.SimpleSolidColorMaterial(new Color(.82f, .30f, 1f, .92f));

        private static Material LoadMaterial()
        {
            Shader shader = DefDatabase<ShaderDef>.GetNamedSilentFail("RC_PulseOrbFx")?.Shader;
            return shader != null ? new Material(shader) { name = "RC_PulseOrbFx" } : null;
        }

        internal static void DrawTrail(List<Vector3> trail, float headSize)
        {
            if (trail == null || trail.Count < 2) return;
            float y = AltitudeLayer.Projectile.AltitudeFor() + .01f;
            for (int i = 0; i < trail.Count - 1; i++)
            {
                float t = (i + 1f) / trail.Count;
                Vector3 p = trail[i];
                p.y = y;
                float r = headSize * .24f * t;
                EyeDrawing.Disc(p, r, r, TrailMat);
            }
        }

        internal static void DrawOrb(Vector3 pos, float size, float depthNorm)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(size, 1f, size));
            if (ShaderMaterial == null)
            {
                Graphics.DrawMesh(MeshPool.plane10, matrix, FallbackOrb, 0, null, 0);
                return;
            }
            Properties.Clear();
            Properties.SetColor("_Color", Color.white);
            Properties.SetVector("_PulseFx", new Vector4(Time.realtimeSinceStartup, depthNorm, 1.15f, 0f));
            Graphics.DrawMesh(MeshPool.plane10, matrix, ShaderMaterial, 0, null, 0, Properties);
        }
    }
}
