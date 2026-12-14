using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class AbyssCreatureSettings : DefModExtension
    {
        public int minLayer = 1, maxLayer = 2;
        public float swimSpeed = 1.2f;
        public bool stationary, harmless, flee, nonPursuing, shell, camouflage, dash, laser;
        public bool deathBurst, deathPoison;
        public float retaliationDamage = 6f, retaliationRange = 1.4f, dashSpeed = 5f;
        public int retaliationCooldown = 120, windupTicks = 36;
        public DamageDef damageDef;
        public string onHitEffect;
    }

    // Own ecology implementation: the surface sea retains its original habitat
    // and behavior. All combat here is against one recorded attacker, never a faction.
    public sealed class AbyssCreature : Pawn
    {
        private static readonly Action<PawnRenderer, Graphic, Vector3> SetSilhouetteData =
            AccessTools.MethodDelegate<Action<PawnRenderer, Graphic, Vector3>>(
                AccessTools.Method(typeof(PawnRenderer), "SetSilhouetteData"));
        private Vector3 swimPosition, swimGoal, dashDirection;
        private bool movementInitialized, deathEffectMade;
        private int movementMapId = -1, nextWanderTick, provokedUntilTick, nextAttackTick;
        private int chargeStarted, chargeState;
        private Thing provoker;
        private Graphic camouflagedGraphic;
        public AbyssCreatureSettings Settings => def.GetModExtension<AbyssCreatureSettings>();
        public Thing Provoker => provoker;
        public bool IsProvoked => provoker != null && provokedUntilTick > (Find.TickManager?.TicksGame ?? 0);
        public bool IsCharging => chargeState != 0;
        public bool IsCamouflaged => Settings?.camouflage == true && !IsProvoked;
        public bool ShellClosed => Settings?.shell == true && !IsProvoked;
        public override Vector3 DrawPos => Spawned && movementInitialized && !Dead && !Downed
            ? new Vector3(swimPosition.x, AltitudeLayer.Pawn.AltitudeFor(), swimPosition.z) : base.DrawPos;

        public static bool CanOccupy(Map map, IntVec3 cell, AbyssCreatureSettings settings)
        {
            if (settings == null || !AbyssUtility.AppliesTo(map) || !cell.InBounds(map)) return false;
            int layer = AbyssUtility.LayerAt(map, cell);
            if (layer < settings.minLayer || layer > settings.maxLayer) return false;
            string terrain = cell.GetTerrain(map)?.defName;
            if (terrain is not ("RC_AbyssUpperBed" or "RC_AbyssLowerBed" or "RC_AbyssUpperShelf" or
                "RC_AbyssLowerShelf" or "RC_AbyssShaleFloor" or "RC_AbyssGravelFloor")) return false;
            if (map.areaManager.Home[cell]) return false;
            RoofDef roof = map.roofGrid.RoofAt(cell);
            if (roof != null && !roof.isNatural) return false;
            foreach (Thing thing in cell.GetThingList(map))
                if (thing is Building_Door or MapPortal or PocketMapExit ||
                    thing.def.defName == "RC_AbyssDescentPlaceholder" || thing.def.passability == Traversability.Impassable)
                    return false;
            return true;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            pather?.StopDead();
            if (Faction != null) SetFaction(null);
            if (!movementInitialized || movementMapId != map.uniqueID || swimPosition.ToIntVec3() != Position)
                ResetMovement();
            if (!respawningAfterLoad && !ValidProvoker()) ClearProvocation();
        }
        public override void PostMapInit() { pather?.StopDead(); base.PostMapInit(); }
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            ClearProvocation(); movementInitialized = false; base.DeSpawn(mode);
        }
        private void ResetMovement()
        {
            swimPosition = swimGoal = Flat(Position.ToVector3Shifted());
            movementInitialized = true; movementMapId = Map.uniqueID; nextWanderTick = 0;
            ClearProvocation();
        }

        protected override void Tick()
        {
            if (Spawned && !Dead && !Downed && !Suspended)
            {
                if (CurJobDef?.defName != "RC_AbyssFaunaIdle") StartIdle();
                pather?.StopDead();
            }
            base.Tick();
            if (!Spawned || Dead || Downed || Suspended || Settings == null) return;
            if (CurJobDef?.defName != "RC_AbyssFaunaIdle") StartIdle();
            if (movementMapId != Map.uniqueID || swimPosition.ToIntVec3() != Position) ResetMovement();
            pather?.StopDead();
            int now = Find.TickManager.TicksGame;
            if (provoker != null && !ValidProvoker()) ClearProvocation();
            if (provoker != null && !Settings.harmless)
            {
                if (Settings.laser) { TickLaser(now); return; }
                if (Settings.dash && TickDash(now)) return;
                Vector3 delta = Flat(provoker.DrawPos) - swimPosition;
                if (delta.sqrMagnitude <= Settings.retaliationRange * Settings.retaliationRange &&
                    GenSight.LineOfSight(Position, provoker.Position, Map, true))
                {
                    if (now >= nextAttackTick) HitProvoker(now);
                    return;
                }
                if (!Settings.stationary && !Settings.nonPursuing)
                { MoveTowards(Flat(provoker.DrawPos), Settings.swimSpeed, now); return; }
            }
            if (!Settings.stationary && !ShellClosed)
            {
                bool fleeing = provoker != null && Settings.flee;
                if (now >= nextWanderTick || (swimGoal - swimPosition).sqrMagnitude < .12f)
                    ChooseWanderGoal(now, fleeing);
                MoveTowards(swimGoal, Settings.swimSpeed * (fleeing ? 1.65f : 1f), now);
            }
        }

        private bool ValidProvoker() => ValidTarget(provoker, Map, Position) &&
            Find.TickManager.TicksGame < provokedUntilTick && provoker.Position.DistanceToSquared(Position) <= 18 * 18;

        internal static bool ValidTarget(Thing target, Map map, IntVec3 origin) =>
            target != null && !target.Destroyed && target.Spawned && target.Map == map &&
            (target is Pawn || target is Building_Turret) &&
            (target is not Pawn pawn || (!pawn.Dead && !pawn.Downed)) && !map.areaManager.Home[target.Position];

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (Spawned && !Dead && !Downed && CurJobDef?.defName != "RC_AbyssFaunaIdle") StartIdle();
            // A closed slab shell cushions the opening hit; it is never invulnerable.
            if (ShellClosed && dinfo.Def.ExternalViolenceFor(this)) dinfo.SetAmount(dinfo.Amount * .45f);
            base.PreApplyDamage(ref dinfo, out absorbed);
        }
        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (totalDamageDealt > 0 && dinfo.Def.ExternalViolenceFor(this)) RespondToAttack(dinfo.Instigator);
        }
        public void RespondToAttack(Thing attacker)
        {
            if (!Spawned || Dead || Downed || attacker == this || !ValidTarget(attacker, Map, Position)) return;
            provoker = attacker; provokedUntilTick = Find.TickManager.TicksGame + 1800;
            nextAttackTick = Math.Max(nextAttackTick, Find.TickManager.TicksGame + 30);
            nextWanderTick = 0;
        }
        public void ClearProvocation()
        {
            provoker = null; provokedUntilTick = 0; chargeState = 0; swimGoal = swimPosition;
        }
        private void StartIdle()
        {
            jobs?.StartJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_AbyssFaunaIdle")), JobCondition.InterruptForced);
            pather?.StopDead();
        }

        private void HitProvoker(int now)
        {
            if (!ValidProvoker()) return;
            Thing victim = provoker;
            nextAttackTick = now + Settings.retaliationCooldown;
            Rotation = Rot4.FromAngleFlat((Flat(victim.DrawPos) - swimPosition).AngleFlat());
            float dealt = victim.TakeDamage(new DamageInfo(Settings.damageDef ?? DamageDefOf.Bite,
                Settings.retaliationDamage, .08f, -1f, this)).totalDamageDealt;
            if (dealt <= 0 || victim is not Pawn pawn || pawn.Dead || !pawn.RaceProps.IsFlesh) return;
            if (Settings.onHitEffect == "RC_AbyssVenom") Hediff_AbyssVenom.Apply(pawn, this);
            else if (Settings.onHitEffect == "RC_AbyssInk")
            {
                var ink = DefDatabase<HediffDef>.GetNamed("RC_AbyssInk");
                Hediff effect = pawn.health.hediffSet.GetFirstHediffOfDef(ink);
                if (effect == null) pawn.health.AddHediff(ink);
                else if (effect.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears expires)
                    expires.ticksToDisappear = 300;
                FleckMaker.ThrowSmoke(pawn.DrawPos, Map, .5f);
            }
        }

        private bool TickDash(int now)
        {
            if (chargeState == 1)
            {
                if (now - chargeStarted >= Settings.windupTicks) { chargeState = 2; chargeStarted = now; }
                return true;
            }
            if (chargeState == 2)
            {
                if ((Flat(provoker.DrawPos) - swimPosition).sqrMagnitude <= Settings.retaliationRange * Settings.retaliationRange &&
                    GenSight.LineOfSight(Position, provoker.Position, Map, true))
                { HitProvoker(now); chargeState = 0; return true; }
                if (now - chargeStarted >= 36 || !MoveTowards(swimPosition + dashDirection, Settings.dashSpeed, now))
                { chargeState = 0; nextAttackTick = now + Settings.retaliationCooldown; }
                return true;
            }
            Vector3 delta = Flat(provoker.DrawPos) - swimPosition;
            if (now < nextAttackTick || delta.sqrMagnitude < 2f || delta.sqrMagnitude > 7f * 7f ||
                !GenSight.LineOfSight(Position, provoker.Position, Map, true)) return false;
            dashDirection = delta.normalized; Rotation = Rot4.FromAngleFlat(dashDirection.AngleFlat());
            chargeState = 1; chargeStarted = now;
            return true;
        }

        private void TickLaser(int now)
        {
            float distance = (Flat(provoker.DrawPos) - swimPosition).magnitude;
            if (distance > 14f || !GenSight.LineOfSight(Position, provoker.Position, Map, true))
            { chargeState = 0; return; }
            Rotation = Rot4.FromAngleFlat((Flat(provoker.DrawPos) - swimPosition).AngleFlat());
            if (chargeState == 1)
            {
                if (now - chargeStarted >= Settings.windupTicks)
                {
                    AbyssLaserShot.Fire(this, provoker);
                    chargeState = 0; nextAttackTick = now + Settings.retaliationCooldown;
                }
            }
            else if (now >= nextAttackTick) { chargeState = 1; chargeStarted = now; }
        }

        public bool SegmentClear(Vector3 from, Vector3 to)
        {
            int steps = Math.Max(1, Mathf.CeilToInt((to - from).magnitude / .2f));
            const float clearance = .22f;
            for (int i = 1; i <= steps; i++)
            {
                Vector3 point = Vector3.Lerp(from, to, i / (float)steps);
                if (!CanOccupy(Map, point.ToIntVec3(), Settings) ||
                    !CanOccupy(Map, (point + new Vector3(clearance, 0, clearance)).ToIntVec3(), Settings) ||
                    !CanOccupy(Map, (point + new Vector3(clearance, 0, -clearance)).ToIntVec3(), Settings) ||
                    !CanOccupy(Map, (point + new Vector3(-clearance, 0, clearance)).ToIntVec3(), Settings) ||
                    !CanOccupy(Map, (point - new Vector3(clearance, 0, clearance)).ToIntVec3(), Settings)) return false;
            }
            return true;
        }
        private bool MoveTowards(Vector3 goal, float speed, int now)
        {
            Vector3 delta = goal - swimPosition;
            if (delta.sqrMagnitude < .01f) return false;
            speed *= Math.Max(.15f, health.capacities.GetLevel(PawnCapacityDefOf.Moving));
            Vector3 direction = delta.normalized;
            Vector3 point = swimPosition + direction * Math.Min(speed / 60f, delta.magnitude);
            if (!SegmentClear(swimPosition, point)) { nextWanderTick = now + 30; return false; }
            swimPosition = point;
            if (point.ToIntVec3() != Position)
            {
                // Glowing fauna carry small glowers. Native light rectangles
                // are dirtied on cell transitions, never by a whole-map pulse.
                CompGlower glower = this.TryGetComp<CompGlower>();
                if (glower != null) Map.glowGrid.DeRegisterGlower(glower);
                Position = point.ToIntVec3();
                if (glower != null) Map.glowGrid.RegisterGlower(glower);
            }
            Rotation = Rot4.FromAngleFlat(direction.AngleFlat());
            return true;
        }
        private void ChooseWanderGoal(int now, bool fleeing)
        {
            nextWanderTick = now + Rand.Range(180, 420); swimGoal = swimPosition;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                float angle = Rand.Range(0f, Mathf.PI * 2f);
                Vector3 direction = new(Mathf.Sin(angle), 0, Mathf.Cos(angle));
                if (fleeing) direction = ((swimPosition - Flat(provoker.DrawPos)).normalized * 2f + direction).normalized;
                Vector3 point = swimPosition + direction * Rand.Range(1.5f, 5f);
                if (!SegmentClear(swimPosition, point)) continue;
                swimGoal = point; return;
            }
        }

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            if (!Dead && Spawned && !deathEffectMade && Settings != null && (Settings.deathBurst || Settings.deathPoison))
            {
                Thing attacker = dinfo?.Instigator;
                if (!ValidTarget(attacker, Map, Position)) attacker = ValidProvoker() ? provoker : null;
                if (attacker != null)
                {
                    deathEffectMade = true;
                    AbyssRetaliationEffect.Create(this, attacker, Settings.deathBurst);
                }
            }
            base.Kill(dinfo, exactCulprit);
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            if (IsCamouflaged)
                graphic = camouflagedGraphic ??= graphic.GetColoredVersion(graphic.Shader, new Color(.45f, .58f, .58f), Color.white);
            Vector2 size = graphic.drawSize;
            SetSilhouetteData(Drawer.renderer, graphic, DrawPos);
            Graphics.DrawMesh(Rotation == Rot4.West && graphic.WestFlipped ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(DrawPos, Quaternion.identity, new Vector3(size.x, 1, size.y)), graphic.MatAt(Rotation, this), 0);
            if (chargeState == 1)
                GenDraw.DrawRadiusRing(Position, Settings.laser ? 1.5f : .8f, Settings.laser ? Color.red : Color.yellow);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref movementInitialized, "abyssMovementInitialized");
            Scribe_Values.Look(ref movementMapId, "abyssMovementMapId", -1);
            Scribe_Values.Look(ref swimPosition, "abyssSwimPosition"); Scribe_Values.Look(ref swimGoal, "abyssSwimGoal");
            Scribe_Values.Look(ref nextWanderTick, "abyssNextWanderTick");
            Scribe_Values.Look(ref provokedUntilTick, "abyssProvokedUntilTick"); Scribe_Values.Look(ref nextAttackTick, "abyssNextAttackTick");
            Scribe_Values.Look(ref chargeState, "abyssChargeState"); Scribe_Values.Look(ref chargeStarted, "abyssChargeStarted");
            Scribe_Values.Look(ref dashDirection, "abyssDashDirection"); Scribe_Values.Look(ref deathEffectMade, "abyssDeathEffectMade");
            Scribe_References.Look(ref provoker, "abyssProvoker");
        }
        private static Vector3 Flat(Vector3 value) => new(value.x, 0f, value.z);
    }

    public sealed class JobGiver_AbyssCreature : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_AbyssFaunaIdle"));
    }
    public sealed class JobDriver_AbyssFaunaIdle : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;
        protected override IEnumerable<Toil> MakeNewToils() { yield return Toils_General.Wait(180); }
    }

    public sealed class AbyssLaserShot : AstralShieldBullet
    {
        private Thing retaliationTarget;
        public Thing RetaliationTarget => retaliationTarget;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public static AbyssLaserShot Fire(AbyssCreature source, Thing target)
        {
            if (source?.Spawned != true || !AbyssCreature.ValidTarget(target, source.Map, source.Position)) return null;
            var shot = (AbyssLaserShot)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_AbyssLaserShot"));
            shot.retaliationTarget = target;
            GenSpawn.Spawn(shot, source.Position, source.Map);
            shot.Launch(source, source.DrawPos, target, target,
                ProjectileHitFlags.IntendedTarget | ProjectileHitFlags.NonTargetWorld, preventFriendlyFire: true);
            return shot;
        }
        internal bool ThreatensShieldFaction(Faction faction) => faction != null && retaliationTarget?.Spawned == true &&
            retaliationTarget.Map == Map && retaliationTarget.Faction == faction;
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            // World objects still intercept through the native projectile path,
            // but neither walls nor bystanders receive retaliation damage.
            if (hitThing != retaliationTarget || !AbyssCreature.ValidTarget(retaliationTarget, Map, Position)) hitThing = null;
            base.Impact(hitThing, blockedByShield);
        }
        public override void ExposeData() { base.ExposeData(); Scribe_References.Look(ref retaliationTarget, "abyssLaserTarget"); }
    }

    [StaticConstructorOnStartup]
    internal static class AbyssNeutralProjectileShieldCompatibility
    {
        static AbyssNeutralProjectileShieldCompatibility()
        {
            // Reuse the existing narrow neutral-projectile eligibility bridge.
            // Native geometry, interception, shield energy and other projectiles
            // remain unchanged; the original toad result is never replaced.
            var harmony = new Harmony("cross.rimcalamity.abyss.fauna.shield");
            foreach (string method in new[] { "ThingThreat", "FactionThreat" })
                harmony.Patch(AccessTools.Method(typeof(NuclearToadShieldCompatibility), method),
                    postfix: new HarmonyMethod(typeof(AbyssNeutralProjectileShieldCompatibility), nameof(AllowRetaliation)));
        }
        private static void AllowRetaliation(Faction faction, Projectile projectile, ref bool __result)
        {
            if (!__result && projectile is AbyssLaserShot shot && shot.ThreatensShieldFaction(faction)) __result = true;
        }
    }

    // A visual warning/cloud with an explicit target, not a radial damage source.
    // The dead animal stays a normal native corpse throughout the warning.
    public sealed class AbyssRetaliationEffect : Thing
    {
        private Pawn source;
        private Thing target;
        private int created, nextPulse;
        private bool explosion;
        public Thing RetaliationTarget => target;
        public bool Explosion => explosion;
        public static void Create(AbyssCreature source, Thing target, bool explosion)
        {
            var effect = (AbyssRetaliationEffect)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(
                explosion ? "RC_AbyssCannonballBurst" : "RC_AbyssMinnowCloud"));
            effect.source = source; effect.target = target; effect.explosion = explosion;
            effect.created = effect.nextPulse = Find.TickManager.TicksGame;
            GenSpawn.Spawn(effect, source.Position, source.Map);
        }
        protected override void Tick()
        {
            base.Tick();
            int now = Find.TickManager.TicksGame;
            int age = now - created;
            if (explosion)
            {
                if (age < 60) return;
                if (CanAffect(4.5f)) target.TakeDamage(new DamageInfo(DamageDefOf.Bomb, 18f, .1f, -1f, source));
                FleckMaker.ThrowDustPuff(DrawPos, Map, 1.8f);
                Destroy();
            }
            else
            {
                if (age >= 240) { Destroy(); return; }
                if (now < nextPulse) return;
                nextPulse = now + 60;
                if (CanAffect(2.5f) && target is Pawn pawn && pawn.RaceProps.IsFlesh) Hediff_AbyssVenom.Apply(pawn, source);
                FleckMaker.ThrowSmoke(DrawPos, Map, .6f);
            }
        }
        private bool CanAffect(float radius) => AbyssCreature.ValidTarget(target, Map, Position) &&
            (target.DrawPos.Yto0() - DrawPos.Yto0()).sqrMagnitude <= radius * radius &&
            GenSight.LineOfSight(Position, target.Position, Map, true);
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (Spawned && !Position.Fogged(Map)) GenDraw.DrawRadiusRing(Position, explosion ? 4.5f : 2.5f,
                explosion ? new Color(1f, .15f, .12f) : new Color(.55f, .65f, .2f));
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "abyssEffectSource"); Scribe_References.Look(ref target, "abyssEffectTarget");
            Scribe_Values.Look(ref created, "abyssEffectCreated"); Scribe_Values.Look(ref nextPulse, "abyssEffectNextPulse");
            Scribe_Values.Look(ref explosion, "abyssEffectExplosion");
        }
    }

    public sealed class Hediff_AbyssVenom : Hediff
    {
        private Pawn source;
        private int expires, nextPulse;
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame >= expires;
        public static void Apply(Pawn victim, Pawn source)
        {
            if (victim == null || victim.Dead || !victim.RaceProps.IsFlesh || victim.GetStatValue(StatDefOf.ToxicResistance) >= 1f) return;
            var def = DefDatabase<HediffDef>.GetNamed("RC_AbyssVenom");
            var effect = victim.health.hediffSet.GetFirstHediffOfDef(def) as Hediff_AbyssVenom;
            if (effect == null)
            {
                effect = (Hediff_AbyssVenom)HediffMaker.MakeHediff(def, victim);
                effect.nextPulse = Find.TickManager.TicksGame + 60;
                victim.health.AddHediff(effect);
            }
            effect.source = source; effect.expires = Find.TickManager.TicksGame + 300;
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextPulse || now >= expires || pawn.Dead || !pawn.Spawned) return;
            nextPulse = now + 60;
            // Rotting only subtracts a Thing's hit points; Pawns require an
            // injury worker. Internal toxin damage neither re-provokes animals
            // nor creates an extra poisoning status on each pulse.
            pawn.TakeDamage(new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_AbyssVenomDamage"),
                1f, 0f, -1f, source));
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "abyssVenomSource");
            Scribe_Values.Look(ref expires, "abyssVenomExpires"); Scribe_Values.Look(ref nextPulse, "abyssVenomPulse");
        }
    }
}
