using Verse;

namespace RimCalamity
{
    public sealed class EvilSealLoot : GameComponent
    {
        private static readonly string[] ShadowOrbDrops =
        {
            "RC_Vilethorn", "RC_BandOfStarpower", "RC_ShadowOrbCharm"
        };

        private static readonly string[] CrimsonHeartDrops =
        {
            "RC_CrimsonRod", "RC_PanicNecklace", "RC_CrimsonHeartCharm"
        };

        private bool brokeFirstHeart;
        private bool brokeFirstOrb;

        public EvilSealLoot(Game game) { }

        internal string TakeReward(bool crimson)
        {
            ref bool firstWasBroken = ref (crimson ? ref brokeFirstHeart : ref brokeFirstOrb);
            string[] pool = crimson ? CrimsonHeartDrops : ShadowOrbDrops;
            if (firstWasBroken) return pool[Rand.Range(0, pool.Length)];
            firstWasBroken = true;
            return pool[0];
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref brokeFirstHeart, "rcBrokeFirstCrimsonHeart");
            Scribe_Values.Look(ref brokeFirstOrb, "rcBrokeFirstShadowOrb");
        }
    }
}
