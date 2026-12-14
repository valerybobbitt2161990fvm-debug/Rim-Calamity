using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class ScourgeSpear : Bullet
    {
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(ExactPosition,
                ExactRotation * Quaternion.Euler(0, -90, 0), new Vector3(1.8f, 1, 1.8f)), Graphic.MatSingle, 0);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            Vector3 point = ExactPosition;
            Vector3 direction = (destination - origin).normalized;
            Thing owner = launcher;
            ThingDef weapon = equipmentDef;
            float damage = DamageAmount;
            float penetration = ArmorPenetration;
            // Native initial hit retains accuracy, cover, shields, armor and battle logging.
            base.Impact(hitThing, blockedByShield);
            if (blockedByShield || !ScourgeSpearEcho.ValidTarget(hitThing, map)) return;
            var echo = (ScourgeSpearEcho)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("HORG_ScourgeSpearEcho"));
            echo.Initialize(hitThing, owner, weapon, point, direction, damage, penetration);
            GenSpawn.Spawn(echo, hitThing.Position, map);
        }
    }

    public sealed class ScourgeSpearEcho : ThingWithComps
    {
        private Thing target, attacker;
        private ThingDef weapon;
        private Vector3 point, start, endpoint, direction;
        private int age, hits;
        private float damage, penetration;
        public override Vector3 DrawPos => point + Vector3.up * AltitudeLayer.Projectile.AltitudeFor();

        internal static bool ValidTarget(Thing thing, Map map) => map != null && thing != null && !thing.Destroyed && thing.Spawned &&
            thing.Map == map && (thing is Pawn pawn ? !pawn.Dead && (pawn is not DesertWorm worm || !worm.Untargetable) :
                thing is DesertWormHitbox part && part.LiveOwner != null);

        internal void Initialize(Thing victim, Thing owner, ThingDef source, Vector3 pos, Vector3 dir, float amount, float ap)
        {
            target = victim; attacker = owner; weapon = source;
            point = start = new Vector3(pos.x, 0, pos.z);
            direction = new Vector3(dir.x, 0, dir.z).normalized;
            damage = amount; penetration = ap;
            endpoint = start + direction * 2.8f;
        }

        protected override void Tick()
        {
            if (!ValidTarget(target, Map)) { Destroy(); return; }
            Vector3 victim = target.DrawPos; victim.y = 0;
            if ((victim - start).sqrMagnitude > 100) { Destroy(); return; }
            age++;
            Vector3 next = age <= 8 ? Vector3.Lerp(start, endpoint, age / 8f) :
                Vector3.Lerp(endpoint, victim, Mathf.Clamp01((age - 8) / 10f));
            if (!next.ToIntVec3().InBounds(Map) || !GenSight.LineOfSight(point.ToIntVec3(), next.ToIntVec3(), Map))
            { Destroy(); return; }
            Vector3 step = next - point;
            if (step.sqrMagnitude > .0001f) direction = step.normalized;
            point = next;
            Position = point.ToIntVec3();
            if (age < 18) return;
            target.TakeDamage(new DamageInfo(DamageDefOf.Bullet, damage, penetration,
                direction.AngleFlat(), attacker, weapon: weapon));
            hits++;
            if (hits >= 2 || !ValidTarget(target, Map)) { Destroy(); return; }
            age = 0; start = point; endpoint = start + direction * 2.8f;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(DrawPos,
                Quaternion.Euler(0, direction.AngleFlat() - 90, 0), new Vector3(1.8f, 1, 1.8f)), Graphic.MatSingle, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "target"); Scribe_References.Look(ref attacker, "attacker");
            Scribe_Defs.Look(ref weapon, "weapon");
            Scribe_Values.Look(ref point, "point"); Scribe_Values.Look(ref start, "start");
            Scribe_Values.Look(ref endpoint, "endpoint"); Scribe_Values.Look(ref direction, "direction");
            Scribe_Values.Look(ref age, "age"); Scribe_Values.Look(ref hits, "hits");
            Scribe_Values.Look(ref damage, "damage"); Scribe_Values.Look(ref penetration, "penetration");
        }
    }
}
