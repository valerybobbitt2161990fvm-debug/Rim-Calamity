# 参与贡献

欢迎提交 Issue 和 Pull Request，包括 Bug 反馈、平衡建议、英文翻译补全、贴图改进与代码修正。

## 提交 Issue

- 说明 RimWorld 版本、Mod 版本、已启用的相关 Mod 与 DLC
- 描述复现步骤与期望结果；如有报错，请附上 `Player.log` 中的相关段落
- 涉及 Boss / 难度 AI 时，请注明所在难度档位与阶段

## 开发环境

- .NET SDK（项目目标框架 `net10.0`）
- RimWorld 1.7 安装目录（需要 `Assembly-CSharp.dll`、`UnityStubs.dll`、`Waylith.dll`）
- Harmony Mod 的 `0Harmony.dll`
- 构建命令见 [README.md](README.md#构建)；两个 `.csproj` 的默认路径可用 `-p:GameDir=` 与 `-p:HarmonyDir=` 覆盖

构建产物位于各项目的 `bin/Release/`，复制到 `1.7/Assemblies/` 后进游戏测试。

## 代码与内容约定

- **保持兼容性**：不要重命名已有的 DefName、存档字段或 public 类型名；这些标识会影响旧存档与外部扩展（如《灾之旧神》）的引用
- Core 程序集（`Source/RimCalamity.Core`）保持与内容程序集（`Source/RimCalamity.DesertWorm`）解耦，通用框架放 Core，具体内容放内容程序集
- 新增 XML 后请确认文件可被 XML 解析器正常解析；Def 的 `label` 不要包含 `[ ] { }` 等非法字符
- 中文注释保持项目既有风格：句末不加句号
- 不要提交 `bin/`、`obj/`、`*.bak*`、`*.pdb` 等构建产物与备份文件（已在 `.gitignore` 中忽略）
- 使用 AI 辅助编写的代码请在 PR 描述中如实说明，与项目的公开声明一致

## 许可证

提交 Pull Request 即表示你同意你的贡献以 [CC BY-NC-SA 4.0](LICENSE) 协议并入本仓库：署名、非商业性使用、相同方式共享。

## 提交前自检

1. 项目可以正常构建，且没有新增编译警告或错误
2. 进游戏实测改动内容，确认无红字、无贴图丢失
3. 若改动了存档相关逻辑，请分别测试新档与旧档读取
