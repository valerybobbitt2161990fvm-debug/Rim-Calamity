using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class SkeletronProgression : GameComponent
    {
        private bool defeated;
        private bool rewardsQueued;
        private bool boneGloveQueued;
        public SkeletronProgression(Game game) { }
        public static bool Defeated => Current.Game?.GetComponent<SkeletronProgression>()?.defeated == true;
        internal void LiftCurse()
        {
            defeated = true;
            foreach (Map m in Find.Maps)
                if (m.Parent is DungeonSite) m.GetComponent<DungeonCurse>().LiftCurse();
        }
        internal void QueueRewardsOnce(Map map, IntVec3 cell)
        {
            if (boneGloveQueued) return;
            // Previously cleared worlds may already have received the relic and lore.
            map.GetComponent<EvilBossRewards>().QueueSkeletron(cell, includeMementos: !rewardsQueued);
            rewardsQueued = true;
            boneGloveQueued = true;
        }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref defeated, "rcSkeletronDefeated");
            Scribe_Values.Look(ref rewardsQueued, "rcSkeletronRewardsQueued");
            Scribe_Values.Look(ref boneGloveQueued, "rcSkeletronBoneGloveQueued");
        }
    }

    public sealed class DungeonCurse : MapComponent
    {
        private int summonAt = -1;
        private SkeletronHead head;
        private Pawn elder;
        private int gateHp = -1;
        private static ThingDef Named(string name) => DefDatabase<ThingDef>.GetNamed(name);
        private IntVec3 GateCell => map.Size.x == 150 ? new IntVec3(75,0,59) : new IntVec3(100,0,80);
        private IntVec3 Front => map.Size.x == 150 ? new IntVec3(75,0,40) : new IntVec3(100,0,54);
        public DungeonCurse(Map map) : base(map) { }
        public static bool CanSpawnDungeonEnemies(Map m) => m?.Parent is DungeonSite && SkeletronProgression.Defeated;
        internal bool Ready => map.Parent is DungeonSite && !SkeletronProgression.Defeated && summonAt < 0 &&
            head is not { Spawned:true, Dead:false };
        internal bool CanChallenge(Pawn keeper, Pawn speaker) =>
            keeper != null && keeper == elder && keeper.Map == map && speaker?.Map == map &&
            !speaker.Downed && speaker.IsColonistPlayerControlled && Ready && Find.Maps.Contains(map);

        public override void FinalizeInit()
        {
            if (map.Parent is not DungeonSite) return;
            if (SkeletronProgression.Defeated)
            {
                LiftCurse();
                // The Old Man cannot offer a rematch in a world that cleared the Dungeon before these rewards existed.
                Current.Game.GetComponent<SkeletronProgression>().QueueRewardsOnce(map, Front);
                return;
            }
            // A sealed edifice blocks ordinary pathfinding. No pawn movement or teleport hook is needed.
            Building gate = GateCell.GetEdifice(map);
            if (gate == null || gate.def.defName == "RC_DungeonDoor")
            {
                gateHp = gate?.HitPoints ?? -1;
                gate?.Destroy(DestroyMode.Vanish);
                GenSpawn.Spawn(Named("RC_DungeonCursedGate"), GateCell, map);
            }
            if (Ready) EnsureOldMan();
            else DismissOldMan();
        }

        internal void LiftCurse()
        {
            summonAt = -1;
            DismissOldMan();
            Building gate = GateCell.GetEdifice(map);
            if (gate?.def.defName == "RC_DungeonCursedGate")
            {
                gate.Destroy(DestroyMode.Vanish);
                Thing door = GenSpawn.Spawn(Named("RC_DungeonDoor"), GateCell, map);
                if (gateHp > 0) door.HitPoints = Math.Min(gateHp, door.MaxHitPoints);
            }
        }

        private void DismissOldMan()
        {
            if (elder != null) DiscardKeeper(elder);
            elder = null;
            // Older saves can have a spawned keeper even after the encounter began.
            foreach (Pawn keeper in map.mapPawns.AllPawnsSpawned.Where(DungeonOldMan.IsKeeper).ToList())
                DiscardKeeper(keeper);
        }

        private static void DiscardKeeper(Pawn keeper)
        {
            if (!DungeonOldMan.IsKeeper(keeper) || keeper.Discarded) return;
            if (keeper.Spawned) keeper.DeSpawn();
            keeper.holdingOwner?.Remove(keeper);
            if (Find.WorldPawns.Contains(keeper)) Find.WorldPawns.RemovePawn(keeper);
            Find.WorldPawns.PassToWorld(keeper, PawnDiscardDecideMode.Discard);
        }

        private void EnsureOldMan()
        {
            if (elder == null || elder.Destroyed || elder.Dead)
                elder=map.mapPawns.AllPawnsSpawned.FirstOrDefault(DungeonOldMan.IsKeeper);
            if (elder is { Spawned:true, Dead:false } && elder.Map == map && elder.Position.InHorDistOf(Front,12f)) return;
            IntVec3 cell = OpenCell(Front);
            if (!cell.IsValid) return;
            if (elder == null || elder.Destroyed || elder.Dead)
                elder = DungeonOldMan.Generate(map);
            if (elder.Spawned) elder.DeSpawn();
            elder.holdingOwner?.Remove(elder);
            if (Find.WorldPawns.Contains(elder)) Find.WorldPawns.RemovePawn(elder);
            GenSpawn.Spawn(elder,cell,map,Rot4.South);
        }
        private IntVec3 OpenCell(IntVec3 center) =>
            GenRadial.RadialCellsAround(center, 12f, true).FirstOrDefault(c =>
                c.InBounds(map) && c.Standable(map) && !c.Roofed(map) && c.GetFirstPawn(map) == null &&
                !c.GetThingList(map).Any(t=>t is Building), IntVec3.Invalid);

        internal void Begin(Pawn oldMan, Pawn speaker)
        {
            if (!CanChallenge(oldMan, speaker) || !speaker.CanReachImmediate(oldMan, PathEndMode.Touch)) return;
            summonAt = Find.TickManager.TicksGame + 300;
            var location = new TargetInfo(oldMan.Position, map);
            DismissOldMan();
            Messages.Message("RC_DungeonCursePending".Translate(), location, MessageTypeDefOf.ThreatSmall, false);
        }
        public override void MapComponentTick()
        {
            if (map.Parent is not DungeonSite) return;
            int now = Find.TickManager.TicksGame;
            if (SkeletronProgression.Defeated) return;
            if (summonAt >= 0 && now >= summonAt)
            {
                summonAt = -1;
                IntVec3 where = OpenCell(Front + new IntVec3(0,0,-6));
                if (!where.IsValid || !map.mapPawns.FreeColonistsSpawned.Any(p=>!p.Downed))
                {
                    EnsureOldMan();
                    Messages.Message("RC_DungeonCurseRetry".Translate(),new TargetInfo(Front,map),MessageTypeDefOf.NeutralEvent,false);
                    return;
                }
                head = SkeletronHead.SpawnFight(map, where, rematch: false);
                Find.LetterStack.ReceiveLetter("RC_DungeonCurseAwoke".Translate(),"RC_DungeonCurseFight".Translate(),LetterDefOf.ThreatBig,head);
            }
            if (now % 180 != 0) return;
            if (head is { Spawned:true, Dead:false } && !map.mapPawns.FreeColonistsSpawned.Any(p=>!p.Downed))
                head.Destroy(DestroyMode.Vanish);
            if (Ready)
            {
                head = null;
                EnsureOldMan();
            }
        }
        internal void Defeat(SkeletronHead killed)
        {
            if (head != killed || SkeletronProgression.Defeated) return;
            head = null;
            var progression = Current.Game.GetComponent<SkeletronProgression>();
            progression.QueueRewardsOnce(map, killed.Position);
            progression.LiftCurse();
            Find.LetterStack.ReceiveLetter("RC_DungeonCurseBroken".Translate(), "RC_DungeonCurseOpen".Translate(),LetterDefOf.PositiveEvent,new TargetInfo(GateCell,map));
        }
        public override void ExposeData()
        {
            Scribe_Values.Look(ref summonAt,"rcCurseSummonAt",-1);
            Scribe_References.Look(ref head,"rcDungeonSkeletron");
            Scribe_References.Look(ref elder,"rcDungeonKeeper");
            Scribe_Values.Look(ref gateHp,"rcDungeonEntranceHp",-1);
        }
    }

    public sealed class JobDriver_DungeonTalk : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) =>
            pawn.Reserve(job.targetA,job,errorOnFailed:errorOnFailed);
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A,PathEndMode.Touch);
            yield return Toils_General.Do(() => DungeonOldMan.Talk(job.targetA.Pawn,pawn));
        }
    }
}
