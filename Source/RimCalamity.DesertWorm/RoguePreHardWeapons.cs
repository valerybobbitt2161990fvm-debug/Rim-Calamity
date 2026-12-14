using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    public sealed class HediffCompProperties_RogueAcidDot : HediffCompProperties
    {
        public int tickInterval = 30;
        public float burnDamage = 1.4f;
        public HediffCompProperties_RogueAcidDot() => compClass = typeof(HediffComp_RogueAcidDot);
    }

    public sealed class HediffComp_RogueAcidDot : HediffComp
    {
        private int nextTick;
        public HediffCompProperties_RogueAcidDot Props => (HediffCompProperties_RogueAcidDot)props;

        public override void CompPostTick(ref float severityAdjustment)
        {
            base.CompPostTick(ref severityAdjustment);
            if (Pawn == null || !Pawn.Spawned || Pawn.Dead || Pawn.Map == null) return;
            int now = Find.TickManager.TicksGame;
            if (nextTick == 0) { nextTick = now + Props.tickInterval; return; }
            if (now < nextTick) return;
            nextTick = now + Props.tickInterval;
            Pawn.TakeDamage(new DamageInfo(DamageDefOf.Burn, Props.burnDamage, .10f));
        }

        public override void CompExposeData()
        {
            base.CompExposeData();
            Scribe_Values.Look(ref nextTick, "rcRogueDotNextTick");
        }
    }

    internal static class RoguePreHardEffects
    {
        internal static void ApplyDebuff(Pawn target, string hediffDefName, int durationTicks)
        {
            if (target?.health?.hediffSet == null || target.Dead || target.Destroyed) return;
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(hediffDefName);
            if (def == null) return;
            Hediff existing = target.health.hediffSet.GetFirstHediffOfDef(def);
            if (existing == null)
            {
                existing = HediffMaker.MakeHediff(def, target);
                target.health.AddHediff(existing);
            }
            var timer = existing.TryGetComp<HediffComp_Disappears>();
            if (timer != null) timer.ticksToDisappear = Math.Max(timer.ticksToDisappear, durationTicks);
        }

        internal static bool ValidHostile(Thing launcher, Thing candidate)
        {
            if (candidate is not Pawn p || !p.Spawned || p.Dead || p.Downed || p == launcher) return false;
            return launcher == null || p.HostileTo(launcher);
        }

        internal static Pawn FindNearestHostile(Map map, Thing launcher, Vector3 center, float radius, HashSet<int> excludeIds, bool needLos = false)
        {
            if (map == null) return null;
            float bestSq = radius * radius;
            Pawn best = null;
            IntVec3 originCell = center.ToIntVec3();
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn p = all[i];
                if (!ValidHostile(launcher, p)) continue;
                if (excludeIds != null && excludeIds.Contains(p.thingIDNumber)) continue;
                float sq = (p.DrawPos.Yto0() - center.Yto0()).sqrMagnitude;
                if (sq > bestSq) continue;
                if (needLos && originCell.InBounds(map) && !GenSight.LineOfSight(originCell, p.Position, map, true)) continue;
                bestSq = sq;
                best = p;
            }
            return best;
        }
    }

    // 1. 钨钢飞刀弹幕：潜伏打击可穿透至后方额外1名敌人，且命中时通过磁吸回流为盗贼返还10%最大潜伏值
    public sealed class WulfrumKnifeProjectile : Bullet, IRogueStealthProjectile
    {
        internal bool stealthStrike;
        public bool StealthStrike { get => stealthStrike; set => stealthStrike = value; }
        internal bool isPiercedContinuation;
        private int ignoredTargetId;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 impactPos = ExactPosition.Yto0();
            Vector3 flightDir = (destination - origin).Yto0();
            Thing attacker = launcher;
            ThingDef weapon = equipmentDef;

            if (hitThing is Pawn struck && !struck.Dead && struck.thingIDNumber == ignoredTargetId)
            {
                Destroy();
                return;
            }

            bool hitEnemy = !blockedByShield && hitThing is Pawn p && !p.Dead && (attacker == null || p.HostileTo(attacker));
            int struckId = hitEnemy ? hitThing.thingIDNumber : 0;

            base.Impact(hitThing, blockedByShield);

            if (!stealthStrike || !hitEnemy || map == null) return;

            // 磁吸回流返还10%最大潜伏值（3连全中返30%）
            if (!isPiercedContinuation && attacker is Pawn rogue)
            {
                Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(rogue);
                stealth?.RestorePercent(.10f);
                if (!impactPos.ToIntVec3().Fogged(map))
                    FleckMaker.ThrowMicroSparks(impactPos, map);
            }

            // 潜伏穿透：继续沿弹道穿刺后方最多1名敌人
            if (!isPiercedContinuation && flightDir.sqrMagnitude > .01f)
            {
                Vector3 dir = flightDir.normalized;
                Vector3 nextPos = impactPos + dir * 7.5f;
                IntVec3 spawnCell = impactPos.ToIntVec3();
                IntVec3 destCell = new IntVec3(
                    Mathf.Clamp(Mathf.RoundToInt(nextPos.x), 0, map.Size.x - 1),
                    0,
                    Mathf.Clamp(Mathf.RoundToInt(nextPos.z), 0, map.Size.z - 1));
                if (spawnCell.InBounds(map) && destCell.InBounds(map) && destCell != spawnCell)
                {
                    var pierce = (WulfrumKnifeProjectile)GenSpawn.Spawn(def, spawnCell, map);
                    pierce.stealthStrike = true;
                    pierce.isPiercedContinuation = true;
                    pierce.ignoredTargetId = struckId;
                    pierce.Launch(attacker, impactPos + dir * .35f, new LocalTargetInfo(destCell),
                        new LocalTargetInfo(destCell), ProjectileHitFlags.All, preventFriendlyFire: true,
                        equipment: (attacker as Pawn)?.equipment?.Primary);
                    if (weapon != null) pierce.equipmentDef = weapon;
                }
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stealthStrike, "rcWulfStealth");
            Scribe_Values.Look(ref isPiercedContinuation, "rcWulfPierced");
            Scribe_Values.Look(ref ignoredTargetId, "rcWulfIgnored");
        }
    }

    // 2. 海胆毒刺弹幕：普通发射1主刺+2半伤散射副刺（挂3秒毒）；潜伏发射1根高浓缩毒刺，挂10秒毒并引爆辐射酸毒范围伤害
    public sealed class UrchinStingerProjectile : Bullet, IRogueStealthProjectile
    {
        internal bool stealthStrike;
        public bool StealthStrike { get => stealthStrike; set => stealthStrike = value; }
        internal bool isSecondary;
        private bool splitSpawned;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            bool isStealth = stealthStrike || RogueStealthHooks.IsPendingStealthCast(launcher, equipment?.def ?? equipmentDef);
            if (isStealth) stealthStrike = true;
            if (isStealth || isSecondary || splitSpawned || !Spawned || Map == null) return;

            splitSpawned = true;
            Vector3 baseVec = (usedTarget.CenterVector3 - origin).Yto0();
            if (baseVec.sqrMagnitude < .25f) return;
            float dist = Mathf.Clamp(baseVec.magnitude, 2f, 22f);
            Vector3 baseDir = baseVec.normalized;
            IntVec3 spawnCell = origin.ToIntVec3();
            if (!spawnCell.InBounds(Map)) spawnCell = Position;

            float[] offsets = { -11f, 11f };
            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(offsets[i] + Rand.Range(-4f, 4f), Vector3.up) * baseDir;
                Vector3 aim = origin.Yto0() + dir * dist;
                IntVec3 cell = new IntVec3(
                    Mathf.Clamp(Mathf.RoundToInt(aim.x), 0, Map.Size.x - 1),
                    0,
                    Mathf.Clamp(Mathf.RoundToInt(aim.z), 0, Map.Size.z - 1));
                var extra = (UrchinStingerProjectile)GenSpawn.Spawn(def, spawnCell, Map);
                extra.isSecondary = true;
                extra.splitSpawned = true;
                extra.Launch(launcher, origin, new LocalTargetInfo(cell), intendedTarget.IsValid ? intendedTarget : new LocalTargetInfo(cell),
                    hitFlags | ProjectileHitFlags.NonTargetPawns, preventFriendlyFire, equipment, targetCoverDef);
            }
        }

        public override int DamageAmount => isSecondary ? Math.Max(2, Mathf.RoundToInt(base.DamageAmount * .5f)) : base.DamageAmount;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 pos = ExactPosition.Yto0();
            Thing attacker = launcher;
            ThingDef weapon = equipmentDef;
            float blastBaseDmg = DamageAmount * .85f;
            Pawn struck = !blockedByShield ? hitThing as Pawn : null;

            base.Impact(hitThing, blockedByShield);

            if (struck != null && !struck.Dead && (attacker == null || struck.HostileTo(attacker)))
                RoguePreHardEffects.ApplyDebuff(struck, "RC_UrchinPoison", stealthStrike ? 600 : 180);

            if (!stealthStrike || map == null) return;

            // 潜伏打击：毒刺辐爆（UrchinIrradiation），半径2.6格范围酸毒爆炸并施加5秒辐射减甲减速
            if (!pos.ToIntVec3().Fogged(map))
            {
                FleckMaker.ThrowDustPuffThick(pos, map, 1.8f, new Color(.58f, .92f, .24f, .82f));
                for (int i = 0; i < 4; i++) FleckMaker.ThrowMicroSparks(pos, map);
            }
            DefDatabase<SoundDef>.GetNamedSilentFail("Pawn_Melee_SmallScratch_HitPawn")?.PlayOneShot(new TargetInfo(pos.ToIntVec3(), map));

            const float radius = 2.6f;
            float rSq = radius * radius;
            var list = new List<Pawn>(map.mapPawns.AllPawnsSpawned);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (i >= list.Count) continue;
                Pawn p = list[i];
                if (!RoguePreHardEffects.ValidHostile(attacker, p)) continue;
                if ((p.DrawPos.Yto0() - pos).sqrMagnitude > rSq) continue;
                p.TakeDamage(new DamageInfo(DamageDefOf.Burn, blastBaseDmg, .20f, -1f, attacker, null, weapon));
                if (!p.Dead)
                {
                    RoguePreHardEffects.ApplyDebuff(p, "RC_UrchinPoison", 360);
                    RoguePreHardEffects.ApplyDebuff(p, "RC_Irradiated", 300);
                }
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stealthStrike, "rcUrchinStealth");
            Scribe_Values.Look(ref isSecondary, "rcUrchinSec");
            Scribe_Values.Look(ref splitSpawned, "rcUrchinSplit");
        }
    }

    // 3. 胆汁烧瓶弹幕：飞行中旋转，落点/命中碎裂生成3秒污染胆汁酸雾；潜伏打击的酸雾还会持续迸发追踪酸液毒泡
    public sealed class ContaminatedBileProjectile : Bullet, IRogueStealthProjectile
    {
        internal bool stealthStrike;
        public bool StealthStrike { get => stealthStrike; set => stealthStrike = value; }
        private int age;

        protected override void Tick()
        {
            age++;
            base.Tick();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Material mat = def.DrawMatSingle;
            float spin = (age * 20f) % 360f;
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(drawLoc, Quaternion.AngleAxis(spin, Vector3.up), new Vector3(def.graphicData.drawSize.x, 1f, def.graphicData.drawSize.y)),
                mat, 0);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            IntVec3 cell = Position;
            Vector3 pos = ExactPosition.Yto0();
            Thing attacker = launcher;
            ThingDef weapon = equipmentDef;
            float cloudDamage = Math.Max(3.5f, DamageAmount * .42f);

            base.Impact(hitThing, blockedByShield);

            if (map == null || !cell.InBounds(map)) return;
            if (!cell.Fogged(map))
            {
                FleckMaker.ThrowDustPuffThick(pos, map, stealthStrike ? 2.1f : 1.6f, new Color(.55f, .86f, .18f, .85f));
                FleckMaker.ThrowMicroSparks(pos, map);
            }
            DefDatabase<SoundDef>.GetNamedSilentFail("BulletImpact_Ground")?.PlayOneShot(new TargetInfo(cell, map));

            ThingDef cloudDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_ContaminatedBileCloud");
            if (cloudDef == null) return;
            var cloud = (ContaminatedBileCloud)ThingMaker.MakeThing(cloudDef);
            cloud.Initialize(attacker, weapon, cloudDamage, stealthStrike);
            GenSpawn.Spawn(cloud, cell, map);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stealthStrike, "rcBileStealth");
            Scribe_Values.Look(ref age, "rcBileAge");
        }
    }

    // 胆汁污染酸雾（持续3秒，周期灼烧范围内敌人并挂辐射；潜伏版额外迸发追踪酸液毒泡）
    public sealed class ContaminatedBileCloud : Thing
    {
        private Thing attacker;
        private ThingDef weaponDef;
        private float tickDamage = 4.5f;
        private bool stealthStrike;
        private int age, maxAge = 180;

        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal void Initialize(Thing owner, ThingDef weapon, float dmg, bool isStealth)
        {
            attacker = owner;
            weaponDef = weapon;
            tickDamage = dmg;
            stealthStrike = isStealth;
            age = 0;
            maxAge = 180;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            age++;
            if (age >= maxAge) { Destroy(); return; }

            float radius = stealthStrike ? 3.2f : 2.6f;
            Vector3 center = DrawPos.Yto0();

            if (age % 14 == 0 && !Position.Fogged(Map))
            {
                Vector3 jitter = new Vector3(Rand.Range(-radius * .55f, radius * .55f), 0f, Rand.Range(-radius * .55f, radius * .55f));
                FleckMaker.ThrowDustPuffThick(center + jitter, Map, Rand.Range(1.1f, 1.7f), new Color(.52f, .86f, .18f, .65f));
            }

            if (age == 1 || age % 25 == 0)
            {
                float rSq = radius * radius;
                var list = new List<Pawn>(Map.mapPawns.AllPawnsSpawned);
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (i >= list.Count) continue;
                    Pawn p = list[i];
                    if (!RoguePreHardEffects.ValidHostile(attacker, p)) continue;
                    if ((p.DrawPos.Yto0() - center).sqrMagnitude > rSq) continue;
                    p.TakeDamage(new DamageInfo(DamageDefOf.Burn, tickDamage, .16f, -1f, attacker, null, weaponDef));
                    if (!p.Dead) RoguePreHardEffects.ApplyDebuff(p, "RC_Irradiated", 150);
                }
            }

            // 潜伏打击专属：每28 tick 向附近敌军迸发1颗追踪酸液毒泡（共6颗）
            if (stealthStrike && age % 28 == 10)
            {
                Pawn target = RoguePreHardEffects.FindNearestHostile(Map, attacker, center, 9f, null, needLos: true);
                ThingDef bubbleDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_BileAcidBubble");
                if (target != null && bubbleDef != null)
                {
                    var bubble = (BileAcidBubbleProjectile)GenSpawn.Spawn(bubbleDef, Position, Map);
                    bubble.Launch(attacker, center + new Vector3(Rand.Range(-.8f, .8f), 0f, Rand.Range(-.8f, .8f)),
                        target, target, ProjectileHitFlags.IntendedTarget, preventFriendlyFire: true);
                    if (weaponDef != null) bubble.SetWeaponDef(weaponDef);
                }
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref attacker, "rcBileOwner");
            Scribe_Defs.Look(ref weaponDef, "rcBileWeapon");
            Scribe_Values.Look(ref tickDamage, "rcBileDmg", 4.5f);
            Scribe_Values.Look(ref stealthStrike, "rcBileStealth");
            Scribe_Values.Look(ref age, "rcBileAge");
            Scribe_Values.Look(ref maxAge, "rcBileMaxAge", 180);
        }
    }

    public sealed class BileAcidBubbleProjectile : Bullet
    {
        internal void SetWeaponDef(ThingDef weapon) => equipmentDef = weapon;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 pos = ExactPosition.Yto0();
            Pawn struck = !blockedByShield ? hitThing as Pawn : null;
            Thing attacker = launcher;
            base.Impact(hitThing, blockedByShield);
            if (map != null && !pos.ToIntVec3().Fogged(map))
                FleckMaker.ThrowDustPuffThick(pos, map, .95f, new Color(.62f, .95f, .24f, .8f));
            if (struck != null && !struck.Dead && (attacker == null || struck.HostileTo(attacker)))
                RoguePreHardEffects.ApplyDebuff(struck, "RC_Irradiated", 180);
        }
    }

    // 4. 镀金飞刀弹幕：普通命中后自动向周围未命中敌人弹射1次（共2击）；潜伏打击连环追踪弹射至多4击且每次弹射增伤+10%
    public sealed class GildedDaggerProjectile : Bullet, IRogueStealthProjectile
    {
        internal bool stealthStrike;
        public bool StealthStrike { get => stealthStrike; set => stealthStrike = value; }
        private int bouncesDone;
        private List<int> hitIds = new();
        private int age;

        public override int DamageAmount
        {
            get
            {
                float mult = Mathf.Pow(1.10f, bouncesDone);
                if (stealthStrike && bouncesDone == 0) mult *= 1.25f;
                return Math.Max(1, Mathf.RoundToInt(base.DamageAmount * mult));
            }
        }

        protected override void Tick()
        {
            age++;
            base.Tick();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Material mat = def.DrawMatSingle;
            // 原贴图刀尖指向右上45°：初段减45°对齐弹道，弹射后高速旋转
            float rot = bouncesDone > 0
                ? (age * 28f) % 360f
                : ExactRotation.eulerAngles.y - 45f;
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(drawLoc, Quaternion.AngleAxis(rot, Vector3.up), new Vector3(def.graphicData.drawSize.x, 1f, def.graphicData.drawSize.y)),
                mat, 0);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 impactPos = ExactPosition.Yto0();
            Thing attacker = launcher;
            ThingDef weapon = equipmentDef;
            bool hitEnemy = !blockedByShield && hitThing is Pawn p && !p.Dead && (attacker == null || p.HostileTo(attacker));
            int struckId = hitEnemy ? hitThing.thingIDNumber : 0;

            base.Impact(hitThing, blockedByShield);

            if (!hitEnemy || map == null) return;
            if (!impactPos.ToIntVec3().Fogged(map))
                FleckMaker.ThrowMicroSparks(impactPos, map);

            hitIds ??= new List<int>();
            if (!hitIds.Contains(struckId)) hitIds.Add(struckId);

            int maxBounces = stealthStrike ? 3 : 1; // 普通共2击，潜伏共4击
            if (bouncesDone >= maxBounces) return;

            var exclude = new HashSet<int>(hitIds);
            float searchRadius = stealthStrike ? 12f : 9f;
            Pawn nextTarget = RoguePreHardEffects.FindNearestHostile(map, attacker, impactPos, searchRadius, exclude, needLos: true);
            if (nextTarget == null) return;

            IntVec3 spawnCell = impactPos.ToIntVec3();
            if (!spawnCell.InBounds(map)) return;
            var next = (GildedDaggerProjectile)GenSpawn.Spawn(def, spawnCell, map);
            next.stealthStrike = stealthStrike;
            next.bouncesDone = bouncesDone + 1;
            next.hitIds = new List<int>(hitIds);
            next.Launch(attacker, impactPos, nextTarget, nextTarget, ProjectileHitFlags.IntendedTarget,
                preventFriendlyFire: true, equipment: (attacker as Pawn)?.equipment?.Primary);
            if (weapon != null) next.equipmentDef = weapon;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stealthStrike, "rcGildedStealth");
            Scribe_Values.Look(ref bouncesDone, "rcGildedBounces");
            Scribe_Values.Look(ref age, "rcGildedAge");
            Scribe_Collections.Look(ref hitIds, "rcGildedHitIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIds ??= new List<int>();
        }
    }
}
