using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class CompProperties_DraedonHologram : CompProperties
    {
        public CompProperties_DraedonHologram() => compClass = typeof(CompDraedonHologram);
    }

    public sealed class CompDraedonHologram : ThingComp
    {
        private static Material projectionMaterial;
        private static readonly MaterialPropertyBlock ProjectionTint = new();

        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!parent.Spawned) return;

            int tick = Find.TickManager.TicksGame + parent.thingIDNumber % 293;
            int cycle = tick % 300;
            // A short blackout between transmissions and a few dropped frames during recovery.
            if (cycle >= 242 || cycle is >= 7 and <= 10 || cycle is >= 152 and <= 154) return;
            float fade = Mathf.Min(cycle / 19f, (242 - cycle) / 26f);
            float brightness = Mathf.Clamp01(fade) * (.85f + .15f * Mathf.Sin(cycle * .105f));
            if (brightness <= .02f) return;

            projectionMaterial ??= MaterialPool.MatFrom("RimCalamity/DraedonLab/HologramProjection",
                ShaderDatabase.Transparent);
            ProjectionTint.SetColor(ShaderPropertyIDs.Color, new Color(1f, 1f, 1f, brightness));
            Vector2 size = parent.def.graphicData.drawSize;
            Vector3 position = drawLoc + new Vector3(0f, .012f, 0f);
            var matrix = Matrix4x4.TRS(position, Quaternion.identity, new Vector3(size.x, 1f, size.y));
            Graphics.DrawMesh(MeshPool.plane10, matrix, projectionMaterial, 0, null, 0, ProjectionTint);
        }
    }
}
