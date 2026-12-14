using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_Starfury : CompProperties_AbilityEffect
    {
        public CompProperties_Starfury() => compClass = typeof(CompAbilityEffect_Starfury);
    }

    public sealed class CompAbilityEffect_Starfury : CompAbilityEffect
    {
        public override bool Valid(LocalTargetInfo target, bool throwMessages = false) =>
            StarfuryAttack.ValidCell(parent.pawn, target.Cell) &&
            (!target.HasThing || target.Thing is Pawn pawn && StarfuryAttack.Enemy(pawn, parent.pawn, parent.pawn.Map));

        public override void Apply(LocalTargetInfo target, LocalTargetInfo dest)
        {
            Pawn caster = parent.pawn;
            ThingWithComps weapon = caster?.equipment?.Primary;
            if (weapon?.def.defName != "RC_Starfury" ||
                weapon.GetComp<CompEquippableAbility>()?.AbilityForReading != parent || !Valid(target)) return;
            base.Apply(target, dest);
            // Ability.PreActivate already starts this equipment's saved cooldown before Apply.
            StarfuryAttack.Summon(caster, weapon, target.Cell);
        }

        public override void DrawEffectPreview(LocalTargetInfo target)
        {
            if (Valid(target)) GenDraw.DrawRadiusRing(target.Cell, .7f);
        }
    }

    [StaticConstructorOnStartup]
    internal static class StarfuryAttack
    {
        internal const int Cooldown = 180;
        internal const float Range = 18f;

        static StarfuryAttack()
        {
            new Harmony("cross.rimcalamity.starfury").Patch(
                AccessTools.DeclaredMethod(typeof(Verb_MeleeAttack), "TryCastShot"),
                prefix: new HarmonyMethod(typeof(StarfuryAttack), nameof(BeforeSwing)),
                postfix: new HarmonyMethod(typeof(StarfuryAttack), nameof(AfterSwing)));
        }

        internal static bool Enemy(Pawn pawn, Thing caster, Map map) => pawn != null && caster != null &&
            pawn.Spawned && pawn.Map == map && !pawn.Dead && pawn != caster && pawn.HostileTo(caster);

        internal static bool ValidCell(Pawn caster, IntVec3 cell)
        {
            Map map = caster?.Map;
            return caster?.Spawned == true && map != null && cell.InBounds(map) && !cell.Fogged(map) &&
                !cell.Roofed(map) && cell.CanBeSeenOverFast(map) && cell != caster.Position &&
                (cell - caster.Position).LengthHorizontalSquared <= Range * Range &&
                GenSight.LineOfSight(caster.Position, cell, map, true);
        }

        private static void BeforeSwing(Verb_MeleeAttack __instance, out IntVec3 __state)
        {
            __state = IntVec3.Invalid;
            if (__instance.EquipmentSource?.def.defName != "RC_Starfury") return;
            Pawn caster = __instance.CasterPawn;
            LocalTargetInfo target = __instance.CurrentTarget;
            if (caster?.Spawned != true || caster.stances.FullBodyBusy ||
                !Enemy(target.Pawn, caster, caster.Map) || !__instance.CanHitTarget(target) ||
                !ValidCell(caster, target.Cell)) return;
            __state = target.Cell;
        }

        private static void AfterSwing(Verb_MeleeAttack __instance, IntVec3 __state)
        {
            if (!__state.IsValid) return;
            Pawn caster = __instance.CasterPawn;
            ThingWithComps weapon = __instance.EquipmentSource;
            Ability ability = weapon?.GetComp<CompEquippableAbility>()?.AbilityForReading;
            if (ability == null || ability.OnCooldown || caster?.equipment?.Primary != weapon ||
                !ValidCell(caster, __state)) return;
            // Missed and dodged swings still summon; an invalid/out-of-reach attempt never does.
            ability.StartCooldown(Cooldown);
            Summon(caster, weapon, __state);
        }

        internal static void Summon(Pawn caster, ThingWithComps weapon, IntVec3 target)
        {
            Map map = caster.Map;
            Vector3 end = target.ToVector3Shifted();
            float side = target.x < map.Size.x / 2 ? 1f : -1f;
            Vector3 start = end + new Vector3(side * 5f, 0f, 7f);
            start.x = Mathf.Clamp(start.x, .5f, map.Size.x - .5f);
            start.z = Mathf.Clamp(start.z, .5f, map.Size.z - .5f);
            // Keep an actual diagonal approach even against the map's northern edge.
            if ((start - end).sqrMagnitude < 4f)
                start = end + new Vector3(side * 3f, 0f, -3f);
            start.x = Mathf.Clamp(start.x, .5f, map.Size.x - .5f);
            start.z = Mathf.Clamp(start.z, .5f, map.Size.z - .5f);
            var star = (StarfuryFallingStar)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("RC_StarfuryFallingStar"),
                start.ToIntVec3(), map);
            star.Launch(caster, start, new LocalTargetInfo(target), new LocalTargetInfo(target),
                ProjectileHitFlags.None, preventFriendlyFire: true, equipment: weapon);
            star.SetFlight(end);
        }
    }

    // Remains a native projectile so projectile interceptors and the constellation shield see its flight.
    // The overhead descent becomes a short ground-level piercing segment only at the marked target.
    public sealed class StarfuryFallingStar : AstralShieldBullet
    {
        private const int WarningTicks = 12;
        private const int DescentTicks = 28;
        private const int PierceTicks = 12;
        private static readonly Color TrailColor = new(1f, .53f, .78f, .78f);
        private int warning = WarningTicks;
        private int segmentTicks = DescentTicks;
        private bool piercing;
        private List<int> hitIds = new();
        private IntVec3 aimCell;
        private IntVec3 scannedCell = IntVec3.Invalid;

        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public override Vector3 ExactPosition => Vector3.Lerp(origin, destination,
            1f - Mathf.Clamp01(ticksToImpact / (float)System.Math.Max(1, segmentTicks))) + Vector3.up * def.Altitude;

        internal void SetFlight(Vector3 end)
        {
            destination = end.Yto0();
            aimCell = destination.ToIntVec3();
            ticksToImpact = segmentTicks = DescentTicks;
        }

        protected override void TickInterval(int delta)
        {
            if (warning > 0) { warning -= delta; return; }
            Vector3 from = ExactPosition.Yto0();
            bool wasPiercing = piercing;
            // Native and constellation shield interception runs before any damage along this segment.
            base.TickInterval(delta);
            if (!Spawned || !wasPiercing) return;
            Vector3 to = ExactPosition.Yto0();
            int steps = Mathf.Max(1, Mathf.CeilToInt((to - from).magnitude * 5f));
            for (int i = 0; i <= steps && Spawned; i++)
                HitCell(Vector3.Lerp(from, to, i / (float)steps).ToIntVec3());
        }

        protected override void ImpactSomething()
        {
            HitCell(destination.ToIntVec3());
            if (!Spawned) return;
            if (piercing) { Destroy(); return; }
            Vector3 direction = (destination - origin).Yto0().normalized;
            origin = destination;
            destination = origin + direction * 3f;
            piercing = true;
            ticksToImpact = segmentTicks = PierceTicks;
        }

        private void HitCell(IntVec3 cell)
        {
            if (!cell.InBounds(Map) || cell.Roofed(Map) || !cell.CanBeSeenOverFast(Map))
            {
                Destroy();
                return;
            }
            if (cell == scannedCell) return;
            scannedCell = cell;
            // Copy because damage can despawn a pawn, a boss, or its corpse from the cell's thing list.
            var things = new List<Thing>(cell.GetThingList(Map));
            foreach (Thing thing in things)
            {
                if (thing is not Pawn pawn || !StarfuryAttack.Enemy(pawn, launcher, Map) || hitIds.Contains(pawn.thingIDNumber)) continue;
                hitIds.Add(pawn.thingIDNumber);
                var damage = new DamageInfo(def.projectile.damageDef, DamageAmount, ArmorPenetration,
                    ExactRotation.eulerAngles.y, launcher, weapon: equipmentDef, intendedTarget: pawn);
                damage.SetWeaponQuality(equipmentQuality);
                pawn.TakeDamage(damage);
                if (Find.CurrentMap == Map && !cell.Fogged(Map))
                    FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), Map, .45f, TrailColor);
                if (hitIds.Count >= 2) { Destroy(); return; }
            }
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            // Shield interception must consume the projectile, never create a second falling star.
            Destroy();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!piercing && aimCell.InBounds(Map) && !aimCell.Fogged(Map))
                GenDraw.DrawRadiusRing(aimCell, .7f);
            if (warning > 0) return;
            Vector3 point = ExactPosition;
            Vector3 backward = (origin - destination).Yto0().normalized;
            Material trail = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, TrailColor);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(point + backward * .6f,
                Quaternion.LookRotation(backward), new Vector3(.12f, 1f, 1.25f)), trail, 0);
            Graphic.Draw(point + Vector3.up * .002f, Rot4.North, this);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref warning, "starWarning", WarningTicks);
            Scribe_Values.Look(ref segmentTicks, "starSegmentTicks", DescentTicks);
            Scribe_Values.Look(ref piercing, "starPiercing");
            Scribe_Values.Look(ref aimCell, "starAimCell");
            Scribe_Values.Look(ref scannedCell, "starScannedCell", IntVec3.Invalid);
            Scribe_Collections.Look(ref hitIds, "starHitIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIds ??= new List<int>();
        }
    }
}
