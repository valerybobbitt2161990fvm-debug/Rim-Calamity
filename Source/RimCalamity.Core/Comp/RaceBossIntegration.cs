using System;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    /// Optional encounter-specific rules used by shared boss combat and presentation.
    public static class RaceBossIntegration
    {
        public static Func<Thing, bool> IsAirborne { get; set; }
        public static Func<Pawn, float, float?> ApplyDamage { get; set; }
        public static Func<Pawn, IRaceBossBar> Bar { get; set; }
        public static Func<Map, bool> HasShields { get; set; }
        public static Func<Projectile, Vector3, Vector3, bool> Intercept { get; set; }
    }

    public interface IRaceBossBar
    {
        bool UsesBossHealth { get; }
        float MaxDisplayHealth { get; }
        float DisplayHealthFraction(float vanilla);
        string PhaseLabel { get; }
        void Draw(Rect rect, float fraction);
    }
}
