# Rim Calamity（边缘灾厄）

把《泰拉瑞亚》灾厄模组（Calamity Mod）搬进 RimWorld 的非官方致敬移植 —— 13 位肉前 Boss 与三档难度 AI、盗贼潜伏、召唤师与哨兵、完整群系与探索内容。

[Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3855609531) ｜ [音乐包](https://steamcommunity.com/sharedfiles/filedetails/?id=3855613592) ｜ [English](README_EN.md)

- 适配版本：RimWorld 1.7（Waylith）
- 当前版本：0.1（肉前全量）
- 必需依赖：[Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)、Biotech
- 交流群：1140127233

## 内容一览

### Boss 与难度

- 13 位肉前 Boss：史莱姆王、荒漠灾虫、克苏鲁之眼、菌生蟹、腐巢意志、血肉宿主、蜂王、骷髅王、史莱姆之神、巨像蛤、克苏鲁之脑、世界吞噬怪、血肉墙
- 每位 Boss 均有 **普通 / 复仇 / 死亡** 三档难度 AI；通用倍率为复仇（生命 ×1.35、伤害 ×1.25）、死亡（生命 ×1.50、伤害 ×1.50），并在此之上各有独立招式分化
- Boss 圣物仅在复仇 / 死亡难度掉落；Boss 战进行中锁定难度切换
- Boss 血条、入场演出、死亡演出与战意增益
- Boss 音乐由独立的[音乐包](https://steamcommunity.com/sharedfiles/filedetails/?id=3855613592)提供（本仓库不包含音乐文件）

### 职业、武器与装备

- 盗贼体系：潜伏框架、潜伏打击、三档肉前盗贼套装与 4 把肉前盗贼武器（钨钢飞刀、海胆毒刺、胆汁、镀金飞刀）
- 嘉登三武器：**P-LSR 空域侦击器**、**P-PMA 水下猎捕无人机**、**P-PLS 脉冲手枪**，均带 1.7 GLSL Shader 特效
- 召唤师与哨兵：鞭子、法杖、随从与独立哨兵框架；核蟾哨兵与腐蚀蛙杖、海岸哨兵等
- 9 套肉前护甲，带保温分级；圣物可拆除产出材料
- 饰品栏位扩展至 4 格、饰品链、装备套装效果等

### 世界与生物

- 群系与结构：硫磺海、深渊、沉沦之海、地牢、腐化与猩红洞窟、发光蘑菇地、丛林地下实验室与神庙、空岛、地狱与硫火之崖
- 肉前怪物扩充：14 款史莱姆变体、地狱怪物（小鬼、恶魔、巫毒恶魔、蝙蝠、骨蛇、噬魂者等）以及硫火之崖怪物
- 晶塔传送与 24 小时冷却、Mod 设置直选地形、研究进度解锁、传颂阅读系统

### 视觉与界面

- 1.7 GLSL Shader 弹幕、Boss 贴图与动画
- 难度悬浮徽章（三档花瓣展开与悬停说明）
- 简体中文与英文文本（英文翻译目前覆盖部分条目）

## 安装

### Steam 创意工坊（推荐）

1. 订阅 [Rim Calamity](https://steamcommunity.com/sharedfiles/filedetails/?id=3855609531)
2. 订阅依赖 [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)，并启用 Biotech DLC
3. 如需 Boss 战斗音乐，另订阅[音乐包](https://steamcommunity.com/sharedfiles/filedetails/?id=3855613592)

### 手动安装

下载本仓库（或 Release 压缩包）并解压到 RimWorld 的 `Mods` 文件夹，确认 `About/`、`1.7/`、`LoadFolders.xml` 位于同一层目录，然后在 Mod 列表中启用。`Source/` 不参与游戏加载，可保留或删除。

## 构建

需要 .NET SDK（项目目标框架 `net10.0`）、RimWorld 1.7 安装目录（含 `Assembly-CSharp.dll`、`UnityStubs.dll`、`Waylith.dll`）以及 Harmony 的 `0Harmony.dll`。

```bash
dotnet build Source/RimCalamity.Core/RimCalamity.Core.csproj -c Release \
  -p:GameDir="<RimWorld 安装目录>" \
  -p:HarmonyDir="<Harmony 1.7/Assemblies 目录>"

dotnet build Source/RimCalamity.DesertWorm/RimCalamity.DesertWorm.csproj -c Release \
  -p:GameDir="<RimWorld 安装目录>" \
  -p:HarmonyDir="<Harmony 1.7/Assemblies 目录>"
```

构建完成后，将以下文件复制到 `1.7/Assemblies/`：

- `Source/RimCalamity.Core/bin/Release/RimCalamity.Core.dll`
- `Source/RimCalamity.DesertWorm/bin/Release/RimCalamity.DesertWorm.dll`

两个 `.csproj` 中的默认路径是作者本机路径，使用 `-p:` 覆盖即可。仓库内 `1.7/Assemblies/` 已附带与 0.1 发布版一致的 DLL，克隆后可直接进游戏。

## 目录结构

```text
About/                         模组元数据、图标与预览图
1.7/
  Assemblies/                  已编译 DLL（与 0.1 发布一致）
  Defs/                        XML 内容定义
  Languages/                   简体中文 / 英文文本
  Patches/                     XML 补丁
  Shaders/                     GLSL 着色器
  Sounds/                      UI 音效
  Textures/                    贴图资源
Source/
  RimCalamity.Core/            RC 框架（Core 程序集）
  RimCalamity.DesertWorm/      内容程序集（Boss、群系、装备等）
  AssetGen/                    贴图生成脚本
LoadFolders.xml                RimWorld 1.7 加载规则
```

更详细的模块说明见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)，参与开发见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 声明与致谢

- 本项目是完全由个人制作的**第三方非官方 Mod**，与 Terraria、Calamity Mod 官方制作组及相关人员无隶属、合作、授权或认可关系；相关权利归各自权利人所有。
- 贴图几乎全部由 AI 生成，约 50% 的代码由 AI 辅助完成（Codex、Claude、Gemini）。作者对此不隐瞒、不道歉。完整声明见 [DISCLAIMER.md](DISCLAIMER.md)。
- 感谢 Re-Logic、Calamity Mod 团队、Ludeon Studios、Harmony 作者，以及所有反馈与测试的玩家。

## 许可证

本仓库代码与原创内容采用 [CC BY-NC-SA 4.0（署名-非商业性使用-相同方式共享 4.0 国际）](LICENSE)。

- 你可以自由使用、修改、分发本仓库内容，包括用于其他 Mod 或衍生作品
- 必须保留署名（cross / Rim Calamity）
- 不得用于商业用途
- 衍生作品必须使用相同的 CC BY-NC-SA 4.0 许可证发布

Terraria、Calamity Mod 等第三方知识产权及音乐包曲目不在许可范围内，详见 [DISCLAIMER.md](DISCLAIMER.md)。
