using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    public sealed class Apparel_BrainOfConfusion : Apparel
    {
        internal const float DodgeChance = .5f;
        internal const int HasteTicks = 180;
        internal const int CooldownTicks = 300;
        private const int OrbitTicks = 144;
        private const int BurstTicks = 24;
        private const float Turn = 2f * Mathf.PI;
        private int readyTick;

        internal bool TryDodge(Pawn pawn, int now)
        {
            if (now < readyTick || Destroyed || Wearer != pawn || !Rand.Chance(DodgeChance)) return false;

            readyTick = now + CooldownTicks;
            HediffDef hasteDef = DefDatabase<HediffDef>.GetNamed("RC_ConfusionBrainHaste");
            Hediff haste = pawn.health.hediffSet.GetFirstHediffOfDef(hasteDef);
            if (haste == null)
            {
                haste = HediffMaker.MakeHediff(hasteDef, pawn);
                pawn.health.AddHediff(haste);
            }
            if (haste.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears duration)
                duration.ticksToDisappear = HasteTicks;
            return true;
        }

        public override void DrawWornExtras()
        {
            base.DrawWornExtras();
            Pawn wearer = Wearer;
            if (wearer?.Spawned != true || wearer.Dead || wearer.Position.Fogged(wearer.Map)) return;

            int now = Find.TickManager.TicksGame;
            int age = CooldownTicks - (readyTick - now);
            bool active = age >= 0 && age < HasteTicks;
            // Two extra revolutions during haste let the phase match the idle orbit afterward.
            float phase = ((now % OrbitTicks + wearer.thingIDNumber % OrbitTicks) / (float)OrbitTicks) * Turn;
            float angle = phase + (active ? 2f * Turn * age / HasteTicks : 0f);
            float depth = Mathf.Cos(angle);
            Vector3 center = wearer.DrawPos;
            center.y = AltitudeLayer.PawnState.AltitudeFor() + .015f;
            float spread = active ? Mathf.Lerp(1f, 1.28f, Mathf.Clamp01(age / 10f)) : 1f;
            Vector3 point = center + OrbitOffset(angle) * spread;
            float size = (active ? .65f : now < readyTick ? .41f : .47f) - depth * .045f;
            if (active) DrawActiveOrbit(center, angle, spread, age);
            var pose = Matrix4x4.TRS(point, Quaternion.Euler(0f, Mathf.Sin(angle) * 16f, 0f),
                new Vector3(size, 1f, size));
            Graphics.DrawMesh(MeshPool.plane10, pose, Graphic.MatSingle, 0);
        }

        private static Vector3 OrbitOffset(float angle) =>
            new Vector3(Mathf.Sin(angle) * .74f, 0f, Mathf.Cos(angle) * .43f);

        private static void DrawActiveOrbit(Vector3 center, float angle, float spread, int age)
        {
            Material trail = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.8f, .49f, 1f, .68f));
            for (int i = 1; i <= 3; i++)
            {
                float behind = angle - i * .26f;
                Vector3 point = center + OrbitOffset(behind) * spread;
                float size = .15f - i * .025f;
                DrawShard(point, behind * Mathf.Rad2Deg + 55f, size, trail);
            }

            if (age >= BurstTicks) return;
            float progress = age / (float)BurstTicks;
            Material glass = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .77f, .95f, .92f));
            for (int i = 0; i < 7; i++)
            {
                float direction = i * Turn / 7f;
                float radius = .37f + progress * (1.05f + (i % 2) * .25f);
                Vector3 point = center + new Vector3(Mathf.Sin(direction) * radius, .01f, Mathf.Cos(direction) * radius);
                DrawShard(point, direction * Mathf.Rad2Deg + progress * 80f, .28f * (1f - progress), i % 2 == 0 ? glass : trail);
            }
        }

        private static void DrawShard(Vector3 point, float angle, float size, Material material)
        {
            var pose = Matrix4x4.TRS(point, Quaternion.Euler(0f, angle, 0f), new Vector3(size * .38f, 1f, size));
            Graphics.DrawMesh(MeshPool.plane10, pose, material, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyTick, "brainOfConfusionReadyTick");
        }
    }

    [StaticConstructorOnStartup]
    internal static class BrainOfConfusionRuntime
    {
        static BrainOfConfusionRuntime()
        {
            new Harmony("cross.rimcalamity.brainOfConfusion").Patch(
                AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.PreApplyDamage)),
                prefix: new HarmonyMethod(typeof(BrainOfConfusionRuntime), nameof(TryDodgeDamage)));
        }

        private static bool TryDodgeDamage(DamageInfo dinfo, ref bool absorbed, Pawn ___pawn)
        {
            if (!(dinfo.Amount > 0f) || ___pawn?.apparel == null) return true;
            var worn = ___pawn.apparel.WornApparel;
            for (int i = 0; i < worn.Count; i++)
            {
                if (worn[i] is not Apparel_BrainOfConfusion brain || brain.Destroyed || brain.Wearer != ___pawn)
                    continue;
                // One roll per incoming hit, even if a mod allows stacking the same accessory.
                if (!brain.TryDodge(___pawn, Find.TickManager.TicksGame)) return true;
                absorbed = true;
                if (___pawn.Spawned && ___pawn.Map == Find.CurrentMap)
                    DefDatabase<SoundDef>.GetNamedSilentFail("GestatorGlassShattered")?.PlayOneShot(new TargetInfo(___pawn.Position, ___pawn.Map));
                return false;
            }
            return true;
        }
    }
}
