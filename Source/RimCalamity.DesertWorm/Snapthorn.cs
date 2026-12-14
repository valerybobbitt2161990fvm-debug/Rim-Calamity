using Verse;
using RimCalamity.Framework.Whips;

namespace RimCalamity
{
    // Compatibility adapters preserve XML classes and existing save references.
    public sealed class SnapthornSettings : SummonerWhipSettings { }
    public sealed class Verb_Snapthorn : Verb_Whip { }
    public sealed class SnapthornSwing : SummonerWhipSwing
    {
        protected override string SavePrefix => "snapthorn";
        protected override Thing Identity(Thing target) => target is DesertWormHitbox part ? part.LiveOwner : target;
        protected override bool AdditionalTargetAllowed(Thing target) => Identity(target) is not DesertWorm { Untargetable: true };
        protected override bool IsAttackableType(Thing target) => base.IsAttackableType(target) || target is DesertWormHitbox;
        protected override void OnPrimaryHit(Thing target) => SummonerUtility.SetPriorityTarget(Owner,target);
    }
}
