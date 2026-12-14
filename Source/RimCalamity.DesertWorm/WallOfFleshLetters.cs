using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class WallOfFleshLetters : GameComponent
    {
        private List<Pending> pending = new();

        public WallOfFleshLetters(Game game) { }

        public static void Queue(Map map, IntVec3 cell)
        {
            WallOfFleshLetters letters = Current.Game?.GetComponent<WallOfFleshLetters>();
            if (letters == null || map == null) return;
            int now = Find.TickManager.TicksGame;
            letters.pending.Add(new Pending(now + 20, "RC_Wof_LetterSouls", map, cell));
            letters.pending.Add(new Pending(now + 160, "RC_Wof_LetterStar", map, cell));
            if (ModsConfig.IsActive("cross.OldGodsOfCalamity"))
                letters.pending.Add(new Pending(now + 300, "RC_Wof_LetterWitness", map, cell));
        }

        public override void GameComponentTick()
        {
            if (pending.Count == 0) return;
            int now = Find.TickManager.TicksGame;
            for (int i = 0; i < pending.Count;)
            {
                Pending item = pending[i];
                if (item.tick > now) { i++; continue; }
                pending.RemoveAt(i);
                if (item.map == null || item.map.Disposed) continue;
                Find.LetterStack.ReceiveLetter((item.key + "_Title").Translate(), (item.key + "_Text").Translate(),
                    LetterDefOf.NeutralEvent, new TargetInfo(item.cell, item.map));
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref pending, "wofLetters", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) pending ??= new List<Pending>();
        }

        private sealed class Pending : IExposable
        {
            public int tick;
            public string key;
            public Map map;
            public IntVec3 cell;

            public Pending() { }
            public Pending(int tick, string key, Map map, IntVec3 cell)
            {
                this.tick = tick;
                this.key = key;
                this.map = map;
                this.cell = cell;
            }

            public void ExposeData()
            {
                Scribe_Values.Look(ref tick, "tick");
                Scribe_Values.Look(ref key, "key");
                Scribe_References.Look(ref map, "map");
                Scribe_Values.Look(ref cell, "cell");
            }
        }
    }
}
