using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Verb_DungeonStream : Verb_Shoot
    {
        protected override bool TryCastShot()
        {
            var map = caster.Map;
            if (map == null || !currentTarget.IsValid || currentTarget.HasThing && currentTarget.Thing.Map != map) return false;
            Vector3 start = caster.DrawPos.Yto0();
            Vector3 aim = (currentTarget.Thing?.DrawPos ?? currentTarget.Cell.ToVector3Shifted()).Yto0();
            Vector3 direction = (aim - start).normalized;
            if (direction.sqrMagnitude < .1f || !GenSight.LineOfSight(caster.Position, currentTarget.Cell, map, true)) return false;
            bool rainbow = EquipmentSource.def.defName == "RC_RainbowGun";
            float length = rainbow ? Mathf.Min((aim - start).magnitude, verbProps.range) : verbProps.range;
            Vector3 endpoint = rainbow ? start + direction * length : AerialiteShots.ClearEndpoint(map, start, direction, length);
            if ((endpoint - start).sqrMagnitude < .2f) return false;
            var effect = DefDatabase<ThingDef>.GetNamed(rainbow ? "RC_PrismaticRibbon" : "RC_AquaJet");
            var stream = (DungeonWeaponStream)ThingMaker.MakeThing(effect);
            stream.Set(caster, currentTarget.Thing, EquipmentSource, verbProps.defaultProjectile.projectile, start, endpoint);
            if (!stream.HasClearPath) { stream.Destroy(); return false; }
            if (rainbow)
            {
                var active = map.listerThings.ThingsOfDef(effect);
                for (int i = active.Count - 1; i >= 0; i--)
                    if (active[i] is DungeonWeaponStream other && other.Source == caster) other.Destroy();
            }
            GenSpawn.Spawn(stream, stream.CenterCell, map);
            return true;
        }
    }

    public sealed partial class DungeonWeaponStream : Thing
    {
        private Thing source, aimedAt;
        private ThingDef weapon;
        private DamageDef damageType;
        private float damage, penetration;
        private Vector3 start, end;
        private int age;
        private Vector3 bend;
        private float clearFraction = 1f;
        internal bool HasClearPath => (Point(clearFraction) - start).sqrMagnitude > .2f;
        internal IntVec3 CenterCell => Point(clearFraction * .5f).ToIntVec3();

        private Vector3 Point(float t) => Vector3.Lerp(start, end, t) + bend * (4f * t * (1f - t));

        private void ClipAtWalls(Map map)
        {
            // Walk the same quadratic that is drawn. A straight line to the victim would skip walls on the outside of the bend.
            int steps = Mathf.Max(1, Mathf.CeilToInt(((end - start).magnitude + 2f * bend.magnitude) * clearFraction / .16f));
            IntVec3 previous = start.ToIntVec3();
            for (int i = 1; i <= steps; i++)
            {
                Vector3 point = Point(clearFraction * i / steps);
                IntVec3 cell = point.ToIntVec3();
                if (cell == previous) continue;
                bool pinched = cell.x != previous.x && cell.z != previous.z &&
                    !FungalSpores.Open(new IntVec3(cell.x, 0, previous.z), map) &&
                    !FungalSpores.Open(new IntVec3(previous.x, 0, cell.z), map);
                if (!FungalSpores.InsideMargin(point, map) || !FungalSpores.Open(cell, map) || pinched)
                {
                    clearFraction *= (i - 1f) / steps;
                    return;
                }
                previous = cell;
            }
        }
        private List<int> struck = new();
        private readonly List<Pawn> targets = new();
        internal Thing Source => source;
        private bool Rainbow => def.defName == "RC_PrismaticRibbon";
        // The jet advances over a third of a second; the ribbon lingers for four seconds.
        private float Front => Rainbow ? Mathf.Clamp01(age / 10f) : Mathf.Clamp01(age / 18f);
        private float Tail => Rainbow ? 0f : Mathf.Clamp01((age - 6) / 18f);

        internal void Set(Thing caster, Thing target, Thing equipment, ProjectileProperties projectile, Vector3 origin, Vector3 endpoint)
        {
            source = caster; aimedAt = target; weapon = equipment.def;
            damageType = projectile.damageDef;
            damage = projectile.GetDamageAmount(equipment);
            penetration = projectile.GetArmorPenetration(equipment);
            start = origin; end = endpoint;
            if (Rainbow)
            {
                Vector3 delta = end - start;
                Vector3 normal = new Vector3(-delta.z, 0f, delta.x);
                // Horizontal shots bow towards the top of the map, vertical ones towards the right.
                if ((Mathf.Abs(delta.x) >= Mathf.Abs(delta.z) ? normal.z : normal.x) < 0f) normal = -normal;
                bend = normal * .18f;
                ClipAtWalls(caster.Map);
            }
        }

        protected override void Tick()
        {
            if (++age > (Rainbow ? 240 : 24) || source == null || source.Destroyed || source.Map != Map)
            { Destroy(); return; }
            if (Rainbow ? age % 30 != 10 : age % 2 != 0) return;

            if (Rainbow) ClipAtWalls(Map);
            float first = Mathf.Min(clearFraction, Tail), last = Mathf.Min(clearFraction, Front);
            if (last <= first) return;
            int segments = Rainbow ? Mathf.Max(2, Mathf.CeilToInt((end - start).magnitude * (last-first))) : 1;
            targets.Clear();
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (!FungalSpores.ValidTarget(pawn, source, Map) &&
                    !(pawn == aimedAt && pawn != source && !pawn.Dead)) continue;
                if (!Rainbow && struck.Contains(pawn.thingIDNumber)) continue;
                if (Touches(pawn, first, last, segments)) targets.Add(pawn);
            }
            foreach (Pawn victim in targets)
            {
                if (!victim.Spawned || victim.Map != Map || victim.Dead) continue;
                if (!Rainbow) struck.Add(victim.thingIDNumber);
                victim.TakeDamage(new DamageInfo(damageType, damage, penetration, -1f, source, weapon: weapon));
            }
        }

        private bool Touches(Pawn pawn, float first, float last, int segments)
        {
            Vector3 position = pawn.DrawPos.Yto0(), a = Point(first);
            for (int i = 1; i <= segments; ++i)
            {
                Vector3 b = Point(Mathf.Lerp(first, last, i / (float)segments));
                Vector3 v = b - a;
                Vector3 nearest = a + v * Mathf.Clamp01(Vector3.Dot(position - a, v) / Mathf.Max(.0001f, v.sqrMagnitude));
                if ((position - nearest).sqrMagnitude <= .59f && GenSight.LineOfSight(nearest.ToIntVec3(), pawn.Position, Map, true)) return true;
                a = b;
            }
            return false;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref source, "source"); Scribe_References.Look(ref aimedAt, "aimedAt");
            Scribe_Defs.Look(ref weapon, "weapon"); Scribe_Defs.Look(ref damageType, "damageType");
            Scribe_Values.Look(ref damage, "damage"); Scribe_Values.Look(ref penetration, "penetration");
            Scribe_Values.Look(ref start, "start"); Scribe_Values.Look(ref end, "end"); Scribe_Values.Look(ref age, "age");
            // Old in-flight ribbons have no bend and finish on their original straight path.
            Scribe_Values.Look(ref bend, "ribbonBend");
            Scribe_Values.Look(ref clearFraction, "clearFraction", 1f);
            Scribe_Collections.Look(ref struck, "struck", LookMode.Value);
            struck ??= new List<int>();
        }
    }

}
