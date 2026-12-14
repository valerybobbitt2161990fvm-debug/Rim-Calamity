using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Apparel_FungalClump : Apparel
    {
        private const float Range = 12f;
        private const float Damage = 4f;
        private const float HealFraction = .30f;
        private const int AttachTicks = 21;
        private const int PulseTicks = 120;
        private const int SearchTicks = 30;
        private const int CheckTicks = 10;
        private static readonly Color TetherColor = new Color(.32f, .82f, .94f, .27f);
        private static readonly Color PulseColor = new Color(.74f, 1f, .87f, .94f);

        private Pawn attached;
        private int attachedAt;
        private int nextPulseAt;
        private int nextCheckAt;
        private int lastDrainAt = -1000;

        internal void UpdateClump(Pawn wearer)
        {
            if (Destroyed || Wearer != wearer || !CanAttack(wearer))
            {
                attached = null;
                return;
            }

            int now = Find.TickManager.TicksGame;
            if (now < nextCheckAt && (attached == null || now < nextPulseAt)) return;

            if (!ValidTarget(wearer, attached))
            {
                attached = FindTarget(wearer);
                nextCheckAt = now + SearchTicks;
                if (attached == null) return;
                attachedAt = now;
                nextPulseAt = Mathf.Max(nextPulseAt, now + AttachTicks);
                lastDrainAt = -1000;
                return;
            }

            nextCheckAt = now + CheckTicks;
            if (now < nextPulseAt) return;
            nextPulseAt = now + PulseTicks;
            Pawn victim = attached;
            var damage = new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_FungalClumpDrain"), Damage, .08f, -1f,
                wearer, weapon: def, hitPart: null);
            damage.SetBodyRegion(BodyPartHeight.Undefined, BodyPartDepth.Outside);
            damage.SetAllowDamagePropagation(false);
            float inflicted = victim.TakeDamage(damage).totalDamageDealt;
            if (victim.Dead || victim.Destroyed || victim.Downed) attached = null;
            if (!float.IsFinite(inflicted) || inflicted <= 0f || Wearer != wearer || !CanAttack(wearer)) return;

            lastDrainAt = now;
            HealInjury(wearer, Mathf.Min(Damage, inflicted) * HealFraction);
        }

        private static bool CanAttack(Pawn wearer) => wearer is { Spawned: true, Dead: false, Downed: false } &&
            wearer.Faction != null && wearer.Awake() && !wearer.WorkTagIsDisabled(WorkTags.Violent);

        private static bool InRange(Pawn wearer, Pawn target) =>
            wearer.Position.DistanceToSquared(target.Position) <= Range * Range;

        private static bool ValidTarget(Pawn wearer, Pawn target) =>
            target is not EvilBrainDecoy && AmidiasPrismProjectile.ValidTarget(target, wearer, wearer.Map) &&
            InRange(wearer, target) && GenHostility.IsActiveThreatTo(target, wearer.Faction, false, false) &&
            GenSight.LineOfSight(wearer.Position, target.Position, wearer.Map);

        private static Pawn FindTarget(Pawn wearer)
        {
            Pawn best = null;
            float closest = Range * Range;
            foreach (Pawn pawn in wearer.Map.mapPawns.AllPawnsSpawned)
            {
                int distance = wearer.Position.DistanceToSquared(pawn.Position);
                if (distance > closest || !ValidTarget(wearer, pawn)) continue;
                best = pawn;
                closest = distance;
            }
            return best;
        }

        private static void HealInjury(Pawn wearer, float amount)
        {
            Hediff_Injury wound = null;
            var set = wearer.health.hediffSet;
            foreach (Hediff hediff in set.hediffs)
            {
                if (hediff is Hediff_Injury injury && injury.Part != null && injury.Severity > (wound?.Severity ?? 0f) &&
                    injury.CanHealNaturally() && !set.PartIsMissing(injury.Part)) wound = injury;
            }
            if (wound == null) return;
            wound.Heal(Mathf.Min(amount, wound.Severity));
            Map map = wearer.Map;
            if (map?.flecks != null && Find.CurrentMap == map && !wearer.Position.Fogged(map))
                FleckMaker.Static(wearer.DrawPos, map, FleckDefOf.HealingCross, .48f);
        }

        public override void DrawWornExtras()
        {
            base.DrawWornExtras();
            Pawn wearer = Wearer;
            Pawn target = attached;
            Map map = wearer?.Map;
            if (wearer?.Spawned != true || wearer.Dead || wearer.Downed || target?.Spawned != true || target.Map != map ||
                target.Dead || target.Downed || !InRange(wearer, target) || wearer.Position.Fogged(map) || target.Position.Fogged(map)) return;

            int now = Find.TickManager.TicksGame;
            Vector3 from = wearer.DrawPos;
            Vector3 to = target.DrawPos;
            from.y = to.y = AltitudeLayer.PawnState.AltitudeFor() + .025f;
            from.z += .22f;
            to.z += .42f * Mathf.Clamp(target.BodySize, .7f, 2.3f);
            to.x += .24f;
            float travel = Mathf.Clamp01((now - attachedAt) / (float)AttachTicks);
            Vector3 point = Vector3.Lerp(from, to, travel);
            point.z += Mathf.Sin(travel * Mathf.PI) * .45f;
            Vector3 delta = point - from;
            if (delta.sqrMagnitude > .04f)
            {
                Material tether = SolidColorMaterials.SimpleSolidColorMaterial(TetherColor);
                Draw((from + point) * .5f, tether, .044f, delta.magnitude, Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg);
            }

            int pulseAge = now - lastDrainAt;
            float pulse = 1f - Mathf.Clamp01(pulseAge / 20f);
            point.y += .004f;
            float size = .64f + .12f * pulse;
            Draw(point, Graphic.MatSingle, size, size);
            if (pulse > 0f)
            {
                Material glow = SolidColorMaterials.SimpleSolidColorMaterial(PulseColor);
                Vector3 returning = Vector3.Lerp(from, point, pulse);
                returning.y += .008f;
                Draw(returning, glow, .14f, .14f, 45f);
            }
        }

        private static void Draw(Vector3 point, Material material, float width, float depth, float rotation = 0f)
        {
            var matrix = Matrix4x4.TRS(point, Quaternion.Euler(0f, rotation, 0f), new Vector3(width, 1f, depth));
            Graphics.DrawMesh(MeshPool.plane10, matrix, material, 0);
        }

        public override void Notify_Unequipped(Pawn pawn)
        {
            attached = null;
            nextCheckAt = 0;
            base.Notify_Unequipped(pawn);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref attached, "rcFungalClumpAttached");
            Scribe_Values.Look(ref attachedAt, "rcFungalClumpAttachedAt");
            Scribe_Values.Look(ref nextPulseAt, "rcFungalClumpNextPulseAt");
        }
    }

    [StaticConstructorOnStartup]
    internal static class FungalClumpRuntime
    {
        static FungalClumpRuntime()
        {
            new Harmony("cross.rimcalamity.fungalclump").Patch(
                AccessTools.Method(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.ApparelTrackerTickInterval)),
                postfix: new HarmonyMethod(typeof(FungalClumpRuntime), nameof(UpdateWornClump)));
        }

        private static void UpdateWornClump(Pawn_ApparelTracker __instance, Pawn ___pawn)
        {
            var worn = __instance.WornApparel;
            for (int i = 0; i < worn.Count; i++)
            {
                if (worn[i] is not Apparel_FungalClump clump || clump.Destroyed) continue;
                clump.UpdateClump(___pawn);
                return;
            }
        }
    }
}
