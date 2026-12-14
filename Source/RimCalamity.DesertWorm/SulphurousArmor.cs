using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Only the three actually worn pieces count. No ticking map scan or hidden
    // permanent bonus: the health entry is a readout of this equipment condition.
    public static class SulphurousArmor
    {
        public const string Helmet = "RC_SulphurousHelmet";
        public const string Breastplate = "RC_SulphurousBreastplate";
        public const string Leggings = "RC_SulphurousLeggings";
        public const string Status = "RC_SulphurousArmorSet";

        public static bool FullSet(Pawn pawn)
        {
            if (pawn?.apparel == null || pawn.Dead) return false;
            int pieces = 0;
            foreach (Apparel item in pawn.apparel.WornApparel)
            {
                if (item.Destroyed || item.Wearer != pawn) continue;
                if (item.def.defName == Helmet) pieces |= 1;
                else if (item.def.defName == Breastplate) pieces |= 2;
                else if (item.def.defName == Leggings) pieces |= 4;
            }
            return pieces == 7;
        }

        public static float AcidFactor(Pawn pawn) => FullSet(pawn) ? .5f : 1f;

        internal static void Synchronize(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null || pawn.Dead || Current.Game == null) return;
            bool needed = FullSet(pawn), kept = false;
            var list = pawn.health.hediffSet.hediffs;
            for (int i = list.Count - 1; i >= 0; --i)
            {
                Hediff h = list[i];
                if (h.def.defName != Status) continue;
                if (needed && !kept && h is Hediff_SulphurousArmorSet status)
                {
                    status.Bind(pawn);
                    kept = true;
                }
                else pawn.health.RemoveHediff(h);
            }
            if (needed && !kept)
            {
                var status = (Hediff_SulphurousArmorSet)HediffMaker.MakeHediff(DefDatabase<HediffDef>.GetNamed(Status), pawn);
                status.Bind(pawn);
                pawn.health.AddHediff(status);
            }
        }
    }

    public sealed class Hediff_SulphurousArmorSet : Hediff
    {
        private Apparel helmet, breastplate, leggings;
        internal void Bind(Pawn wearer)
        {
            helmet = breastplate = leggings = null;
            if (wearer?.apparel == null) return;
            foreach (Apparel item in wearer.apparel.WornApparel)
            {
                if (item.Destroyed || item.Wearer != wearer) continue;
                if (item.def.defName == SulphurousArmor.Helmet) helmet = item;
                else if (item.def.defName == SulphurousArmor.Breastplate) breastplate = item;
                else if (item.def.defName == SulphurousArmor.Leggings) leggings = item;
            }
        }
        private bool Valid(Apparel item) => item != null && !item.Destroyed && item.Wearer == pawn;
        public override bool ShouldRemove => base.ShouldRemove || pawn == null || pawn.Dead ||
            !Valid(helmet) || !Valid(breastplate) || !Valid(leggings);
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref helmet, "sulphurousHelmet");
            Scribe_References.Look(ref breastplate, "sulphurousBreastplate");
            Scribe_References.Look(ref leggings, "sulphurousLeggings");
        }
    }

    [StaticConstructorOnStartup]
    internal static class SulphurousArmorHooks
    {
        static SulphurousArmorHooks()
        {
            var h = new Harmony("cross.rimcalamity.sulphurousArmor");
            h.Patch(AccessTools.DeclaredMethod(typeof(Pawn_ApparelTracker), "Notify_ApparelChanged", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(SulphurousArmorHooks), nameof(ApparelChanged)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Pawn), nameof(Pawn.ExposeData), Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(SulphurousArmorHooks), nameof(Loaded)));
        }
        private static void ApparelChanged(Pawn ___pawn)
        {
            if (Scribe.mode == LoadSaveMode.Inactive) SulphurousArmor.Synchronize(___pawn);
        }
        private static void Loaded(Pawn __instance)
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit) SulphurousArmor.Synchronize(__instance);
        }
    }

    // Normalized alpha bounds are measured from the unmodified generated PNGs.
    // Fitting in the render transform preserves the original transparent image,
    // and avoids storing 15 nearly identical raster copies for each garment.
    public sealed class SulphurousApparelRenderProperties : PawnRenderNodeProperties
    {
        public Vector2 sizeSouth = new Vector2(.8f, .8f), centerSouth = new Vector2(.5f, .5f);
        public Vector2 sizeEast = new Vector2(.8f, .8f), centerEast = new Vector2(.5f, .5f);
        public Vector2 sizeNorth = new Vector2(.8f, .8f), centerNorth = new Vector2(.5f, .5f);
    }

    public sealed class PawnRenderNode_SulphurousArmor : PawnRenderNode_Apparel
    {
        public PawnRenderNode_SulphurousArmor(Pawn pawn, PawnRenderNodeProperties props, PawnRenderTree tree)
            : base(pawn, ApparelRenderPropsCloner.CloneForNode(props), tree) { }
        protected override IEnumerable<Graphic> GraphicsFor(Pawn pawn)
        {
            Graphic graphic = GraphicFor(pawn);
            if (graphic != null) yield return graphic;
        }
    }

    public static class SulphurousArmorFit
    {
        // Match native pawn body silhouettes. South/north share width, east/west
        // use the side silhouette. The garment has one rounded lower hem, no legs.
        public static Rect Target(Pawn pawn, Rot4 facing, bool head)
        {
            if (head) return facing == Rot4.North ? new Rect(72, 42, 112, 137) :
                facing.IsHorizontal ? new Rect(66, 42, 118, 143) : new Rect(72, 42, 112, 143);
            bool side = facing.IsHorizontal;
            return pawn?.story?.bodyType?.defName switch
            {
                "Female" => side ? new Rect(68, 74, 100, 145) : new Rect(76, 72, 104, 147),
                "Thin" => side ? new Rect(80, 84, 78, 132) : new Rect(96, 82, 64, 134),
                "Fat" => side ? new Rect(40, 72, 164, 152) : new Rect(42, 72, 168, 152),
                "Hulk" => side ? new Rect(50, 68, 144, 164) : new Rect(46, 60, 162, 172),
                _ => side ? new Rect(80, 82, 96, 136) : new Rect(72, 82, 112, 136)
            };
        }

        private static void Source(PawnRenderNode node, Rot4 facing, out Vector2 size, out Vector2 center)
        {
            var p = (SulphurousApparelRenderProperties)node.Props;
            if (facing == Rot4.North) { size = p.sizeNorth; center = p.centerNorth; }
            else if (facing.IsHorizontal) { size = p.sizeEast; center = p.centerEast; }
            else { size = p.sizeSouth; center = p.centerSouth; }
        }
        public static Vector3 Scale(PawnRenderNode node, PawnDrawParms parms, Vector3 original, bool head)
        {
            Source(node, parms.facing, out Vector2 size, out _);
            Rect target = Target(parms.pawn, parms.facing, head);
            original.x *= target.width / 256f / Mathf.Max(.01f, size.x);
            original.z *= target.height / 256f / Mathf.Max(.01f, size.y);
            return original;
        }
        public static Vector3 Offset(PawnRenderNode node, PawnDrawParms parms, Vector3 original, bool head)
        {
            Source(node, parms.facing, out Vector2 size, out Vector2 center);
            Rect target = Target(parms.pawn, parms.facing, head);
            float sx = target.width / 256f / Mathf.Max(.01f, size.x);
            float sz = target.height / 256f / Mathf.Max(.01f, size.y);
            float width = head ? HumanlikeMeshPoolUtility.HumanlikeHeadWidthForPawn(parms.pawn) :
                HumanlikeMeshPoolUtility.HumanlikeBodyWidthForPawn(parms.pawn);
            float x = target.center.x / 256f - .5f - (center.x - .5f) * sx;
            float z = .5f - target.center.y / 256f - (.5f - center.y) * sz;
            if (parms.facing == Rot4.West) x = -x;
            return original + new Vector3(x * width, 0f, z * width);
        }
    }

    public sealed class PawnRenderNodeWorker_SulphurousBody : PawnRenderNodeWorker_Apparel_Body
    {
        public override Vector3 ScaleFor(PawnRenderNode node, PawnDrawParms parms) =>
            SulphurousArmorFit.Scale(node, parms, base.ScaleFor(node, parms), false);
        public override Vector3 OffsetFor(PawnRenderNode node, PawnDrawParms parms, out Vector3 pivot) =>
            SulphurousArmorFit.Offset(node, parms, base.OffsetFor(node, parms, out pivot), false);
    }
    public sealed class PawnRenderNodeWorker_SulphurousHead : PawnRenderNodeWorker_Apparel_Head
    {
        public override Vector3 ScaleFor(PawnRenderNode node, PawnDrawParms parms) =>
            SulphurousArmorFit.Scale(node, parms, base.ScaleFor(node, parms), true);
        public override Vector3 OffsetFor(PawnRenderNode node, PawnDrawParms parms, out Vector3 pivot) =>
            SulphurousArmorFit.Offset(node, parms, base.OffsetFor(node, parms, out pivot), true);
    }
}
