using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    public enum BossDeathStyle
    {
        Generic = 0,
        KingSlime = 1,
        EyeOfCthulhu = 2,
        Crabulon = 3,
        GiantClam = 4,
        EaterOfWorlds = 5,
        EaterSegment = 6,
        BrainOfCthulhu = 7,
        HiveMind = 8,
        PerforatorHive = 9,
        PerforatorSegment = 10,
        QueenBee = 11,
        SkeletronHead = 12,
        SkeletronHand = 13,
        SlimeGodEbonian = 14,
        SlimeGodCrimulan = 15,
        SlimeGodCore = 16
    }

    // 共享 8 片不规则 Voronoi 碎裂网格与冲击波环网格，静态初始化一次零泄露
    [StaticConstructorOnStartup]
    internal static class BossDeathArt
    {
        internal const int ShardCount = 8;
        internal static readonly Mesh[] Shards = new Mesh[ShardCount];
        internal static readonly Vector2[] ShardCenters = new Vector2[ShardCount];
        internal static readonly Mesh RingMesh = MakeRingMesh(36);
        internal static readonly Material Glow = MaterialPool.MatFrom("Developer/danmaku_trail_soft", ShaderDatabase.TransparentPostLight);
        internal static readonly Material RingMat = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.TransparentPostLight, Color.white);
        private static readonly Dictionary<string, Material> CutoutCache = new();
        private static readonly Dictionary<string, Material> TransparentCache = new();

        static BossDeathArt()
        {
            // 8 个错落分布的 Voronoi 种子，将原贴图完整切分为 8 块不规则多边形碎片
            Vector2[] sites =
            {
                new(.26f, .76f), new(.72f, .79f),
                new(.18f, .48f), new(.50f, .54f), new(.82f, .46f),
                new(.25f, .21f), new(.55f, .24f), new(.80f, .19f)
            };
            for (int i = 0; i < ShardCount; i++)
            {
                Vector2 site = sites[i];
                var poly = new List<Vector2> { new(0, 0), new(0, 1), new(1, 1), new(1, 0) };
                for (int j = 0; j < ShardCount; j++)
                {
                    if (i == j) continue;
                    Vector2 other = sites[j];
                    poly = Clip(poly, other - site, (other.sqrMagnitude - site.sqrMagnitude) * .5f);
                }
                if (poly.Count < 3)
                    poly = new List<Vector2> { new(.4f, .4f), new(.6f, .4f), new(.5f, .6f) };

                Vector2 centroid = Vector2.zero;
                for (int k = 0; k < poly.Count; k++) centroid += poly[k];
                centroid /= poly.Count;
                ShardCenters[i] = centroid;

                var verts = new Vector3[poly.Count];
                var uvs = new Vector2[poly.Count];
                for (int k = 0; k < poly.Count; k++)
                {
                    verts[k] = new Vector3(poly[k].x - centroid.x, 0f, poly[k].y - centroid.y);
                    uvs[k] = poly[k];
                }
                var tris = new int[(poly.Count - 2) * 3];
                for (int k = 0; k < poly.Count - 2; k++)
                {
                    tris[k * 3] = 0;
                    tris[k * 3 + 1] = k + 1;
                    tris[k * 3 + 2] = k + 2;
                }
                var mesh = new Mesh
                {
                    name = "RC Boss Death Shard " + i,
                    vertices = verts,
                    uv = uvs,
                    triangles = tris
                };
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                Shards[i] = mesh;
            }
        }

        private static List<Vector2> Clip(List<Vector2> poly, Vector2 normal, float limit)
        {
            var result = new List<Vector2>(poly.Count + 2);
            if (poly.Count == 0) return result;
            Vector2 a = poly[poly.Count - 1];
            float da = Vector2.Dot(a, normal) - limit;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 b = poly[i];
                float db = Vector2.Dot(b, normal) - limit;
                if ((da <= 0f) != (db <= 0f)) result.Add(Vector2.Lerp(a, b, da / (da - db)));
                if (db <= 0f) result.Add(b);
                a = b;
                da = db;
            }
            return result;
        }

        private static Mesh MakeRingMesh(int segments)
        {
            var verts = new Vector3[segments * 2];
            var uvs = new Vector2[segments * 2];
            var tris = new int[segments * 6];
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                verts[i * 2] = new Vector3(c * .86f, 0f, s * .86f);
                verts[i * 2 + 1] = new Vector3(c, 0f, s);
                uvs[i * 2] = new Vector2(0f, 0f);
                uvs[i * 2 + 1] = new Vector2(1f, 1f);
                int n = (i + 1) % segments;
                int k = i * 6;
                tris[k] = i * 2; tris[k + 1] = i * 2 + 1; tris[k + 2] = n * 2 + 1;
                tris[k + 3] = i * 2; tris[k + 4] = n * 2 + 1; tris[k + 5] = n * 2;
            }
            var mesh = new Mesh { name = "RC Boss Death Ring", vertices = verts, uv = uvs, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static Material Cutout(string path)
        {
            if (path.NullOrEmpty()) return null;
            if (!CutoutCache.TryGetValue(path, out Material mat))
            {
                Texture2D tex = ContentFinder<Texture2D>.Get(path, false)
                    ?? ContentFinder<Texture2D>.Get(path + "_south", false);
                mat = tex != null ? MaterialPool.MatFrom(tex, ShaderDatabase.Cutout, Color.white) : null;
                CutoutCache[path] = mat;
            }
            return mat;
        }

        internal static Material Transparent(string path)
        {
            if (path.NullOrEmpty()) return null;
            if (!TransparentCache.TryGetValue(path, out Material mat))
            {
                Texture2D tex = ContentFinder<Texture2D>.Get(path, false)
                    ?? ContentFinder<Texture2D>.Get(path + "_south", false);
                mat = tex != null ? MaterialPool.MatFrom(tex, ShaderDatabase.Transparent, Color.white) : null;
                TransparentCache[path] = mat;
            }
            return mat;
        }
    }

    // 独立短生命周期 Boss 死亡演出实体：零碰撞、零掉落耦合、纯视觉音效，自动销毁并支持读档续播
    public sealed class BossDeathFx : Thing
    {
        private static readonly MaterialPropertyBlock Props = new();

        private int styleId;
        private string texPath;
        private string extraTexPath;
        private Vector3 rootPos;
        private Vector2 drawSize = Vector2.one * 3f;
        private float startAngle;
        private int age, shakeTicks = 40, shatterTicks = 115, seed;
        private bool burstPlayed;

        private BossDeathStyle Style => (BossDeathStyle)styleId;
        private int TotalDuration => shakeTicks + shatterTicks;
        public override int UpdateRateTicks => 1;
        protected override int MaxTickIntervalRate => 1;

        internal static void Spawn(Map map, IntVec3 cell, Vector3 pos, BossDeathStyle style,
            string spritePath, Vector2 size, float angle, int idSeed, string extraPath = null)
        {
            if (map == null || !cell.InBounds(map) || spritePath.NullOrEmpty()) return;
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("RC_BossDeathFx");
            if (def == null) return;
            var fx = (BossDeathFx)ThingMaker.MakeThing(def);
            fx.styleId = (int)style;
            fx.texPath = spritePath;
            fx.extraTexPath = extraPath;
            fx.rootPos = pos.Yto0();
            fx.drawSize = new Vector2(Mathf.Max(.6f, size.x), Mathf.Max(.6f, size.y));
            fx.startAngle = angle;
            fx.seed = idSeed;
            ConfigureTimings(fx, style);
            GenSpawn.Spawn(fx, cell, map);
        }

        internal static void BeginSlimeGodCore(Thing_SlimeGodCore core)
        {
            if (core == null || !core.Spawned || core.Map == null) return;
            Vector2 sz = core.def?.graphicData?.drawSize ?? new Vector2(2.6f, 2.6f);
            string path = core.def?.graphicData?.texPath ?? "RimCalamity/SlimeGod/SlimeGodCore";
            Spawn(core.Map, core.Position, core.DrawPos.Yto0() + new Vector3(0f, 0f, 3.6f),
                BossDeathStyle.SlimeGodCore, path, sz, 0f, core.thingIDNumber);
        }

        private static void ConfigureTimings(BossDeathFx fx, BossDeathStyle style)
        {
            switch (style)
            {
                case BossDeathStyle.EaterSegment:
                case BossDeathStyle.PerforatorSegment:
                    fx.shakeTicks = 10; fx.shatterTicks = 55; break;
                case BossDeathStyle.SkeletronHand:
                    fx.shakeTicks = 18; fx.shatterTicks = 70; break;
                case BossDeathStyle.SlimeGodEbonian:
                case BossDeathStyle.SlimeGodCrimulan:
                    fx.shakeTicks = 32; fx.shatterTicks = 98; break;
                case BossDeathStyle.SlimeGodCore:
                case BossDeathStyle.SkeletronHead:
                case BossDeathStyle.HiveMind:
                case BossDeathStyle.Crabulon:
                    fx.shakeTicks = 44; fx.shatterTicks = 130; break;
                default:
                    fx.shakeTicks = 38; fx.shatterTicks = 118; break;
            }
        }

        protected override void Tick()
        {
            if (!Spawned || Map == null) { Destroy(); return; }
            age++;
            if (!burstPlayed && age >= shakeTicks)
            {
                burstPlayed = true;
                PlayBurstEffects();
            }
            if (age >= TotalDuration) Destroy();
        }

        private void PlayBurstEffects()
        {
            if (!Position.InBounds(Map) || Position.Fogged(Map)) return;
            GetThemeColors(out Color primary, out Color secondary, out _);
            float scale = Mathf.Clamp(drawSize.x * .38f, .7f, 2.2f);
            FleckMaker.ThrowDustPuffThick(rootPos, Map, scale * 1.4f, Color.Lerp(primary, Color.white, .25f));
            int sparks = IsMinorPart ? 3 : 7;
            for (int i = 0; i < sparks; i++)
            {
                Vector3 off = new Vector3(Rand.Range(-scale, scale), 0f, Rand.Range(-scale, scale)) * .45f;
                FleckMaker.ThrowMicroSparks(rootPos + off, Map);
            }
            if (!IsMinorPart)
            {
                FleckMaker.ThrowDustPuffThick(rootPos, Map, scale, secondary);
                SoundDef sound = Style switch
                {
                    BossDeathStyle.SkeletronHead or BossDeathStyle.SkeletronHand => DefDatabase<SoundDef>.GetNamedSilentFail("Pawn_Melee_Punch_HitBuilding") ?? DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb"),
                    BossDeathStyle.GiantClam => DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_EMP") ?? DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb"),
                    _ => DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb")
                };
                sound?.PlayOneShot(new TargetInfo(Position, Map));
            }
        }

        private bool IsMinorPart => Style is BossDeathStyle.EaterSegment or BossDeathStyle.PerforatorSegment or BossDeathStyle.SkeletronHand;

        private void GetThemeColors(out Color primary, out Color secondary, out int orbCount)
        {
            switch (Style)
            {
                case BossDeathStyle.KingSlime:
                    primary = new Color(.22f, .68f, 1f); secondary = new Color(1f, .84f, .24f); orbCount = 16; break;
                case BossDeathStyle.EyeOfCthulhu:
                    primary = new Color(.88f, .14f, .20f); secondary = new Color(1f, .46f, .44f); orbCount = 16; break;
                case BossDeathStyle.Crabulon:
                    primary = new Color(.20f, .86f, 1f); secondary = new Color(.48f, .52f, 1f); orbCount = 20; break;
                case BossDeathStyle.GiantClam:
                    primary = new Color(.28f, .90f, .84f); secondary = new Color(.92f, .98f, 1f); orbCount = 18; break;
                case BossDeathStyle.EaterOfWorlds:
                    primary = new Color(.62f, .26f, .92f); secondary = new Color(.42f, .88f, .36f); orbCount = 16; break;
                case BossDeathStyle.EaterSegment:
                    primary = new Color(.58f, .24f, .86f); secondary = new Color(.36f, .78f, .34f); orbCount = 6; break;
                case BossDeathStyle.BrainOfCthulhu:
                    primary = new Color(.96f, .22f, .38f); secondary = new Color(1f, .56f, .74f); orbCount = 16; break;
                case BossDeathStyle.HiveMind:
                    primary = new Color(.54f, .20f, .92f); secondary = new Color(.50f, .96f, .38f); orbCount = 20; break;
                case BossDeathStyle.PerforatorHive:
                    primary = new Color(.88f, .14f, .16f); secondary = new Color(1f, .82f, .20f); orbCount = 18; break;
                case BossDeathStyle.PerforatorSegment:
                    primary = new Color(.84f, .16f, .16f); secondary = new Color(.98f, .78f, .22f); orbCount = 6; break;
                case BossDeathStyle.QueenBee:
                    primary = new Color(1f, .76f, .14f); secondary = new Color(1f, .94f, .52f); orbCount = 16; break;
                case BossDeathStyle.SkeletronHead:
                    primary = new Color(.58f, .95f, 1f); secondary = new Color(.92f, .90f, .80f); orbCount = 18; break;
                case BossDeathStyle.SkeletronHand:
                    primary = new Color(.64f, .94f, 1f); secondary = new Color(.88f, .85f, .76f); orbCount = 7; break;
                case BossDeathStyle.SlimeGodEbonian:
                    primary = new Color(.56f, .22f, .94f); secondary = new Color(.84f, .52f, 1f); orbCount = 14; break;
                case BossDeathStyle.SlimeGodCrimulan:
                    primary = new Color(.92f, .16f, .28f); secondary = new Color(1f, .52f, .56f); orbCount = 14; break;
                case BossDeathStyle.SlimeGodCore:
                    primary = new Color(.66f, .24f, .98f); secondary = new Color(.98f, .20f, .34f); orbCount = 24; break;
                default:
                    primary = new Color(.86f, .44f, 1f); secondary = Color.white; orbCount = 12; break;
            }
        }

        private float Hash(int i)
        {
            double n = Math.Sin((i + seed * .017) * 12.9898) * 43758.5453;
            return (float)(n - Math.Floor(n));
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Map == null || !Position.InBounds(Map) || Position.Fogged(Map)) return;
            GetThemeColors(out Color primary, out Color secondary, out int orbCount);
            float baseY = AltitudeLayer.Pawn.AltitudeFor() + .06f;

            if (age < shakeTicks)
            {
                DrawShakePhase(baseY, primary, secondary);
            }
            else
            {
                DrawShatterPhase(baseY, primary, secondary, orbCount);
            }
        }

        private void DrawShakePhase(float baseY, Color primary, Color secondary)
        {
            float t = Mathf.Clamp01(age / (float)Math.Max(1, shakeTicks));
            Material bodyMat = BossDeathArt.Cutout(texPath);
            if (bodyMat == null) return;

            float amp = (.04f + .26f * t * t) * Mathf.Clamp(drawSize.x * .3f, .5f, 1.5f);
            Vector3 shake = new Vector3(Mathf.Sin(age * 2.7f + seed), 0f, Mathf.Cos(age * 2.1f + seed * 1.3f)) * amp;
            Vector3 pos = new Vector3(rootPos.x + shake.x, baseY, rootPos.z + shake.z);

            float rot = startAngle;
            Vector3 scale = new Vector3(drawSize.x, 1f, drawSize.y);

            // 各 Boss 颤抖蓄爆特色动作
            if (Style is BossDeathStyle.KingSlime or BossDeathStyle.SlimeGodEbonian or BossDeathStyle.SlimeGodCrimulan)
            {
                float wobble = Mathf.Sin(age * .85f) * (.10f + .16f * t);
                scale.x *= 1f + wobble + t * .12f;
                scale.z *= 1f - wobble * .85f + t * .12f;
            }
            else if (Style is BossDeathStyle.EyeOfCthulhu or BossDeathStyle.SkeletronHead)
            {
                rot += age * (4.5f + t * 14f);
            }
            else if (Style == BossDeathStyle.QueenBee)
            {
                pos.x += Mathf.Sin(age * 4.2f) * .12f;
            }
            else
            {
                rot += Mathf.Sin(age * 1.4f) * (5f + t * 8f);
            }

            // 克苏鲁之脑：灵能错位残影闪烁
            if (Style == BossDeathStyle.BrainOfCthulhu)
            {
                Material ghostMat = BossDeathArt.Transparent(texPath);
                if (ghostMat != null)
                {
                    float offset = (.45f + t * .6f) * Mathf.Sin(age * 1.7f);
                    Props.SetColor(ShaderPropertyIDs.Color, new Color(primary.r, primary.g, primary.b, .38f));
                    Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos + new Vector3(offset, -.01f, .1f), Quaternion.AngleAxis(rot, Vector3.up), scale * 1.05f), ghostMat, 0, null, 0, Props);
                    Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos + new Vector3(-offset, -.01f, -.1f), Quaternion.AngleAxis(rot, Vector3.up), scale * 1.05f), ghostMat, 0, null, 0, Props);
                }
            }

            // 蓄爆内核光晕
            float glowSize = drawSize.x * (.75f + t * .95f);
            DrawOrb(new Vector3(pos.x, AltitudeLayer.MoteOverhead.AltitudeFor() - .02f, pos.z), glowSize,
                Style == BossDeathStyle.SlimeGodCore && (age / 4) % 2 == 0 ? secondary : primary, .16f + t * .42f);

            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.AngleAxis(rot, Vector3.up), scale), bodyMat, 0);

            // 史莱姆王：头顶王冠随之剧烈抖动
            if (Style == BossDeathStyle.KingSlime && !extraTexPath.NullOrEmpty())
            {
                Material crownMat = BossDeathArt.Cutout(extraTexPath);
                if (crownMat != null)
                {
                    float crownSz = drawSize.x * .37f;
                    Vector3 crownPos = new Vector3(pos.x, baseY + .02f, pos.z + scale.z * .39f + Mathf.Abs(Mathf.Sin(age * 1.2f)) * .16f * t);
                    Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(crownPos, Quaternion.AngleAxis(Mathf.Sin(age * 1.5f) * 18f * t, Vector3.up), new Vector3(crownSz, 1f, crownSz)), crownMat, 0);
                }
            }

            // 蓄爆脉冲预警环（菌生蟹 / 巨像蛤 / 史莱姆之神核心）
            if (Style is BossDeathStyle.Crabulon or BossDeathStyle.GiantClam or BossDeathStyle.SlimeGodCore)
            {
                float ringT = (age % 18) / 18f;
                float r = Style == BossDeathStyle.SlimeGodCore
                    ? Mathf.Lerp(drawSize.x * 1.7f, drawSize.x * .3f, ringT)
                    : Mathf.Lerp(drawSize.x * .3f, drawSize.x * 1.35f, ringT);
                DrawRing(rootPos, r, ringT < .5f ? primary : secondary, (1f - ringT) * .55f);
            }
        }

        private void DrawShatterPhase(float baseY, Color primary, Color secondary, int orbCount)
        {
            float t = Mathf.Clamp01((age - shakeTicks) / (float)Math.Max(1, shatterTicks));
            float seconds = (age - shakeTicks) / 60f;
            float spreadScale = Mathf.Clamp(drawSize.x * .38f, .65f, 2.2f);

            // 1. 中心瞬时爆发闪光 + 主题扩散冲击波环
            if (t < .45f)
            {
                float flashT = t / .45f;
                float flashAlpha = Mathf.Sin(flashT * Mathf.PI) * .72f;
                DrawOrb(rootPos, drawSize.x * (1.1f + flashT * 1.4f), Color.Lerp(primary, Color.white, .45f), flashAlpha);
            }
            if (t < .75f)
            {
                float rT = t / .75f;
                float r = drawSize.x * (.35f + Mathf.Pow(rT, .62f) * (IsMinorPart ? 1.5f : 2.35f));
                DrawRing(rootPos, r, primary, (1f - rT) * .78f);
                if (!IsMinorPart && t > .08f)
                {
                    float rT2 = Mathf.Clamp01((t - .08f) / .67f);
                    float r2 = drawSize.x * (.25f + Mathf.Pow(rT2, .68f) * 1.9f);
                    DrawRing(rootPos, r2, secondary, (1f - rT2) * .62f);
                }
            }

            // 2. 8 片 Voronoi 贴图碎裂飞散
            Material shardMat = BossDeathArt.Transparent(texPath);
            if (shardMat != null && t < .92f)
            {
                float alpha = 1f - Mathf.InverseLerp(.42f, .92f, t);
                Quaternion baseRot = Quaternion.AngleAxis(startAngle, Vector3.up);
                Props.SetColor(ShaderPropertyIDs.Color, new Color(1f, 1f, 1f, alpha));
                for (int i = 0; i < BossDeathArt.ShardCount; i++)
                {
                    Vector2 c = BossDeathArt.ShardCenters[i];
                    Vector3 local = new Vector3((c.x - .5f) * drawSize.x, 0f, (c.y - .5f) * drawSize.y);
                    Vector3 outward = (baseRot * new Vector3(c.x - .5f, 0f, c.y - .5f)).normalized;
                    if (outward.sqrMagnitude < .01f) outward = Vector3.forward;
                    float h1 = Hash(i * 13 + 1), h2 = Hash(i * 13 + 7);
                    float speed = (2.2f + h1 * 3.0f) * spreadScale;
                    Vector3 p = rootPos + baseRot * local + outward * (speed * seconds * (1f - t * .32f));
                    p.z += Mathf.Sin(t * Mathf.PI) * (.9f + h2 * 1.2f) * spreadScale;
                    p.y = baseY + i * .0015f;
                    float spin = seconds * (95f + h2 * 190f) * (i % 2 == 0 ? 1f : -1f);
                    float shrink = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - .35f) / .57f)) * .45f;
                    Matrix4x4 m = Matrix4x4.TRS(p, baseRot * Quaternion.AngleAxis(spin, Vector3.up),
                        new Vector3(drawSize.x * shrink, 1f, drawSize.y * shrink));
                    Graphics.DrawMesh(BossDeathArt.Shards[i], m, shardMat, 0, null, 0, Props);
                }
            }

            // 3. 史莱姆王专属演出：金王冠高高弹起、翻转弹跳一次后金光消散
            if (Style == BossDeathStyle.KingSlime && !extraTexPath.NullOrEmpty())
            {
                Material crownMat = BossDeathArt.Transparent(extraTexPath);
                if (crownMat != null)
                {
                    float crownSz = drawSize.x * .38f;
                    float arc = t < .55f
                        ? Mathf.Sin((t / .55f) * Mathf.PI) * (drawSize.x * .95f)
                        : Mathf.Sin(((t - .55f) / .45f) * Mathf.PI) * (drawSize.x * .32f);
                    Vector3 cp = new Vector3(
                        rootPos.x + (Hash(77) - .5f) * 2.2f * t,
                        baseY + .03f,
                        rootPos.z + drawSize.y * .30f * (1f - t) + arc);
                    float crownAlpha = 1f - Mathf.InverseLerp(.72f, 1f, t);
                    float crownSpin = t < .55f ? t / .55f * 540f : 540f + (t - .55f) * 90f;
                    Props.SetColor(ShaderPropertyIDs.Color, new Color(1f, 1f, 1f, crownAlpha));
                    Graphics.DrawMesh(MeshPool.plane10,
                        Matrix4x4.TRS(cp, Quaternion.AngleAxis(crownSpin, Vector3.up), new Vector3(crownSz, 1f, crownSz)),
                        crownMat, 0, null, 0, Props);
                    if (crownAlpha > .2f) DrawOrb(cp, crownSz * 1.4f, secondary, crownAlpha * .35f);
                }
            }

            // 4. 主题散逸灵光 / 孢子 / 魂火 / 蜜滴 / 灵液飞沫
            for (int i = 0; i < orbCount; i++)
            {
                float delay = Hash(i + 300) * .18f;
                float pt = Mathf.Clamp01((t - delay) / Math.Max(.15f, 1f - delay));
                if (pt <= 0f || pt >= 1f) continue;
                float angle = (i / (float)orbCount) * Mathf.PI * 2f + Hash(i + 400) * .6f;
                float spiral = Style is BossDeathStyle.Crabulon or BossDeathStyle.SkeletronHead or BossDeathStyle.HiveMind or BossDeathStyle.SlimeGodCore
                    ? pt * 2.2f * (i % 2 == 0 ? 1f : -1f)
                    : 0f;
                float dist = Mathf.Pow(pt, .72f) * (1.8f + Hash(i + 500) * 3.2f) * spreadScale;
                float lift = Style is BossDeathStyle.SkeletronHead or BossDeathStyle.Crabulon or BossDeathStyle.HiveMind or BossDeathStyle.GiantClam
                    ? pt * (2.4f + Hash(i + 600) * 2.2f)
                    : Mathf.Sin(pt * Mathf.PI) * (1.2f + Hash(i + 600) * 1.4f);
                Vector3 at = new Vector3(
                    rootPos.x + Mathf.Cos(angle + spiral) * dist,
                    AltitudeLayer.MoteOverhead.AltitudeFor() + i * .0008f,
                    rootPos.z + Mathf.Sin(angle + spiral) * dist + lift);
                float alpha = Mathf.Clamp01(pt * 6f) * (1f - Mathf.InverseLerp(.55f, 1f, pt));
                float sz = (.42f + Hash(i + 700) * .58f) * Mathf.Clamp(spreadScale * .85f, .6f, 1.5f) * (1f - pt * .35f);
                Color col = i % 2 == 0 ? primary : secondary;
                DrawOrb(at, sz * 1.7f, col, alpha * .42f);
                DrawOrb(at + Vector3.up * .002f, sz * .75f, Color.Lerp(col, Color.white, .55f), alpha * .85f);
            }
        }

        private static void DrawOrb(Vector3 at, float size, Color color, float alpha)
        {
            if (alpha <= .005f || BossDeathArt.Glow == null) return;
            at.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            color.a = alpha;
            Props.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(at, Quaternion.identity, new Vector3(size, 1f, size)),
                BossDeathArt.Glow, 0, null, 0, Props);
        }

        private static void DrawRing(Vector3 at, float radius, Color color, float alpha)
        {
            if (alpha <= .005f || radius <= .05f || BossDeathArt.RingMat == null) return;
            at.y = AltitudeLayer.MoteOverhead.AltitudeFor() - .01f;
            color.a = alpha;
            Props.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(BossDeathArt.RingMesh, Matrix4x4.TRS(at, Quaternion.identity, new Vector3(radius, 1f, radius)),
                BossDeathArt.RingMat, 0, null, 0, Props);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref styleId, "rcBdStyle");
            Scribe_Values.Look(ref texPath, "rcBdTex");
            Scribe_Values.Look(ref extraTexPath, "rcBdExtraTex");
            Scribe_Values.Look(ref rootPos, "rcBdPos");
            Scribe_Values.Look(ref drawSize, "rcBdSize", Vector2.one * 3f);
            Scribe_Values.Look(ref startAngle, "rcBdAngle");
            Scribe_Values.Look(ref age, "rcBdAge");
            Scribe_Values.Look(ref shakeTicks, "rcBdShake", 40);
            Scribe_Values.Look(ref shatterTicks, "rcBdShatter", 115);
            Scribe_Values.Look(ref seed, "rcBdSeed");
            Scribe_Values.Look(ref burstPlayed, "rcBdBurst");
        }
    }

    // 统一在四大 Boss 基类 Kill 前抓拍外观并生成死亡演出，完全不干扰掉落、成就、音乐与读档逻辑
    [StaticConstructorOnStartup]
    internal static class BossDeathHooks
    {
        static BossDeathHooks()
        {
            var h = new Harmony("cross.rimcalamity.bossdeathfx");
            var pre = new HarmonyMethod(typeof(BossDeathHooks), nameof(BeforeBossKill));
            foreach (Type type in new[] { typeof(EvilBossPawn), typeof(EyeBossPawn), typeof(RoyalSlimePawn), typeof(ClamPawn) })
            {
                var m = AccessTools.DeclaredMethod(type, "Kill");
                if (m != null) h.Patch(m, prefix: pre);
            }
        }

        private static void BeforeBossKill(Pawn __instance)
        {
            if (__instance == null || __instance.Dead || !__instance.Spawned || __instance.Map == null) return;
            Map map = __instance.Map;
            IntVec3 cell = __instance.Position;
            Vector3 pos = __instance.DrawPos.Yto0();
            int id = __instance.thingIDNumber;

            switch (__instance)
            {
                case KingSlime ks:
                {
                    float sz = ks.CurrentBodySize;
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.KingSlime,
                        "RimCalamity/Slimes/BlueSlime", new Vector2(sz, sz), 0f, id, "RimCalamity/Slimes/KingCrown");
                    return;
                }
                case EyeOfCthulhu eye:
                {
                    bool p2 = eye.CurrentBossHealth <= eye.MaxBossHealth * .62f;
                    string path = p2 ? "RimCalamity/EyeOfCthulhu/EyePhase2" : "RimCalamity/EyeOfCthulhu/EyePhase1";
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.EyeOfCthulhu,
                        path, new Vector2(4.2f, 4.2f), eye.Rotation.AsAngle, id);
                    return;
                }
                case Crabulon crab:
                {
                    Vector2 sz = crab.kindDef?.lifeStages?[0]?.bodyGraphicData?.drawSize ?? new Vector2(4.2f, 4.2f);
                    string path = crab.kindDef?.lifeStages?[0]?.bodyGraphicData?.texPath ?? "RimCalamity/Crabulon/Crabulon";
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.Crabulon, path, sz, 0f, id);
                    return;
                }
                case GiantClam clam:
                {
                    float sz = ClamCombatState.GiantDrawSize;
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.GiantClam,
                        "Things/SunkenSea/Fauna/ClamOpen", new Vector2(sz, sz), 0f, id);
                    return;
                }
                case EaterOfWorlds:
                {
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.EaterOfWorlds,
                        "RimCalamity/EvilCaverns/EaterHead", new Vector2(2.6f, 2.6f), __instance.Rotation.AsAngle, id);
                    return;
                }
                case EaterOfWorldsPart:
                {
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.EaterSegment,
                        "RimCalamity/EvilCaverns/EaterBody", new Vector2(2.3f, 2.3f), __instance.Rotation.AsAngle, id);
                    return;
                }
                case BrainOfCthulhu:
                {
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.BrainOfCthulhu,
                        "RimCalamity/EvilCaverns/BrainPhase2", new Vector2(4.6f, 4.6f), 0f, id);
                    return;
                }
                case HiveMind hm:
                {
                    Vector2 sz = hm.kindDef?.lifeStages?[0]?.bodyGraphicData?.drawSize ?? new Vector2(4.6f, 4.6f);
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.HiveMind,
                        "RimCalamity/HiveMind/HiveMindPhase2", sz, 0f, id);
                    return;
                }
                case PerforatorHive:
                {
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.PerforatorHive,
                        "RimCalamity/EvilWorld/PerforatorHive", new Vector2(4.8f, 4.8f), 0f, id);
                    return;
                }
                case PerforatorWorm pw:
                {
                    string path = pw.SizeIndex switch
                    {
                        0 => "RimCalamity/EvilCaverns/EaterHead",
                        1 => "RimCalamity/EvilWorld/Perforators/MediumHead",
                        _ => "RimCalamity/EvilWorld/Perforators/LargeHead"
                    };
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.PerforatorSegment,
                        path, new Vector2(2.3f, 2.3f), __instance.Rotation.AsAngle, id);
                    return;
                }
                case PerforatorWormPart:
                {
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.PerforatorSegment,
                        "RimCalamity/EvilWorld/Perforators/MediumBody", new Vector2(2.0f, 2.0f), __instance.Rotation.AsAngle, id);
                    return;
                }
                case QueenBeePawn qb:
                {
                    Vector2 sz = qb.kindDef?.lifeStages?[0]?.bodyGraphicData?.drawSize ?? new Vector2(4.4f, 4.4f);
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.QueenBee,
                        "RimCalamity/QueenBee/Queen_south", sz, 0f, id);
                    return;
                }
                case SkeletronHead sk:
                {
                    Vector2 sz = sk.kindDef?.lifeStages?[0]?.bodyGraphicData?.drawSize ?? new Vector2(4.2f, 4.2f);
                    string path = sk.kindDef?.lifeStages?[0]?.bodyGraphicData?.texPath ?? "RimCalamity/Skeletron/Head";
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.SkeletronHead, path, sz, 0f, id);
                    return;
                }
                case SkeletronHand sh:
                {
                    Vector2 sz = sh.kindDef?.lifeStages?[0]?.bodyGraphicData?.drawSize ?? new Vector2(2.2f, 2.2f);
                    string path = sh.kindDef?.lifeStages?[0]?.bodyGraphicData?.texPath ?? "RimCalamity/Skeletron/Hand";
                    BossDeathFx.Spawn(map, cell, pos, BossDeathStyle.SkeletronHand, path, sz, 0f, id);
                    return;
                }
                case Thing_SlimeGodPaladin pal when !pal.IsMinion:
                {
                    bool crimson = pal.def.defName.Contains("Crimulan");
                    Vector2 sz = pal.kindDef?.lifeStages?[0]?.bodyGraphicData?.drawSize ?? new Vector2(3.6f, 3.6f);
                    string path = pal.kindDef?.lifeStages?[0]?.bodyGraphicData?.texPath ?? "";
                    BossDeathFx.Spawn(map, cell, pos,
                        crimson ? BossDeathStyle.SlimeGodCrimulan : BossDeathStyle.SlimeGodEbonian,
                        path, sz, 0f, id);
                    return;
                }
            }
        }
    }
}
