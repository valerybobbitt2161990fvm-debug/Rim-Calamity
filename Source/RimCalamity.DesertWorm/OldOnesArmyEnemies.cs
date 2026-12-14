using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimCalamity.Framework.Summoning;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // These portal creatures use their native core HP as the encounter health pool.
    // Injury bookkeeping and armor remain native; a shared core must not count one wound as simultaneous organ failures.
    public sealed class Hediff_EtherianIntegrity : Hediff
    {
        public override bool Visible => false;
        public override bool CauseDeathNow() => base.CauseDeathNow() ||
            pawn is OldOnesArmyEnemy && Part != null && pawn.health.hediffSet.GetPartHealth(Part) <= 0f;
    }

    public sealed class OldOnesArmyEnemyProperties : DefModExtension
    {
        public string role = "Goblin";
        public float damage = 4.5f, crystalDamage = 5f, armorPenetration = .02f;
        public float range = 1.6f, defenderRadius = 2.2f, drawSize = 1.35f, blastRadius = 1.35f;
        public int cooldownTicks = 120, windupTicks = 30, diveTicks = 30;
        public ThingDef projectile;
        public ThingDef weapon;
        public DamageDef damageDef;
        public int healInterval = 600, summonInterval = 480, healTargets = 3;
        public float healRadius = 8f, healAmount = 4f;
        public PawnKindDef skeletonKind;
    }

    // Native pawns keep health, armor, hostility and attack-target registration. Only movement and attacks are custom.
    public sealed partial class OldOnesArmyEnemy : Pawn
    {
        private int encounterId, nextSearch, nextAttack, attackAt, diveUntil, nextHeal, nextSummon;
        private bool removed, initialized, moving, facesWest, weaponIssued;
        private Vector3 position, attackPoint;
        private IntVec3 waypoint = IntVec3.Invalid;
        private Thing target, pendingTarget;
        private ThingWithComps pendingWeapon, issuedWeapon;
        public int EncounterId => encounterId;
        public Thing CombatTarget => target;
        public bool WindingUp => attackAt > 0;
        public Vector3 TelegraphPoint => attackPoint;
        public OldOnesArmyEnemyProperties Config => def.GetModExtension<OldOnesArmyEnemyProperties>();
        public bool HasRequiredWeapon => Config.weapon == null || equipment?.Primary?.def == Config.weapon;
        private bool UsesProjectile => Config.projectile != null && HasRequiredWeapon;
        private float AttackRange => HasRequiredWeapon ? Config.range : 1.6f;
        private int AttackWindup => HasRequiredWeapon ? Config.windupTicks : 30;
        private int AttackCooldown => HasRequiredWeapon ? Config.cooldownTicks : 120;
        private OldOnesArmyEvent Event => Map?.GetComponent<OldOnesArmyEvent>();
        public void BindEvent(int id) { encounterId = id; removed = false; }
        public override Vector3 DrawPos => initialized && Spawned ? new Vector3(position.x, AltitudeLayer.Pawn.AltitudeFor(), position.z) : base.DrawPos;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            // The saved guard also migrates a pre-equipment event pawn once. A disarmed pawn
            // keeps the flag, so loading or respawning it never creates another weapon.
            if (Config.weapon != null && !weaponIssued)
            {
                weaponIssued = true;
                equipment ??= new Pawn_EquipmentTracker(this);
                if (equipment.Primary == null)
                    equipment.AddEquipment((ThingWithComps)ThingMaker.MakeThing(Config.weapon));
                if (equipment.Primary.def == Config.weapon) issuedWeapon = equipment.Primary;
            }
            HediffDef integrity = DefDatabase<HediffDef>.GetNamed("RC_EtherianIntegrity");
            // Hediffs persist normally. This also migrates pre-fix event pawns without adding duplicates on reload.
            if (health.hediffSet.GetFirstHediffOfDef(integrity) == null)
                health.AddHediff(integrity, RaceProps.body.corePart);
            if (!initialized) { position = Position.ToVector3Shifted().Yto0(); initialized = true; }
            if (visualFacing < 0)
            {
                visualFacing = Rotation.AsInt;
                if (Event?.Crystal is { Spawned: true } crystal) Face(crystal.DrawPos);
            }
            if (!respawningAfterLoad)
            {
                int now = Find.TickManager.TicksGame;
                nextAttack = now + 60; nextHeal = now + Config.healInterval; nextSummon = now + Config.summonInterval;
                nextSearch = now + thingIDNumber % 15;
            }
        }
        protected override void Tick()
        {
            if (Event?.Resolving == true) { pather?.StopDead(); moving = false; return; }
            base.Tick();
            if (!Spawned || Dead) return;
            if (Downed) { Kill(null); return; }
            OldOnesArmyEvent encounter = Event;
            if (encounter == null || !encounter.Active || encounter.EncounterId != encounterId) { Destroy(DestroyMode.Vanish); return; }
            pather?.StopDead(); moving = false;
            int now = Find.TickManager.TicksGame;
            if (Config.role == "DarkMage") Support(encounter, now);
            if (!Spawned || !encounter.Active) return;
            if (diveUntil > 0) { TickDive(encounter, now); return; }
            if (attackAt > 0)
            {
                Face(attackPoint);
                if (now >= attackAt) ResolveAttack(encounter, now);
                return;
            }
            if (now >= nextSearch)
            {
                nextSearch = now + 15;
                target = FindDefender(encounter);
            }
            if (!ValidDefender(target, this)) target = null;
            Thing destination = target ?? encounter.Crystal;
            if (destination == null || !destination.Spawned) return;
            float distance = Vector3.Distance(position, destination.DrawPos.Yto0());
            bool contactAttack = !UsesProjectile && Config.role != "Wyvern";
            if (distance <= AttackRange && ClearLine(Map, Position, destination.Position) &&
                (!contactAttack || MeleeReachable(destination)))
            {
                Face(destination.DrawPos);
                if (now >= nextAttack) BeginAttack(destination, now);
                return;
            }
            MoveTowardCrystal(encounter, target);
        }

        // Invulnerable summons are not physical defenders; they remain free to attack this pawn.
        public static bool ValidDefender(Thing victim, Pawn attacker)
        {
            if (victim == null || attacker == null || !victim.Spawned || victim.Map != attacker.Map ||
                victim == attacker || victim is ISummonedSource || !attacker.HostileTo(victim)) return false;
            if (victim is Pawn pawn) return !pawn.Dead && !pawn.Downed;
            return victim is Building_Turret;
        }
        private Thing FindDefender(OldOnesArmyEvent encounter)
        {
            Thing best = null; float bestDistance = Config.defenderRadius * Config.defenderRadius;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Position, Config.defenderRadius, true))
            {
                if (!cell.InBounds(Map)) continue;
                foreach (Thing candidate in cell.GetThingList(Map))
                {
                    if (!ValidDefender(candidate, this) || !ClearLine(Map, Position, candidate.Position)) continue;
                    float score = (candidate.DrawPos.Yto0() - position).sqrMagnitude;
                    if (score < bestDistance) { bestDistance = score; best = candidate; }
                }
            }
            return best;
        }
        public static bool ClearLine(Map map, IntVec3 start, IntVec3 end)
        {
            if (map == null || !start.InBounds(map) || !end.InBounds(map)) return false;
            foreach (IntVec3 cell in GenSight.PointsOnLineOfSight(start, end))
            {
                if (cell == start || cell == end) continue;
                Thing wall = cell.GetEdifice(map);
                if (wall is Building_Door door ? !door.Open || !door.HoldOpen : wall?.def.Fillage == FillCategory.Full) return false;
            }
            return true;
        }
        private void BeginAttack(Thing victim, int now)
        {
            pendingTarget = victim;
            pendingWeapon = Config.weapon != null && HasRequiredWeapon ? equipment.Primary : null;
            attackPoint = victim.DrawPos.Yto0();
            attackAt = now + Math.Max(1, AttackWindup);
            waypoint = IntVec3.Invalid;
        }
        private bool MeleeReachable(Thing victim)
        {
            // Continuous positions can be only 1.55 cells apart while occupying non-adjacent cells.
            // Native Wait_Combat only retaliates against adjacent pawns. Match native touch reachability both ways.
            return victim?.Spawned == true && victim.Map == Map && this.CanReachImmediate(victim, PathEndMode.Touch) &&
                (victim is not Pawn defender || defender.CanReachImmediate(this, PathEndMode.Touch));
        }
        private void ResolveAttack(OldOnesArmyEvent encounter, int now)
        {
            attackAt = 0; nextAttack = now + AttackCooldown;
            // The very item which began the throw must still be equipped. This also safely
            // cancels a pre-migration saved windup whose pending equipment was not recorded.
            if (Config.weapon != null && pendingWeapon != (HasRequiredWeapon ? equipment?.Primary : null))
            {
                pendingWeapon = null; pendingTarget = null; return;
            }
            attackReleasedAt = now;
            if (Config.role == "Wyvern")
            {
                // A fixed destination and visible wind-up permit sidestepping. The dive remains targetable.
                diveUntil = now + Config.diveTicks;
                return;
            }
            if (UsesProjectile)
                OldOnesArmyProjectile.Fire(this, attackPoint, Config);
            else if (MeleeReachable(pendingTarget) &&
                Vector3.Distance(position, pendingTarget.DrawPos.Yto0()) <= AttackRange + .15f && ClearLine(Map, Position, pendingTarget.Position))
                Strike(pendingTarget, encounter);
            pendingTarget = null; pendingWeapon = null;
        }
        private void Strike(Thing victim, OldOnesArmyEvent encounter)
        {
            if (encounter.Resolving) return;
            if (victim == encounter.Crystal)
            {
                ContactFeedback(victim);
                encounter.DamageCrystal(HasRequiredWeapon ? Config.crystalDamage : 4f, this);
            }
            else if (ValidDefender(victim, this))
            {
                ContactFeedback(victim);
                victim.TakeDamage(new DamageInfo(HasRequiredWeapon ? Config.damageDef ?? DamageDefOf.Blunt : DamageDefOf.Blunt,
                    HasRequiredWeapon ? Config.damage : 4f, HasRequiredWeapon ? Config.armorPenetration : 0f, -1, this));
            }
        }
        private void TickDive(OldOnesArmyEvent encounter, int now)
        {
            Vector3 next = Vector3.MoveTowards(position, attackPoint, Math.Max(.08f, Config.range / Math.Max(1, Config.diveTicks)));
            // Flying ignores low cover, but never passes closed doors or a wall corner.
            if (SafeSegment(position, next)) SetPosition(next); else diveUntil = now;
            if (now < diveUntil && Vector3.Distance(position, attackPoint) > .12f) return;
            diveUntil = 0; pendingTarget = null;
            Map map = Map;
            // Destroying the crystal synchronously finishes the event and destroys this pawn.
            // Resolve the query before any damage and stop immediately after event cleanup.
            Thing[] victims = ThingsNear(position, 1.15f).ToArray();
            foreach (Thing victim in victims)
            {
                if (!Spawned || Map != map || !encounter.Active) return;
                if (victim.Spawned && victim.Map == map && ClearLine(map, Position, victim.Position)) Strike(victim, encounter);
            }
            if (Spawned && Map == map && encounter.Active) FleckMaker.ThrowDustPuff(DrawPos, map, .4f);
        }
        private IEnumerable<Thing> ThingsNear(Vector3 at, float radius)
        {
            var seen = new HashSet<Thing>();
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(at.ToIntVec3(), radius + .7f, true))
                if (cell.InBounds(Map)) foreach (Thing thing in cell.GetThingList(Map).ToArray())
                    if (seen.Add(thing) && (thing.DrawPos.Yto0() - at).sqrMagnitude <= radius * radius) yield return thing;
        }
        private void MoveTowardCrystal(OldOnesArmyEvent encounter, Thing defender)
        {
            if (!waypoint.IsValid || Vector3.Distance(position, waypoint.ToVector3Shifted().Yto0()) < .06f ||
                !OldOnesArmyEvent.OpenEventCell(Map, waypoint))
            {
                waypoint = IntVec3.Invalid;
                int currentDistance = encounter.PathDistanceAt(Position);
                float best = float.MaxValue;
                foreach (IntVec3 direction in GenAdj.CardinalDirections)
                {
                    IntVec3 cell = Position + direction;
                    if (!OldOnesArmyEvent.OpenEventCell(Map, cell)) continue;
                    int distance = encounter.PathDistanceAt(cell);
                    if (distance < 0 || currentDistance >= 0 && distance >= currentDistance) continue;
                    float score = distance;
                    if (defender != null) score += cell.DistanceToSquared(defender.Position) * .05f;
                    if (score < best) { best = score; waypoint = cell; }
                }
            }
            if (!waypoint.IsValid) return;
            Vector3 next = Vector3.MoveTowards(position, waypoint.ToVector3Shifted().Yto0(), this.GetStatValue(StatDefOf.MoveSpeed) / 60f);
            if (!SafeSegment(position, next)) { waypoint = IntVec3.Invalid; return; }
            Face(next); moving = true; SetPosition(next);
        }
        private bool SafeSegment(Vector3 start, Vector3 end)
        {
            IntVec3 from = start.ToIntVec3(), to = end.ToIntVec3();
            if (from == to) return true;
            if (!OldOnesArmyEvent.OpenEventCell(Map, to)) return false;
            int dx = to.x - from.x, dz = to.z - from.z;
            if (Math.Abs(dx) > 1 || Math.Abs(dz) > 1) return false;
            return dx == 0 || dz == 0 || OldOnesArmyEvent.OpenEventCell(Map, from + new IntVec3(dx, 0, 0)) &&
                OldOnesArmyEvent.OpenEventCell(Map, from + new IntVec3(0, 0, dz));
        }
        private void SetPosition(Vector3 next)
        {
            position = next.Yto0();
            IntVec3 cell = position.ToIntVec3();
            if (cell != Position) Position = cell;
        }
        private void Face(Vector3 at)
        {
            Vector3 delta = at.Yto0() - position;
            if (delta.sqrMagnitude < .001f) return;
            Rotation = Math.Abs(delta.x) > Math.Abs(delta.z) ? (delta.x < 0 ? Rot4.West : Rot4.East) : (delta.z < 0 ? Rot4.South : Rot4.North);
            visualFacing = Rotation.AsInt;
            if (Math.Abs(delta.x) > .01f) facesWest = delta.x < 0;
        }
        private void Support(OldOnesArmyEvent encounter, int now)
        {
            if (now >= nextHeal)
            {
                nextHeal = now + Config.healInterval;
                int healed = 0;
                foreach (Pawn ally in Map.mapPawns.AllPawnsSpawned.ToArray())
                {
                    if (ally == this || !encounter.IsEventEnemy(ally) || ally.Dead || ally.Downed ||
                        !ally.Position.InHorDistOf(Position, Config.healRadius) || !ClearLine(Map, Position, ally.Position)) continue;
                    float remaining = Config.healAmount;
                    foreach (Hediff_Injury injury in ally.health.hediffSet.hediffs.OfType<Hediff_Injury>().ToArray())
                    {
                        if (injury.IsPermanent()) continue;
                        float amount = Math.Min(remaining, injury.Severity); injury.Heal(amount); remaining -= amount;
                        if (remaining <= 0) break;
                    }
                    if (remaining < Config.healAmount)
                    {
                        FleckMaker.ThrowLightningGlow(ally.DrawPos, Map, .5f);
                        if (++healed >= Config.healTargets) break;
                    }
                }
            }
            if (now < nextSummon) return;
            nextSummon = now + Config.summonInterval;
            if (Config.skeletonKind == null || !encounter.CanSummonSkeleton) return;
            IntVec3 cell = GenRadial.RadialCellsAround(Position, 2.5f, false).FirstOrDefault(c =>
                OldOnesArmyEvent.OpenEventCell(Map, c) && encounter.PathDistanceAt(c) >= 0 &&
                c.GetThingList(Map).All(t => t is not Pawn), IntVec3.Invalid);
            if (!cell.IsValid) return;
            var skeleton = (OldOnesArmyEnemy)PawnGenerator.GeneratePawn(Config.skeletonKind, Faction);
            skeleton.BindEvent(encounterId);
            GenSpawn.Spawn(skeleton, cell, Map);
            if (!encounter.TryRegisterSummonedSkeleton(skeleton)) skeleton.Destroy(DestroyMode.Vanish);
            else FleckMaker.ThrowDustPuff(skeleton.DrawPos, Map, .55f);
        }
        private void NotifyRemoved(Map map)
        {
            if (removed || map == null) return;
            removed = true; map.GetComponent<OldOnesArmyEvent>()?.NotifyEnemyGone(this);
        }
        private void ClearEventEquipment()
        {
            equipment?.DestroyAllEquipment();
            // A deliberately dropped item may already be on the map or held by somebody
            // else. Its saved identity lets cleanup remove only this event-issued item,
            // without scanning maps/containers or leaving a farmable disarm reward.
            if (issuedWeapon is { Destroyed: false }) issuedWeapon.Destroy(DestroyMode.Vanish);
            issuedWeapon = null; pendingWeapon = null;
        }
        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            if (Dead || Destroyed) return;
            Map map = Map; Vector3 deathPosition = DrawPos;
            // Portal creatures and their issued equipment vanish together. Destroy before
            // native Kill can drop the weapon; wave rewards remain the only event rewards.
            ClearEventEquipment();
            base.Kill(dinfo, exactCulprit);
            if (!Dead) return;
            if (map != null && dinfo.HasValue) OldOnesArmyPresentation.DeathPuff(deathPosition, map, Config.role == "Skeleton");
            NotifyRemoved(map); Corpse?.Destroy(DestroyMode.Vanish);
        }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            if (Destroyed) return;
            ClearEventEquipment();
            Map map = Map; base.Destroy(mode); NotifyRemoved(map);
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead || phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            DrawCombatBody(graphic);
            if (attackAt > 0 || diveUntil > 0)
            {
                bool markedGround = Config.role == "Bomber" || Config.role == "Wyvern";
                GenDraw.DrawRadiusRing(markedGround ? attackPoint.ToIntVec3() : Position,
                    markedGround ? Config.blastRadius : .6f, new Color(1f, .5f, .16f));
            }
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref encounterId, "rcOoaEncounterId"); Scribe_Values.Look(ref removed, "rcOoaRemoved");
            Scribe_Values.Look(ref initialized, "rcOoaInitialized"); Scribe_Values.Look(ref position, "rcOoaPosition");
            Scribe_Values.Look(ref facesWest, "rcOoaFacesWest"); Scribe_Values.Look(ref waypoint, "rcOoaWaypoint", IntVec3.Invalid);
            Scribe_References.Look(ref target, "rcOoaTarget"); Scribe_References.Look(ref pendingTarget, "rcOoaPendingTarget");
            Scribe_Values.Look(ref attackPoint, "rcOoaAttackPoint"); Scribe_Values.Look(ref nextSearch, "rcOoaNextSearch");
            Scribe_Values.Look(ref nextAttack, "rcOoaNextAttack"); Scribe_Values.Look(ref attackAt, "rcOoaAttackAt");
            Scribe_Values.Look(ref diveUntil, "rcOoaDiveUntil"); Scribe_Values.Look(ref nextHeal, "rcOoaNextHeal");
            Scribe_Values.Look(ref nextSummon, "rcOoaNextSummon");
            Scribe_Values.Look(ref visualFacing, "rcOoaVisualFacing", -1);
            Scribe_Values.Look(ref weaponIssued, "rcOoaWeaponIssued");
            Scribe_References.Look(ref pendingWeapon, "rcOoaPendingWeapon");
            Scribe_References.Look(ref issuedWeapon, "rcOoaIssuedWeapon");
        }
    }

    // Native flight retains interception by personal and area shields. Hits use normal native DamageInfo/armor.
    public sealed class OldOnesArmyProjectile : AstralShieldBullet
    {
        private OldOnesArmyEnemy source;
        private int encounterId, age;
        private float damage, crystalDamage, penetration, radius;
        private bool bomb;
        private DamageDef damageType;
        private Vector3 previous;
        private IntVec3 lastCell = IntVec3.Invalid;
        public override int DamageAmount => Mathf.RoundToInt(damage);
        public override float ArmorPenetration => penetration;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public static void Fire(OldOnesArmyEnemy shooter, Vector3 end, OldOnesArmyEnemyProperties settings)
        {
            if (!shooter.Spawned || settings.projectile == null || !shooter.HasRequiredWeapon) return;
            var shot = (OldOnesArmyProjectile)ThingMaker.MakeThing(settings.projectile);
            shot.source = shooter; shot.encounterId = shooter.EncounterId;
            shot.damage = settings.damage; shot.crystalDamage = settings.crystalDamage;
            shot.penetration = settings.armorPenetration; shot.damageType = settings.damageDef ?? DamageDefOf.Blunt;
            shot.bomb = settings.role == "Bomber"; shot.radius = settings.blastRadius;
            Vector3 start = shooter.DrawPos.Yto0();
            GenSpawn.Spawn(shot, shooter.Position, shooter.Map);
            shot.Launch(shooter, start, end.ToIntVec3(), end.ToIntVec3(), ProjectileHitFlags.None, preventFriendlyFire: true);
            shot.origin = start; shot.destination = end;
            shot.lifetime = shot.ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(shot.StartingTicksToImpact));
            shot.previous = start;
        }
        private bool CurrentEncounter(out OldOnesArmyEvent encounter)
        {
            encounter = Map?.GetComponent<OldOnesArmyEvent>();
            return encounter?.Active == true && !encounter.Resolving && encounter.EncounterId == encounterId && source != null && source.EncounterId == encounterId;
        }
        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++)
            {
                if (++age > 600 || !CurrentEncounter(out _)) { Destroy(); return; }
                previous = ExactPosition.Yto0();
                base.TickInterval(1);
                if (Spawned) Sweep(previous, ExactPosition.Yto0());
            }
        }
        private void Sweep(Vector3 from, Vector3 to)
        {
            if (!CurrentEncounter(out OldOnesArmyEvent encounter)) { Destroy(); return; }
            int count = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / .15f));
            for (int i = 0; i <= count && Spawned; i++)
            {
                Vector3 point = Vector3.Lerp(from, to, i / (float)count);
                IntVec3 cell = point.ToIntVec3();
                if (!cell.InBounds(Map)) { Destroy(); return; }
                if (cell == lastCell) continue;
                lastCell = cell;
                Thing wall = cell.GetEdifice(Map);
                if (wall == encounter.Crystal)
                {
                    if (bomb) Detonate(point, encounter);
                    else { Hit(wall, encounter); if (!Destroyed) Destroy(); }
                    return;
                }
                if (wall is Building_Door door ? !door.Open : wall?.def.Fillage == FillCategory.Full)
                { Detonate(point, encounter); return; }
                if (bomb) continue;
                foreach (Thing victim in cell.GetThingList(Map).ToArray())
                {
                    if (victim == encounter.Crystal || ProjectileDefender(victim))
                    { Hit(victim, encounter); if (!Destroyed) Destroy(); return; }
                    if (victim != source && victim.def.category == ThingCategory.Building && victim.def.fillPercent > 0 &&
                        victim is not Building_Door && Rand.Chance(victim.def.fillPercent * .65f))
                    { Destroy(); return; }
                }
            }
        }
        private bool ProjectileDefender(Thing victim) => victim?.Spawned == true && victim.Map == Map && victim != source &&
            victim is not ISummonedSource && OldOnesArmyEvent.HostileEventSource(source, victim.Faction) &&
            victim.HostileTo(source.Faction) &&
            (victim is Pawn pawn ? !pawn.Dead && !pawn.Downed : victim is Building_Turret);
        private void Hit(Thing victim, OldOnesArmyEvent encounter)
        {
            if (encounter.Resolving) return;
            if (victim == encounter.Crystal) encounter.DamageCrystal(crystalDamage, source);
            else if (ProjectileDefender(victim)) victim.TakeDamage(new DamageInfo(damageType, damage, penetration, -1, source));
        }
        private void Detonate(Vector3 at, OldOnesArmyEvent encounter)
        {
            Map map = Map;
            if (bomb && map != null)
            {
                var victims = new HashSet<Thing>();
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(at.ToIntVec3(), radius + .7f, true))
                    if (cell.InBounds(map)) foreach (Thing victim in cell.GetThingList(map))
                        if ((victim.DrawPos.Yto0() - at).sqrMagnitude <= radius * radius &&
                            OldOnesArmyEnemy.ClearLine(map, at.ToIntVec3(), victim.Position)) victims.Add(victim);
                foreach (Thing victim in victims)
                {
                    if (!Spawned || Map != map || !encounter.Active) break;
                    if (victim.Spawned && victim.Map == map) Hit(victim, encounter);
                }
                if (Spawned && Map == map)
                { FleckMaker.ThrowDustPuff(at, map, 1f); FleckMaker.ThrowLightningGlow(at, map, .7f); }
            }
            if (!Destroyed) Destroy();
        }
        protected override void ImpactSomething()
        {
            if (!Spawned) return;
            Sweep(previous, ExactPosition.Yto0());
            if (Spawned && CurrentEncounter(out OldOnesArmyEvent encounter)) Detonate(ExactPosition.Yto0(), encounter);
            else if (!Destroyed) Destroy();
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            Vector3 at = ExactPosition;
            if (bomb)
            {
                float progress = Mathf.Clamp01(1f - ticksToImpact / Math.Max(1f, StartingTicksToImpact));
                at.z += 4f * progress * (1f - progress) * .65f;
                GenDraw.DrawRadiusRing(destination.ToIntVec3(), radius, new Color(1f, .5f, .16f));
            }
            float angle = bomb ? age * 8f : (destination - origin).AngleFlat();
            float size = bomb ? .32f : .42f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(size, 1, size)), Graphic.MatSingle, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref source, "rcOoaSource");
            Scribe_Values.Look(ref encounterId, "rcOoaEncounterId"); Scribe_Values.Look(ref age, "rcOoaAge");
            Scribe_Values.Look(ref damage, "rcOoaDamage"); Scribe_Values.Look(ref crystalDamage, "rcOoaCrystalDamage");
            Scribe_Values.Look(ref penetration, "rcOoaPenetration"); Scribe_Values.Look(ref radius, "rcOoaRadius");
            Scribe_Values.Look(ref bomb, "rcOoaBomb"); Scribe_Defs.Look(ref damageType, "rcOoaDamageType");
            Scribe_Values.Look(ref previous, "rcOoaPrevious"); Scribe_Values.Look(ref lastCell, "rcOoaLastCell", IntVec3.Invalid);
        }
    }
    public sealed class JobGiver_OldOnesArmy : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(JobDefOf.Wait, 90);
    }
    [StaticConstructorOnStartup]
    internal static class OldOnesArmyAutoAttack
    {
        static OldOnesArmyAutoAttack() => new Harmony("cross.rimcalamity.oldonesarmy.enemies").Patch(
            AccessTools.Method(typeof(JobDriver_Wait), "CheckForAutoAttack"), prefix: new HarmonyMethod(typeof(OldOnesArmyAutoAttack), nameof(Prefix)));
        private static bool Prefix(JobDriver_Wait __instance) => __instance.pawn is not OldOnesArmyEnemy;
    }
}
