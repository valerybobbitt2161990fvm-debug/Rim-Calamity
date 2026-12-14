using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    /// <summary>
    /// 传颂之物：击败旧神后掉落的一篇传说，右键「阅读」弹出正文
    ///
    /// 正文走 Keyed：props.taleKey，或默认 <defName>_Tale
    /// 每个旧神一篇，写在自己 mod 的语言文件里，核心库不碰具体文案
    /// </summary>
    public class ThingComp_ReadableTale : ThingComp
    {
        private CompProperties_ReadableTale Props => (CompProperties_ReadableTale)props;

        private TaggedString TaleText => (Props.taleKey.NullOrEmpty()
            ? parent.def.defName + "_Tale"
            : Props.taleKey).Translate();

        public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn selPawn)
        {
            yield return new FloatMenuOption("RimCalamity_ReadTale".Translate(), OpenTale);
        }

        // 选中物品即可阅读，不要求先指定殖民者
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            yield return new Command_Action
            {
                defaultLabel = "RimCalamity_ReadTale".Translate(),
                defaultDesc = "RimCalamity_ReadTaleDesc".Translate(),
                icon = parent.def.uiIcon,
                action = OpenTale
            };
        }

        private void OpenTale() =>
            Find.WindowStack.Add(new Dialog_MessageBox(TaleText, title: parent.LabelCap));
    }
}
