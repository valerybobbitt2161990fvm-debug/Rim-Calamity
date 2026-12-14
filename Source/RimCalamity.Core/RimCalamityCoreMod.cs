using Verse;
using UnityEngine;

namespace RimCalamity
{
    /// <summary>
    /// RC框架的内置入口。当前随 Rim Calamity 分发；保留程序集与类型名以兼容旧档和扩展包。
    /// </summary>
    public class RimCalamityCoreMod : Mod
    {
        public static RCModSettings Settings { get; private set; }
        public RimCalamityCoreMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<RCModSettings>();
        }

        public override string SettingsCategory() => "Rim Calamity";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Settings ??= GetSettings<RCModSettings>();
            Settings.Draw(inRect);
        }
    }
}
