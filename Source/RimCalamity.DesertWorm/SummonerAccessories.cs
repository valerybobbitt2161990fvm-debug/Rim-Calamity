using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class SummonerAccessorySettings : DefModExtension
    {
        public float dropChance, extraScrapChance;
        public bool minionLight;
        public float lightRadius = 4f;
        public ColorInt lightColor = new ColorInt(150, 225, 105, 0);
        public float staticChance;
        public int staticDurationTicks = 60, staticPulseTicks = 12;
        public float staticIdleDamagePerSecond = 2.5f, staticMovingDamagePerSecond = 10f;
        public float orbDamage, orbSpeed = .28f;
        public int orbStaticDurationTicks = 90, orbCooldownTicks = 60, orbLifeTicks = 120;
        public int glyphBuffDurationTicks = 120;
    }

    public sealed class SpiritGlyphBuffSettings : DefModExtension
    {
        public float healPerSecond;
    }

    public sealed class Apparel_SummonerAccessory : Apparel
    {
        private bool lightEnabled = true;
        public bool LightEnabled => lightEnabled;
        public void SetLightEnabled(bool enabled)
        {
            lightEnabled = enabled;
            SummonerAccessoryUtility.RefreshLights(Wearer);
        }
        public override IEnumerable<Gizmo> GetWornGizmos()
        {
            foreach (Gizmo g in base.GetWornGizmos()) yield return g;
            if (def.GetModExtension<SummonerAccessorySettings>()?.minionLight == true && Wearer?.Faction == Faction.OfPlayer)
                yield return new Command_Toggle
                {
                    defaultLabel = "RC_SummonLightLabel".Translate(), defaultDesc = "RC_SummonLightDesc".Translate(),
                    icon = def.uiIcon, isActive = () => lightEnabled, toggleAction = () => SetLightEnabled(!lightEnabled)
                };
        }
        public override void Notify_Equipped(Pawn pawn)
        { base.Notify_Equipped(pawn); SummonerAccessoryUtility.RefreshLights(pawn); }
        public override void Notify_Unequipped(Pawn pawn)
        {
            base.Notify_Unequipped(pawn);
            if (def.defName == SummonerAccessoryUtility.Glyph) SummonerAccessoryUtility.ClearGlyphBuffs(pawn);
            if (def.defName == SummonerAccessoryUtility.Battery) SummonerAccessoryUtility.ReleaseLights(pawn);
        }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            Pawn pawn = Wearer;
            if (def.defName == SummonerAccessoryUtility.Glyph) SummonerAccessoryUtility.ClearGlyphBuffs(pawn);
            if (def.defName == SummonerAccessoryUtility.Battery) SummonerAccessoryUtility.ReleaseLights(pawn);
            base.Destroy(mode);
        }
        public override void ExposeData()
        { base.ExposeData(); Scribe_Values.Look(ref lightEnabled, "summonLightEnabled", true); }
    }

    // Native equipped offsets display each item's bonus. Only the shared jelly slot is removed here.
    public sealed class StatPart_SummonerJellySlots : StatPart
    {
        private float Duplicate(StatRequest req)
        {
            Pawn pawn = req.Thing as Pawn;
            Apparel jelly = SummonerAccessoryUtility.Worn(pawn, SummonerAccessoryUtility.Jelly);
            Apparel battery = SummonerAccessoryUtility.Worn(pawn, SummonerAccessoryUtility.Charged);
            if (jelly == null || battery == null) return 0f;
            float a = 0, b = 0;
            if (jelly.def.equippedStatOffsets != null)
                foreach (StatModifier mod in jelly.def.equippedStatOffsets) if (mod.stat == parentStat) a += mod.value;
            if (battery.def.equippedStatOffsets != null)
                foreach (StatModifier mod in battery.def.equippedStatOffsets) if (mod.stat == parentStat) b += mod.value;
            return Mathf.Max(0f, Mathf.Min(a, b));
        }
        public override void TransformValue(StatRequest req, ref float val) => val -= Duplicate(req);
        public override string ExplanationPart(StatRequest req)
        {
            float amount = Duplicate(req);
            return amount > 0 ? "RC_SummonJellySharedSlot".Translate(amount.ToString("0.##")) : null;
        }
    }

    public sealed class SummonerAccessoryState : IExposable
    {
        public Pawn owner;
        public int nextOrbTick;
        public void ExposeData()
        { Scribe_References.Look(ref owner, "owner"); Scribe_Values.Look(ref nextOrbTick, "nextOrbTick"); }
    }
    public sealed class SummonerAccessoryWorld : GameComponent
    {
        private List<SummonerAccessoryState> states = new List<SummonerAccessoryState>();
        public SummonerAccessoryWorld(Game game) { }
        public SummonerAccessoryState StateFor(Pawn owner)
        {
            if (owner == null) return null;
            for (int i = 0; i < states.Count; i++) if (states[i].owner == owner) return states[i];
            var state = new SummonerAccessoryState { owner = owner }; states.Add(state); return state;
        }
        public override void ExposeData()
        {
            Scribe_Collections.Look(ref states, "summonerAccessoryStates", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { states ??= new List<SummonerAccessoryState>(); states.RemoveAll(s => s?.owner == null); }
        }
    }

    public static class SummonerAccessoryUtility
    {
        public const string Battery = "RC_WulfrumBattery", Jelly = "RC_VoltaicJelly", Charged = "RC_JellyChargedBattery", Glyph = "RC_SpiritGlyph";
        public static readonly string[] GlyphBuffs = { "RC_SpiritGlyphMight", "RC_SpiritGlyphWard", "RC_SpiritGlyphRenewal" };
        public static SummonerAccessorySettings Config(string defName) => DefDatabase<ThingDef>.GetNamedSilentFail(defName)?.GetModExtension<SummonerAccessorySettings>();
        public static SummonerAccessoryWorld World => Current.Game?.GetComponent<SummonerAccessoryWorld>();
        public static Apparel Worn(Pawn owner, string defName)
        {
            var list = owner?.apparel?.WornApparel;
            if (list != null) for (int i = 0; i < list.Count; i++) if (!list[i].Destroyed && list[i].def.defName == defName) return list[i];
            return null;
        }
        public static bool HasWulfrumBattery(Pawn owner) => Worn(owner, Battery) != null;
        public static bool HasSpiritGlyph(Pawn owner) => Worn(owner, Glyph) != null;
        public static SummonerAccessorySettings LightConfig(Pawn owner)
        {
            var item = Worn(owner, Battery) as Apparel_SummonerAccessory;
            return item?.LightEnabled == true ? item.def.GetModExtension<SummonerAccessorySettings>() : null;
        }
        public static void RefreshLights(Pawn owner)
        {
            var bond = SummonerUtility.World?.BondFor(owner);
            if (bond != null) for (int i = 0; i < bond.slots.Count; i++) bond.slots[i].visual?.SynchronizeAccessoryLight();
        }
        public static void ReleaseLights(Pawn owner)
        {
            var bond = SummonerUtility.World?.BondFor(owner);
            if (bond != null) for (int i = 0; i < bond.slots.Count; i++) bond.slots[i].visual?.ReleaseAccessoryLight();
        }
        public static Thing CanonicalTarget(Thing target) => target is DesertWormHitbox part ? part.LiveOwner : target;
        public static bool Living(Thing thing) => thing?.Spawned == true && !thing.Destroyed && (!(thing is Pawn pawn) || !pawn.Dead);
        public static float DealDamage(Thing victim, DamageInfo damage)
        {
            if (!Living(victim)) return 0;
            var pool = CanonicalTarget(victim) as IBossHealthPool;
            float before = pool?.CurrentBossHealth ?? 0f;
            var result = victim.TakeDamage(damage);
            return Mathf.Max(result.totalDamageDealt, pool == null ? 0 : before - pool.CurrentBossHealth);
        }
        // Called only by a successful minion contact, never by a whip, reflected damage, DOT or energy ball.
        public static void NotifyMinionHit(Pawn owner, Thing victim, Thing source, ThingDef weapon, float actualDamage)
        {
            if (actualDamage <= 0 || !SummonerUtility.CanCommand(owner) || !(source is RimCalamity.Framework.Summoning.ISummonedSource minion) || minion.Owner != owner) return;
            if (HasSpiritGlyph(owner)) ApplyGlyphBuff(owner, Rand.Range(0, GlyphBuffs.Length));
            Thing target = CanonicalTarget(victim);
            if (!Living(target) || target.Map != owner.Map) return;
            Apparel charged = Worn(owner, Charged);
            Apparel discharge = charged ?? Worn(owner, Jelly);
            SummonerAccessorySettings settings = discharge?.def.GetModExtension<SummonerAccessorySettings>();
            if (settings == null) return;
            if (Rand.Chance(settings.staticChance)) SummonerStaticCharge.Apply(owner, target, discharge.def, settings.staticDurationTicks);
            if (charged == null || settings.orbDamage <= 0f) return;
            SummonerAccessoryState state = World?.StateFor(owner);
            int now = Find.TickManager.TicksGame;
            if (state == null || now < state.nextOrbTick) return;
            state.nextOrbTick = now + Math.Max(1, settings.orbCooldownTicks);
            SummonerEnergyOrb.Launch(owner, target, charged.def, weapon);
        }
        public static void ApplyGlyphBuff(Pawn owner, int index)
        {
            if (owner?.health == null || owner.Dead || !HasSpiritGlyph(owner) || index < 0 || index >= GlyphBuffs.Length) return;
            HediffDef def = DefDatabase<HediffDef>.GetNamed(GlyphBuffs[index]);
            var buff = owner.health.hediffSet.GetFirstHediffOfDef(def) as Hediff_SpiritGlyph;
            if (buff == null) { buff = (Hediff_SpiritGlyph)HediffMaker.MakeHediff(def, owner); owner.health.AddHediff(buff); }
            buff.Refresh(Config(Glyph)?.glyphBuffDurationTicks ?? 120);
        }
        public static void ClearGlyphBuffs(Pawn owner)
        {
            var list = owner?.health?.hediffSet?.hediffs;
            if (list == null) return;
            for (int i = list.Count - 1; i >= 0; i--) if (list[i] is Hediff_SpiritGlyph) owner.health.RemoveHediff(list[i]);
        }
    }

    public sealed class Hediff_SpiritGlyph : Hediff
    {
        private int expireTick, nextHealTick, lastHealTick;
        public int ExpireTick => expireTick;
        public override bool ShouldRemove => base.ShouldRemove || Find.TickManager.TicksGame >= expireTick || !SummonerAccessoryUtility.HasSpiritGlyph(pawn);
        public void Refresh(int duration)
        {
            int now = Find.TickManager.TicksGame;
            if (expireTick > 0 && now >= expireTick)
            {
                HealUntil(expireTick);
                lastHealTick = now; nextHealTick = now + 60;
            }
            expireTick = now + Math.Max(1, duration);
            if (nextHealTick == 0) { lastHealTick = now; nextHealTick = now + 60; }
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextHealTick || now > expireTick || !SummonerAccessoryUtility.HasSpiritGlyph(pawn)) return;
            nextHealTick = now + 60;
            HealUntil(Math.Min(now, expireTick));
        }
        private void HealUntil(int tick)
        {
            int elapsed = Math.Max(0, tick - lastHealTick);
            lastHealTick = tick;
            if (pawn == null || pawn.Dead || !SummonerAccessoryUtility.HasSpiritGlyph(pawn)) return;
            float amount = (def.GetModExtension<SpiritGlyphBuffSettings>()?.healPerSecond ?? 0) * elapsed / 60f;
            if (amount <= 0) return;
            Hediff_Injury injury = null;
            var injuries = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < injuries.Count; i++)
                if (injuries[i] is Hediff_Injury candidate && !candidate.IsPermanent() && candidate.Severity > 0 &&
                    (injury == null || candidate.Severity > injury.Severity)) injury = candidate;
            injury?.Heal(Mathf.Min(amount, injury.Severity));
        }
        public override void PostRemoved()
        {
            // Health may remove an expired hediff before its final TickInterval. Settle only
            // already elapsed time on natural expiration, never future time on unequipping.
            if (Find.TickManager.TicksGame >= expireTick && nextHealTick != 0) HealUntil(expireTick);
            base.PostRemoved();
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref expireTick, "glyphExpireTick");
            Scribe_Values.Look(ref nextHealTick, "glyphNextHealTick"); Scribe_Values.Look(ref lastHealTick, "glyphLastHealTick");
        }
    }

    public sealed class SummonerStaticCharge : Thing
    {
        private Pawn owner;
        private Thing target;
        private ThingDef settingsDef;
        private int expireTick, nextPulseTick, lastTick;
        private Vector3 lastPosition;
        private float accumulatedDamage;
        public Pawn Owner => owner;
        public Thing Target => target;
        public int ExpireTick => expireTick;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override Vector3 DrawPos => target?.DrawPos ?? base.DrawPos;
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed) => absorbed = true;
        public static SummonerStaticCharge Apply(Pawn owner, Thing target, ThingDef settingsDef, int duration)
        {
            target = SummonerAccessoryUtility.CanonicalTarget(target);
            if (!SummonerAccessoryUtility.Living(target) || settingsDef == null || duration <= 0) return null;
            ThingDef effectDef = DefDatabase<ThingDef>.GetNamed("RC_SummonerStaticCharge");
            List<Thing> existing = target.Map.listerThings.ThingsOfDef(effectDef);
            int now = Find.TickManager.TicksGame;
            for (int i = 0; i < existing.Count; i++)
                if (existing[i] is SummonerStaticCharge old && old.target == target)
                { old.expireTick = Math.Max(old.expireTick, now + duration); old.owner = owner; old.settingsDef = settingsDef; return old; }
            var effect = (SummonerStaticCharge)ThingMaker.MakeThing(effectDef);
            effect.owner = owner; effect.target = target; effect.settingsDef = settingsDef;
            effect.expireTick = now + duration; effect.lastTick = now; effect.lastPosition = target.DrawPos;
            effect.nextPulseTick = now + Math.Max(1, settingsDef.GetModExtension<SummonerAccessorySettings>().staticPulseTicks);
            GenSpawn.Spawn(effect, target.Position, target.Map);
            return effect;
        }
        protected override void Tick()
        {
            if (!SummonerAccessoryUtility.Living(target) || target.Map != Map) { Destroy(); return; }
            var settings = settingsDef?.GetModExtension<SummonerAccessorySettings>();
            if (settings == null) { Destroy(); return; }
            int now = Find.TickManager.TicksGame;
            int elapsed = Math.Max(0, Math.Min(now, expireTick) - lastTick);
            bool moving = (target.DrawPos - lastPosition).Yto0().sqrMagnitude > .000025f;
            accumulatedDamage += (moving ? settings.staticMovingDamagePerSecond : settings.staticIdleDamagePerSecond) * elapsed / 60f;
            lastTick = now; lastPosition = target.DrawPos;
            if (target.Position != Position) Position = target.Position;
            if (now >= nextPulseTick || now >= expireTick)
            {
                float damage = accumulatedDamage; accumulatedDamage = 0;
                nextPulseTick = now + Math.Max(1, settings.staticPulseTicks);
                if (damage > 0) SummonerAccessoryUtility.DealDamage(target, new DamageInfo(DamageDefOf.Burn, damage * SummonerStatusUtility.WeaponDamageFactor(owner), 0f, -1f, owner));
            }
            if (now >= expireTick || !SummonerAccessoryUtility.Living(target)) Destroy();
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!SummonerAccessoryUtility.Living(target) || Position.Fogged(Map)) return;
            SummonerAccessoryDrawing.StaticArc(DrawPos, thingIDNumber, Find.TickManager.TicksGame);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner, "chargeOwner"); Scribe_References.Look(ref target, "chargeTarget");
            Scribe_Defs.Look(ref settingsDef, "chargeSettings"); Scribe_Values.Look(ref expireTick, "expireTick");
            Scribe_Values.Look(ref nextPulseTick, "nextPulseTick"); Scribe_Values.Look(ref lastTick, "lastTick");
            Scribe_Values.Look(ref lastPosition, "lastPosition"); Scribe_Values.Look(ref accumulatedDamage, "accumulatedDamage");
        }
    }

    public sealed class SummonerEnergyOrb : Thing
    {
        private Pawn owner;
        private Thing target;
        private ThingDef settingsDef, weaponDef;
        private Vector3 position;
        private int expireTick;
        public Pawn Owner => owner;
        public Thing Target => target;
        public int ExpireTick => expireTick;
        public override Vector3 DrawPos => position;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed) => absorbed = true;
        public static SummonerEnergyOrb Launch(Pawn owner, Thing target, ThingDef settingsDef, ThingDef weapon)
        {
            // Called by a successfully authorized summon hit. The captured target is
            // the permission snapshot, including when that hit was already in flight.
            if (owner?.Spawned != true || !SummonerAccessoryUtility.Living(target) || target.Map != owner.Map ||
                !SummonerControl.CanResolveShot(owner, target, target)) return null;
            var orb = (SummonerEnergyOrb)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_SummonerEnergyOrb"));
            orb.owner = owner; orb.target = target; orb.settingsDef = settingsDef; orb.weaponDef = weapon;
            orb.position = owner.DrawPos; orb.position.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            orb.expireTick = Find.TickManager.TicksGame + Math.Max(1, settingsDef.GetModExtension<SummonerAccessorySettings>().orbLifeTicks);
            GenSpawn.Spawn(orb, owner.Position, owner.Map); return orb;
        }
        protected override void Tick()
        {
            if (!SummonerAccessoryUtility.Living(target) || target.Map != Map || owner?.Spawned != true || owner.Map != Map ||
                Find.TickManager.TicksGame >= expireTick || !SummonerControl.CanResolveShot(owner, target, target)) { Destroy(); return; }
            var settings = settingsDef.GetModExtension<SummonerAccessorySettings>();
            Vector3 difference = (target.DrawPos - position).Yto0();
            float speed = Mathf.Max(.01f, settings.orbSpeed);
            Vector3 next = position + Vector3.ClampMagnitude(difference, speed);
            IntVec3 cell = next.ToIntVec3();
            if (!cell.InBounds(Map) || !GenSight.LineOfSight(Position, cell, Map, true) ||
                cell != target.Position && !cell.CanBeSeenOverFast(Map)) { Destroy(); return; }
            position = next; if (cell != Position) Position = cell;
            if (difference.sqrMagnitude <= speed * speed + .04f)
            {
                float dealt = SummonerAccessoryUtility.DealDamage(target, new DamageInfo(DamageDefOf.Burn,
                    settings.orbDamage * SummonerUtility.DamageFactor(owner) * SummonerStatusUtility.WeaponDamageFactor(owner), 0f, -1f, owner, weapon: weaponDef));
                if (dealt > 0 && SummonerAccessoryUtility.Living(target)) SummonerStaticCharge.Apply(owner, target, settingsDef, settings.orbStaticDurationTicks);
                Destroy();
            }
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        { if (Spawned && !Position.Fogged(Map)) SummonerAccessoryDrawing.Orb(position, Find.TickManager.TicksGame); }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner, "orbOwner"); Scribe_References.Look(ref target, "orbTarget");
            Scribe_Defs.Look(ref settingsDef, "orbSettings"); Scribe_Defs.Look(ref weaponDef, "orbWeapon");
            Scribe_Values.Look(ref position, "orbPosition"); Scribe_Values.Look(ref expireTick, "expireTick");
        }
    }

    [StaticConstructorOnStartup]
    internal static class SummonerAccessoryDrawing
    {
        private static readonly Material Arc = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.35f, .85f, 1f, .85f));
        private static readonly Material Core = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.85f, 1f, 1f, 1f));
        private static readonly Material Halo = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.18f, .7f, 1f, .38f));
        private static readonly Mesh Disc = MakeDisc();
        private static Mesh MakeDisc()
        {
            const int count = 16;
            var vertices = new Vector3[count + 1]; var indices = new int[count * 3];
            for (int i = 0; i < count; i++)
            {
                float a = 2f * Mathf.PI * i / count;
                vertices[i + 1] = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                indices[i * 3] = 0; indices[i * 3 + 1] = (i + 1) % count + 1; indices[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { vertices = vertices, triangles = indices }; mesh.RecalculateNormals(); return mesh;
        }
        private static void Segment(Vector3 a, Vector3 b, float width, Material material)
        {
            Vector3 d = b - a; d.y = 0;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS((a + b) * .5f,
                Quaternion.Euler(0, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 0), new Vector3(width, 1, d.magnitude)), material, 0);
        }
        public static void StaticArc(Vector3 center, int seed, int now)
        {
            if ((now + seed) % 12 >= 7) return;
            center.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float side = ((seed + now / 6) & 1) == 0 ? 1 : -1;
            Vector3 a = center + new Vector3(-.25f, 0, -.14f * side);
            Vector3 b = center + new Vector3(-.08f, 0, .2f * side);
            Vector3 c = center + new Vector3(.09f, 0, -.15f * side);
            Vector3 d = center + new Vector3(.25f, 0, .2f * side);
            Segment(a, b, .035f, Arc); Segment(b, c, .035f, Core); Segment(c, d, .035f, Arc);
        }
        public static void Orb(Vector3 center, int now)
        {
            center.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float pulse = .2f + .018f * Mathf.Sin(now * .4f);
            Graphics.DrawMesh(Disc, Matrix4x4.TRS(center, Quaternion.identity, new Vector3(pulse, 1, pulse)), Halo, 0);
            center.y += .002f;
            Graphics.DrawMesh(Disc, Matrix4x4.TRS(center, Quaternion.identity, new Vector3(.09f, 1, .09f)), Core, 0);
            StaticArc(center, 0, now);
        }
    }

    [StaticConstructorOnStartup]
    internal static class SummonerAccessoryLifecycle
    {
        static SummonerAccessoryLifecycle()
        {
            new Harmony("cross.rimcalamity.summoner.accessories").Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DeSpawn)),
                prefix: new HarmonyMethod(typeof(SummonerAccessoryLifecycle), nameof(BeforeOwnerDespawn)));
        }
        private static void BeforeOwnerDespawn(Pawn __instance) => SummonerAccessoryUtility.ReleaseLights(__instance);
    }
}
