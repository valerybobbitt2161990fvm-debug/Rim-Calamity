using System;
using System.Collections.Generic;
using Verse;

namespace RimCalamity
{
    /// <summary>
    /// 旧神技能的数据定义。
    ///
    /// 没有做成 AbilityDef：原版 AbilityDef.ConfigErrors 会在 verbProperties 为空时
    /// 无条件报「verbProperties are null」，而旧神的技能全是自走逻辑、根本不需要 verb
    /// （boss 在 LordJob 底下，原版那套施法门控也全都用不上）
    /// 独立 Def 类绕开原版校验，字段按演出需要各就各位，决策循环读同一份数据
    /// </summary>
    public interface IOldGodSkill { }

    public class OldGodSkillDef : Def
    {
        /// <summary>运行时行为类，必须是 OldGodSkill 的子类</summary>
        public Type skillClass;

        /// <summary>起手时飘在 boss 头顶的图标 mote（Textures/UI/Abilities/RimCalamity 那五张）</summary>
        public ThingDef iconMoteDef;

        /// <summary>两次释放之间的最短间隔</summary>
        public int cooldownTicks = 900;

        /// <summary>决策优先级，大的先选</summary>
        public float priority;

        /// <summary>被动技能：不进决策循环，只在事件回调里冒头（拾名那种）</summary>
        public bool isPassive;

        /// <summary>起手前至少要有一层拾名充能</summary>
        public bool requiresCharge;

        /// <summary>血量高于此值才肯放（0~1 上限），-1 = 不看血量。留给将来的残血狂暴技</summary>
        public float hpThreshold = -1f;

        /// <summary>一场战斗只放一次</summary>
        public bool oncePerFight;

        /// <summary>伤害参数，damageAmount &lt;= 0 表示这个技能不打伤害</summary>
        public DamageDef damageDef;
        public float damageAmount;
        public float damageRadius;
        public float armorPenetration;

        /// <summary>选目标的距离窗口（格），对 boss 当前位置算</summary>
        public float minRange;
        public float maxRange = 999f;

        /// <summary>人群搜索半径：在这个半径里找身边敌人最密的那个点当落点</summary>
        public float clusterRadius = 5.5f;

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors())
                yield return e;

            if (skillClass == null)
                yield return "skillClass is null";
            else if (!typeof(IOldGodSkill).IsAssignableFrom(skillClass))
                yield return "skillClass must extend OldGodSkill";

            if (damageAmount > 0f && damageDef == null)
                yield return "damageAmount > 0 but damageDef is null";

            if (maxRange <= minRange)
                yield return "maxRange must be greater than minRange";
        }
    }
}
