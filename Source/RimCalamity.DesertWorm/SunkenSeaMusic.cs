using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    /// <summary>
    /// Ambient music follows the expedition, even while another map is viewed.
    /// Runtime ownership belongs to this game component, never to a static/global player.
    /// The track definition only exists when the optional music pack is loaded.
    /// </summary>
    public sealed class SunkenSeaMusicWatch : GameComponent
    {
        public const string SongDefName = "RC_SunkenSeaTheme";
        private const float CheckIntervalSeconds = 0.5f;

        // 1.7 ForcePlaySong assumes MusicUpdate has created the native audio source.
        // Wait for that initialization rather than creating a second audio player.
        // Optional music must never take the component down if a future build renames
        // the field; null simply disables the ambient track.
        private static readonly AccessTools.FieldRef<MusicManagerPlay, bool> MusicInitialized = FindMusicInitialized();

        private static AccessTools.FieldRef<MusicManagerPlay, bool> FindMusicInitialized()
        {
            try
            {
                System.Reflection.FieldInfo field = AccessTools.Field(typeof(MusicManagerPlay), "gameObjectCreated");
                return field == null ? null : AccessTools.FieldRefAccess<MusicManagerPlay, bool>(field);
            }
            catch
            {
                return null;
            }
        }

        private readonly Game game;
        private SongDef seaSong;
        private SongDef heldSong;
        private MusicManagerPlay heldManager;
        private float nextCheckTime;

        public SunkenSeaMusicWatch(Game game)
        {
            this.game = game;
        }

        public override void StartedNewGame() => ResetRuntime();
        public override void LoadedGame() => ResetRuntime();

        private void ResetRuntime()
        {
            seaSong = null;
            heldSong = null;
            heldManager = null;
            nextCheckTime = 0f;
        }

        public override void GameComponentUpdate()
        {
            if (Current.Game != game)
                return;

            float now = Time.realtimeSinceStartup;
            if (now < nextCheckTime)
                return;
            nextCheckTime = now + CheckIntervalSeconds;

            MusicManagerPlay music = Find.MusicManagerPlay;
            if (music == null || MusicInitialized == null || !MusicInitialized(music))
                return;

            Reconcile(music);
        }

        internal void Reconcile(MusicManagerPlay music)
        {
            if (heldManager != null && heldManager != music)
            {
                heldManager = null;
                heldSong = null;
            }

            seaSong ??= DefDatabase<SongDef>.GetNamedSilentFail(SongDefName);
            if (seaSong == null
                || CurrentMapHasBossSong()
                || !HasExpeditionColonist())
            {
                Release(music);
                return;
            }

            // CurrentSong remains populated when the native song reaches its end.
            if (music.CurrentSong != seaSong || !music.IsPlaying)
                music.ForcePlaySong(seaSong, false);
            heldSong = seaSong;
            heldManager = music;
        }

        private void Release(MusicManagerPlay music)
        {
            // Another mod or a boss may already own the player.
            // Never stop their song, and never repeatedly silence an empty sea map.
            if (heldManager == music && heldSong != null
                && music.CurrentSong == heldSong && music.IsPlaying)
                music.ForceSilenceFor(0.1f);
            heldSong = null;
            heldManager = null;
        }

        internal static bool HasExpeditionColonist()
        {
            foreach (Map map in Find.Maps)
            {
                if (map == null || map.Disposed || map.mapPawns == null
                    || !SunkenSeaEnvironment.AppliesTo(map))
                    continue;

                var pawns = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (pawn != null && pawn.Spawned && pawn.Map == map && !pawn.Dead
                        && pawn.IsColonist && !pawn.IsPrisoner)
                        return true;
                }
            }
            return false;
        }

        internal static bool CurrentMapHasBossSong() =>
            OldGodBossWatch.HasActiveBossMusic(Find.CurrentMap);
    }
}
