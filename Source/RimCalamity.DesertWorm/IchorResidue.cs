using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class PawnRenderNode_IchorResidue : PawnRenderNode
    {
        public PawnRenderNode_IchorResidue(Pawn pawn, PawnRenderNodeProperties props, PawnRenderTree tree)
            : base(pawn, props, tree) { }

        public override Graphic GraphicFor(Pawn pawn) =>
            GraphicDatabase.Get<Graphic_Single>(Props.texPath, ShaderDatabase.Transparent, Vector2.one,
                new Color(1f, .94f, .78f, .82f));
    }
}
