using Verse;

namespace RimCalamity
{
    internal static class QueenBeeRewards
    {
        internal static void Enqueue(Map map, int queenId, IntVec3 cell) =>
            map.GetComponent<EvilBossRewards>().QueueQueenBee(queenId, cell);
    }
}
