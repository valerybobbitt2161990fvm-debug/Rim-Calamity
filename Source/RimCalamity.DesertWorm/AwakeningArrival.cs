using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class AwakeningLetter : StandardLetter
    {
        public override void OpenLetter()
        {
            CameraJumper.TryJumpAndSelect(lookTargets.TryGetPrimaryTarget());
            base.OpenLetter();
        }
    }

    public sealed class AwakeningArrival : GameComponent
    {
        internal const int ArrivalTick = 6 * GenDate.TicksPerHour;
        private bool delivered;
        private Thing pending;
        private Thing manifested;
        private int effectUntil;
        public AwakeningArrival(Game game) { }

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (manifested?.Spawned == true && now < effectUntil && now % 12 == 0)
            {
                float angle = (effectUntil - now) * .2f;
                Vector3 pos = manifested.DrawPos + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .45f;
                FleckMaker.Static(pos, manifested.Map, FleckDefOf.MicroSparks, .35f);
            }
            if (now >= effectUntil) manifested = null;
            if (delivered || now < ArrivalTick || now % 60 != 0) return;
            foreach (Map map in Find.Maps)
            {
                if (!map.IsPlayerHome || map.mapPawns.FreeColonistsSpawned.Count == 0) continue;
                Pawn colonist = map.mapPawns.FreeColonistsSpawned[0];
                IntVec3 cell = CellFinder.RandomClosewalkCellNear(colonist.Position, map, 4);
                if (!cell.InBounds(map) || cell.Fogged(map) || !cell.Standable(map)) continue;
                pending ??= ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("HORG_Tale_Awakening"));
                if (!GenPlace.TryPlaceThing(pending, cell, map, ThingPlaceMode.Near)) continue;
                delivered = true;
                manifested = pending;
                pending = null;
                effectUntil = now + 90;
                FleckMaker.Static(manifested.DrawPos, map, FleckDefOf.LightningGlow, 1.2f);
                FleckMaker.Static(manifested.DrawPos, map, FleckDefOf.FlashHollow, 1.1f);
                Find.LetterStack.ReceiveLetter("RC_Awakening_Arrived".Translate(),
                    "RC_Awakening_ArrivedText".Translate(),
                    DefDatabase<LetterDef>.GetNamed("HORG_AwakeningArrival"), manifested);
                break;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref delivered, "rimCalamityAwakeningDelivered");
            Scribe_Deep.Look(ref pending, "rimCalamityAwakeningPending");
            Scribe_References.Look(ref manifested, "rimCalamityAwakeningManifested");
            Scribe_Values.Look(ref effectUntil, "rimCalamityAwakeningEffectUntil");
        }
    }
}
