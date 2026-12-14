using System;

namespace RimCalamity
{
    // Pure state/animation math: the pawn saves these fields and the preview/tests use the same timing.
    public enum ClamAction { Idle, Slam, Recover, CallClams, Hop }

    public sealed class ClamCombatState
    {
        public const int SlamWarningTicks = 90;
        public const int SlamRiseTicks = 18;
        public const int SlamFallTicks = 12;
        public const int SlamTicks = SlamWarningTicks + SlamFallTicks;
        public const float GiantDrawSize = 9.5f;
        public const float SlamRadius = 6f;
        public const float GiantLandingClearance = 4.5f;
        public const float HopDistance = 3f;
        public const int HopTicks = 48;
        public const int HopRecoveryTicks = 150;
        public const int SummonLimit = 6;
        public const int SummonBatchSize = 3;
        public const int SummonRecoveryTicks = 480;
        public const int SummonCooldownTicks = 1200;
        public bool Angry;
        public bool Summoned;
        public bool DeathSettled;
        public int Provocations;
        public float Health = -1f;
        public ClamAction Action;
        public int ActionStarted;
        public int NextAction;
        public int TotalSummoned;
        public int NextSummonTick;

        public bool CanSummon(int now) => TotalSummoned >= 0 && TotalSummoned < SummonLimit &&
            now >= NextSummonTick;

        public int RemainingSummons => Math.Min(SummonBatchSize, Math.Max(0, SummonLimit - TotalSummoned));

        public void RestoreSummonHistory(bool giant)
        {
            // Older saves counted only live reinforcements, so dead summons cannot be recovered.
            // Do not give an already active legacy encounter a fresh budget after loading it.
            TotalSummoned = TotalSummoned < 0 ? (giant && Angry ? SummonLimit : 0) :
                Math.Clamp(TotalSummoned, 0, SummonLimit);
        }

        public bool Provoke(int requiredHits)
        {
            if (Angry || DeathSettled) return false;
            Provocations = Math.Min(requiredHits, Provocations + 1);
            if (Provocations < requiredHits) return false;
            Angry = true;
            return true;
        }

        public float CurrentHealth(float maximum) => Health < 0 ? maximum : Math.Clamp(Health, 0f, maximum);

        public float ApplyPostArmorDamage(float amount, float maximum, bool vulnerable)
        {
            if (!vulnerable || DeathSettled || !float.IsFinite(amount) || amount <= 0) return 0;
            float spent = Math.Min(CurrentHealth(maximum), amount);
            Health = CurrentHealth(maximum) - spent;
            return spent;
        }

        public static float SlamHeight(int age)
        {
            if (age <= 0 || age >= SlamTicks) return 0;
            if (age < SlamRiseTicks)
            {
                float t = age / (float)SlamRiseTicks;
                return 4.2f * (1f - (1f - t) * (1f - t));
            }
            if (age < SlamWarningTicks) return 4.2f;
            float fall = (age - SlamWarningTicks) / (float)SlamFallTicks;
            return 4.2f * (1 - fall * fall);
        }

        public static float HopHeight(int age) =>
            age <= 0 || age >= HopTicks ? 0f : 0.65f * (float)Math.Sin(age * Math.PI / HopTicks);

        public static bool PermitsLanding(string terrain, bool artificialRoof) =>
            !artificialRoof && terrain != null && !terrain.StartsWith("RC_Lab", StringComparison.Ordinal);
    }
}
