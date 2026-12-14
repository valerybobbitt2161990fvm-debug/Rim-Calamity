using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_PrehardEvent : CompProperties_UseEffect
    {
        public PrehardEventKind eventKind;
        public CompProperties_PrehardEvent() => compClass = typeof(CompUseEffect_PrehardEvent);
    }
    public sealed class CompUseEffect_PrehardEvent : CompUseEffect
    {
        private CompProperties_PrehardEvent Config => (CompProperties_PrehardEvent)props;
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            if (pawn?.Spawned != true || pawn.Downed || !pawn.IsColonistPlayerControlled || !parent.Spawned || pawn.Map != parent.Map)
                return "将道具放在地面上，由能行动的殖民者使用";
            string why = pawn.Map.GetComponent<PrehardEventMap>().StartBlock(Config.eventKind);
            return why == null ? AcceptanceReport.WasAccepted : why;
        }
        public override void DoEffect(Pawn usedBy)
        {
            var report = CanBeUsedBy(usedBy);
            if (!report.Accepted) { Messages.Message(report.Reason, usedBy, MessageTypeDefOf.RejectInput, false); return; }
            if (usedBy.Map.GetComponent<PrehardEventMap>().TryStart(Config.eventKind, out var why)) parent.SplitOff(1).Destroy(DestroyMode.Vanish);
            else Messages.Message(why, usedBy, MessageTypeDefOf.RejectInput, false);
        }
    }
    public sealed class GameCondition_PrehardSky : GameCondition
    {
        private bool Acid => def.defName == "RC_AcidRainSky";
        public override float SkyTargetLerpFactor(Map map) => .55f;
        public override SkyTarget? SkyTarget(Map map)
        {
            Color ambient = Acid ? new Color(.78f, .80f, .62f) : new Color(.68f, .34f, .40f);
            return new SkyTarget(Acid ? .55f : .2f, new SkyColorSet(ambient, Color.white, ambient, 1f), 1f, 0f);
        }
        public override WeatherDef ForcedWeather() => Acid ? DefDatabase<WeatherDef>.GetNamed("RC_AcidRainWeather") : null;
    }
}
