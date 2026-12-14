using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Per-pocket-map ledger. Destruction, not clicking or selecting, counts a seal.
    public sealed class EvilCavernEncounter : MapComponent
    {
        private List<int> brokenSealIds = new();
        private bool summoned;
        private int retryAt = -1;
        private IntVec3 lastSealCell = IntVec3.Invalid;
        public int BrokenCount => Math.Min(3, brokenSealIds.Count);
        public bool Summoned => summoned;
        public EvilCavernEncounter(Map map) : base(map) { }

        public void NotifyBroken(int id, IntVec3 cell, bool crimson)
        {
            if (!EvilCavernUtility.AppliesTo(map) || EvilCavernUtility.IsCrimson(map) != crimson ||
                summoned || brokenSealIds.Contains(id) || BrokenCount >= 3) return;
            brokenSealIds.Add(id);
            lastSealCell = cell;
            var rewards = Current.Game.GetComponent<EvilSealLoot>();
            map.GetComponent<EvilBossRewards>().QueueSealDrop(cell, rewards.TakeReward(crimson));
            if (BrokenCount < 3)
            {
                string text = BrokenCount == 1 ? "一阵令人不安的寒意掠过……（1/3）" : "洞窟深处传来了回响……（2/3）";
                Messages.Message(text, new TargetInfo(cell, map), MessageTypeDefOf.NeutralEvent);
            }
            else retryAt = Find.TickManager.TicksGame + 1;
        }

        public override void MapComponentTick()
        {
            if (retryAt < 0 || summoned || Find.TickManager.TicksGame < retryAt || !EvilCavernUtility.AppliesTo(map)) return;
            // Bounded retries preserve a consumed third seal if a temporary spawn obstruction occurs.
            retryAt = Find.TickManager.TicksGame + 120;
            bool crimson = EvilCavernUtility.IsCrimson(map);
            try
            {
                if (!EvilBossSummoning.TrySummon(map, crimson, lastSealCell.IsValid ? lastSealCell : map.Center)) return;
                summoned = true;
                retryAt = -1;
                string boss = crimson ? "克苏鲁之脑" : "世界吞噬者";
                Find.LetterStack.ReceiveLetter(boss + "苏醒了", "第三个" + (crimson ? "猩红之心" : "暗影珠") +
                    "已经破碎，" + boss + "正在洞窟中逼近", LetterDefOf.ThreatBig, new TargetInfo(lastSealCell, map));
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("[Rim Calamity] Cavern encounter spawn failed; saved trigger will retry: " + ex, 62724103);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref brokenSealIds, "evilBrokenSealIds", LookMode.Value);
            Scribe_Values.Look(ref summoned, "evilBossSummoned");
            Scribe_Values.Look(ref retryAt, "evilSummonRetryAt", -1);
            Scribe_Values.Look(ref lastSealCell, "evilLastSealCell", IntVec3.Invalid);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) brokenSealIds ??= new();
        }
    }

    public sealed class EvilCavernSeal : Building
    {
        private static readonly MaterialPropertyBlock GlowProps = new();
        private bool counted;
        private bool playerBreak;
        private bool IsCrimson => def.defName == "RC_CrimsonHeart";
        internal bool MatchesMap => Spawned && EvilCavernUtility.AppliesTo(Map) &&
            EvilCavernUtility.IsCrimson(Map) == IsCrimson;

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (phase != DrawPhase.Draw || !Spawned || Position.Fogged(Map)) return;

            float t = (Find.TickManager.TicksGame + (thingIDNumber % 360)) / 60f;
            Vector3 center = drawLoc;
            float baseSize = def.graphicData != null ? def.graphicData.drawSize.x : 1.4f;

            if (IsCrimson)
            {
                // 猩红之心：双搏心跳律动 + 猩红辉光脉冲 + 轻薄血纹扩散环 + 飘浮红微光
                float cycle = t % 1.35f;
                float beat1 = Mathf.Exp(-Mathf.Pow((cycle - .16f) / .09f, 2f));
                float beat2 = Mathf.Exp(-Mathf.Pow((cycle - .40f) / .10f, 2f)) * .62f;
                float pulse = Mathf.Clamp01(beat1 + beat2);

                DrawGlowQuad(center, AltitudeLayer.Building.AltitudeFor() - .02f, 3.35f + pulse * .65f,
                    new Color(.96f, .12f, .24f, .30f + pulse * .18f));
                DrawGlowQuad(center, AltitudeLayer.Building.AltitudeFor() - .01f, 1.85f + pulse * .35f,
                    new Color(1f, .44f, .50f, .26f + pulse * .20f));

                if (BossDeathArt.RingMat != null && cycle < .95f)
                {
                    float rt = cycle / .95f;
                    float ringRadius = .62f + rt * 1.15f;
                    Color rc = new Color(1f, .24f, .36f, (1f - rt) * (1f - rt) * .38f);
                    GlowProps.SetColor(ShaderPropertyIDs.Color, rc);
                    Vector3 rp = new Vector3(center.x, AltitudeLayer.MoteOverhead.AltitudeFor() - .02f, center.z);
                    Graphics.DrawMesh(BossDeathArt.RingMesh,
                        Matrix4x4.TRS(rp, Quaternion.identity, new Vector3(ringRadius, 1f, ringRadius)),
                        BossDeathArt.RingMat, 0, null, 0, GlowProps);
                }

                float scale = baseSize * (1f + pulse * .085f);
                Vector3 bodyPos = new Vector3(center.x, AltitudeLayer.Building.AltitudeFor() + .01f, center.z);
                Graphics.DrawMesh(MeshPool.plane10,
                    Matrix4x4.TRS(bodyPos, Quaternion.identity, new Vector3(scale, 1f, scale)), Graphic.MatSingle, 0);

                // 3 颗缓慢上浮的猩红光尘
                for (int i = 0; i < 3; i++)
                {
                    float mt = (t * .38f + i * .333f) % 1f;
                    float mx = Mathf.Sin((t * 1.4f) + i * 2.1f) * .42f;
                    float mz = -.25f + mt * 1.15f;
                    float alpha = Mathf.Sin(mt * Mathf.PI) * .68f;
                    DrawGlowQuad(new Vector3(center.x + mx, 0f, center.z + mz),
                        AltitudeLayer.MoteOverhead.AltitudeFor(), .34f, new Color(1f, .38f, .46f, alpha));
                }
            }
            else
            {
                // 暗影珠：幽紫悬浮呼吸 + 神秘紫晕双层辉光 + 4 颗环绕紫光尘
                float breath = .5f + .5f * Mathf.Sin(t * 2.4f);
                float bob = Mathf.Sin(t * 2.1f) * .055f;
                Vector3 bobCenter = new Vector3(center.x, center.y, center.z + bob);

                DrawGlowQuad(bobCenter, AltitudeLayer.Building.AltitudeFor() - .02f, 3.45f + breath * .55f,
                    new Color(.58f, .22f, 1f, .32f + breath * .16f));
                DrawGlowQuad(bobCenter, AltitudeLayer.Building.AltitudeFor() - .01f, 1.85f + breath * .28f,
                    new Color(.84f, .64f, 1f, .28f + breath * .16f));

                float scale = baseSize * (1f + breath * .035f);
                Vector3 bodyPos = new Vector3(bobCenter.x, AltitudeLayer.Building.AltitudeFor() + .01f, bobCenter.z);
                Graphics.DrawMesh(MeshPool.plane10,
                    Matrix4x4.TRS(bodyPos, Quaternion.identity, new Vector3(scale, 1f, scale)), Graphic.MatSingle, 0);

                // 4 颗绕球体缓缓公转的暗紫微光
                for (int i = 0; i < 4; i++)
                {
                    float ang = t * 1.15f + i * (Mathf.PI * .5f);
                    float rx = Mathf.Cos(ang) * (.68f + .10f * Mathf.Sin(t * 1.8f + i));
                    float rz = Mathf.Sin(ang) * (.56f + .08f * Mathf.Cos(t * 1.5f + i));
                    float alpha = .45f + .35f * (.5f + .5f * Mathf.Sin(t * 3f + i * 1.7f));
                    DrawGlowQuad(new Vector3(bobCenter.x + rx, 0f, bobCenter.z + rz),
                        AltitudeLayer.MoteOverhead.AltitudeFor(), .36f, new Color(.80f, .52f, 1f, alpha));
                }
            }
            Comps_PostDraw();
        }

        private static void DrawGlowQuad(Vector3 at, float y, float size, Color color)
        {
            if (color.a <= .005f || BossDeathArt.Glow == null) return;
            at.y = y;
            GlowProps.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(at, Quaternion.identity, new Vector3(size, 1f, size)),
                BossDeathArt.Glow, 0, null, 0, GlowProps);
        }

        private static bool PlayerDamage(DamageInfo? damage) =>
            damage?.Instigator?.Faction is Faction faction && faction == Faction.OfPlayer;

        public override string GetInspectString()
        {
            string text = base.GetInspectString();
            if (Spawned && EvilCavernUtility.AppliesTo(Map))
                text += "\n已破坏：" + Map.GetComponent<EvilCavernEncounter>().BrokenCount + "/3，破坏第三个将唤醒洞窟中的 Boss";
            return text.Trim();
        }
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (MatchesMap && !PlayerDamage(dinfo))
            {
                absorbed = true;
                return;
            }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            playerBreak = PlayerDamage(dinfo);
            try { base.Kill(dinfo, exactCulprit); }
            finally { playerBreak = false; }
        }

        internal void Smash()
        {
            playerBreak = true;
            try { Destroy(DestroyMode.KillFinalize); }
            finally { playerBreak = false; }
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            Map oldMap = Map;
            IntVec3 cell = Position;
            bool notify = playerBreak && !counted && MatchesMap && mode == DestroyMode.KillFinalize;
            if (notify) counted = true;
            base.Destroy(mode);
            if (notify) oldMap.GetComponent<EvilCavernEncounter>().NotifyBroken(thingIDNumber, cell, IsCrimson);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref counted, "evilSealCounted");
        }
    }

    public sealed class CompProperties_BreakEvilSeal : CompProperties_UseEffect
    {
        public CompProperties_BreakEvilSeal() => compClass = typeof(CompUseEffect_BreakEvilSeal);
    }
    public sealed class CompUseEffect_BreakEvilSeal : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            if (pawn?.Faction != Faction.OfPlayer || parent is not EvilCavernSeal { MatchesMap: true } ||
                pawn.Map != parent.Map)
                return "需要由殖民者在对应洞窟中砸碎";
            if (pawn.WorkTagIsDisabled(WorkTags.Violent)) return "该殖民者无法执行暴力行为";
            return base.CanBeUsedBy(pawn);
        }
        public override void DoEffect(Pawn usedBy)
        {
            if (!CanBeUsedBy(usedBy).Accepted) return;
            FleckMaker.ThrowDustPuff(parent.DrawPos, parent.Map, 1.5f);
            ((EvilCavernSeal)parent).Smash();
        }
    }
}
