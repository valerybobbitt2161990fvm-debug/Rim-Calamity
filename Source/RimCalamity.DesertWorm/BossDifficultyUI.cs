using System;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    // 每张地图一个实例，只在当前地图绘制悬浮按钮；状态与位置存在 Mod 设置里
    public sealed class BossDifficultyMapComponent : MapComponent
    {
        public BossDifficultyMapComponent(Map map) : base(map) { }
        public override void MapComponentOnGUI()
        {
            if (Find.CurrentMap != map || !WorldRendererUtility.DrawingMap) return;
            BossDifficultyUI.Draw();
        }
    }

    internal static class BossDifficultyUI
    {
        private const float ButtonSize = 96f;
        private const float OptionSize = 86f;
        private const float PetalOffsetX = 92f;
        private const float PetalOffsetY = 52f;
        private const float OpenDuration = .24f;
        private const float CloseDuration = .16f;
        private const float OptionStagger = .18f;
        private const string CommonHintLine = "（点击图标选择难度，长按图标可拖拽位置，mod设置中可隐藏图标）";

        private static readonly RCBossDifficulty[] Modes =
            { RCBossDifficulty.Normal, RCBossDifficulty.Revengeance, RCBossDifficulty.Death };

        private static Texture2D texNormal, texRevengeance, texDeath, texLockedChains, texSoftHalo;
        private static bool menuOpen, pressing, dragging;
        private static Vector2 pressPos, grabOffset;
        private static float expandProgress, lastFrameTime;
        private static float mainHoverScale = 1f;
        private static readonly float[] optionHoverScale = { 1f, 1f };
        private static readonly RCBossDifficulty[] otherModes = new RCBossDifficulty[2];
        private static readonly Rect[] optionRects = new Rect[2];
        private static float lockShakeUntil, selectPulseUntil, nextLockMessageAt;

        private static Texture2D IconFor(RCBossDifficulty mode) => mode switch
        {
            RCBossDifficulty.Revengeance => texRevengeance ??=
                ContentFinder<Texture2D>.Get("RimCalamity/UI/DifficultyRevengeance"),
            RCBossDifficulty.Death => texDeath ??=
                ContentFinder<Texture2D>.Get("RimCalamity/UI/DifficultyDeath"),
            _ => texNormal ??=
                ContentFinder<Texture2D>.Get("RimCalamity/UI/DifficultyNormal")
        };

        private static Texture2D LockedChainsIcon =>
            texLockedChains ??= ContentFinder<Texture2D>.Get("RimCalamity/UI/DifficultyLockedChains");

        private static Texture2D SoftHaloTex
        {
            get
            {
                if (texSoftHalo != null) return texSoftHalo;
                const int sz = 64;
                var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[sz * sz];
                for (int y = 0; y < sz; y++)
                {
                    float dy = (y + .5f) / sz * 2f - 1f;
                    for (int x = 0; x < sz; x++)
                    {
                        float dx = (x + .5f) / sz * 2f - 1f;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Pow(Mathf.Clamp01(1f - r), 1.85f);
                        px[y * sz + x] = new Color(1f, 1f, 1f, a);
                    }
                }
                tex.SetPixels32(px);
                tex.Apply(false, true);
                return texSoftHalo = tex;
            }
        }

        private static string DescriptionLine(RCBossDifficulty mode) => mode switch
        {
            RCBossDifficulty.Revengeance => "<color=#FF9966>复仇</color>：难度中等，boss获得数值与AI强化",
            RCBossDifficulty.Death => "<color=#D67BFF>死亡</color>：难度较高，boss获得大量强化！献给真正的挑战者",
            _ => "<color=#9EE3A8>普通</color>：难度较低，适合只想体验mod内容的休闲玩家"
        };

        private static string TooltipFor(RCBossDifficulty mode, bool locked)
        {
            string desc = DescriptionLine(mode);
            if (locked)
                return desc + "\n<color=#FF6B6B>Boss 战期间难度已锁定，只能在非 Boss 战状态下更改</color>\n<color=#B8B8B8>" + CommonHintLine + "</color>";
            return desc + "\n<color=#B8B8B8>" + CommonHintLine + "</color>";
        }

        private static Color GlowColorFor(RCBossDifficulty mode) => mode switch
        {
            RCBossDifficulty.Revengeance => new Color(1f, .42f, .20f, .24f),
            RCBossDifficulty.Death => new Color(.78f, .28f, 1f, .28f),
            _ => new Color(.45f, .92f, .55f, .22f)
        };

        private static RCModSettings Settings => RimCalamityCoreMod.Settings;

        internal static void Draw()
        {
            RCModSettings s = Settings;
            if (s == null) return;
            if (!s.ShowDifficultyButton)
            {
                menuOpen = false;
                expandProgress = 0f;
                return;
            }
            bool locked = RCBossBattle.AnyBossActive();
            if (locked) menuOpen = false;

            Event e = Event.current;
            Rect button = ButtonRect(s);
            FillOtherModes(s.BossDifficulty);
            UpdateAnimation(e, button, locked);
            ComputeOptionRects(button);
            HandleEvents(e, s, button, locked);

            // 先绘制从主图标后方展开的另外两个难度图标，再绘制主图标盖在顶层
            if (expandProgress > .005f) DrawExpandedOptions(locked);
            DrawMainButton(s, button, locked);
        }

        private static void FillOtherModes(RCBossDifficulty current)
        {
            int idx = 0;
            for (int i = 0; i < Modes.Length; i++)
            {
                if (Modes[i] == current) continue;
                otherModes[idx++] = Modes[i];
            }
        }

        private static void UpdateAnimation(Event e, Rect button, bool locked)
        {
            if (e == null || e.type != EventType.Repaint) return;
            float now = Time.realtimeSinceStartup;
            float dt = lastFrameTime > 0f ? Mathf.Clamp(now - lastFrameTime, 0f, .05f) : .016f;
            lastFrameTime = now;

            float target = menuOpen && !locked && !dragging ? 1f : 0f;
            float speed = target > expandProgress ? 1f / OpenDuration : 1f / CloseDuration;
            expandProgress = Mathf.MoveTowards(expandProgress, target, dt * speed);

            Vector2 mouse = e.mousePosition;
            float mainTarget = !dragging && button.Contains(mouse) ? 1.06f : 1f;
            mainHoverScale = Mathf.Lerp(mainHoverScale, mainTarget, Mathf.Clamp01(dt * 16f));

            for (int i = 0; i < 2; i++)
            {
                float optTarget = menuOpen && !locked && expandProgress > .4f && optionRects[i].Contains(mouse) ? 1.12f : 1f;
                optionHoverScale[i] = Mathf.Lerp(optionHoverScale[i], optTarget, Mathf.Clamp01(dt * 18f));
            }
        }

        private static Rect ButtonRect(RCModSettings s)
        {
            float x = s.DifficultyButtonX >= 0f ? s.DifficultyButtonX : UI.screenWidth - ButtonSize - 16f;
            float y = s.DifficultyButtonY >= 0f ? s.DifficultyButtonY : UI.screenHeight * .3f;
            x = Mathf.Clamp(x, 0f, Mathf.Max(0f, UI.screenWidth - ButtonSize));
            y = Mathf.Clamp(y, 0f, Mathf.Max(0f, UI.screenHeight - ButtonSize));
            return new Rect(x, y, ButtonSize, ButtonSize);
        }

        private static void ComputeOptionRects(Rect button)
        {
            Vector2 center = button.center;
            // 默认朝左呈灾厄花瓣三角展开；拖到屏幕左边缘时自动镜像朝右展开
            bool expandLeft = center.x >= PetalOffsetX + OptionSize * .5f + 12f;
            float dirX = expandLeft ? -1f : 1f;
            float targetX = Mathf.Clamp(center.x + dirX * PetalOffsetX, OptionSize * .5f + 6f,
                Mathf.Max(OptionSize * .5f + 6f, UI.screenWidth - OptionSize * .5f - 6f));

            float topY = center.y - PetalOffsetY;
            float bottomY = center.y + PetalOffsetY;
            float minY = OptionSize * .5f + 6f;
            float maxY = Mathf.Max(minY, UI.screenHeight - OptionSize * .5f - 6f);
            if (topY < minY)
            {
                float shift = minY - topY;
                topY += shift;
                bottomY = Mathf.Min(maxY, bottomY + shift);
            }
            else if (bottomY > maxY)
            {
                float shift = bottomY - maxY;
                bottomY -= shift;
                topY = Mathf.Max(minY, topY - shift);
            }

            Vector2[] targets = { new Vector2(targetX, topY), new Vector2(targetX, bottomY) };
            for (int i = 0; i < 2; i++)
            {
                float raw = OptionProgress(i);
                float eased = menuOpen ? EaseOutBack(raw) : EaseInCubic(raw);
                Vector2 pos = Vector2.LerpUnclamped(center, targets[i], eased);
                float size = OptionSize * Mathf.Lerp(.30f, 1f, Mathf.Clamp01(eased)) * optionHoverScale[i];
                optionRects[i] = new Rect(pos.x - size * .5f, pos.y - size * .5f, size, size);
            }
        }

        private static float OptionProgress(int index)
        {
            if (expandProgress <= 0f) return 0f;
            if (expandProgress >= 1f) return 1f;
            float delay = index * OptionStagger;
            return Mathf.Clamp01((expandProgress - delay) / Mathf.Max(.01f, 1f - delay));
        }

        private static float EaseOutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.45f;
            const float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        private static float EaseInCubic(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t;
        }

        private static void HandleEvents(Event e, RCModSettings s, Rect button, bool locked)
        {
            if (e == null) return;
            if (e.type == EventType.MouseDown)
            {
                if (button.Contains(e.mousePosition))
                {
                    if (e.button == 0)
                    {
                        pressing = true;
                        dragging = false;
                        pressPos = e.mousePosition;
                        grabOffset = e.mousePosition - button.position;
                        e.Use();
                        return;
                    }
                }
                else if (menuOpen && !locked && expandProgress > .35f)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        if (!optionRects[i].Contains(e.mousePosition)) continue;
                        if (e.button == 0)
                        {
                            RCBossDifficulty chosen = otherModes[i];
                            s.BossDifficulty = chosen;
                            menuOpen = false;
                            selectPulseUntil = Time.realtimeSinceStartup + .24f;
                            Save();
                            RCModSettings.PlayModeSound(chosen);
                        }
                        e.Use();
                        return;
                    }
                    menuOpen = false;
                }
            }
            else if (e.type == EventType.MouseDrag && pressing && e.button == 0)
            {
                if (!dragging && (e.mousePosition - pressPos).sqrMagnitude > 25f)
                {
                    dragging = true;
                    menuOpen = false;
                }
                if (dragging)
                {
                    s.DifficultyButtonX = Mathf.Clamp(e.mousePosition.x - grabOffset.x, 0f, Mathf.Max(0f, UI.screenWidth - ButtonSize));
                    s.DifficultyButtonY = Mathf.Clamp(e.mousePosition.y - grabOffset.y, 0f, Mathf.Max(0f, UI.screenHeight - ButtonSize));
                    e.Use();
                }
            }
            else if (e.type == EventType.MouseUp && e.button == 0 && pressing)
            {
                pressing = false;
                if (dragging)
                {
                    dragging = false;
                    Save();
                }
                else if (locked)
                {
                    menuOpen = false;
                    float now = Time.realtimeSinceStartup;
                    lockShakeUntil = now + .28f;
                    SoundDefOf.ClickReject.PlayOneShotOnCamera();
                    if (now >= nextLockMessageAt)
                    {
                        nextLockMessageAt = now + 2.5f;
                        Messages.Message("Boss 战期间难度已锁定，只能在非 Boss 战状态下更改", MessageTypeDefOf.RejectInput, false);
                    }
                }
                else
                {
                    menuOpen = !menuOpen;
                    SoundDefOf.Click.PlayOneShotOnCamera();
                }
                e.Use();
            }
        }

        private static void DrawExpandedOptions(bool locked)
        {
            Color oldColor = GUI.color;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    float raw = OptionProgress(i);
                    if (raw <= .01f) continue;
                    float alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(raw * 1.55f));
                    Rect rect = optionRects[i];
                    RCBossDifficulty mode = otherModes[i];

                    if (optionHoverScale[i] > 1.015f)
                    {
                        float glowT = Mathf.Clamp01((optionHoverScale[i] - 1f) / .12f);
                        Color glow = GlowColorFor(mode);
                        glow.a = Mathf.Min(.75f, glow.a * 2.2f) * glowT * alpha;
                        GUI.color = glow;
                        Rect glowRect = rect.ExpandedBy(12f);
                        GUI.DrawTexture(glowRect, SoftHaloTex, ScaleMode.ScaleToFit);
                    }

                    GUI.color = new Color(1f, 1f, 1f, alpha);
                    GUI.DrawTexture(rect, IconFor(mode), ScaleMode.ScaleToFit);

                    if (menuOpen && !locked && raw > .5f)
                        TooltipHandler.TipRegion(rect, new TipSignal(TooltipFor(mode, false), 748210 + (int)mode));
                }
            }
            finally
            {
                GUI.color = oldColor;
            }
        }

        private static void DrawMainButton(RCModSettings s, Rect rect, bool locked)
        {
            float now = Time.realtimeSinceStartup;
            float scale = mainHoverScale;
            float pulseRem = selectPulseUntil - now;
            if (pulseRem > 0f)
                scale *= 1f + .16f * Mathf.Sin(Mathf.Clamp01(pulseRem / .24f) * Mathf.PI);

            Vector2 center = rect.center;
            float w = rect.width * scale;
            float h = rect.height * scale;
            Rect drawRect = new Rect(center.x - w * .5f, center.y - h * .5f, w, h);

            if (locked)
            {
                float rem = lockShakeUntil - now;
                if (rem > 0f)
                    drawRect.x += Mathf.Sin(rem * 55f) * 4.5f * Mathf.Clamp01(rem / .28f);
            }

            Color oldColor = GUI.color;
            try
            {
                GUI.color = locked ? new Color(.64f, .64f, .68f, 1f) : Color.white;
                GUI.DrawTexture(drawRect, IconFor(s.BossDifficulty), ScaleMode.ScaleToFit);
                if (locked && LockedChainsIcon != null)
                {
                    GUI.color = Color.white;
                    GUI.DrawTexture(drawRect, LockedChainsIcon, ScaleMode.ScaleToFit);
                }
            }
            finally
            {
                GUI.color = oldColor;
            }

            if (!dragging)
                TooltipHandler.TipRegion(drawRect, new TipSignal(TooltipFor(s.BossDifficulty, locked), 748200 + (int)s.BossDifficulty));
        }

        private static void Save() => LoadedModManager.GetMod<RimCalamityCoreMod>()?.WriteSettings();
    }
}
