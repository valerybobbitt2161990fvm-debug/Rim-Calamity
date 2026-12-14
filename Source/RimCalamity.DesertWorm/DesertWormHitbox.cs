using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class DesertWormHitbox : ThingWithComps, IAttackTarget
    {
        private DesertWorm owner;
        private int segment;
        private bool tail;

        internal DesertWorm Owner => owner;
        internal DesertWorm LiveOwner => owner?.Spawned == true && !owner.Dead && !owner.Untargetable && owner.Map == Map ? owner : null;
        internal int Segment => segment;

        public override string LabelNoCount => tail ? "RC_DesertWorm_TailTarget".Translate().ToString() : base.LabelNoCount;
        Thing IAttackTarget.Thing => this;
        public LocalTargetInfo TargetCurrentlyAimingAt => LocalTargetInfo.Invalid;
        public float TargetPriorityFactor => 0.8f;
        public bool ThreatDisabled(IAttackTargetSearcher disabledFor) => LiveOwner == null;

        internal void Initialize(DesertWorm worm, int index, bool isTail)
        {
            owner = worm;
            segment = index;
            tail = isTail;
            SetFaction(worm.Faction);
        }

        protected override void Tick()
        {
            DesertWorm worm = LiveOwner;
            if (worm == null)
                Destroy();
            else if (Faction != worm.Faction)
                SetFaction(worm.Faction);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "worm");
            Scribe_Values.Look(ref segment, "segment");
            Scribe_Values.Look(ref tail, "tail");
        }
    }

    [StaticConstructorOnStartup]
    internal static class DesertWormHitRouting
    {
        private static readonly Action<Projectile, Thing, bool> Impact =
            AccessTools.MethodDelegate<Action<Projectile, Thing, bool>>(AccessTools.Method(typeof(Projectile), "Impact"));

        static DesertWormHitRouting()
        {
            var harmony = new Harmony("cross.rimcalamity.desertworm.hitboxes");
            harmony.Patch(AccessTools.PropertyGetter(typeof(ThingDef), nameof(ThingDef.CanHaveFaction)),
                postfix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(AllowFaction)));
            harmony.Patch(AccessTools.Method(typeof(TargetingParameters), nameof(TargetingParameters.CanTarget)),
                prefix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(TargetSegment)));
            harmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.ThreatDisabled)),
                postfix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(HiddenThreat)));
            harmony.Patch(AccessTools.Method(typeof(GenHostility), nameof(GenHostility.IsPotentialThreat)),
                prefix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(EncounterStillActive)));
            harmony.Patch(AccessTools.Method(typeof(Projectile), "CanHit"),
                postfix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(HiddenProjectileTarget)));
            foreach (var method in typeof(Verb).GetMethods())
                if (method.Name == nameof(Verb.CanHitTarget) || method.Name == nameof(Verb.TryStartCastOn))
                    harmony.Patch(method, prefix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(HiddenVerbTarget)));
            harmony.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage)),
                prefix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(ForwardDamage)) { priority = Priority.Last });
            harmony.Patch(AccessTools.Method(typeof(Projectile), "CheckForFreeIntercept"),
                postfix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(InterceptProjectile)));
            harmony.Patch(AccessTools.Method(typeof(DamageWorker), "ExplosionDamageThing"),
                prefix: new HarmonyMethod(typeof(DesertWormHitRouting), nameof(CountBlastOnce)));
        }

        private static void AllowFaction(ThingDef __instance, ref bool __result)
        {
            if (__instance.thingClass == typeof(DesertWormHitbox))
                __result = true;
        }

        private static bool TargetSegment(TargetingParameters __instance, TargetInfo __0,
            ITargetingSource __1, ref bool __result)
        {
            if (__0.Thing is DesertWorm hidden && hidden.Untargetable)
            {
                __result = false;
                return false;
            }
            if (__0.Thing is not DesertWormHitbox hitbox || __1 is not Verb verb || !verb.verbProps.violent)
                return true;
            DesertWorm worm = hitbox.LiveOwner;
            __result = worm != null && __instance.CanTarget(new TargetInfo(worm), __1);
            return false;
        }

        private static bool ForwardDamage(Thing __instance, ref DamageInfo dinfo, ref DamageWorker.DamageResult __result)
        {
            // Proxy hits are forwarded first so the final recipient applies the factor exactly once.
            if (__instance is not DesertWormHitbox && dinfo.Instigator is DesertWorm attacker && attacker.IsMinion)
                dinfo.SetAmount(dinfo.Amount * 0.75f);
            if (__instance is DesertWorm hidden && hidden.Untargetable)
            {
                __result = new DamageWorker.DamageResult();
                return false;
            }
            if (__instance is not DesertWormHitbox hitbox)
                return true;

            __result = hitbox.LiveOwner?.TakeDamage(dinfo) ?? new DamageWorker.DamageResult();
            return false;
        }

        private static void HiddenThreat(Pawn __instance, ref bool __result)
        {
            if (__instance is DesertWorm worm && worm.Untargetable)
                __result = true;
        }

        private static bool EncounterStillActive(IAttackTarget __0, ref bool __result)
        {
            if (__0?.Thing is not DesertWorm worm || !worm.Spawned || worm.Dead ||
                (worm.CurrentBossHealth <= 0f && !worm.Dying))
                return true;
            __result = true;
            return false;
        }

        private static void HiddenProjectileTarget(Thing __0, ref bool __result)
        {
            if (__0 is DesertWorm worm && worm.Untargetable ||
                __0 is DesertWormHitbox part && part.Owner?.Untargetable == true)
                __result = false;
        }

        private static bool HiddenVerbTarget(LocalTargetInfo __0, ref bool __result)
        {
            Thing target = __0.Thing;
            bool hidden = target is DesertWorm worm && worm.Untargetable ||
                target is DesertWormHitbox part && part.Owner?.Untargetable == true;
            if (!hidden)
                return true;
            __result = false;
            return false;
        }

        private static void InterceptProjectile(Projectile __instance, IntVec3 __0, Thing ___launcher,
            Vector3 ___destination, LocalTargetInfo ___usedTarget, ref bool __result)
        {
            if (__result || !__instance.Spawned || __instance.def.projectile.flyOverhead ||
                (__instance.HitFlags & ProjectileHitFlags.NonTargetPawns) == 0 ||
                (___usedTarget.HasThing && __0 == ___destination.ToIntVec3()))
                return;

            foreach (Thing thing in __0.GetThingList(__instance.Map))
            {
                if (thing is not DesertWormHitbox hitbox || hitbox.LiveOwner is not DesertWorm worm ||
                    (___launcher != null && !___launcher.HostileTo(worm)))
                    continue;

                Impact(__instance, hitbox, false);
                __result = true;
                return;
            }
        }

        private static bool CountBlastOnce(Thing __1, List<Thing> __2, List<Thing> __3)
        {
            if (__1 is not DesertWormHitbox hitbox)
                return true;

            DesertWorm worm = hitbox.LiveOwner;
            if (worm == null || __2.Contains(worm) || __3?.Contains(worm) == true || __3?.Contains(hitbox) == true)
                return false;

            __2.Add(worm);
            return true;
        }
    }
}

