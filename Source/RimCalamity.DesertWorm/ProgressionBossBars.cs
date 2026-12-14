using System.Collections.Generic;
using Verse;

namespace RimCalamity
{
    public sealed class ProgressionBossBars : MapComponent, IBossHealthBarSource
    {
        private readonly Dictionary<int, int> wormRows = new();

        public ProgressionBossBars(Map map) : base(map) { }

        public void BeginCollection() => wormRows.Clear();

        public bool TryCollectPawn(Pawn pawn, List<BossHealthBarRow> rows)
        {
            if (pawn is GiantClam clam && !clam.IsAngry) return true;
            if (pawn is EaterOfWorlds worm)
            {
                float remaining = worm.FragmentHealth;
                if (remaining > 0f)
                {
                    if (wormRows.TryGetValue(worm.EncounterId, out int index))
                    {
                        BossHealthBarRow first = rows[index];
                        rows[index] = new BossHealthBarRow(first.Label, first.Current + remaining, first.Maximum);
                    }
                    else
                    {
                        wormRows.Add(worm.EncounterId, rows.Count);
                        rows.Add(new BossHealthBarRow(worm.LabelShort, remaining, worm.EncounterMaxBossHealth));
                    }
                }
                return true;
            }
            if (pawn is EvilBossPawn boss)
            {
                if (!boss.ShowBossBar) return false;
                if (boss.CurrentBossHealth > 0f) rows.Add(BossHealthBarRow.FromPawn(boss));
                return true;
            }
            if (pawn is not (KingSlime or EyeOfCthulhu or GiantClam)) return false;
            rows.Add(BossHealthBarRow.FromPawn(pawn));
            return true;
        }

        public void CollectMapRows(List<BossHealthBarRow> rows)
        {
            foreach (Thing thing in map.listerThings.ThingsOfDef(SlimeGodEncounter.CoreDef))
            {
                if (thing is not Thing_SlimeGodCore core || core.MaximumHealth <= 0f) continue;
                float remaining = core.RemainingHealth;
                if (remaining > 0f)
                    rows.Add(new BossHealthBarRow("RC_SlimeGodBossBar".Translate(), remaining, core.MaximumHealth));
            }
        }
    }
}
