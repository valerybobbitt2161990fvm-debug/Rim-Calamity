using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class SlimeGodSpearSettings : DefModExtension
    {
        public int count, splitCount, warmupTicks, aimLockTicks, staggerTicks;
        public float reach, splitReach, radius, splitRadius, damage, splitDamage;
    }

    public static class SlimeGodSpears
    {
        public static bool Cast(Thing_SlimeGodPaladin owner, Pawn target)
        {
            if (owner?.Spawned != true || owner.IsMinion || target?.Spawned != true ||
                target.Dead || target.Downed || owner.Map != target.Map) return false;
            var def = DefDatabase<ThingDef>.GetNamed(owner.IsRed ? "RC_CrimulanGelPierce" : "RC_EbonianGelLanceCast");
            var settings = def.GetModExtension<SlimeGodSpearSettings>();
            int count = owner.IsSplit ? settings.splitCount : settings.count;
            float reach = owner.IsSplit ? settings.splitReach : settings.reach;
            var center = owner.IsRed ? target.Position : owner.Position;
            var towardTarget = (target.Position - owner.Position).ToVector3().normalized;
            if (towardTarget.sqrMagnitude < .1f) towardTarget = Vector3.forward;
            var placed = new List<IntVec3>(count);
            float turn = Rand.Range(0f, 360f);
            for (int i = 0; i < count; i++)
            {
                Vector3 offset;
                if (owner.IsRed)
                    offset = i == 0 ? Vector3.zero : Vector3.forward.RotatedBy(turn + (i - 1) * 150f) * reach;
                else
                    offset = towardTarget.RotatedBy(90f + i * 180f / Mathf.Max(1, count - 1)) * reach;
                IntVec3 wanted = (center.ToVector3Shifted() + offset).ToIntVec3();
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(wanted, 3f, true))
                {
                    if (!cell.InBounds(owner.Map) || !cell.Standable(owner.Map) || cell.GetEdifice(owner.Map) != null ||
                        !GenSight.LineOfSight(center, cell, owner.Map, true) ||
                        placed.Exists(p => p.DistanceToSquared(cell) < (owner.IsRed ? 4 : 1))) continue;
                    var mark = (SlimeGodSpearCast)ThingMaker.MakeThing(def);
                    mark.Initialize(owner, target, i);
                    GenSpawn.Spawn(mark, cell, owner.Map);
                    placed.Add(cell);
                    break;
                }
            }
            return placed.Count > 0;
        }
    }

    public sealed class SlimeGodSpearCast : ThingWithComps
    {
        private Thing_SlimeGodPaladin caster;
        private Pawn target;
        private int age, index;
        private Vector3 lastAim;
        private bool red, small;
        private SlimeGodSpearSettings Settings => def.GetModExtension<SlimeGodSpearSettings>();
        private float Radius => small ? Settings.splitRadius : Settings.radius;
        private int FireTick => Settings.warmupTicks + index * Settings.staggerTicks;

        internal void Initialize(Thing_SlimeGodPaladin owner, Pawn victim, int slot)
        {
            caster = owner;
            target = victim;
            lastAim = victim.DrawPos.Yto0();
            red = owner.IsRed;
            small = owner.IsSplit;
            index = slot;
        }

        protected override void Tick()
        {
            if (caster?.Spawned != true || caster.Map != Map || caster.Dead || caster.core?.Spawned != true)
            {
                Destroy();
                return;
            }
            age++;
            if (!red && age <= Settings.aimLockTicks && target?.Spawned == true && target.Map == Map && !target.Dead)
                lastAim = target.DrawPos.Yto0();
            if (age == FireTick)
            {
                if (red) Erupt();
                else
                {
                    var lanceDef = DefDatabase<ThingDef>.GetNamed("RC_EbonianGelLance");
                    var lance = (SlimeGodFlyingSpear)GenSpawn.Spawn(lanceDef, Position, Map);
                    lance.Fire(caster, lastAim, small);
                    Destroy();
                    return;
                }
            }
            if (age > FireTick + 26) Destroy();
        }

        private void Erupt()
        {
            FleckMaker.ThrowDustPuff(Position.ToVector3Shifted(), Map, Radius);
            // Apply once per victim; a pawn can be despawned by damage handlers.
            var victims = new List<Pawn>();
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(Position, Map, Radius, true))
                if (t is Pawn { Dead: false, Downed: false } p && p.HostileTo(caster) &&
                    GenSight.LineOfSight(Position, p.Position, Map, true)) victims.Add(p);
            foreach (var pawn in victims)
                if (pawn.Spawned && !pawn.Dead)
                    pawn.TakeDamage(new DamageInfo(DamageDefOf.Stab, small ? Settings.splitDamage : Settings.damage,
                        0f, -1f, caster));
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (Position.Fogged(Map)) return;
            var p = Position.ToVector3Shifted();
            p.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            if (!red)
            {
                var facing = (lastAim - p).Yto0();
                float grow = Mathf.Clamp01((age + 1f) / 18f);
                SlimeGodSpearArt.Draw(p, facing.AngleFlat(), (small ? 1.75f : 2.75f) * grow, false);
                return;
            }
            if (age < FireTick)
            {
                SlimeGodSpearArt.Warn(p, Radius, age / (float)FireTick);
                return;
            }
            int elapsed = age - FireTick;
            float height = Mathf.Clamp01((elapsed + 1f) / 5f) * Mathf.Clamp01((26f - elapsed) / 10f);
            for (int i = -1; i <= 1; i++)
            {
                float angle = i * 25f;
                float length = (small ? 1.85f : 3f) * (i == 0 ? 1f : .82f) * height;
                Vector3 root = p + new Vector3(i * Radius * .39f, 0f, -.35f * Radius);
                Vector3 aim = Vector3.forward.RotatedBy(angle);
                SlimeGodSpearArt.Draw(root + aim * (.5f * length), angle, length, true);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref caster, "caster");
            Scribe_References.Look(ref target, "target");
            Scribe_Values.Look(ref lastAim, "aim");
            Scribe_Values.Look(ref index, "slot");
            Scribe_Values.Look(ref age, "age");
            Scribe_Values.Look(ref red, "red");
            Scribe_Values.Look(ref small, "small");
        }
    }

    public sealed class SlimeGodFlyingSpear : AstralShieldBullet
    {
        private bool small;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal void Fire(Thing_SlimeGodPaladin owner, Vector3 lockedAim, bool split)
        {
            small = split;
            Vector3 start = Position.ToVector3Shifted().Yto0();
            var delta = (lockedAim - start).Yto0();
            if (delta.sqrMagnitude < .1f) delta = Vector3.forward;
            var end = AerialiteShots.ClearEndpoint(Map, start, delta.normalized, split ? 23f : 32f);
            if ((end - start).sqrMagnitude < .1f) { Destroy(); return; }
            var cell = new LocalTargetInfo(end.ToIntVec3());
            Launch(owner, start, cell, cell, ProjectileHitFlags.None, true);
            origin = start;
            destination = end;
            lifetime = ticksToImpact = Mathf.Max(1, Mathf.CeilToInt(StartingTicksToImpact));
        }

        protected override void TickInterval(int delta)
        {
            for (int i = 0; i < delta && Spawned; i++)
            {
                Vector3 start = ExactPosition;
                base.TickInterval(1);
                if (!Spawned) return;
                var end = ExactPosition;
                int steps = Mathf.Max(1, Mathf.CeilToInt((end - start).magnitude * 4f));
                for (int j = 0; j <= steps; j++)
                    if (HitCell(Vector3.Lerp(start, end, j / (float)steps).ToIntVec3())) return;
            }
        }

        protected override void ImpactSomething()
        {
            if (!HitCell(destination.ToIntVec3())) base.Impact(null);
        }

        private bool HitCell(IntVec3 cell)
        {
            if (!cell.InBounds(Map)) { Destroy(); return true; }
            if (!FungalSpores.Open(cell, Map)) { base.Impact(cell.GetEdifice(Map)); return true; }
            foreach (Thing t in cell.GetThingList(Map))
                if (t is Pawn { Dead: false, Downed: false } victim && victim.HostileTo(launcher?.Faction ?? Faction.OfInsects))
                {
                    base.Impact(victim);
                    return true;
                }
            return false;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false) =>
            SlimeGodSpearArt.Draw(ExactPosition, (destination - origin).AngleFlat(), small ? 1.75f : 2.75f, false);

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref small, "small");
        }
    }

    [StaticConstructorOnStartup]
    internal static class SlimeGodSpearArt
    {
        // A long gelatinous point, with a swollen base and a raised ridge that catches the light.
        private static readonly Mesh blade = Polygon("gel lance", new[] {
            new Vector2(0,.50f), new Vector2(.075f,.06f), new Vector2(.043f,-.12f),
            new Vector2(.065f,-.34f), new Vector2(.046f,-.46f), new Vector2(0,-.50f),
            new Vector2(-.052f,-.46f), new Vector2(-.066f,-.34f), new Vector2(-.045f,-.12f), new Vector2(-.068f,.04f) });
        private static readonly Mesh ridge = Polygon("gel lance glint", new[] {
            new Vector2(0,.44f), new Vector2(-.011f,.001f), new Vector2(-.032f,-.10f),
            new Vector2(-.047f,.023f) });
        private static readonly Material crimson = Mat(.76f,.025f,.105f);
        private static readonly Material garnet = Mat(.27f,.008f,.045f);
        private static readonly Material rose = Mat(1f,.49f,.54f);
        private static readonly Material ebony = Mat(.115f,.075f,.17f);
        private static readonly Material black = Mat(.028f,.016f,.045f);
        private static readonly Material violet = Mat(.60f,.43f,.76f);
        private static readonly Material warning = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.88f,.045f,.09f,.28f));
        private static readonly Material ring = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f,.30f,.36f,.80f));

        private static Material Mat(float r,float g,float b) => SolidColorMaterials.SimpleSolidColorMaterial(new Color(r,g,b,1f));

        private static Mesh Polygon(string name, Vector2[] outline)
        {
            var vertices = new Vector3[outline.Length + 1];
            var triangles = new int[outline.Length * 3];
            for (int i = 0; i < outline.Length; i++)
            {
                vertices[i+1] = new Vector3(outline[i].x, 0, outline[i].y);
                vertices[0] += vertices[i+1] / outline.Length;
                triangles[i*3+1] = i+1;
                triangles[i*3+2] = (i+1) % outline.Length + 1;
            }
            var mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        internal static void Warn(Vector3 p, float radius, float t)
        {
            p.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            SlimeDrawing.DrawDisc(p, radius, warning);
            float r = radius * (1f - t * .68f);
            for (int i = 0; i < 4; i++)
            {
                Vector3 dir = Vector3.forward.RotatedBy(90f*i + 45f);
                SlimeDrawing.DrawStrip(p + dir*r, p + dir*(r+.29f), .11f, ring);
            }
        }

        internal static void Draw(Vector3 center, float angle, float length, bool red)
        {
            Quaternion rotation = Quaternion.Euler(0,angle,0);
            void Layer(Mesh m, Material ink, float width, float height)
            {
                center.y += .008f;
                Graphics.DrawMesh(m, Matrix4x4.TRS(center,rotation,new Vector3(width*length,1f,height*length)), ink,0);
            }
            Layer(blade, red ? garnet : black, 1.15f, 1.04f);
            Layer(blade, red ? crimson : ebony, .90f, .94f);
            Layer(ridge, red ? rose : violet, 1f, .92f);
        }
    }
}
