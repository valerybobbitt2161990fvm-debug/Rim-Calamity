using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class Verb_Vilethorn : Verb_Shoot
    {
        protected override bool TryCastShot()
        {
            Map map = caster.Map;
            Thing target = currentTarget.Thing;
            if (map == null || !currentTarget.IsValid ||
                (target != null && target.Map != map) ||
                (target == null && currentTarget.Cell == caster.Position))
                return false;

            Vector3 origin = caster.DrawPos.Yto0();
            Vector3 aim = target?.DrawPos ?? currentTarget.Cell.ToVector3Shifted();
            Vector3 heading = (aim - origin).Yto0();
            if (heading.sqrMagnitude < .01f) return false;

            var thorn = (VilethornGrowth)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_VilethornGrowth"));
            var projectile = verbProps.defaultProjectile.projectile;
            Thing equipment = EquipmentSource;
            thorn.Initialize(caster, target, equipment?.def, projectile.damageDef,
                projectile.GetDamageAmount(equipment), projectile.GetArmorPenetration(equipment),
                origin, heading.normalized, verbProps.range, map);
            GenSpawn.Spawn(thorn, caster.Position, map);
            return true;
        }
    }

    public sealed class VilethornGrowth : ThingWithComps
    {
        private const int GrowTicks = 32;
        private const int FadeTick = 48;
        private const int Lifetime = 69;
        private const float BaseOffset = .25f;
        private const float HitRadius = .5f;

        private Thing source, aimTarget;
        private ThingDef weapon;
        private DamageDef damageDef;
        private Vector3 start, direction;
        private float reach, damage, armorPenetration;
        private int age;
        private List<int> struck = new();
        private readonly List<Thing> contacts = new();

        private float VisibleLength => reach * Mathf.Lerp(.27f, 1f, Mathf.Clamp01(age / (float)GrowTicks));

        internal void Initialize(Thing caster, Thing target, ThingDef equipment, DamageDef damageType,
            float amount, float penetration, Vector3 origin, Vector3 heading, float range, Map map)
        {
            source = caster;
            aimTarget = target;
            weapon = equipment;
            damageDef = damageType;
            damage = amount;
            armorPenetration = penetration;
            direction = heading;
            float mapReach = range;
            if (heading.x > 0f) mapReach = Mathf.Min(mapReach, (map.Size.x - .02f - origin.x) / heading.x);
            if (heading.x < 0f) mapReach = Mathf.Min(mapReach, (.02f - origin.x) / heading.x);
            if (heading.z > 0f) mapReach = Mathf.Min(mapReach, (map.Size.z - .02f - origin.z) / heading.z);
            if (heading.z < 0f) mapReach = Mathf.Min(mapReach, (.02f - origin.z) / heading.z);
            float offset = Mathf.Clamp(mapReach, 0f, BaseOffset);
            start = origin + direction * offset;
            reach = Mathf.Max(0f, mapReach - offset);
        }

        protected override void Tick()
        {
            if (age < FadeTick && source != null && reach > 0f)
                DamageAlongThorn(VisibleLength);
            if (++age >= Lifetime) Destroy();
        }

        private void DamageAlongThorn(float length)
        {
            Map map = Map;
            Vector3 end = start + direction * length;
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.x, end.x) - HitRadius));
            int minZ = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.z, end.z) - HitRadius));
            int maxX = Mathf.Min(map.Size.x - 1, Mathf.FloorToInt(Mathf.Max(start.x, end.x) + HitRadius));
            int maxZ = Mathf.Min(map.Size.z - 1, Mathf.FloorToInt(Mathf.Max(start.z, end.z) + HitRadius));
            contacts.Clear();

            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                    foreach (Thing candidate in new IntVec3(x, 0, z).GetThingList(map))
                    {
                        if (!CanStrike(candidate) || contacts.Contains(candidate)) continue;
                        Vector3 delta = (candidate.DrawPos - start).Yto0();
                        float along = Vector3.Dot(delta, direction);
                        if (along < 0f || along > length) continue;
                        if ((delta - direction * along).sqrMagnitude <= HitRadius * HitRadius)
                            contacts.Add(candidate);
                    }

            // A hit can remove a thing or summon another one. Resolve after reading the cell lists.
            foreach (Thing candidate in contacts)
            {
                if (!CanStrike(candidate)) continue;
                struck.Add(HitIdentity(candidate).thingIDNumber);
                candidate.TakeDamage(new DamageInfo(damageDef, damage, armorPenetration,
                    direction.AngleFlat(), source, weapon: weapon));
            }
        }

        private bool CanStrike(Thing candidate)
        {
            if (candidate == source || !candidate.Spawned || candidate.Destroyed ||
                candidate is Pawn { Dead: true } || candidate is DesertWorm { Untargetable: true } ||
                candidate is DesertWormHitbox { LiveOwner: null })
                return false;
            if (candidate != aimTarget && !(candidate is Pawn || candidate is Building || candidate is DesertWormHitbox))
                return false;
            if (candidate != aimTarget && !candidate.HostileTo(source)) return false;
            return !struck.Contains(HitIdentity(candidate).thingIDNumber);
        }

        private static Thing HitIdentity(Thing candidate)
        {
            // The head and aimable segments of this boss share one health pool.
            return candidate is DesertWormHitbox part ? part.LiveOwner : candidate;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            float opacity = 1f - Mathf.InverseLerp(FadeTick, Lifetime, age);
            VilethornDrawing.Draw(start + Vector3.up * def.Altitude, direction, VisibleLength, opacity);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref source, "source");
            Scribe_References.Look(ref aimTarget, "aimTarget");
            Scribe_Defs.Look(ref weapon, "weapon");
            Scribe_Defs.Look(ref damageDef, "damageDef");
            Scribe_Values.Look(ref start, "start");
            Scribe_Values.Look(ref direction, "direction");
            Scribe_Values.Look(ref reach, "reach");
            Scribe_Values.Look(ref damage, "damage");
            Scribe_Values.Look(ref armorPenetration, "armorPenetration");
            Scribe_Values.Look(ref age, "age");
            Scribe_Collections.Look(ref struck, "struck", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) struck ??= new List<int>();
        }
    }

    internal static class VilethornDrawing
    {
        private const float BarbSpacing = .72f;
        private static readonly Material Material = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, Color.white);
        private static readonly MaterialPropertyBlock Properties = new();
        private static readonly Color Outline = new(.30f, .09f, .44f);
        private static readonly Color Violet = new(.69f, .36f, .84f);
        private static readonly Color Glint = new(.88f, .68f, .98f);

        private static readonly Mesh Barbs = new()
        {
            name = "Vilethorn barbs",
            vertices = new[]
            {
                new Vector3(-.07f, 0f, -.21f), new Vector3(-.5f, 0f, -.38f), new Vector3(-.06f, 0f, .24f),
                new Vector3(.07f, 0f, -.19f), new Vector3(.06f, 0f, .25f), new Vector3(.43f, 0f, -.29f)
            },
            triangles = new[] { 0, 1, 2, 3, 4, 5 }
        };

        private static readonly Mesh Tip = new()
        {
            name = "Vilethorn tip",
            vertices = new[] { new Vector3(-.5f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(.5f, 0f, 0f) },
            triangles = new[] { 0, 1, 2 }
        };

        internal static void Draw(Vector3 start, Vector3 direction, float length, float opacity)
        {
            if (length <= .01f || opacity <= 0f) return;
            Quaternion rotation = Quaternion.LookRotation(direction);
            float tipLength = Mathf.Min(.52f, length);
            float spineLength = length - tipLength * .78f;
            Vector3 center = start + direction * (spineLength * .5f);
            DrawMesh(MeshPool.plane10, center, rotation, .22f, spineLength, Outline, opacity);
            DrawMesh(MeshPool.plane10, center + Vector3.up * .002f, rotation, .096f, spineLength, Glint, opacity * .86f);

            for (float offset = .40f; offset + tipLength < length; offset += BarbSpacing)
            {
                Vector3 barb = start + direction * offset + Vector3.up * .004f;
                DrawMesh(Barbs, barb, rotation, .69f, .56f, Outline, opacity);
                DrawMesh(Barbs, barb + Vector3.up * .002f, rotation, .49f, .38f, Violet, opacity);
            }

            Vector3 tip = start + direction * (length - tipLength) + Vector3.up * .008f;
            DrawMesh(Tip, tip, rotation, .34f, tipLength, Outline, opacity);
            DrawMesh(Tip, tip + direction * .04f + Vector3.up * .002f, rotation,
                .20f, tipLength * .83f, Glint, opacity);
        }

        private static void DrawMesh(Mesh mesh, Vector3 position, Quaternion rotation,
            float width, float length, Color tint, float opacity)
        {
            tint.a = opacity;
            Properties.SetColor(ShaderPropertyIDs.Color, tint);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(position, rotation, new Vector3(width, 1f, length)),
                Material, 0, null, 0, Properties);
        }
    }
}
