using Verse;

namespace RimCalamity
{
    /// <summary>
    /// 传颂之物的组件属性。挂在传颂之物 ThingDef 上（模板 OldGod_TaleBase）
    /// </summary>
    public class CompProperties_ReadableTale : CompProperties
    {
        /// <summary>正文的 Keyed 键，不填就走默认键 <defName>_Tale</summary>
        public string taleKey;

        public CompProperties_ReadableTale()
        {
            compClass = typeof(ThingComp_ReadableTale);
        }
    }
}
