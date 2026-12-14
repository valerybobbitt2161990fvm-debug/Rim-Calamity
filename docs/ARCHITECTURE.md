# 架构概览

Rim Calamity 由两个 .NET 程序集组成，均以 RimWorld 1.7（Waylith）为目标：

| 程序集 | 源目录 | 职责 |
| --- | --- | --- |
| `RimCalamity.Core.dll` | `Source/RimCalamity.Core` | RC 框架（通用能力），不依赖内容程序集 |
| `RimCalamity.DesertWorm.dll` | `Source/RimCalamity.DesertWorm` | 具体内容：Boss、群系、装备、怪物、事件等 |

内容程序集引用 Core；Core 不反向引用内容程序集。DefName、存档字段与既有类型名保持不变，以兼容旧存档与《灾之旧神》等外部扩展。

## RimCalamity.Core

`Framework/` 下是通用框架：

- `Whips/`：鞭子武器。`WhipSettings` 通过 XML 配置动作曲线、射程、速度与伤害系数；`Verb_Whip` / `WhipSwing` 负责扫击、几何绘制与碰撞
- `Equipment/`：`EquipmentSetDef` 装备套装，按实际穿戴统计加值与倍率
- `Summoning/`：`SentryFramework` 独立哨兵体系（`SentryDef`、`SentryWorld`、容量与生命周期）
- `Rogue/`：潜伏框架与潜伏 UI
- `BossBattle/`：Boss 战状态与光环
- `Music/`：Boss 音乐框架，由独立音乐包按注册信息提供曲目，未安装音乐包时自动跳过

其他目录：

- `Bosses/`：Boss 奖励表与奖励队列
- `Comp/`：可阅读传颂、护盾弹幕、Boss 血池、种族 Boss 整合等 ThingComp
- `Fx/`：Boss 血条、音乐源、旧神监听
- `Generation/`：生成过滤
- `Identity/`：旧神文化可见性、意识形态模板
- `UI/`：标题样式与通用界面
- `Compatibility/`：旧存档兼容桩
- `DebugActions/`：开发调试动作

## RimCalamity.DesertWorm

内容程序集按功能平铺在 `Source/RimCalamity.DesertWorm/`，主要包括：

- Boss：`KingSlime`、`DesertWorm`、`EyeCthulhu`、`Crabulon`、`HiveMind`、`Perforator*`、`QueenBee`、`Skeletron`、`SlimeGod*`、`GiantClam`、`EvilBoss*`、`WallOfFlesh*` 等，含三档难度 AI、死亡演出与奖励
- 群系与生成：硫磺海、深渊、沉沦之海、地牢、腐化与猩红、发光蘑菇地、丛林地下、空岛、地狱
- 生物与事件：史莱姆变体、地狱怪物、硫火之崖怪物、旧日军队事件等
- 装备与武器：护甲、饰品、盗贼武器、召唤师与哨兵武器、嘉登武器等
- 通用系统：护甲保温、饰品栏位、圣物拆除、晶塔传送、难度 UI、Mod 设置等

## 资源目录

- `1.7/Defs/`：全部 XML 内容定义（Boss、装备、世界、召唤师、研发等）
- `1.7/Languages/`：简体中文与英文文本
- `1.7/Patches/`：XML 补丁
- `1.7/Textures/`：贴图；其中 `Textures/Developer/` 实际存放 Boss 弹幕等项目共用的贴图资源
- `1.7/Shaders/`：1.7 GLSL 着色器
- `1.7/Sounds/`：UI 选择音效；Boss 音乐不在本仓库
- `1.7/Assemblies/`：构建输出（与 0.1 发布一致）
