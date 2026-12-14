using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class PawnRenderNode_WormScarf : PawnRenderNode
    {
        public PawnRenderNode_WormScarf(Pawn pawn, PawnRenderNodeProperties props, PawnRenderTree tree)
            : base(pawn, ApparelRenderPropsCloner.CloneForNode(props), tree) { }

        public override Graphic GraphicFor(Pawn pawn) =>
            GraphicDatabase.Get<Graphic_Multi>(Props.texPath, ShaderDatabase.Cutout, Vector2.one, Color.white);

        public override GraphicMeshSet MeshSetFor(Pawn pawn) =>
            HumanlikeMeshPoolUtility.GetHumanlikeHeadSetForPawn(pawn, .52f, .4f);

        public override bool FlipGraphic(PawnDrawParms parms) => base.FlipGraphic(parms) ^ (parms.facing == Rot4.West);
    }

    public sealed class PawnRenderNodeWorker_WormScarf : PawnRenderNodeWorker
    {
        public override Vector3 OffsetFor(PawnRenderNode node, PawnDrawParms parms, out Vector3 pivot)
        {
            Vector3 offset = base.OffsetFor(node, parms, out pivot);
            float side = parms.facing == Rot4.East ? -.055f : parms.facing == Rot4.West ? .055f : 0f;
            float headScale = HumanlikeMeshPoolUtility.HumanlikeHeadWidthForPawn(parms.pawn) / 1.5f;
            return offset + new Vector3(side, 0f, -.235f) * headScale;
        }

        public override Vector3 ScaleFor(PawnRenderNode node, PawnDrawParms parms)
        {
            Vector3 scale = base.ScaleFor(node, parms);
            if (parms.facing.IsHorizontal) scale.x *= .78f;
            return scale;
        }
    }
}
