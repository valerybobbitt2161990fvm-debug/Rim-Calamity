namespace RimCalamity
{
    public interface IBossHealthPool
    {
        float CurrentBossHealth { get; }
        float MaxBossHealth { get; }
        float ReceiveBossDamage(float amount);
    }
}
