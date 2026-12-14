using System;
using System.Collections.Generic;
using System.Linq;
using RimCalamity.Framework.Summoning;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public enum OldOnesArmyTowerKind { Flameburst, Ballista, ExplosiveTrap, LightningAura }
    public sealed class OldOnesArmySentrySettings : DefModExtension
    {
        public OldOnesArmyTowerKind kind;
        public float damage = 12f, armorPenetration = .08f, areaRadius = 1.2f;
        public int cooldownTicks = 90;
        public ThingDef projectile;
    }

    public sealed class OldOnesArmySentryPolicy : SentryDeploymentPolicy
    {
        public const int ManaCost = 10;
        private static OldOnesArmyEvent Event(Pawn pawn) => pawn?.Map?.GetComponent<OldOnesArmyEvent>();
        public override string Rejection(Pawn owner, ThingDef weapon, IntVec3 cell)
        {
            var encounter = Event(owner);
            if (encounter?.Active == true)
                return encounter.CanDeployEventTower(owner, out string reason) ? null : reason;
            return OldOnesArmyProgress.Current?.TierOneCleared == true ? null : "RC_OOA_OutsideLocked".Translate().ToString();
        }
        public override bool ExternalCapacity(Pawn owner, ThingDef weapon) => Event(owner)?.Active == true;
        public override bool Commit(SentryRecord record)
        {
            if (!record.externalCapacity) return OldOnesArmyProgress.Current?.TierOneCleared == true;
            var encounter = Event(record.owner);
            if (encounter?.Active != true || !encounter.TrySpendEventMana(ManaCost)) return false;
            bool registered = false;
            try { registered = encounter.RegisterEventTower(record.visual); return registered; }
            finally { if (!registered) encounter.RefundEventMana(ManaCost); }
        }
        public override bool Keep(SentryRecord record) => !record.externalCapacity || Event(record.owner)?.IsRegisteredTower(record.visual) == true;
        public override string CommandLabel(Pawn owner, ThingDef weapon)
        {
            var encounter = Event(owner);
            return encounter?.Active == true ? "RC_OOA_DeployEventTower".Translate(
                weapon.GetModExtension<SentryWeaponSettings>().sentry.LabelCap, encounter.RegisteredTowerCount, encounter.ActiveTowerCap).ToString() : null;
        }
        public override string CommandDescription(Pawn owner, ThingDef weapon)
        {
            var encounter = Event(owner);
            return encounter?.Active == true ? "RC_OOA_EventTowerDescription".Translate(ManaCost, encounter.SharedMana).ToString() :
                "RC_OOA_NormalTowerDescription".Translate().ToString();
        }
    }

    public sealed class OldOnesArmySentry : Sentry
    {
        private Thing target;
        private int nextSearch, lastAttack = -1000;
        private float facingAngle;
        public OldOnesArmySentrySettings Settings => def.GetModExtension<OldOnesArmySentrySettings>();
        public Thing CombatTarget => target;
        protected override void TickSentry(SentryRecord record)
        {
            if (record.externalCapacity && Map?.GetComponent<OldOnesArmyEvent>()?.Resolving == true) return;
            int now = Find.TickManager.TicksGame;
            if (!SummonerControl.CanEngageSentry(Owner, target)) target = null;
            if (now >= nextSearch)
            {
                nextSearch = now + 12;
                target = SummonCombat.Pick(Owner, DrawPos, Definition.attackRange, target, sentry: true);
            }
            if (target == null || now < record.nextAttackTick || !GenSight.LineOfSight(Position, target.Position, Map, true) ||
                (target.DrawPos - DrawPos).Yto0().sqrMagnitude > Definition.attackRange * Definition.attackRange) return;
            Vector3 direction = (target.DrawPos - DrawPos).Yto0();
            facingAngle = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            switch (Settings.kind)
            {
                case OldOnesArmyTowerKind.Flameburst:
                case OldOnesArmyTowerKind.Ballista:
                    if (OldOnesArmyShot.Fire(this, target) == null) return;
                    break;
                case OldOnesArmyTowerKind.ExplosiveTrap:
                case OldOnesArmyTowerKind.LightningAura:
                    OldOnesArmySentryCombat.AreaHit(this, Owner, WeaponDef, Position, Settings.areaRadius, target,
                        Settings.kind == OldOnesArmyTowerKind.LightningAura ? DamageDefOf.Burn : DamageDefOf.Blunt,
                        Settings.damage * SummonerUtility.DamageFactor(Owner), Settings.armorPenetration);
                    if (Settings.kind == OldOnesArmyTowerKind.ExplosiveTrap) FleckMaker.ThrowDustPuff(DrawPos, Map, 1f);
                    else FleckMaker.ThrowMicroSparks(DrawPos, Map);
                    break;
            }
            lastAttack = now;
            record.nextAttackTick = now + Math.Max(1, Settings.cooldownTicks);
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            var size = def.graphicData.drawSize;
            int since = Find.TickManager.TicksGame - lastAttack;
            float recoil = since >= 0 && since < 10 ? .08f * (1f - since / 10f) : 0f;
            float angle = Settings.kind == OldOnesArmyTowerKind.Ballista ? facingAngle : 0f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(DrawPos, Quaternion.AngleAxis(angle, Vector3.up),
                new Vector3(size.x * (1f + recoil), 1f, size.y * (1f - recoil))), Graphic.MatSingle, 0);
            if (Settings.kind == OldOnesArmyTowerKind.LightningAura && since >= 0 && since < 14)
                GenDraw.DrawRadiusRing(Position, Settings.areaRadius, new Color(.25f, .85f, 1f, .65f));
            if (Find.Selector.IsSelected(this)) GenDraw.DrawRadiusRing(Position, Definition.attackRange);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "rcOoaTowerTarget");
            Scribe_Values.Look(ref nextSearch, "rcOoaTowerSearch");
            Scribe_Values.Look(ref lastAttack, "rcOoaTowerAttack", -1000);
            Scribe_Values.Look(ref facingAngle, "rcOoaTowerFacing");
        }
    }

    public static class OldOnesArmySentryCombat
    {
        // The same tags, accessories and impact-time whip penalty as the shared summon pipeline.
        // Authorizing a shot does not authorize collateral hits on unrelated neutral or friendly targets.
        public static float Hit(Thing source, Pawn owner, ThingDef weapon, Thing victim, Thing authorizedTarget,
            DamageDef damageDef, float damage, float armorPenetration)
        {
            if (source?.Map?.GetComponent<OldOnesArmyEvent>()?.Resolving == true) return 0f;
            if (source is not ISummonedSource summon || summon.Owner != owner || source.Map != owner?.Map ||
                !SummonerControl.CanResolveShot(owner, victim, authorizedTarget)) return 0f;
            Map map = victim.Map; IntVec3 cell = victim.Position;
            float amount = (damage + (SummonerWhipWorld.Instance?.TagDamage(owner, victim) ?? 0f)) * SummonerStatusUtility.WeaponDamageFactor(owner);
            float dealt = SummonerAccessoryUtility.DealDamage(victim, new DamageInfo(damageDef, amount, armorPenetration, -1f, owner, weapon: weapon));
            if (dealt > 0)
            {
                SummonerAccessoryUtility.NotifyMinionHit(owner, victim, source, weapon, dealt);
                SummonerWhipWorld.Instance?.TriggerMeteor(owner, victim, damage, dealt, map, cell);
            }
            return dealt;
        }
        public static void AreaHit(Thing source, Pawn owner, ThingDef weapon, IntVec3 center, float radius, Thing authorizedTarget,
            DamageDef damageDef, float damage, float armorPenetration)
        {
            if (source?.Spawned != true) return;
            var identities = new HashSet<int>();
            foreach (Thing victim in GenRadial.RadialDistinctThingsAround(center, source.Map, radius, true).ToArray())
            {
                Thing identity = SummonerWhipWorld.Identity(victim);
                if (identity == null || !SummonerControl.CanResolveShot(owner, victim, authorizedTarget) ||
                    !GenSight.LineOfSight(center, victim.Position, source.Map, true) || !identities.Add(identity.thingIDNumber)) continue;
                Hit(source, owner, weapon, victim, authorizedTarget, damageDef, damage, armorPenetration);
            }
        }
    }

    public sealed class OldOnesArmyShot : AstralShieldBullet, ISummonedSource
    {
        private Pawn owner;
        private Thing authorizedTarget;
        private ThingDef weapon;
        private float damage, armorPenetration, areaRadius;
        private bool explosive;
        private int age;
        private Vector3 beforeTick;
        private List<int> hitIdentities = new List<int>();
        public Pawn Owner => owner;
        public ThingDef WeaponDef => weapon;
        public override int DamageAmount => Mathf.Max(0, Mathf.RoundToInt(damage * SummonerStatusUtility.WeaponDamageFactor(owner)));
        public override float ArmorPenetration => armorPenetration;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;
        public static OldOnesArmyShot Fire(OldOnesArmySentry tower, Thing target)
        {
            if (tower?.Spawned != true || !SummonerControl.CanEngageSentry(tower.Owner, target) || tower.Settings.projectile == null) return null;
            var shot = ThingMaker.MakeThing(tower.Settings.projectile) as OldOnesArmyShot;
            if (shot == null) return null;
            shot.owner = tower.Owner; shot.weapon = tower.WeaponDef; shot.authorizedTarget = target;
            shot.damage = tower.Settings.damage * SummonerUtility.DamageFactor(tower.Owner);
            shot.armorPenetration = tower.Settings.armorPenetration; shot.areaRadius = tower.Settings.areaRadius;
            shot.explosive = tower.Settings.kind == OldOnesArmyTowerKind.Flameburst;
            Vector3 start = tower.Position.ToVector3Shifted().Yto0();
            Vector3 direction = (target.DrawPos.Yto0() - start).normalized;
            float range = shot.explosive ? Math.Max(.2f, Vector3.Distance(start, target.DrawPos.Yto0())) : tower.Definition.attackRange + 1f;
            if (direction.x > .001f) range = Math.Min(range, (tower.Map.Size.x - .2f - start.x) / direction.x);
            if (direction.x < -.001f) range = Math.Min(range, (.2f - start.x) / direction.x);
            if (direction.z > .001f) range = Math.Min(range, (tower.Map.Size.z - .2f - start.z) / direction.z);
            if (direction.z < -.001f) range = Math.Min(range, (.2f - start.z) / direction.z);
            GenSpawn.Spawn(shot, tower.Position, tower.Map);
            Vector3 end = start + direction * range;
            shot.Launch(tower.Owner, start, end.ToIntVec3(), target, ProjectileHitFlags.None, preventFriendlyFire: true);
            shot.origin = start; shot.destination = end; shot.beforeTick = start;
            shot.lifetime = shot.ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(shot.StartingTicksToImpact));
            return shot;
        }
        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++)
            {
                if (!SummonerUtility.CanCommand(owner) || owner.Map != Map || ++age > 300) { Destroy(); return; }
                beforeTick = ExactPosition.Yto0();
                base.TickInterval(1);
                if (Spawned) Sweep(beforeTick, ExactPosition.Yto0());
            }
        }
        private void Sweep(Vector3 start, Vector3 end)
        {
            int samples = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end) / .18f));
            IntVec3 previous = start.ToIntVec3();
            for (int i = 0; i <= samples && Spawned; i++)
            {
                IntVec3 cell = Vector3.Lerp(start, end, i / (float)samples).ToIntVec3();
                if (!cell.InBounds(Map)) { Destroy(); return; }
                Building wall = cell.GetEdifice(Map);
                if (wall != null && (wall is Building_Door door ? !door.Open : wall.def.Fillage == FillCategory.Full))
                {
                    if (explosive) Detonate(previous);
                    else { TryHit(wall); if (Spawned) Destroy(); }
                    return;
                }
                foreach (Thing victim in cell.GetThingList(Map).ToArray()) if (Spawned) TryHit(victim);
                previous = cell;
            }
        }
        private void TryHit(Thing victim)
        {
            if (!SummonerControl.CanResolveShot(owner, victim, authorizedTarget)) return;
            Thing identity = SummonerWhipWorld.Identity(victim);
            if (identity == null || hitIdentities.Contains(identity.thingIDNumber)) return;
            if (explosive) { Detonate(victim.Position); return; }
            hitIdentities.Add(identity.thingIDNumber);
            OldOnesArmySentryCombat.Hit(this, owner, weapon, victim, authorizedTarget, DamageDefOf.Stab, damage, armorPenetration);
            if (hitIdentities.Count >= 3) Destroy();
        }
        private void Detonate(IntVec3 cell)
        {
            if (!Spawned || !cell.InBounds(Map)) return;
            OldOnesArmySentryCombat.AreaHit(this, owner, weapon, cell, areaRadius, authorizedTarget, DamageDefOf.Burn, damage, armorPenetration);
            FleckMaker.ThrowMicroSparks(cell.ToVector3Shifted(), Map);
            FleckMaker.ThrowDustPuff(cell.ToVector3Shifted(), Map, .65f);
            Destroy();
        }
        protected override void ImpactSomething()
        {
            if (Spawned) Sweep(beforeTick, ExactPosition.Yto0());
            if (Spawned && explosive) Detonate(ExactPosition.ToIntVec3());
            if (!Destroyed) Destroy();
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            var direction = (destination - origin).Yto0();
            float angle = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            var color = explosive ? new Color(1f, .45f, .10f) : new Color(.72f, .60f, .35f);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(ExactPosition, Quaternion.AngleAxis(angle, Vector3.up),
                explosive ? new Vector3(.25f, 1f, .35f) : new Vector3(.07f, 1f, .60f)), SolidColorMaterials.SimpleSolidColorMaterial(color), 0);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner, "rcOoaShotOwner"); Scribe_References.Look(ref authorizedTarget, "rcOoaShotTarget");
            Scribe_Defs.Look(ref weapon, "rcOoaShotWeapon"); Scribe_Values.Look(ref damage, "rcOoaShotDamage");
            Scribe_Values.Look(ref armorPenetration, "rcOoaShotPenetration"); Scribe_Values.Look(ref areaRadius, "rcOoaShotArea");
            Scribe_Values.Look(ref explosive, "rcOoaShotExplosive"); Scribe_Values.Look(ref age, "rcOoaShotAge");
            Scribe_Collections.Look(ref hitIdentities, "rcOoaShotHits", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitIdentities ??= new List<int>();
        }
    }
}
