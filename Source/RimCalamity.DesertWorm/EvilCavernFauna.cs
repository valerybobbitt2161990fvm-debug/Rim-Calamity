using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public static class EvilCavernFauna
    {
        // Called once by map generation, never a respawning population controller.
        public static void Populate(Map map, bool crimson, List<IntVec3> openCells)
        {
            if (map == null || openCells == null || openCells.Count == 0) return;
            var candidates = new List<IntVec3>(openCells);
            candidates.Shuffle();
            var occupied = new List<IntVec3>();
            int wanted = Rand.RangeInclusive(8, 12);
            foreach (IntVec3 cell in candidates)
            {
                if (wanted <= 0) break;
                if (!cell.InBounds(map) || !cell.Standable(map) || cell.GetFirstPawn(map) != null || cell.CloseToEdge(map, 10)) continue;
                bool nearby = false;
                foreach (IntVec3 used in occupied) if (used.DistanceToSquared(cell) < 12 * 12) { nearby = true; break; }
                if (nearby) continue;
                string name = crimson ? (Rand.Bool ? "RC_CrimeraKind" : "RC_BloodCrawlerKind") : "RC_EaterOfSoulsKind";
                PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail(name);
                if (kind == null) continue;
                Pawn pawn = PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
                GenSpawn.Spawn(pawn, cell, map);
                occupied.Add(cell);
                wanted--;
            }
        }

        internal static Pawn Target(Pawn hunter, float range)
        {
            if (!hunter.Spawned) return null;
            Pawn best = null;
            float maxSq = range * range;
            float bestScore = float.MaxValue;
            foreach (Pawn pawn in hunter.Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (pawn.Dead || pawn.Downed || !hunter.HostileTo(pawn)) continue;
                float rawSq = pawn.Position.DistanceToSquared(hunter.Position);
                if (rawSq > maxSq) continue;
                float score = RogueStealthUtility.EffectiveDistSq(pawn, rawSq);
                if (score < bestScore) { bestScore = score; best = pawn; }
            }
            return best;
        }
    }

    public sealed class JobGiver_EvilCavernFauna : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            Pawn target = EvilCavernFauna.Target(pawn, 32f);
            if (target != null && pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly))
            {
                Job attack = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
                attack.expiryInterval = 240;
                attack.checkOverrideOnExpire = true;
                attack.maxNumMeleeAttacks = 1;
                return attack;
            }
            IntVec3 cell = CellFinder.RandomClosewalkCellNear(pawn.Position, pawn.Map, 7);
            if (cell.IsValid && cell != pawn.Position)
            {
                Job wander = JobMaker.MakeJob(JobDefOf.Goto, cell);
                wander.expiryInterval = 180;
                wander.checkOverrideOnExpire = true;
                return wander;
            }
            return JobMaker.MakeJob(JobDefOf.Wait, 90);
        }
    }

    public sealed class EvilCavernAnimal : Pawn
    {
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            float size = def.defName == "RC_BloodCrawler" ? 1.45f : 1.8f;
            Vector3 point = DrawPos;
            point.y += .02f;
            if (def.defName != "RC_BloodCrawler") point.z += .14f + Mathf.Sin((Find.TickManager.TicksGame + thingIDNumber * 7) * .07f) * .05f;
            EvilBossDrawing.Sprite(point, "RimCalamity/EvilCaverns/" + def.defName.Substring(3), size, Rotation.AsAngle);
        }
    }
}
