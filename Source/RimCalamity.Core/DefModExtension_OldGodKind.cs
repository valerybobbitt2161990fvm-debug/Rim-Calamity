using System.Collections.Generic;
using Verse;

namespace RimCalamity
{
    /// <summary>
    /// 挂在每个旧神的 PawnKindDef 上，声明这个 boss 的个体信息。
    /// 生成逻辑在 QuestPart_OldGodEncounter 里读这里。
    ///
    /// 性别不在这里：PawnKindDef 自带 fixedGender 字段（原版生成器会朝它重掷），
    /// 直接写在 kindDef XML 上即可。年龄没有对应的 XML 字段，才需要这个扩展。
    /// </summary>
    public class DefModExtension_OldGodKind : DefModExtension
    {
        /// <summary>生成时写死的生物年龄。-1 = 不指定，走正常随机</summary>
        public int fixedBiologicalAge = -1;

        /// <summary>生成时写死的实足年龄。-1 = 不指定</summary>
        public int fixedChronologicalAge = -1;

        /// <summary>生成后直接发放的武器，null = 空手</summary>
        public ThingDef weaponDef;

        /// <summary>生成后直接穿戴的服装，可空</summary>
        public List<ThingDef> apparelDefs;

        /// <summary>姓名 Keyed 翻译键。三个要一起给，缺一个就用生成器随机名</summary>
        public string nameFirstKey;
        public string nameNickKey;
        public string nameLastKey;

        /// <summary>召唤到降临之间的倒计时 tick 数。-1 = 用默认值（旧神 1 天）</summary>
        public int summonDelayTicks = -1;

        /// <summary>这个旧神的技能表，由 OldGodSkillDriver 读。空 = 只会拿武器平砍</summary>
        public List<OldGodSkillDef> skillDefs;

        /// <summary>血条样式 id（OldGodBossWatch 读，"raven" = 渡鸦黑金，
        /// 素材取 UI/OldGod/BossBar/bossbar_frame_{id} 与 bossbar_fill_{id}）。
        /// null、空或 "default" = 通用黑灰银框暗红样式，缺少皮肤素材也回退通用样式</summary>
        public string bossBarSkin;

        /// <summary>Boss 战 BGM。由可选音乐包通过补丁写入；null = 不接管原版音乐</summary>
        public SongDef bossSongDef;

        /// <summary>二阶段替换曲。重生组件进入二阶段后由 OldGodBossWatch 切换；null = 沿用 bossSongDef</summary>
        public SongDef bossPhase2SongDef;

        /// <summary>降临演出里藏掉法阵那三层（seeker_seal 贴图的 01 主法阵 / 02 内层刻纹 /
        /// 15 残留纹），其余层照常。等新法阵美术的旧神用它，正式旧神不写这行</summary>
        public bool hideDescentSeal;

        // Spawn directly without the raven descent, tail stun, seal or ambient feathers
        public bool skipDescent;
    }
}
