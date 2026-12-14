using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RimCalamity
{
    /// <summary>
    /// Registration-based boss music, supplied by a content pack such as the standalone
    /// music pack. Registration is data only; playback stays in OldGodBossWatch.
    /// Use kind for a pawn boss, or thing for a non-pawn encounter core.
    /// </summary>
    public sealed class BossMusicDef : Def
    {
        public PawnKindDef kind;
        public ThingDef thing;
        public SongDef song;
        public SongDef phase2Song;
        /// <summary>Optional track played once after the registered boss is killed.</summary>
        public SongDef victorySong;
        public int priority;

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors()) yield return error;
            if (kind == null && thing == null) yield return "BossMusicDef needs either a kind or a thing.";
            if (kind != null && thing != null) yield return "BossMusicDef should use either kind or thing, not both.";
            if (song == null) yield return "BossMusicDef needs a song.";
            if (kind == null && phase2Song != null) yield return "phase2Song only applies to pawn kinds.";
        }
    }

    public static class BossMusicRegistry
    {
        private static Dictionary<PawnKindDef, BossMusicDef> byKind;
        private static Dictionary<ThingDef, BossMusicDef> byThing;
        private static List<BossMusicDef> thingEntries;
        private static int indexedCount = -1;

        // Rebuilds when the def list changes (startup and dev hot reload).
        private static void EnsureLoaded()
        {
            List<BossMusicDef> defs = DefDatabase<BossMusicDef>.AllDefsListForReading;
            if (byKind != null && indexedCount == defs.Count) return;
            byKind = new Dictionary<PawnKindDef, BossMusicDef>();
            byThing = new Dictionary<ThingDef, BossMusicDef>();
            thingEntries = new List<BossMusicDef>();
            foreach (BossMusicDef def in defs)
            {
                if (def?.song == null) continue;
                if (def.kind != null)
                {
                    // A later registration only wins when it explicitly has higher priority.
                    if (!byKind.TryGetValue(def.kind, out BossMusicDef existing) || def.priority > existing.priority)
                        byKind[def.kind] = def;
                }
                else if (def.thing != null && !byThing.ContainsKey(def.thing))
                {
                    byThing[def.thing] = def;
                    thingEntries.Add(def);
                }
            }
            indexedCount = defs.Count;
        }

        public static BossMusicDef For(PawnKindDef kind)
        {
            if (kind == null) return null;
            EnsureLoaded();
            return byKind.TryGetValue(kind, out BossMusicDef def) ? def : null;
        }

        public static IReadOnlyList<BossMusicDef> ThingEntries
        {
            get
            {
                EnsureLoaded();
                return thingEntries;
            }
        }
    }
}
