using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    public enum OoaDifficulty { Relaxed, Standard, Challenge }

    // Boss 难度档位：通用血量/伤害倍率 + 各 Boss 差异化 AI
    public enum RCBossDifficulty { Normal, Revengeance, Death }

    public sealed class RCModSettings : ModSettings
    {
        public OoaDifficulty OldOnesArmyDifficulty = OoaDifficulty.Standard;
        public OoaDifficulty PrehardEventDifficulty = OoaDifficulty.Standard;
        public RCBossDifficulty BossDifficulty = RCBossDifficulty.Normal;
        public bool ShowDifficultyButton = true;
        public float DifficultyButtonX = -1f;
        public float DifficultyButtonY = -1f;
        public bool AllowDirectTerrainChoice;
        private int tab;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref OldOnesArmyDifficulty, "oldOnesArmyDifficulty", OoaDifficulty.Standard);
            Scribe_Values.Look(ref PrehardEventDifficulty, "prehardEventDifficulty", OoaDifficulty.Standard);
            Scribe_Values.Look(ref BossDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
            Scribe_Values.Look(ref ShowDifficultyButton, "rcShowDifficultyButton", true);
            Scribe_Values.Look(ref DifficultyButtonX, "rcDifficultyButtonX", -1f);
            Scribe_Values.Look(ref DifficultyButtonY, "rcDifficultyButtonY", -1f);
            Scribe_Values.Look(ref AllowDirectTerrainChoice, "rcAllowDirectTerrainChoice", false);
            if (PrehardEventDifficulty < OoaDifficulty.Relaxed || PrehardEventDifficulty > OoaDifficulty.Challenge)
                PrehardEventDifficulty = OoaDifficulty.Standard;
            if (OldOnesArmyDifficulty < OoaDifficulty.Relaxed || OldOnesArmyDifficulty > OoaDifficulty.Challenge)
                OldOnesArmyDifficulty = OoaDifficulty.Standard;
            if (BossDifficulty < RCBossDifficulty.Normal || BossDifficulty > RCBossDifficulty.Death)
                BossDifficulty = RCBossDifficulty.Normal;
        }

        public static string DifficultyLabel(OoaDifficulty difficulty) => difficulty switch
        {
            OoaDifficulty.Relaxed => "宽松",
            OoaDifficulty.Challenge => "挑战",
            _ => "标准"
        };

        public static string BossDifficultyLabel(RCBossDifficulty difficulty) => difficulty switch
        {
            RCBossDifficulty.Revengeance => "复仇",
            RCBossDifficulty.Death => "死亡",
            _ => "普通"
        };

        // 复仇/死亡档位使用专属选择音效，普通档沿用默认点击音
        public static void PlayModeSound(RCBossDifficulty mode)
        {
            SoundDef def = mode switch
            {
                RCBossDifficulty.Revengeance => DefDatabase<SoundDef>.GetNamedSilentFail("RC_SelectRevengeance"),
                RCBossDifficulty.Death => DefDatabase<SoundDef>.GetNamedSilentFail("RC_SelectDeath"),
                _ => null
            };
            (def ?? SoundDefOf.Click).PlayOneShotOnCamera();
        }

        // 1.7 的 IMGUI 滚动视图交互不可靠，改为标签页：每页内容控制在一屏内
        public void Draw(Rect rect)
        {
            GameFont oldFont = Text.Font;
            Color oldColor = GUI.color;
            TextAnchor oldAnchor = Text.Anchor;
            try
            {
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.UpperLeft;
                string[] tabs = { "Boss 难度", "旧日军团", "肉前事件", "探索与便捷" };
                float tabWidth = (rect.width - 6f * (tabs.Length - 1)) / tabs.Length;
                for (int i = 0; i < tabs.Length; i++)
                {
                    var tabRect = new Rect(rect.x + i * (tabWidth + 6f), rect.y, tabWidth, 30f);
                    if (Widgets.ButtonText(tabRect, (tab == i ? "● " : "") + tabs[i]))
                    {
                        tab = i;
                        SoundDefOf.Click.PlayOneShotOnCamera();
                    }
                }
                var body = new Rect(rect.x, rect.y + 38f, rect.width, rect.height - 38f);
                var listing = new Listing_Standard();
                listing.Begin(body);
                switch (tab)
                {
                    case 0: DrawBossDifficulty(listing); break;
                    case 1: DrawOldOnesArmy(listing); break;
                    case 2: DrawPrehardEvents(listing); break;
                    default: DrawExploration(listing); break;
                }
                listing.End();
            }
            finally { Text.Font = oldFont; GUI.color = oldColor; Text.Anchor = oldAnchor; }
        }

        private void DrawBossDifficulty(Listing_Standard listing)
        {
            Text.Font = GameFont.Medium;
            listing.Label("Boss 难度档位");
            Text.Font = GameFont.Small;
            listing.GapLine();
            listing.CheckboxLabeled("显示游戏内右上角难度切换按钮", ref ShowDifficultyButton,
                "关闭后隐藏悬浮按钮，在此处重新勾选即可恢复");
            listing.Gap(8f);
            bool locked = RCBossBattle.AnyBossActive();
            if (locked)
            {
                Color prev = GUI.color;
                GUI.color = new Color(1f, .62f, .42f);
                listing.Label("【难度已锁定】当前正处于 RC Boss 战期间，只能在非 Boss 战状态下更改难度");
                GUI.color = prev;
                listing.Gap(4f);
            }
            foreach (RCBossDifficulty mode in new[] { RCBossDifficulty.Normal, RCBossDifficulty.Revengeance, RCBossDifficulty.Death })
                if (listing.RadioButton("Boss 难度：" + BossDifficultyLabel(mode) + (locked ? "（战斗锁定）" : ""), BossDifficulty == mode))
                {
                    if (locked)
                    {
                        SoundDefOf.ClickReject.PlayOneShotOnCamera();
                    }
                    else
                    {
                        BossDifficulty = mode;
                        PlayModeSound(mode);
                    }
                }
            listing.Gap(8f);
            listing.Label("普通：基础血量与伤害（1.0× / 1.0×），基础 AI 行为，不掉落 Boss 圣物");
            listing.Label("复仇：Boss 血量 ×1.35，伤害 ×1.25，掉落圣物，启用复仇 AI（已实装：史莱姆王、荒漠灾虫、克苏鲁之眼、菌生蟹、克苏鲁之脑、世界吞噬者、蜂王）");
            listing.Label("死亡：Boss 血量 ×1.50，伤害 ×1.50，掉落圣物，启用死亡 AI（已实装：史莱姆王、荒漠灾虫、克苏鲁之眼、菌生蟹、克苏鲁之脑、世界吞噬者、蜂王）");
            listing.Gap(6f);
            listing.Label("RC Boss 战期间难度切换将被铁链锁定，只能在非 Boss 战状态下修改");
        }

        private void DrawOldOnesArmy(Listing_Standard listing)
        {
            Text.Font = GameFont.Medium;
            listing.Label("旧日军团 · 挑战难度");
            Text.Font = GameFont.Small;
            listing.GapLine();
            listing.Label("选择下一场旧日军团的难度，已开始的战斗保留开战档位");
            listing.Gap(12f);
            Choice(listing, OoaDifficulty.Relaxed, "宽松", "约 75% 的敌人，出怪间隔延长 20%");
            Choice(listing, OoaDifficulty.Standard, "标准", "完整五波敌人，标准出怪间隔");
            Choice(listing, OoaDifficulty.Challenge, "挑战", "约 125% 的敌人，出怪间隔缩短 15%，需要更强的输出");
            listing.GapLine();
            listing.Label("三个档位的敌人属性、奖励与同屏上限相同");
            listing.Gap(8f);
            listing.Label("难度固定，不随殖民地财富或输出上涨");
            listing.Gap(8f);
            listing.Label("两侧入口必须保持畅通，封路10秒挑战失败");
        }

        private void DrawPrehardEvents(Listing_Standard listing)
        {
            Text.Font = GameFont.Medium;
            listing.Label("肉前事件 · 血月／哥布林入侵／酸雨");
            Text.Font = GameFont.Small;
            listing.GapLine();
            listing.Label("使用血泪、哥布林战旗或腐蚀之泪主动开启对应事件，血月限夜间，酸雨限硫磺海地表");
            listing.Gap(8f);
            foreach (OoaDifficulty mode in new[] { OoaDifficulty.Relaxed, OoaDifficulty.Standard, OoaDifficulty.Challenge })
                if (listing.RadioButton("肉前事件：" + DifficultyLabel(mode), PrehardEventDifficulty == mode)) PrehardEventDifficulty = mode;
            listing.Gap(8f);
            listing.Label("血月总数量不限，持续补怪至次日6时，之后余敌撤退，哥布林与酸雨的宽松／标准／挑战采用75%／100%／125%总数量，三类事件出怪间隔分别为标准的120%／100%／85%，生命、伤害和掉落概率不变，血月和酸雨同时最多8名，哥布林最多10名");
            listing.Gap(4f);
            listing.Label("三类事件由道具主动开启，彼此互斥，难度在开战时固定并随存档保存，已经开始的事件会继续进行");
        }

        private void DrawExploration(Listing_Standard listing)
        {
            Text.Font = GameFont.Medium;
            listing.Label("探索与便捷");
            Text.Font = GameFont.Small;
            listing.GapLine();
            listing.CheckboxLabeled("晶塔和快速通道可直接选择地形", ref AllowDirectTerrainChoice,
                "开启后，开启新地图时可直接选择空岛或丛林地下地形，默认关闭");
            listing.Gap(8f);
            listing.Label("生效范围：");
            listing.Label("· 空岛晶塔：可直接选择「房屋空岛」「天湖空岛」「嘉登低轨实验室」或保持随机");
            listing.Label("· 丛林地下通道：可直接选择「普通地下丛林」「常春回廊」「丛林神庙」「嘉登丛林实验室」或保持随机");
            listing.Gap(8f);
            listing.Label("可随时切换，仅影响下一次开启的地图");
        }

        private void Choice(Listing_Standard listing, OoaDifficulty difficulty, string label, string description)
        {
            if (listing.RadioButton(label, OldOnesArmyDifficulty == difficulty)) OldOnesArmyDifficulty = difficulty;
            listing.Label(description);
            listing.Gap(10f);
        }
    }
}
