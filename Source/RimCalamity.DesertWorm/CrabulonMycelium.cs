using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CrabulonMycelium : MapComponent
    {
        private const int ArmingTicks = 24;
        private const int ArmedLifetimeTicks = 480;
        private const int SeedLimit = 14;
        private const float TriggerRadius = .65f;
        private const float Damage = 6f;
        private List<Seed> seeds = new(SeedLimit);
        private readonly List<(Seed seed, Pawn pawn)> hits = new(SeedLimit);

        public CrabulonMycelium(Map map) : base(map) { }

        public void Spray(Crabulon boss, Vector3 groundOrigin, Vector3 toward)
        {
            if (!Active(boss) || !groundOrigin.ToIntVec3().InBounds(map)) return;
            groundOrigin.y = toward.y = 0f;
            Vector3 direction = (toward - groundOrigin).normalized;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            int count = Rand.Range(6, 9);
            int tick = Find.TickManager.TicksGame;
            for (int shot = 0; shot < count; shot++)
            {
                float fanAngle = Mathf.Lerp(-75f, 75f, (shot + .5f) / count);
                if (!TryFindLanding(groundOrigin, direction, fanAngle, out IntVec3 landing)) continue;
                MakeRoom(boss);
                seeds.Add(new Seed
                {
                    Owner = boss,
                    Origin = groundOrigin,
                    Landing = landing,
                    LaunchedAt = tick,
                    LandsAt = tick + Rand.Range(22, 39)
                });
            }
        }

        public void Clear(Crabulon boss) => seeds.RemoveAll(seed => seed?.Owner == boss);

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref seeds, "rcCrabulonMyceliumSeeds", LookMode.Deep);
            seeds ??= new List<Seed>(SeedLimit);
        }

        public override void MapComponentTick()
        {
            if (seeds.Count == 0) return;
            int tick = Find.TickManager.TicksGame;
            for (int i = seeds.Count - 1; i >= 0; i--)
            {
                Seed seed = seeds[i];
                if (seed == null || !Active(seed.Owner) || tick >= seed.ArmsAt + ArmedLifetimeTicks ||
                    !EvilBossPawn.Open(seed.Landing, map))
                {
                    seeds.RemoveAt(i);
                    continue;
                }
                if (tick == seed.LandsAt) Puff(seed.Landing, .9f);
                if (tick < seed.ArmsAt) continue;
                Pawn pawn = TriggeringPawn(seed);
                if (pawn == null) continue;
                seeds.RemoveAt(i);
                hits.Add((seed, pawn));
            }

            // Taking damage can synchronously despawn pawns or clear the owner's other seeds.
            foreach (var hit in hits)
            {
                if (!Active(hit.seed.Owner) || !CanTrigger(hit.pawn, hit.seed.Owner)) continue;
                Puff(hit.seed.Landing, 1.35f);
                hit.pawn.TakeDamage(new DamageInfo(DamageDefOf.Blunt, Damage, 0f, -1f, hit.seed.Owner));
            }
            hits.Clear();
        }

        private bool Active(Crabulon boss) => boss is { Spawned: true, Dead: false, Destroyed: false } &&
            boss.Map == map && boss.CurrentBossHealth > 0f;

        private bool CanTrigger(Pawn pawn, Crabulon boss) => pawn != boss && pawn.Spawned && !pawn.Dead &&
            pawn.Map == map && pawn.Faction != null && boss.HostileTo(pawn);

        private Pawn TriggeringPawn(Seed seed)
        {
            Vector3 center = seed.Landing.ToVector3Shifted();
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.Position.DistanceToSquared(seed.Landing) > 4 || !CanTrigger(pawn, seed.Owner)) continue;
                Vector3 delta = pawn.DrawPos - center;
                if (delta.x * delta.x + delta.z * delta.z <= TriggerRadius * TriggerRadius) return pawn;
            }
            return null;
        }

        private bool TryFindLanding(Vector3 origin, Vector3 direction, float fanAngle, out IntVec3 cell)
        {
            for (int attempt = 0; attempt < 7; attempt++)
            {
                float angle = fanAngle + Rand.Range(-13f, 13f);
                Vector3 offset = Quaternion.AngleAxis(angle, Vector3.up) * direction * Rand.Range(3.2f, 8.8f);
                cell = (origin + offset).ToIntVec3();
                if (!EvilBossPawn.Open(cell, map) ||
                    !GenSight.LineOfSight(origin.ToIntVec3(), cell, map, skipFirstCell: true)) continue;
                bool crowded = false;
                foreach (Seed previous in seeds)
                {
                    if (previous == null || previous.Landing.DistanceToSquared(cell) > 2) continue;
                    crowded = true;
                    break;
                }
                if (!crowded) return true;
            }
            cell = IntVec3.Invalid;
            return false;
        }

        private void MakeRoom(Crabulon boss)
        {
            int first = -1;
            int count = 0;
            for (int i = 0; i < seeds.Count; i++)
            {
                if (seeds[i]?.Owner != boss) continue;
                if (first < 0) first = i;
                count++;
            }
            if (count >= SeedLimit) seeds.RemoveAt(first);
        }

        private void Puff(IntVec3 cell, float size)
        {
            if (Find.CurrentMap == map && !cell.Fogged(map))
                FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), map, size, new Color(.68f, .86f, .48f, .8f));
        }

        public override void MapComponentUpdate()
        {
            if (seeds.Count == 0 || Find.CurrentMap != map || !WorldRendererUtility.DrawingMap || Find.CameraDriver == null) return;
            int tick = Find.TickManager.TicksGame;
            CellRect visible = Find.CameraDriver.CurrentViewRect.ExpandedBy(3);
            foreach (Seed seed in seeds)
            {
                if (seed == null || !Active(seed.Owner) || !seed.Landing.InBounds(map) ||
                    seed.Landing.Fogged(map)) continue;
                Vector3 center = seed.Landing.ToVector3ShiftedWithAltitude(AltitudeLayer.MetaOverlays);
                bool flying = tick < seed.LandsAt;
                bool armed = tick >= seed.ArmsAt;
                if (visible.Contains(seed.Landing))
                {
                    if (armed) SlimeDrawing.DrawDisc(center, TriggerRadius, Art.ArmedFill);
                    Art.DrawRing(center, TriggerRadius, armed ? Art.ArmedRim : Art.WarningRim);
                    if (!flying)
                    {
                        float growth = Mathf.Clamp01((tick - seed.LandsAt) / (float)ArmingTicks);
                        EvilBossDrawing.Sprite(center, Art.Mushroom, Mathf.Lerp(.32f, .85f, growth), 0f);
                    }
                }
                if (!flying) continue;
                float progress = Mathf.Clamp01((tick - seed.LaunchedAt) / (float)(seed.LandsAt - seed.LaunchedAt));
                Vector3 spore = FlightPoint(seed, center, progress);
                if (!visible.Contains(spore.ToIntVec3())) continue;
                for (int trail = 3; trail >= 1; trail--)
                    SlimeDrawing.DrawDisc(FlightPoint(seed, center, Mathf.Max(0f, progress - trail * .045f)),
                        .10f - trail * .016f, Art.Trail);
                SlimeDrawing.DrawDisc(spore, .16f, Art.ArmedRim);
                SlimeDrawing.DrawDisc(spore + new Vector3(0, .01f, 0), .085f, Art.SporeCore);
            }
        }

        private static Vector3 FlightPoint(Seed seed, Vector3 center, float progress)
        {
            Vector3 point = Vector3.Lerp(seed.Origin, center, progress);
            point.y = center.y + .03f;
            point.z += Mathf.Sin(progress * Mathf.PI) * 1.10f;
            return point;
        }

        public sealed class Seed : IExposable
        {
            public Crabulon Owner;
            public Vector3 Origin;
            public IntVec3 Landing;
            public int LaunchedAt;
            public int LandsAt;
            public int ArmsAt => LandsAt + ArmingTicks;

            public void ExposeData()
            {
                Scribe_References.Look(ref Owner, "owner");
                Scribe_Values.Look(ref Origin, "origin");
                Scribe_Values.Look(ref Landing, "landing");
                Scribe_Values.Look(ref LaunchedAt, "launchedAt");
                Scribe_Values.Look(ref LandsAt, "landsAt");
            }
        }

        private static class Art
        {
            public const string Mushroom = "RimCalamity/GlowingMushroom/GlowingMushroom";
            public static readonly Material WarningRim = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.92f, .88f, .41f, .68f));
            public static readonly Material ArmedRim = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .63f, .18f, .93f));
            public static readonly Material ArmedFill = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.75f, .44f, .08f, .29f));
            public static readonly Material Trail = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.76f, .96f, .42f, .56f));
            public static readonly Material SporeCore = SolidColorMaterials.SimpleSolidColorMaterial(new Color(1f, .98f, .73f));
            private static readonly Mesh ring = MakeRing();

            public static void DrawRing(Vector3 center, float radius, Material material)
            {
                center.y += .01f;
                Graphics.DrawMesh(ring, Matrix4x4.TRS(center, Quaternion.identity, new Vector3(radius, 1f, radius)),
                    material, 0, null, 0);
            }

            private static Mesh MakeRing()
            {
                const int sides = 32;
                var vertices = new Vector3[sides * 2];
                var indices = new int[sides * 6];
                for (int i = 0; i < sides; i++)
                {
                    float angle = i * 2f * Mathf.PI / sides;
                    int outer = i * 2;
                    int next = (i + 1) % sides * 2;
                    vertices[outer] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    vertices[outer + 1] = vertices[outer] * .91f;
                    int start = i * 6;
                    indices[start] = outer;
                    indices[start + 1] = outer + 1;
                    indices[start + 2] = next;
                    indices[start + 3] = outer + 1;
                    indices[start + 4] = next + 1;
                    indices[start + 5] = next;
                }
                var mesh = new Mesh { name = "CrabulonMyceliumWarning", vertices = vertices, triangles = indices };
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
