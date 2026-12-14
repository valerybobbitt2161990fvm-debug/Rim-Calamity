using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // 世界吞噬者体节喷出的绿色诅咒焰球：命中附加诅咒狱火持续灼烧
    // 走原版 Bullet 飞行，Launch 时开启 preventFriendlyFire，穿过同阵营体节不会误伤
    public sealed class CursedFlameBall : Bullet
    {
        public void LaunchAt(Thing launcher, Vector3 origin, Pawn target)
        {
            var cell = new LocalTargetInfo(target.Position);
            Launch(launcher, origin, cell, cell, ProjectileHitFlags.All, true);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            // 终点格兜底也可能选中同阵营单位，这里直接收掉避免误伤
            if (hitThing is Pawn victim && launcher != null && !launcher.HostileTo(victim))
            {
                Destroy(DestroyMode.Vanish);
                return;
            }
            base.Impact(hitThing, blockedByShield);
            if (!blockedByShield && hitThing is Pawn pawn && !pawn.Dead && !pawn.Destroyed &&
                launcher != null && launcher.HostileTo(pawn))
                ApplyCursedInferno(pawn, 240);
        }

        internal static void ApplyCursedInferno(Pawn victim, int ticks)
        {
            HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail("RC_CursedInferno");
            if (def == null || victim?.health?.hediffSet == null) return;
            Hediff hediff = victim.health.hediffSet.GetFirstHediffOfDef(def) ?? victim.health.AddHediff(def);
            if (hediff.TryGetComp<HediffComp_Disappears>() is HediffComp_Disappears disappears)
                disappears.ticksToDisappear = Math.Max(disappears.ticksToDisappear, ticks);
        }
    }

    public sealed class HediffCompProperties_CursedInferno : HediffCompProperties
    {
        public int tickInterval = 30;
        public float burnDamage = 1.2f;
        public HediffCompProperties_CursedInferno() => compClass = typeof(HediffComp_CursedInferno);
    }

    // 诅咒狱火：周期性绿焰灼烧，配合深绿烟尘表现
    public sealed class HediffComp_CursedInferno : HediffComp
    {
        private HediffCompProperties_CursedInferno Props => (HediffCompProperties_CursedInferno)props;

        public override void CompPostTick(ref float severityAdjustment)
        {
            base.CompPostTick(ref severityAdjustment);
            if (Pawn == null || !Pawn.Spawned || Pawn.Dead || !Pawn.IsHashIntervalTick(Props.tickInterval)) return;
            var dinfo = new DamageInfo(DamageDefOf.Burn, Props.burnDamage, 2f);
            dinfo.SetIgnoreArmor(true);
            Pawn.TakeDamage(dinfo);
            if (!Pawn.Position.Fogged(Pawn.Map))
                FleckMaker.ThrowDustPuffThick(Pawn.DrawPos, Pawn.Map, .55f, new Color(.32f, .78f, .28f));
        }
    }
}
