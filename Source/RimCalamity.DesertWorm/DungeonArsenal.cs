using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Blocking the displacement or stagger leaves health damage, stun and voluntary jumps intact.
    [StaticConstructorOnStartup]
    internal static class CobaltShieldStability
    {
        static CobaltShieldStability()
        {
            var harmony = new Harmony("cross.rimcalamity.cobaltShield");
            harmony.Patch(AccessTools.Method(typeof(StaggerHandler), nameof(StaggerHandler.StaggerFor)),
                prefix: new HarmonyMethod(typeof(CobaltShieldStability), nameof(AllowStagger)));
            harmony.Patch(AccessTools.Method(typeof(Crabulon), "KnockAway"),
                prefix: new HarmonyMethod(typeof(CobaltShieldStability), nameof(AllowKnockback)));
        }

        private static bool WearingShield(Pawn pawn)
        {
            var garments = pawn?.apparel?.WornApparel;
            if (garments == null) return false;
            foreach (Apparel item in garments)
                if (!item.Destroyed && item.Wearer == pawn && (item.def.defName == "RC_CobaltShield" ||
                    item.def.GetModExtension<BasicAccessorySettings>()?.stableShield == true)) return true;
            return false;
        }
        private static bool AllowStagger(Pawn ___parent) => !WearingShield(___parent);
        private static bool AllowKnockback(Pawn pawn) => !WearingShield(pawn);
    }

    public sealed class DungeonPiranhaBullet : AstralShieldBullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            var victim = hitThing as Pawn;
            Map map = Map;
            bool attach = !blockedByShield && FungalSpores.ValidTarget(victim, launcher, map);
            base.Impact(hitThing, blockedByShield);
            if (attach && FungalSpores.ValidTarget(victim, launcher, map))
                DungeonPiranhaLatch.Attach(victim, launcher, equipmentDef);
        }
    }

    public sealed class DungeonPiranhaLatch : Thing
    {
        private Pawn victim;
        private Thing shooter;
        private ThingDef weapon;
        private int bites, nextBite;

        internal static void Attach(Pawn target, Thing owner, ThingDef weaponDef)
        {
            var def = DefDatabase<ThingDef>.GetNamed("RC_PiranhaLatch");
            var fish = (DungeonPiranhaLatch)ThingMaker.MakeThing(def);
            fish.victim = target;
            fish.shooter = owner;
            fish.weapon = weaponDef;
            fish.nextBite = Find.TickManager.TicksGame + 30;
            GenSpawn.Spawn(fish, target.Position, target.Map);
        }

        protected override void Tick()
        {
            if (!FungalSpores.ValidTarget(victim, shooter, Map) || shooter?.Map != Map)
            { Destroy(); return; }
            if (Position != victim.Position) Position = victim.Position;
            if (Find.TickManager.TicksGame < nextBite) return;
            nextBite += 30;
            victim.TakeDamage(new DamageInfo(DamageDefOf.Bite, 4f, .19f, -1f, shooter, weapon: weapon));
            if (++bites >= 4) Destroy();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (victim?.Spawned != true) return;
            Vector3 pos = victim.DrawPos + new Vector3(.22f, 0f, .12f);
            pos.y = def.Altitude;
            float angle = Mathf.Sin(Find.TickManager.TicksGame * .21f) * 18f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.Euler(0f, angle, 0f),
                new Vector3(.55f, 1f, .55f)), Graphic.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref victim, "latchedPawn");
            Scribe_References.Look(ref shooter, "piranhaShooter");
            Scribe_Defs.Look(ref weapon, "piranhaWeapon");
            Scribe_Values.Look(ref bites, "bites");
            Scribe_Values.Look(ref nextBite, "nextBite");
        }
    }

    internal static class DungeonThrownDrawing
    {
        // Sprite bearings are measured clockwise from the top of the source image.
        internal static void Draw(Projectile shot, Vector3 flight, float spriteBearing)
        {
            Vector2 size = shot.def.graphicData.drawSize;
            float heading = Mathf.Atan2(flight.x, flight.z) * Mathf.Rad2Deg;
            EyeDrawing.Draw(shot.ExactPosition, shot.Graphic.MatSingle, size.x, size.y, heading - spriteBearing);
        }
    }

    public sealed class DungeonScourgeBullet : AerialiteThrownShot
    {
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
            => DungeonThrownDrawing.Draw(this, Heading, 45f);

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 heading = Heading;
            Vector3 point = AerialiteShots.ImpactPoint(map, ExactPosition.Yto0(), heading);
            base.Impact(hitThing, blockedByShield);
            if (blockedByShield) return;
            Pawn target = AerialiteShots.Nearest(map, point, launcher, 8.8f);
            for (int i = -1; i <= 1; ++i)
            {
                Vector3 dir = Quaternion.AngleAxis(i * 43f, Vector3.up) * heading;
                AerialiteShots.Launch("RC_ScourgeEaterShot", map, point, dir, launcher, equipmentDef, equipmentQuality,
                    target, target != null ? 1.3f : 5.5f, target != null);
            }
        }
    }

    public sealed class DungeonStardiskBullet : AerialiteThrownShot
    {
        internal bool stealthStrike;
        private int rainBolts;

        // 堕天星盘潜伏打击（原灾 Wiki）：飞行途中持续降下追踪星辉能量弹，落地炸出双倍星光裂片
        protected override void InFlight()
        {
            if (!stealthStrike || rainBolts >= 7 || flightAge < (rainBolts + 1) * 5) return;
            Vector3 point = ExactPosition.Yto0();
            Pawn victim = AerialiteShots.Nearest(Map, point, launcher, 10f);
            Vector3 dir = victim != null ? (victim.DrawPos.Yto0() - point).normalized : Heading;
            AerialiteShots.Launch("RC_AstralSplinterShot", Map, point, dir,
                launcher, equipmentDef, equipmentQuality, victim, victim != null ? 1.4f : 7f, victim != null);
            rainBolts++;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            float t = Mathf.Clamp01(flightAge / (float)Math.Max(1, initialTicks));
            var pos = ExactPosition + Vector3.forward * (1.8f * Mathf.Sin(t * Mathf.PI));
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.Euler(0f, flightAge * 19f, 0f),
                new Vector3(1.07f, 1f, 1.07f)), Graphic.MatSingle, 0);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 heading = Heading;
            Vector3 point = AerialiteShots.ImpactPoint(map, ExactPosition.Yto0(), heading);
            base.Impact(hitThing, blockedByShield);
            if (blockedByShield) return;
            int count = stealthStrike ? 10 : 5;
            float step = 360f / count;
            for (int i = 0; i < count; i++)
                AerialiteShots.Launch("RC_AstralSplinterShot", map, point, Quaternion.AngleAxis(i * step, Vector3.up) * heading,
                    launcher, equipmentDef, equipmentQuality, null, stealthStrike ? 8f : 6.5f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stealthStrike, "stardiskStealthStrike");
            Scribe_Values.Look(ref rainBolts, "stardiskRainBolts");
        }
    }

    public class DungeonVampireKnife : AstralShieldBullet
    {
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
            => DungeonThrownDrawing.Draw(this, destination - origin, 90f);

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            var victim = hitThing as Pawn;
            var owner = launcher as Pawn;
            bool canHeal = !blockedByShield && owner?.health != null && !owner.Dead && owner.Map == Map &&
                FungalSpores.ValidTarget(victim, launcher, Map) && victim.RaceProps.IsFlesh;
            // A native hit can be entirely deflected. Heal only from the damage this hit actually inflicted.
            float before = canHeal ? InjuryTotal(victim) : 0f;
            base.Impact(hitThing, blockedByShield);
            if (!canHeal) return;
            float amount = Mathf.Min(1.5f, (InjuryTotal(victim) - before) * .15f);
            if (amount <= 0f) return;
            var wound = owner.health.hediffSet.hediffs.OfType<Hediff_Injury>()
                .Where(h => !h.IsPermanent()).OrderByDescending(h => h.Severity).FirstOrDefault();
            wound?.Heal(amount);
        }
        private static float InjuryTotal(Pawn p) => p.health.hediffSet.hediffs.OfType<Hediff_Injury>().Sum(h => h.Severity);
    }

    public sealed class DungeonKnifeVolley : DungeonVampireKnife
    {
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            Vector3 actual = (destination - this.origin).Yto0();
            if (actual.sqrMagnitude < .01f) return;
            var projectile = DefDatabase<ThingDef>.GetNamed("RC_VampireSideKnifeShot");
            foreach (int side in new[] { -1, 1 })
            {
                Vector3 direction = Quaternion.AngleAxis(side * 7f, Vector3.up) * actual.normalized;
                Vector3 end = AerialiteShots.ClearEndpoint(Map, this.origin.Yto0(), direction, Mathf.Clamp(actual.magnitude + 1f, 1.2f, 18f));
                if (end.ToIntVec3() == Position) continue;
                var knife = (Projectile)GenSpawn.Spawn(projectile, Position, Map);
                var aim = new LocalTargetInfo(end.ToIntVec3());
                knife.Launch(launcher, this.origin, aim, aim, ProjectileHitFlags.NonTargetPawns | ProjectileHitFlags.NonTargetWorld, true, equipment);
            }
        }
    }
}
