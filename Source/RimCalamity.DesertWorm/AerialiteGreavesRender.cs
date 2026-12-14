using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class PawnRenderNodeWorker_AerialiteGreaves : PawnRenderNodeWorker_Apparel_Body
    {
        public override float LayerFor(PawnRenderNode node, PawnDrawParms parms)
        {
            float fallback = base.LayerFor(node, parms);
            if (node.tree == null || !node.tree.TryGetNodeByTag(PawnRenderNodeTagDefOf.ApparelBody, out PawnRenderNode root) ||
                root.children == null) return fallback;

            // Explicit apparel nodes do not receive vanilla's 20 + apparel index layers.
            // Read the actual siblings so pants/shirt ordering and a north-facing coat's
            // layer 88 are honored, instead of putting every facing on one guessed layer.
            float innerLayer = root.Props.baseLayer - 1f;
            float outerLayer = float.PositiveInfinity;
            foreach (PawnRenderNode other in root.children)
            {
                if (other == null || other == node || other.apparel == null || other.apparel == node.apparel ||
                    other.apparel.Destroyed || other.apparel.Wearer != parms.pawn ||
                    other.Worker is PawnRenderNodeWorker_AerialiteGreaves) continue;
                ApparelLayerDef layer = other.apparel.def.apparel.LastLayer;
                // Accessories have their own front/back conventions and are not clothing
                // that should determine whether trouser fabric covers the greaves.
                if (layer != ApparelLayerDefOf.OnSkin && layer != ApparelLayerDefOf.Middle &&
                    layer != ApparelLayerDefOf.Shell) continue;
                float actualLayer = other.Worker.LayerFor(other, parms);
                if (layer == ApparelLayerDefOf.OnSkin) innerLayer = Mathf.Max(innerLayer, actualLayer);
                else outerLayer = Mathf.Min(outerLayer, actualLayer);
            }

            float result = Mathf.Max(fallback, innerLayer + .5f);
            if (!float.IsPositiveInfinity(outerLayer))
            {
                result = Mathf.Min(result, outerLayer - .5f);
                // Custom clothing can use closer fractional layers than vanilla's +1.
                if (result <= innerLayer && innerLayer < outerLayer)
                    result = (innerLayer + outerLayer) * .5f;
            }
            return result;
        }
    }
}
