using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Apparel_RottenBrain : Apparel
    {
        private const int CooldownTicks = 12 * 60;
        private int readyTick;

        internal bool Ready(int now) => now >= readyTick;

        internal void StartCooldown(int now) => readyTick = now + CooldownTicks;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref readyTick, "rottenBrainReadyTick");
        }
    }

    [StaticConstructorOnStartup]
    internal static class RottenBrainRuntime
    {
        private const string AccessoryDefName = "RC_RottenBrain";

        static RottenBrainRuntime()
        {
            new Harmony("cross.rimcalamity.rottenBrain").Patch(
                AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.PostApplyDamage),
                    new[] { typeof(DamageInfo), typeof(float) }),
                postfix: new HarmonyMethod(typeof(RottenBrainRuntime), nameof(Retaliate)));
        }

        private static void Retaliate(DamageInfo __0, float __1, Pawn ___pawn)
        {
            if (!(__1 > 0f) || ___pawn is not { Spawned: true, Dead: false } ||
                ___pawn.apparel == null || __0.Weapon?.defName == AccessoryDefName ||
                __0.Instigator is not { Spawned: true } attacker || attacker == ___pawn ||
                attacker.Map != ___pawn.Map || !___pawn.HostileTo(attacker)) return;

            int now = Find.TickManager.TicksGame;
            var worn = ___pawn.apparel.WornApparel;
            Apparel_RottenBrain source = null;
            foreach (Apparel apparel in worn)
            {
                if (apparel is not Apparel_RottenBrain brain) continue;
                if (!brain.Ready(now)) return;
                source ??= brain;
            }
            if (source == null || !RottenBrainSwampEye.TrySummon(___pawn, source, attacker, now)) return;

            // Accessories supplied by another mod can permit multiple copies in this slot.
            foreach (Apparel apparel in worn)
                if (apparel is Apparel_RottenBrain brain) brain.StartCooldown(now);
        }
    }

    public sealed class RottenBrainSwampEye : Thing
    {
        private const int LifetimeTicks = 5 * 60;
        private const int RainInterval = 60;
        private const int FirstRainDelay = 30;
        private const float Radius = 1.65f;
        private const float Height = 1.35f;
        private static readonly Color RainTint = new(.62f, .31f, .91f, .88f);

        private Pawn owner;
        private Apparel_RottenBrain source;
        private Thing attacker;
        private int expiresAt;
        private int nextRainAt;

        internal static bool TrySummon(Pawn owner, Apparel_RottenBrain source, Thing attacker, int now)
        {
            Map map = owner.Map;
            IntVec3 cell = attacker.Position;
            if (!CrimsonRodCloud.Open(cell, map))
            {
                cell = IntVec3.Invalid;
                foreach (IntVec3 nearby in GenRadial.RadialCellsAround(attacker.Position, Radius, false))
                {
                    if (!CrimsonRodCloud.Open(nearby, map)) continue;
                    cell = nearby;
                    break;
                }
            }
            if (!cell.IsValid) return false;

            var eye = (RottenBrainSwampEye)ThingMaker.MakeThing(
                DefDatabase<ThingDef>.GetNamed("RC_RottenBrainSwampEye"));
            eye.owner = owner;
            eye.source = source;
            eye.attacker = attacker;
            eye.expiresAt = now + LifetimeTicks;
            eye.nextRainAt = now + FirstRainDelay;
            GenSpawn.Spawn(eye, cell, map);
            return eye.Spawned;
        }

        protected override void Tick()
        {
            int now = Find.TickManager.TicksGame;
            if (now >= expiresAt || owner is not { Spawned: true, Dead: false } ||
                owner.Map != Map || source?.Wearer != owner || !CrimsonRodCloud.Open(Position, Map))
            {
                Destroy();
                return;
            }

            if (now < nextRainAt) return;
            nextRainAt = now + RainInterval;
            Rain();
        }

        private bool CanHit(Thing thing) =>
            thing is { Spawned: true } && thing.Map == Map && thing != owner &&
            thing is not Pawn { Dead: true } && owner.HostileTo(thing) &&
            (thing.Position - Position).LengthHorizontalSquared <= Radius * Radius &&
            (thing.Position == Position || GenSight.LineOfSight(Position, thing.Position, Map, true));

        private void Rain()
        {
            Thing target = CanHit(attacker) ? attacker : null;
            if (target == null)
            {
                int closest = int.MaxValue;
                foreach (Thing thing in GenRadial.RadialDistinctThingsAround(Position, Map, Radius, useCenter: true))
                {
                    if (thing is not Pawn || !CanHit(thing)) continue;
                    int distance = (thing.Position - Position).LengthHorizontalSquared;
                    if (distance >= closest) continue;
                    target = thing;
                    closest = distance;
                }
            }
            if (target == null) return;

            var damage = new DamageInfo(DamageDefOf.Cut, 4f, .12f, -1f, owner, weapon: source.def);
            if (target.TakeDamage(damage).totalDamageDealt > 0f && target is Pawn pawn)
                EvilWeaponStatus.ApplyBrainRot(pawn, owner, source.def);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (Map == null || Position.Fogged(Map)) return;
            int age = Find.TickManager.TicksGame - (expiresAt - LifetimeTicks);
            float height = Height + .09f * Mathf.Sin(age * .14f);
            Graphic.Draw(drawLoc + Vector3.forward * height, Rot4.North, this);

            Material rain = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, RainTint);
            for (int i = 0; i < 6; i++)
            {
                int cycle = 15 + i % 3 * 3;
                int phase = age + i * 7;
                float descent = phase % cycle / (float)cycle;
                float x = (Mathf.Repeat(i * .618034f + phase / cycle * .381966f, 1f) - .5f) * 1.58f;
                Vector3 point = drawLoc + new Vector3(x, -.006f, height * (1f - descent) - .16f);
                Graphics.DrawMesh(MeshPool.plane10,
                    Matrix4x4.TRS(point, Quaternion.identity, new Vector3(.052f, 1f, .19f + .14f * descent)), rain, 0);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "owner");
            Scribe_References.Look(ref source, "source");
            Scribe_References.Look(ref attacker, "attacker");
            Scribe_Values.Look(ref expiresAt, "expiresAt");
            Scribe_Values.Look(ref nextRainAt, "nextRainAt");
        }
    }
}
