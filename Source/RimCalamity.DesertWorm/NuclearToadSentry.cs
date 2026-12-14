using RimCalamity.Framework.Summoning;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class NuclearToadSentry : Sentry
    {
        private Thing target;
        private int lastBurst = -1;
        private int nextSearch, lastCommandVersion = -1;
        public Thing CombatTarget => target;
        public bool Ready => Find.TickManager.TicksGame >= (lastBurst < 0 ? (Record?.deployedTick ?? 0) : lastBurst) + 120;
        protected override void TickSentry(SentryRecord record)
        {
            int now = Find.TickManager.TicksGame;
            int commandVersion = SummonerControl.CommandVersion(Owner);
            if (commandVersion != lastCommandVersion)
            { lastCommandVersion = commandVersion; nextSearch = now; target = null; }
            // The charge timer runs without a target; reacquisition stays bounded.
            if (now >= nextSearch)
            {
                nextSearch = now + 15;
                target = SummonCombat.Pick(Owner, DrawPos, Definition.attackRange, target, sentry: true);
            }
            if (!SummonerControl.CanEngageSentry(Owner, target)) { target = null; return; }
            SummonCombat.Face(this, target.DrawPos);
            if (!Ready || !GenSight.LineOfSight(Position, target.Position, Map, true) ||
                (target.DrawPos - DrawPos).Yto0().sqrMagnitude > Definition.attackRange * Definition.attackRange) return;
            NuclearToadGlob.Burst(this, Owner, WeaponDef, target, true);
            lastBurst = now;
            record.nextAttackTick = now + 120;
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            float recoil = lastBurst >= 0 ? Mathf.Clamp01(1f - (Find.TickManager.TicksGame - lastBurst) / 12f) : 0;
            Vector2 size = def.graphicData.drawSize;
            Graphics.DrawMesh(Rotation == Rot4.West && Graphic.WestFlipped ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(DrawPos, Quaternion.identity, new Vector3(size.x * (1f + recoil * .16f), 1, size.y * (1f - recoil * .12f))),
                Graphic.MatAt(Rotation, this), 0);
            if (Ready && SentryWorld.CanCommand(Owner)) GenDraw.DrawCircleOutline(DrawPos, .43f, SimpleColor.Green);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref target, "rcToadSentryTarget");
            Scribe_Values.Look(ref lastBurst, "rcToadLastBurst", -1);
            Scribe_Values.Look(ref nextSearch, "rcToadNextSearch");
        }
    }
}
