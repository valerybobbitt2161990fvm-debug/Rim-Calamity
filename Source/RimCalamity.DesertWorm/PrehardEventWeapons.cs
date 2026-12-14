using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class EventAcidBullet : AstralShieldBullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Pawn source = launcher as Pawn;
            base.Impact(hitThing, blockedByShield);
            if (blockedByShield || hitThing is not Pawn p || p.Dead || !p.RaceProps.IsFlesh || p.GetStatValue(StatDefOf.ToxicResistance) >= 1f) return;
            var def = DefDatabase<HediffDef>.GetNamed("RC_EventAcidBurn");
            var h = p.health.hediffSet.GetFirstHediffOfDef(def) as Hediff_EventAcidBurn;
            if (h == null) { h = (Hediff_EventAcidBurn)HediffMaker.MakeHediff(def, p); p.health.AddHediff(h); }
            h.Refresh(source);
        }
    }
    public sealed class Hediff_EventAcidBurn : Hediff
    {
        private int expires, nextPulse;
        private Pawn acidInstigator;
        public void Refresh(Pawn who) { acidInstigator = who; expires = Find.TickManager.TicksGame + 120; if (nextPulse == 0) nextPulse = Find.TickManager.TicksGame + 60; }
        public override bool ShouldRemove => base.ShouldRemove || pawn.Dead || Find.TickManager.TicksGame > expires;
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (!pawn.Spawned || pawn.Dead || now < nextPulse || now > expires) return;
            nextPulse = now + 60;
            float amount = 1f - Mathf.Clamp01(pawn.GetStatValue(StatDefOf.ToxicResistance));
            if (amount > 0) pawn.TakeDamage(new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_BeaconRadiationDamage"), amount, 0, -1, acidInstigator));
        }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref expires,"expires"); Scribe_Values.Look(ref nextPulse,"nextPulse"); Scribe_References.Look(ref acidInstigator,"rcAcidInstigator"); }
    }
}
