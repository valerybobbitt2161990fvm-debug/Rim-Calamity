using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    /// Implement on a MapComponent for encounters with conditional or shared health.
    /// Returning true claims a pawn, including one whose bar is currently hidden.
    public interface IBossHealthBarSource
    {
        void BeginCollection();
        bool TryCollectPawn(Pawn pawn, List<BossHealthBarRow> rows);
        void CollectMapRows(List<BossHealthBarRow> rows);
    }

    public readonly struct BossHealthBarRow
    {
        public string Label { get; }
        public float Current { get; }
        public float Maximum { get; }
        public float Fraction { get; }
        public string SkinId { get; }
        internal IRaceBossBar RaceBar { get; }

        public BossHealthBarRow(string label, float current, float maximum, string skinId = null)
            : this(label, current, maximum, maximum > 0f ? current / maximum : 0f, skinId, null) { }

        private BossHealthBarRow(string label, float current, float maximum, float fraction,
            string skinId, IRaceBossBar raceBar)
        {
            Label = label;
            Current = current;
            Maximum = maximum;
            Fraction = Mathf.Clamp01(fraction);
            SkinId = skinId;
            RaceBar = raceBar;
        }

        public static BossHealthBarRow FromPawn(Pawn pawn, string skinId = null)
        {
            IRaceBossBar raceBar = RaceBossIntegration.Bar?.Invoke(pawn);
            string label = pawn.LabelShort;
            if (skinId == "astral") label += raceBar?.PhaseLabel;
            if (pawn is IBossHealthPool pool && pool.MaxBossHealth > 0f)
                return new BossHealthBarRow(label, pool.CurrentBossHealth, pool.MaxBossHealth,
                    pool.CurrentBossHealth / pool.MaxBossHealth, skinId, raceBar);

            float fraction = pawn.health.summaryHealth.SummaryHealthPercent;
            if (raceBar != null)
                fraction = raceBar.DisplayHealthFraction(Mathf.Clamp01(fraction));
            float maximum = raceBar?.UsesBossHealth == true ? raceBar.MaxDisplayHealth : 0f;
            return new BossHealthBarRow(label, fraction * maximum, maximum, fraction, skinId, raceBar);
        }
    }
}
