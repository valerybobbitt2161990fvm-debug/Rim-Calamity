using System;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // 1.7 原生 GLSL 弹幕特效：恶魔镰刀与火焰小鬼燃烧球均由 Shader 程序化绘制，不依赖静态贴图
    [StaticConstructorOnStartup]
    internal static class UnderworldProjectileFx
    {
        private static readonly MaterialPropertyBlock Properties = new();
        private static readonly Material ShaderMaterial = LoadMaterial();
        private static readonly Material FallbackScythe = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.76f, .24f, .96f, .92f));
        private static readonly Material FallbackFire = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .44f, .10f, .92f));

        private static Material LoadMaterial()
        {
            Shader shader = DefDatabase<ShaderDef>.GetNamedSilentFail("RC_UnderworldProjectileFx")?.Shader;
            if (shader != null) return new Material(shader) { name = "RC_UnderworldProjectileFx" };
            Log.Warning("[RimCalamity] Underworld projectile shader unavailable, falling back to solid disc.");
            return null;
        }

        internal static void DrawDemonScythe(Vector3 pos, float seconds, float speedFactor, float spinRad, float scale)
        {
            pos.y = AltitudeLayer.Projectile.AltitudeFor() + .03f;
            if (ShaderMaterial == null)
            {
                EyeDrawing.Disc(pos, scale * .34f, scale * .34f, FallbackScythe);
                return;
            }
            Properties.SetColor(ShaderPropertyIDs.Color, Color.white);
            Properties.SetVector("_UnderworldFx", new Vector4(seconds, 0f, speedFactor, spinRad));
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(scale, 1f, scale)),
                ShaderMaterial, 0, null, 0, Properties);
        }

        internal static void DrawBurningSphere(Vector3 pos, float seconds, float scale)
        {
            pos.y = AltitudeLayer.Projectile.AltitudeFor() + .03f;
            if (ShaderMaterial == null)
            {
                EyeDrawing.Disc(pos, scale * .32f, scale * .32f, FallbackFire);
                return;
            }
            Properties.SetColor(ShaderPropertyIDs.Color, Color.white);
            Properties.SetVector("_UnderworldFx", new Vector4(seconds, 1f, 1f, 0f));
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(scale, 1f, scale)),
                ShaderMaterial, 0, null, 0, Properties);
        }
    }

    // 火焰小鬼穿墙燃烧球：纯 Shader 绘制，可穿透岩壁，仍会被原生护盾拦截
    public sealed class UnderworldBurningSphere : AstralShieldBullet
    {
        private int ageTicks;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        public void Fire(Pawn caster, Pawn target)
        {
            Vector3 start = caster.DrawPos.Yto0();
            Vector3 ray = (target.DrawPos.Yto0() - start).normalized;
            if (ray.sqrMagnitude < .001f) ray = Vector3.forward;
            float range = 28f;
            if (ray.x > .001f) range = Math.Min(range, (Map.Size.x - .4f - start.x) / ray.x);
            if (ray.x < -.001f) range = Math.Min(range, (.4f - start.x) / ray.x);
            if (ray.z > .001f) range = Math.Min(range, (Map.Size.z - .4f - start.z) / ray.z);
            if (ray.z < -.001f) range = Math.Min(range, (.4f - start.z) / ray.z);
            Vector3 end = start + ray * Math.Max(1f, range);
            Launch(caster, start, end.ToIntVec3(), target, ProjectileHitFlags.None, preventFriendlyFire: true);
            origin = start;
            destination = end;
            lifetime = ticksToImpact = Math.Max(1, Mathf.CeilToInt(StartingTicksToImpact));
        }

        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++)
            {
                ageTicks++;
                Vector3 from = ExactPosition;
                base.TickInterval(1);
                if (!Spawned) return;
                Vector3 end = ExactPosition;
                if (ageTicks % 6 == 0 && !Position.Fogged(Map))
                    FleckMaker.ThrowMicroSparks(end, Map);
                int samples = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(from, end) / .25f));
                for (int j = 0; j <= samples && Spawned; j++)
                {
                    IntVec3 cell = Vector3.Lerp(from, end, j / (float)samples).ToIntVec3();
                    if (!cell.InBounds(Map)) { Destroy(); return; }
                    foreach (Pawn pawn in cell.GetThingList(Map).OfType<Pawn>().ToArray())
                    {
                        if (pawn.Dead || pawn.Downed || launcher == null || !launcher.HostileTo(pawn)) continue;
                        Position = cell;
                        HitPawn(pawn);
                        return;
                    }
                }
            }
        }

        private void HitPawn(Pawn pawn)
        {
            base.Impact(pawn);
            if (!pawn.Destroyed && !pawn.Dead && Rand.Chance(.35f) && pawn.GetStatValue(StatDefOf.Flammability) > .01f)
                pawn.TryAttachFire(.18f, launcher);
        }

        protected override void ImpactSomething() => base.Impact(null);

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            float seconds = (Find.TickManager.TicksGame + thingIDNumber * 7) / 60f;
            UnderworldProjectileFx.DrawBurningSphere(ExactPosition, seconds, .92f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ageTicks, "rcUwSphereAge");
        }
    }

    // 恶魔先慢后快加速旋转魔镰：纯 Shader 绘制，先在恶魔身旁凝聚悬停，三枚齐聚后再依次加速发射
    public sealed class UnderworldDemonScythe : AstralShieldBullet
    {
        private const int MaxLifeTicks = 180;
        private const float InitialSpeed = 1.6f;
        private const float MaxSpeed = 12.0f;
        private Vector3 exactPos;
        private Vector3 velocityDir = Vector3.forward;
        private Vector3 hoverOffset;
        private UnderworldMonster hoverOwner;
        private int ageTicks, hoverAge;
        private float spinAngle;
        private bool hovering, customLaunched;

        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public bool IsHovering => hovering;
        public override Vector3 ExactPosition => hovering || customLaunched ? exactPos : base.ExactPosition;

        public void BeginHover(UnderworldMonster owner, Vector3 localOffset)
        {
            hoverOwner = owner;
            hoverOffset = localOffset;
            hovering = true;
            customLaunched = false;
            hoverAge = 0;
            ageTicks = 0;
            launcher = owner;
            exactPos = ComputeHoverPos(false);
            lifetime = ticksToImpact = MaxLifeTicks;
            IntVec3 cell = exactPos.ToIntVec3();
            if (cell.InBounds(Map) && Position != cell) Position = cell;
        }

        public void Release(Pawn target, float spreadDeg = 0f)
        {
            if (hoverOwner == null || !hoverOwner.Spawned || hoverOwner.Dead || Map == null) { Destroy(); return; }
            Vector3 start = ComputeHoverPos(false);
            Vector3 dir = target is { Spawned: true, Dead: false }
                ? (target.DrawPos.Yto0() - start).normalized
                : hoverOwner.AimDirection;
            if (dir.sqrMagnitude < .001f) dir = Vector3.forward;
            if (Mathf.Abs(spreadDeg) > .01f) dir = (Quaternion.AngleAxis(spreadDeg, Vector3.up) * dir).normalized;

            Vector3 far = start + dir * 28f;
            IntVec3 farCell = new IntVec3(
                Mathf.Clamp(Mathf.RoundToInt(far.x), 0, Map.Size.x - 1),
                0,
                Mathf.Clamp(Mathf.RoundToInt(far.z), 0, Map.Size.z - 1));
            hovering = false;
            Launch(hoverOwner, start, farCell, target, ProjectileHitFlags.None, preventFriendlyFire: true);
            origin = start;
            destination = far;
            exactPos = start;
            velocityDir = dir;
            ageTicks = 0;
            customLaunched = true;
            lifetime = ticksToImpact = MaxLifeTicks;
        }

        public void Fire(Pawn caster, Pawn target, float spreadDeg = 0f)
        {
            Vector3 start = caster.DrawPos.Yto0();
            Vector3 dir = (target.DrawPos.Yto0() - start).normalized;
            if (dir.sqrMagnitude < .001f) dir = Vector3.forward;
            if (Mathf.Abs(spreadDeg) > .01f) dir = (Quaternion.AngleAxis(spreadDeg, Vector3.up) * dir).normalized;

            Vector3 far = start + dir * 28f;
            IntVec3 farCell = new IntVec3(
                Mathf.Clamp(Mathf.RoundToInt(far.x), 0, Map.Size.x - 1),
                0,
                Mathf.Clamp(Mathf.RoundToInt(far.z), 0, Map.Size.z - 1));
            hovering = false;
            Launch(caster, start, farCell, target, ProjectileHitFlags.None, preventFriendlyFire: true);
            origin = start;
            destination = far;
            exactPos = start;
            velocityDir = dir;
            ageTicks = 0;
            customLaunched = true;
            lifetime = ticksToImpact = MaxLifeTicks;
        }

        private Vector3 ComputeHoverPos(bool visual)
        {
            if (hoverOwner == null || !hoverOwner.Spawned || Map == null) return exactPos;
            Vector3 anchor = visual ? hoverOwner.VisualFlightPosition : hoverOwner.DrawPos.Yto0();
            Vector3 fwd = hoverOwner.AimDirection;
            if (fwd.sqrMagnitude < .001f) fwd = Vector3.forward;
            fwd = fwd.Yto0().normalized;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            Vector3 pos = anchor + right * hoverOffset.x + fwd * hoverOffset.z;
            pos.x = Mathf.Clamp(pos.x, .8f, Map.Size.x - .8f);
            pos.z = Mathf.Clamp(pos.z, .8f, Map.Size.z - .8f);
            pos.y = 0f;
            return pos;
        }

        private float CurrentSpeed()
        {
            float ramp = Mathf.Clamp01((ageTicks - 12f) / 56f);
            return Mathf.Lerp(InitialSpeed, MaxSpeed, ramp * ramp);
        }

        protected override void TickInterval(int delta)
        {
            if (hovering)
            {
                if (hoverOwner == null || !hoverOwner.Spawned || hoverOwner.Dead || hoverOwner.Map != Map)
                {
                    Destroy();
                    return;
                }
                hoverAge += delta;
                spinAngle += .14f * delta;
                exactPos = ComputeHoverPos(false);
                IntVec3 cell = exactPos.ToIntVec3();
                if (cell.InBounds(Map) && Position != cell) Position = cell;
                return;
            }
            if (!customLaunched) { base.TickInterval(delta); return; }
            for (int i = 0; i < delta && Spawned; i++)
            {
                ageTicks++;
                if (ageTicks > MaxLifeTicks) { Destroy(); return; }
                float speed = CurrentSpeed();
                spinAngle += (.14f + (speed / MaxSpeed) * .30f);
                Vector3 from = exactPos;
                Vector3 next = exactPos + velocityDir * (speed / 60f);
                if (RaceBossIntegration.HasShields?.Invoke(Map) == true && RaceBossIntegration.Intercept(this, from, next)) return;
                IntVec3 nextCell = next.ToIntVec3();
                if (!nextCell.InBounds(Map)) { Destroy(); return; }

                int samples = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(from, next) / .25f));
                for (int j = 0; j <= samples && Spawned; j++)
                {
                    Vector3 sample = Vector3.Lerp(from, next, j / (float)samples);
                    IntVec3 cell = sample.ToIntVec3();
                    if (!cell.InBounds(Map)) { Destroy(); return; }
                    if (cell.Filled(Map) && cell.GetEdifice(Map) is Building wall && wall.def.Fillage == FillCategory.Full)
                    {
                        exactPos = sample;
                        Position = cell;
                        base.Impact(wall);
                        return;
                    }
                    foreach (Pawn pawn in cell.GetThingList(Map).OfType<Pawn>().ToArray())
                    {
                        if (pawn.Dead || pawn.Downed || launcher == null || !launcher.HostileTo(pawn)) continue;
                        exactPos = sample;
                        Position = cell;
                        base.Impact(pawn);
                        return;
                    }
                }
                exactPos = next;
                if (Position != nextCell) Position = nextCell;
            }
        }

        protected override void ImpactSomething() => base.Impact(null);

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            float seconds = (Find.TickManager.TicksGame + thingIDNumber * 11) / 60f;
            if (hovering)
            {
                float grow = Mathf.Lerp(.32f, 1.04f, Mathf.Clamp01(hoverAge / 14f));
                Vector3 hoverPos = ComputeHoverPos(true);
                hoverPos.z += Mathf.Sin(seconds * 5.2f + thingIDNumber) * .06f;
                UnderworldProjectileFx.DrawDemonScythe(hoverPos, seconds, .16f, spinAngle, 1.12f * grow);
                return;
            }
            float speedFactor = Mathf.Clamp01((CurrentSpeed() - InitialSpeed) / (MaxSpeed - InitialSpeed));
            UnderworldProjectileFx.DrawDemonScythe(ExactPosition, seconds, .18f + speedFactor * .82f, spinAngle, 1.15f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref exactPos, "rcScythePos");
            Scribe_Values.Look(ref velocityDir, "rcScytheDir", Vector3.forward);
            Scribe_Values.Look(ref hoverOffset, "rcScytheHoverOff");
            Scribe_References.Look(ref hoverOwner, "rcScytheOwner");
            Scribe_Values.Look(ref ageTicks, "rcScytheAge");
            Scribe_Values.Look(ref hoverAge, "rcScytheHoverAge");
            Scribe_Values.Look(ref spinAngle, "rcScytheSpin");
            Scribe_Values.Look(ref hovering, "rcScytheHovering");
            Scribe_Values.Look(ref customLaunched, "rcScytheLaunched");
        }
    }

    // 噬魂者硫火飞镖：命中附加硫火焚烧持续灼烧
    public sealed class UnderworldBrimstoneDart : AstralShieldBullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            base.Impact(hitThing, blockedByShield);
            if (!blockedByShield && hitThing is Pawn pawn && !pawn.Dead && !pawn.Destroyed && pawn is not UnderworldMonster)
                UnderworldDebuffs.ApplyBrimstoneFlames(pawn, 240);
        }
    }

    public sealed class HediffCompProperties_BrimstoneFlames : HediffCompProperties
    {
        public int tickInterval = 30;
        public float burnDamage = 1.6f;
        public HediffCompProperties_BrimstoneFlames() => compClass = typeof(HediffComp_BrimstoneFlames);
    }

    public sealed class HediffComp_BrimstoneFlames : HediffComp
    {
        private HediffCompProperties_BrimstoneFlames Props => (HediffCompProperties_BrimstoneFlames)props;

        public override void CompPostTick(ref float severityAdjustment)
        {
            base.CompPostTick(ref severityAdjustment);
            if (Pawn == null || !Pawn.Spawned || Pawn.Dead || !Pawn.IsHashIntervalTick(Props.tickInterval)) return;
            Pawn.TakeDamage(new DamageInfo(DamageDefOf.Burn, Props.burnDamage, .10f));
            if (!Pawn.Position.Fogged(Pawn.Map)) FleckMaker.ThrowMicroSparks(Pawn.DrawPos, Pawn.Map);
        }
    }

    internal static class UnderworldDebuffs
    {
        internal static void ApplyBrimstoneFlames(Pawn victim, int ticks)
        {
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail("RC_BrimstoneFlames");
            if (def == null || victim?.health?.hediffSet == null) return;
            Hediff hediff = victim.health.hediffSet.GetFirstHediffOfDef(def) ?? victim.health.AddHediff(def);
            var disappears = hediff?.TryGetComp<HediffComp_Disappears>();
            if (disappears != null) disappears.ticksToDisappear = Math.Max(disappears.ticksToDisappear, ticks);
        }
    }
}
