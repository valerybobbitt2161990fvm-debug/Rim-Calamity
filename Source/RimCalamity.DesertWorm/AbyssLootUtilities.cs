using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Reuses the existing native moving-light lifecycle. The companion is only
    // a visual: no Pawn, combat AI, summon slot or hidden lamp is created.
    [StaticConstructorOnStartup]
    public sealed class Apparel_OceanSpiritOrb : Apparel_GiantPearl
    {
        private OceanSpiritVisuals visuals;
        private static Graphic spirit;
        internal override float WornLightRadius => 6f;
        internal override ColorInt WornLightColor => new ColorInt(125, 165, 225, 0);
        internal override bool IgnoresDarknessPenalty => false;
        public static bool Underwater(Pawn pawn)
        {
            if (pawn?.Spawned != true) return false;
            string terrain = pawn.Position.GetTerrain(pawn.Map)?.defName ?? "";
            return AbyssUtility.AppliesTo(pawn.Map) || pawn.Map.Biome.defName == "RC_SunkenSea" ||
                terrain.StartsWith("Water", StringComparison.Ordinal) ||
                terrain is "RC_SulphurousWaterShallow" or "RC_SulphurousWaterDeep";
        }
        internal override IntVec3 WornLightPosition(Pawn wearer, Map map)
        {
            OceanSpiritVisuals next = map.GetComponent<OceanSpiritVisuals>();
            if (visuals != next) { visuals?.Forget(this); visuals = next; }
            // Re-entering the same map after a caravan may have pruned this
            // orb from the drawing registry. HashSet.Add is idempotent.
            visuals?.Track(this);
            return Underwater(wearer) ? wearer.Position : IntVec3.Invalid;
        }
        public override void Notify_Unequipped(Pawn pawn)
        { visuals?.Forget(this); visuals = null; base.Notify_Unequipped(pawn); }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        { visuals?.Forget(this); visuals = null; base.Destroy(mode); }
        internal void DrawSpirit()
        {
            Pawn pawn = Wearer;
            if (pawn?.Spawned != true || pawn.Dead) return;
            bool awake = Underwater(pawn);
            spirit ??= GraphicDatabase.Get<Graphic_Single>("RimCalamity/Abyss/Loot/OceanSpirit", ShaderDatabase.Cutout,
                new Vector2(.7f, .7f), Color.white);
            Vector3 point = pawn.DrawPos + new Vector3(.62f, 0f, awake ? .45f : -.25f);
            IntVec3 c = point.ToIntVec3();
            if (!c.InBounds(pawn.Map) || !c.Walkable(pawn.Map) || !GenSight.LineOfSight(pawn.Position, c, pawn.Map)) point = pawn.DrawPos;
            point.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            if (awake) point.z += .07f * Mathf.Sin(Find.TickManager.TicksGame * .045f);
            float size = awake ? .7f : .36f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point, Quaternion.identity, new Vector3(size, 1f, size)),
                awake ? spirit.MatSingle : Graphic.MatSingle, 0);
        }
    }
    public sealed class OceanSpiritVisuals : MapComponent
    {
        private readonly HashSet<Apparel_OceanSpiritOrb> orbs = new();
        private readonly List<Apparel_OceanSpiritOrb> stale = new();
        public OceanSpiritVisuals(Map map) : base(map) { }
        internal void Track(Apparel_OceanSpiritOrb orb) => orbs.Add(orb);
        internal void Forget(Apparel_OceanSpiritOrb orb) => orbs.Remove(orb);
        public override void MapComponentUpdate()
        {
            if (Find.CurrentMap != map || !WorldRendererUtility.DrawingMap || Find.CameraDriver == null) return;
            CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(2);
            foreach (var orb in orbs)
            {
                Pawn pawn = orb.Wearer;
                if (orb.Destroyed || pawn?.Spawned != true || pawn.Dead || pawn.Map != map) { stale.Add(orb); continue; }
                if (view.Contains(pawn.Position) && !pawn.Position.Fogged(map) && !pawn.IsPsychologicallyInvisible()) orb.DrawSpirit();
            }
            foreach (var orb in stale) orbs.Remove(orb);
            stale.Clear();
        }
        public override void MapRemoved() { orbs.Clear(); stale.Clear(); base.MapRemoved(); }
    }

    public sealed class CompProperties_TorrentialTear : CompProperties_UseEffect
    { public CompProperties_TorrentialTear() => compClass = typeof(CompUseEffect_TorrentialTear); }
    public sealed class CompUseEffect_TorrentialTear : CompUseEffect
    {
        private int readyAt;
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            var report = base.CanBeUsedBy(pawn);
            if (!report.Accepted) return report;
            if (pawn?.Spawned != true || pawn.Downed || !pawn.IsColonistPlayerControlled || !parent.Spawned || parent.Map != pawn.Map)
                return "RC_AbyssUseGround".Translate();
            if (pawn.Map.IsPocketMap || pawn.Map.Parent is UnderworldSite || pawn.Map.Biome.defName == "RC_SunkenSea" ||
                pawn.Map.weatherManager.curWeather.defName == "Underground" || pawn.Map.weatherDecider.ForcedWeather != null)
                return "RC_TearNeedSurface".Translate();
            if (Find.TickManager.TicksGame < readyAt) return "RC_TearCooldown".Translate();
            return true;
        }
        public override void DoEffect(Pawn usedBy)
        {
            var accepted = CanBeUsedBy(usedBy);
            if (!accepted.Accepted) { Messages.Message(accepted.Reason, usedBy, MessageTypeDefOf.RejectInput, false); return; }
            Map map = usedBy.Map;
            bool raining = map.weatherManager.curWeather.rainRate > .01f;
            map.weatherManager.TransitionTo(raining ? WeatherDefOf.Clear : DefDatabase<WeatherDef>.GetNamed("Rain"));
            readyAt = Find.TickManager.TicksGame + 600;
            Messages.Message((raining ? "RC_TearStopped" : "RC_TearStarted").Translate(), usedBy, MessageTypeDefOf.NeutralEvent, false);
        }
        public override void PostExposeData() { base.PostExposeData(); Scribe_Values.Look(ref readyAt, "torrentialTearReadyAt"); }
    }

    public sealed class Apparel_AbyssProtection : Apparel
    {
        public override void Notify_Equipped(Pawn pawn)
        {
            base.Notify_Equipped(pawn);
            for (int i = pawn.health.hediffSet.hediffs.Count - 1; i >= 0; i--)
            {
                Hediff h = pawn.health.hediffSet.hediffs[i];
                if (AbyssLootImmunity.BlockedBy(def.defName, h.def.defName)) pawn.health.RemoveHediff(h);
            }
        }
    }
    public sealed class Apparel_AbyssInkBomb : Apparel
    {
        private int readyAt;
        public int ReadyAt => readyAt;
        public void Respond(DamageInfo damage, float dealt)
        {
            Pawn wearer = Wearer;
            if (dealt <= 0 || wearer?.Spawned != true || wearer.Dead || wearer.Downed ||
                !damage.Def.ExternalViolenceFor(wearer) || Find.TickManager.TicksGame < readyAt ||
                damage.Instigator is not Pawn attacker || attacker == wearer || attacker.Dead || !attacker.Spawned ||
                attacker.Map != wearer.Map || !attacker.RaceProps.IsFlesh ||
                attacker.Position.DistanceToSquared(wearer.Position) > 7 * 7 ||
                !GenSight.LineOfSight(wearer.Position, attacker.Position, wearer.Map, true)) return;
            readyAt = Find.TickManager.TicksGame + 1200;
            HediffDef inkDef = DefDatabase<HediffDef>.GetNamed("RC_AbyssInk");
            Hediff ink = attacker.health.hediffSet.GetFirstHediffOfDef(inkDef);
            if (ink == null) { ink = HediffMaker.MakeHediff(inkDef, attacker); attacker.health.AddHediff(ink); }
            var timer = ink.TryGetComp<HediffComp_Disappears>();
            if (timer != null) timer.ticksToDisappear = Math.Max(timer.ticksToDisappear, 300);
            FleckMaker.ThrowSmoke(attacker.DrawPos, wearer.Map, 1.3f);
            attacker.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 6f, .1f, -1f, wearer));
            Hediff_RogueStealth stealth = RogueStealthUtility.GetStealthHediff(wearer);
            if (stealth != null && !stealth.IsFull) stealth.RestorePercent(.5f);
        }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref readyAt, "abyssInkBombReadyAt"); }
    }
    [StaticConstructorOnStartup]
    public static class AbyssLootImmunity
    {
        static AbyssLootImmunity()
        {
            var h = new Harmony("cross.rimcalamity.abyssLootAccessories");
            h.Patch(AccessTools.Method(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.AddHediff),
                new[] { typeof(Hediff), typeof(BodyPartRecord), typeof(DamageInfo?), typeof(DamageWorker.DamageResult) }),
                prefix: new HarmonyMethod(typeof(AbyssLootImmunity), nameof(AllowStatus)));
            h.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.PostApplyDamage)),
                postfix: new HarmonyMethod(typeof(AbyssLootImmunity), nameof(ReactToHit)));
        }
        public static bool BlockedBy(string apparel, string status) => apparel switch
        {
            "RC_Blindfold" => status == "RC_AbyssInk",
            "RC_Bezoar" => status is "RC_SnapthornPoison" or "RC_HornetPoison" or "RC_AbyssWeaponVenom",
            _ => false
        };
        private static bool AllowStatus(Pawn ___pawn, Hediff hediff)
        {
            string status = hediff?.def?.defName;
            if (status is not ("RC_AbyssInk" or "RC_SnapthornPoison" or "RC_HornetPoison" or "RC_AbyssWeaponVenom")) return true;
            var worn = ___pawn?.apparel?.WornApparel;
            if (worn != null) foreach (Apparel item in worn) if (BlockedBy(item.def.defName, status)) return false;
            return true;
        }
        private static void ReactToHit(Pawn __instance, DamageInfo dinfo, float totalDamageDealt)
        {
            var worn = __instance.apparel?.WornApparel;
            if (worn != null) foreach (Apparel item in worn)
                if (item is Apparel_AbyssInkBomb bomb)
                {
                    bomb.Respond(dinfo, totalDamageDealt);
                    // Distinct-accessory rules allow only one. A reciprocal
                    // ink hit may destroy other worn armor, so do not continue
                    // enumerating the possibly changed apparel collection.
                    return;
                }
        }
    }
}
