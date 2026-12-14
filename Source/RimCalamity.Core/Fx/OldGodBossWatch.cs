using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    /// Owns the current map's HUD. Keep the component type and NotifyBossChanged entry point
    /// compatible with existing saves and the optional Old Gods expansion.
    public class OldGodBossWatch : GameComponent
    {
        // 必须正好是这个签名：Game.FillComponents 用 Activator.CreateInstance(type, new object[]{ game }) 建组件
        public OldGodBossWatch(Game game)
        {
        }

        private const int SongCheckIntervalTicks = 60;

        // 屏显布局（高度按出图比例，宽度可调）
        // 960 出自原 uGUI 尺寸：0.5 缩放下内缩 126/12 原生像素正好还原 63/6 画布单位
        private const float BarWidth = 960f;

        // 血条放在殖民者头像与姓名/头衔下方，至少留出一行顶部区域
        private const float BarTopOffset = 104f;
        private const float ColonistLabelReserve = 40f;
        private const float ColonistBarGap = 12f;
        private const float StackGap = 6f;
        private const float ProgressionGap = 30f;

        // 出图规格：外框 1920x92，九宫格左右保护 120；填充相对外框内缩左右 126 / 上下 12
        // （uGUI 时代 canvas 单位的 63/6，按 frame 的 @2x 像素单位 200 换算回贴图像素）
        private const float FrameNativeW = 1920f;
        private const float FrameNativeH = 92f;
        private const float BorderX = 120f;
        private const float FillInsetX = 126f;
        private const float FillInsetY = 12f;

        // 名字文字：暖象牙白 #F1E4C7，配 1px 黑影（uGUI 版轻描边的近似）
        private static readonly Color NameColor = new Color32(241, 228, 199, 255);
        private static readonly Color NameShadowColor = new Color(0f, 0f, 0f, 0.6f);

        private class SkinAssets
        {
            public Texture2D frame;
            public Texture2D fill;
            public bool ok;
            public bool generic;
            public bool astral;
        }

        private static readonly SkinAssets genericSkin = new SkinAssets { ok = true, generic = true };
        private static readonly SkinAssets astralSkin = new SkinAssets { ok = true, astral = true };

        private static readonly Dictionary<string, SkinAssets> skinCache =
            new Dictionary<string, SkinAssets>();

        private readonly List<BossHealthBarRow> primaryRows = new();
        private readonly List<BossHealthBarRow> progressionRows = new();
        private readonly List<IBossHealthBarSource> sources = new();
        private Map lastScanMap;
        private int lastScanTick = -1;
        private SongDef targetSong;
        private int targetSongPawnId = int.MaxValue;
        private SongDef heldSong;
        private int nextSongCheckTick;
        private BossMusicDef activeRegistration;
        private Thing activeSource;
        private Map lastMusicMap;
        private SongDef victorySong;
        private bool victoryStarted;

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now < nextSongCheckTick) return;
            nextSongCheckTick = now + SongCheckIntervalTicks;
            ScanSong();
            TickSong();
        }

        /// <summary>
        /// Which song a pawn wants. Expansion comps may override the registration or the
        /// legacy extension default; null means no opinion.
        /// </summary>
        public static SongDef SongFor(Pawn pawn, DefModExtension_OldGodKind extension)
        {
            BossMusicDef registration = BossMusicRegistry.For(pawn?.kindDef);
            if (pawn?.AllComps != null)
                for (int i = 0; i < pawn.AllComps.Count; i++)
                {
                    if (!(pawn.AllComps[i] is IBossMusicState state)) continue;
                    SongDef song = state.BossMusicFor(registration, extension);
                    if (song != null) return song;
                }
            if (registration?.song != null) return registration.song;
            return extension?.bossSongDef;
        }

        /// <summary>
        /// Resolve the current map's boss track. Registrations are checked first for both
        /// pawn bosses and non-pawn encounter cores; the legacy extension stays as fallback.
        /// Highest priority wins, then the smallest thingID keeps the pick deterministic.
        /// </summary>
        public static bool TryFindSong(Map map, out SongDef song, out int sourceId) =>
            TryFindSong(map, out song, out sourceId, out _, out _);

        public static bool TryFindSong(Map map, out SongDef song, out int sourceId,
            out BossMusicDef winningRegistration, out Thing winningSource)
        {
            song = null;
            sourceId = int.MaxValue;
            winningRegistration = null;
            winningSource = null;
            if (map == null || map.Disposed || map.mapPawns == null) return false;

            int bestPriority = int.MinValue;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn.Dead || pawn.kindDef == null) continue;
                DefModExtension_OldGodKind extension = pawn.kindDef.GetModExtension<DefModExtension_OldGodKind>();
                BossMusicDef registration = BossMusicRegistry.For(pawn.kindDef);
                if (extension == null && registration == null) continue;
                SongDef candidate = SongFor(pawn, extension);
                if (candidate == null) continue;
                int priority = registration?.priority ?? 0;
                if (priority > bestPriority || (priority == bestPriority && pawn.thingIDNumber < sourceId))
                {
                    song = candidate;
                    sourceId = pawn.thingIDNumber;
                    bestPriority = priority;
                    winningRegistration = registration;
                    winningSource = pawn;
                }
            }

            foreach (BossMusicDef registration in BossMusicRegistry.ThingEntries)
            {
                List<Thing> things = map.listerThings.ThingsOfDef(registration.thing);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing thing = things[i];
                    if (thing == null || thing.Destroyed || !thing.Spawned) continue;
                    if (registration.priority > bestPriority ||
                        (registration.priority == bestPriority && thing.thingIDNumber < sourceId))
                    {
                        song = registration.song;
                        sourceId = thing.thingIDNumber;
                        bestPriority = registration.priority;
                        winningRegistration = registration;
                        winningSource = thing;
                    }
                }
            }
            return song != null;
        }

        private void ScanSong()
        {
            Map map = Find.CurrentMap;
            if (map != lastMusicMap)
            {
                lastMusicMap = map;
                activeRegistration = null;
                activeSource = null;
                victorySong = null;
                victoryStarted = false;
            }
            if (TryFindSong(map, out SongDef song, out int sourceId, out BossMusicDef registration, out Thing source))
            {
                targetSong = song;
                targetSongPawnId = sourceId;
                activeRegistration = registration;
                activeSource = source;
                victorySong = null;
                victoryStarted = false;
                return;
            }
            targetSong = null;
            targetSongPawnId = int.MaxValue;
            // A registered boss that actually died can leave one post-defeat track.
            // A boss that merely despawned or left the map does not.
            if (victorySong == null && activeRegistration?.victorySong != null && SourceDefeated())
            {
                victorySong = activeRegistration.victorySong;
                victoryStarted = false;
                heldSong = null;
                Log.Message("[RimCalamity] boss victory BGM: " + victorySong.defName);
            }
            activeRegistration = null;
            activeSource = null;
        }

        private bool SourceDefeated()
        {
            if (activeSource == null) return false;
            if (activeSource is Pawn pawn) return pawn.Dead || pawn.Destroyed;
            return activeSource.Destroyed;
        }

        /// <summary>Boss or victory music currently owns the player on this map.</summary>
        public static bool HasActiveBossMusic(Map map)
        {
            var watch = Current.Game?.GetComponent<OldGodBossWatch>();
            if (watch != null && watch.victorySong != null) return true;
            return TryFindSong(map, out _, out _);
        }

        /// <summary>
        /// Keep the boss track playing while any boss remains; release only a song this
        /// watch started once it is no longer playing, so other sources are never silenced.
        /// </summary>
        private void TickSong()
        {
            MusicManagerPlay music = Find.MusicManagerPlay;
            if (music == null) return;
            if (victorySong != null)
            {
                if (!victoryStarted)
                {
                    victoryStarted = true;
                    music.ForcePlaySong(victorySong, false);
                    return;
                }
                if (music.CurrentSong == victorySong)
                {
                    if (music.IsPlaying) return;
                    victorySong = null;
                    victoryStarted = false;
                    return;
                }
                // Another source already took the player; give up on the victory track.
                if (music.IsPlaying)
                {
                    victorySong = null;
                    victoryStarted = false;
                }
                return;
            }
            if (targetSong != null)
            {
                heldSong = targetSong;
                if (music.CurrentSong != targetSong || !music.IsPlaying)
                {
                    music.ForcePlaySong(targetSong, false);
                    Log.Message("[RimCalamity] boss BGM switch: " + targetSong.defName);
                }
                return;
            }
            if (heldSong != null)
            {
                if (music.CurrentSong == heldSong && music.IsPlaying)
                    music.ForceSilenceFor(0.1f);
                heldSong = null;
            }
        }

        public static void NotifyBossChanged(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map != Find.CurrentMap || Current.Game == null) return;
            var watch = Current.Game.GetComponent<OldGodBossWatch>();
            if (watch == null) return;
            watch.lastScanTick = -1;
            // Spawn and phase transitions must not wait for the periodic music check.
            watch.ScanSong();
            watch.TickSong();
            watch.nextSongCheckTick = (Find.TickManager?.TicksGame ?? 0) + SongCheckIntervalTicks;
        }

        private void CollectRows(Map map)
        {
            primaryRows.Clear();
            progressionRows.Clear();
            if (map != lastScanMap)
            {
                sources.Clear();
                if (map != null)
                    foreach (MapComponent component in map.components)
                        if (component is IBossHealthBarSource source) sources.Add(source);
                lastScanMap = map;
            }
            if (map == null || map.Disposed) return;

            foreach (var source in sources) source.BeginCollection();
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.Dead || pawn.kindDef == null) continue;
                bool claimed = false;
                foreach (var source in sources)
                {
                    if (!source.TryCollectPawn(pawn, progressionRows)) continue;
                    claimed = true;
                    break;
                }
                if (claimed) continue;
                var extension = pawn.kindDef.GetModExtension<DefModExtension_OldGodKind>();
                if (extension != null) primaryRows.Add(BossHealthBarRow.FromPawn(pawn, extension.bossBarSkin));
            }
            foreach (var source in sources) source.CollectMapRows(progressionRows);
        }

        public override void GameComponentOnGUI()
        {
            if (Current.ProgramState != ProgramState.Playing || Event.current?.type != EventType.Repaint ||
                Find.World?.renderer is { wantedMode: not WorldRenderMode.None }) return;
            Map map = Find.CurrentMap;
            if (map == null || map.Disposed)
            {
                if (lastScanMap != null) CollectRows(null);
                return;
            }

            // During normal play, share the snapshot across repaints in the same tick.
            // When paused, dev actions can alter a pawn or an encounter without advancing time.
            int tick = Find.TickManager.TicksGame;
            if (map != lastScanMap || tick != lastScanTick || Find.TickManager.Paused)
            {
                CollectRows(map);
                lastScanTick = tick;
            }
            if (primaryRows.Count == 0 && progressionRows.Count == 0) return;
            float width = Mathf.Min(BarWidth, UI.screenWidth - 80f);
            if (width <= 14f) return;
            float scale = width / FrameNativeW;
            Rect rect = new Rect((UI.screenWidth - width) * 0.5f, BarTop(), width, FrameNativeH * scale);
            foreach (var row in primaryRows)
            {
                DrawBar(rect, row, scale);
                rect.y += rect.height + StackGap;
            }
            rect.y += ProgressionGap - (primaryRows.Count == 0 ? 0f : StackGap);
            foreach (var row in progressionRows)
            {
                DrawBar(rect, row, scale);
                rect.y += rect.height + StackGap;
            }
        }

        /// 使用殖民者栏已计算的 UI 坐标，头像多排或缩放时跟着下移
        private static float BarTop()
        {
            float top = BarTopOffset;
            ColonistBar bar = Find.ColonistBar;
            if (bar == null)
                return top;

            List<Vector2> locs = bar.DrawLocs;
            float height = bar.Size.y;
            for (int i = 0; i < locs.Count; i++)
                top = Mathf.Max(top, locs[i].y + height + ColonistLabelReserve + ColonistBarGap);
            return top;
        }

        /// 通用旧神样式：黑灰底、银灰细框、暗红血量，无种族专属装饰
        /// 全部用原生矩形绘制，不需要贴图，未指定或缺少皮肤时也能显示
        private static void DrawGenericBar(Rect rect, float pct)
        {
            Widgets.DrawBoxSolid(rect, new Color32(116, 122, 132, 255));
            Rect body = new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f);
            Widgets.DrawBoxSolid(body, new Color32(22, 24, 29, 255));
            Rect fill = new Rect(rect.x + 7f, rect.y + 7f, (rect.width - 14f) * pct, rect.height - 14f);
            if (fill.width > 0f)
            {
                Widgets.DrawBoxSolid(fill, new Color32(117, 36, 49, 255));
                Widgets.DrawBoxSolid(new Rect(fill.x, fill.y, fill.width, fill.height * 0.38f),
                    new Color32(155, 49, 66, 255));
                Widgets.DrawBoxSolid(new Rect(fill.x, fill.y, fill.width, 1f),
                    new Color32(190, 97, 108, 255));
            }
        }

        private static void DrawBar(Rect rect, BossHealthBarRow row, float scale)
        {
            Color prevColor = GUI.color;
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            try
            {
                // 贴图不继承调用方留下的 GUI.color，先归白
                GUI.color = Color.white;
                float pct = row.Fraction;
                SkinAssets skin = SkinFor(row.SkinId);
                if (skin.astral && row.RaceBar != null)
                    row.RaceBar.Draw(rect, pct);
                else if (skin.generic || skin.astral)
                    DrawGenericBar(rect, pct);
                else
                {
                    DrawFrame(rect, skin.frame, BorderX);
                    float insetX = FillInsetX * scale;
                    Rect fillRect = new Rect(rect.x + insetX, rect.y + FillInsetY * scale,
                        rect.width - 2f * insetX, rect.height - 2f * FillInsetY * scale);
                    if (pct > 0.001f && fillRect.width > 0f && fillRect.height > 0f)
                    {
                        // 按比例取图左段（对应 uGUI 的 Filled/Horizontal/Origin Left），渐变不缩水
                        GUI.DrawTextureWithTexCoords(
                            new Rect(fillRect.x, fillRect.y, fillRect.width * pct, fillRect.height),
                            skin.fill, new Rect(0f, 0f, pct, 1f));
                    }

                }

                // 名字居中盖在条上，1px 黑影 + 暖白
                Text.Font = GameFont.Medium;
                Text.Anchor = TextAnchor.MiddleCenter;

                string label = row.Label;
                GUI.color = NameShadowColor;
                Widgets.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), label);
                GUI.color = skin.astral ? new Color32(225, 241, 255, 255) : NameColor;
                Widgets.Label(rect, label);
                if (row.Maximum > 0f)
                {
                    Text.Font = GameFont.Small;
                    Text.Anchor = TextAnchor.MiddleRight;
                    string value = Mathf.CeilToInt(row.Current) + " / " + row.Maximum.ToString("0");
                    float valueWidth = Mathf.Max(138f * scale, Text.CalcSize(value).x + 6f);
                    Widgets.Label(new Rect(rect.xMax - 12f * scale - valueWidth, rect.y, valueWidth, rect.height), value);
                }
            }
            finally
            {
                GUI.color = prevColor;
                Text.Font = prevFont;
                Text.Anchor = prevAnchor;
            }
        }

        /// 横向三段拉伸：两端羽饰原比例，中段只横拉——与 uGUI Sliced 观感一致
        /// （上下边线是直的，纵向均匀缩放不切段也不损）
        private static void DrawFrame(Rect rect, Texture2D tex, float borderNativePx)
        {
            // borderNativePx 是贴图原始像素；屏幕宽按 rect.height/tex.height 的缩放比换算
            float scale = rect.height / tex.height;
            float ut = borderNativePx / tex.width;
            float bd = Mathf.Min(borderNativePx * scale, rect.width * 0.45f);

            GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.y, bd, rect.height),
                tex, new Rect(0f, 0f, ut, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(rect.x + bd, rect.y, rect.width - 2f * bd, rect.height),
                tex, new Rect(ut, 0f, 1f - 2f * ut, 1f));
            GUI.DrawTextureWithTexCoords(new Rect(rect.xMax - bd, rect.y, bd, rect.height),
                tex, new Rect(1f - ut, 0f, ut, 1f));
        }

        /// 皮肤素材一次加载缓存（含失败结果，避免每帧重试刷屏）
        private static SkinAssets SkinFor(string skinId)
        {
            if (skinId == "astral") return astralSkin;
            if (skinId.NullOrEmpty() || skinId == "default")
                return genericSkin;

            if (skinCache.TryGetValue(skinId, out SkinAssets cached))
                return cached;

            SkinAssets assets = new SkinAssets();
            assets.frame = ContentFinder<Texture2D>.Get("UI/OldGod/BossBar/bossbar_frame_" + skinId, false);
            assets.fill = ContentFinder<Texture2D>.Get("UI/OldGod/BossBar/bossbar_fill_" + skinId, false);
            assets.ok = assets.frame != null && assets.fill != null;
            if (!assets.ok)
                Log.Warning("[RimCalamity] boss bar skin '" + skinId + "' textures missing (frame=" +
                    (assets.frame != null) + " fill=" + (assets.fill != null) + ")");

            if (!assets.ok)
                assets = genericSkin;
            skinCache.Add(skinId, assets);
            return assets;
        }
    }
}
