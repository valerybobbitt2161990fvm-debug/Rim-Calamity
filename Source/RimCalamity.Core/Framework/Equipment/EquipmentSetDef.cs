using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity.Framework.Equipment
{
    // Sets only inspect equipped apparel: items in inventories or on the ground never qualify.
    public class EquipmentSetDef : Def
    {
        public List<ThingDef> requiredApparel = new();
        public List<StatModifier> statOffsets = new();
        public List<StatModifier> statFactors = new();
        // Optional read-only health entry shown while the set is worn.
        public HediffDef statusHediff;

        public bool IsActive(Pawn pawn) => requiredApparel.Count > 0 && pawn?.apparel != null &&
            requiredApparel.All(piece => piece != null && pawn.apparel.WornApparel.Any(a =>
                a.def == piece && !a.Destroyed && a.Wearer == pawn));

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (var e in base.ConfigErrors()) yield return e;
            if (requiredApparel.Count == 0) yield return "An equipment set requires at least one apparel piece.";
            if (requiredApparel.Distinct().Count() != requiredApparel.Count) yield return "Duplicate required apparel.";
            foreach (var piece in requiredApparel)
                if (piece == null || !piece.IsApparel) yield return "Required set pieces must be apparel.";
            foreach (var value in statOffsets.Concat(statFactors))
                if (value.stat == null || value.stat.parts?.Any(p => p is StatPart_EquipmentSets) != true)
                    yield return "Set bonus stat must include StatPart_EquipmentSets.";
            if (statusHediff != null && (statusHediff.hediffClass == null ||
                !typeof(Hediff_EquipmentSetReadout).IsAssignableFrom(statusHediff.hediffClass)))
                yield return "statusHediff must use Hediff_EquipmentSetReadout.";
        }
    }

    public class StatPart_EquipmentSets : StatPart
    {
        // No cached activation flags: equipping/removing pieces and loading saves use current equipment.
        public override void TransformValue(StatRequest req, ref float val)
        {
            if (req.Thing is not Pawn pawn) return;
            float offset = 0f, factor = 1f;
            foreach (var set in DefDatabase<EquipmentSetDef>.AllDefsListForReading)
            {
                if (!set.IsActive(pawn)) continue;
                foreach (var entry in set.statOffsets) if (entry.stat == parentStat) offset += entry.value;
                foreach (var entry in set.statFactors) if (entry.stat == parentStat) factor *= entry.value;
            }
            val = (val + offset) * factor;
        }
        public override string ExplanationPart(StatRequest req)
        {
            if (req.Thing is not Pawn pawn) return null;
            var lines = new List<string>();
            foreach (var set in DefDatabase<EquipmentSetDef>.AllDefsListForReading)
            {
                if (!set.IsActive(pawn)) continue;
                foreach (var entry in set.statOffsets) if (entry.stat == parentStat)
                    lines.Add(set.LabelCap + ": " + parentStat.ValueToString(entry.value, ToStringNumberSense.Offset));
                foreach (var entry in set.statFactors) if (entry.stat == parentStat)
                    lines.Add(set.LabelCap + ": 脳" + entry.value.ToString("0.##"));
            }
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }
}
