using System;
using System.Linq;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    // A deliberately small rainy-coast encounter, not the Acid Rain event or the ordinary wildlife spawner.
    public sealed class NuclearToadPopulation : MapComponent
    {
        private int nextCheck = -1;
        public NuclearToadPopulation(Map map) : base(map) { }
        public static bool EligibleMap(Map map) => map?.Biome?.defName == "RC_SulphurousSea";
        public static int Count(Map map) => map.mapPawns.AllPawnsSpawned.Count(p => p is NuclearToad && !p.Dead);
        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (nextCheck < 0 && EligibleMap(map)) nextCheck = Find.TickManager.TicksGame + 600;
        }
        public override void MapComponentTick()
        {
            if (nextCheck < 0 || Find.TickManager.TicksGame < nextCheck) return;
            if (!EligibleMap(map)) { nextCheck = -1; return; }
            nextCheck = Find.TickManager.TicksGame + 600;
            if (TrySpawnPack(map) > 0 || Count(map) >= 6) nextCheck = Find.TickManager.TicksGame + 30000;
        }
        public static int TrySpawnPack(Map map)
        {
            if (!EligibleMap(map) || map.GetComponent<PrehardEventMap>()?.Active == true || map.weatherManager.curWeather.rainRate <= .1f || map.mapPawns.FreeColonistsSpawned.Count == 0) return 0;
            int wanted = Math.Min(Rand.RangeInclusive(2, 3), 6 - Count(map));
            if (wanted <= 0) return 0;
            var players = map.mapPawns.AllPawnsSpawned.Where(p => p.Faction == Faction.OfPlayer).ToArray();
            int placed = 0;
            var kind = DefDatabase<PawnKindDef>.GetNamed("RC_NuclearToadKind");
            for (int i = 0; i < 400 && placed < wanted; i++)
            {
                var cell = new IntVec3(Rand.Range(5, map.Size.x - 5), 0, Rand.Range(5, map.Size.z - 5));
                if (!SafeCell(map, cell, players)) continue;
                var pawn = PawnGenerator.GeneratePawn(kind, null);
                GenSpawn.Spawn(pawn, cell, map, Rot4.Random);
                placed++;
            }
            return placed;
        }
        private static bool SafeCell(Map map, IntVec3 cell, Pawn[] players)
        {
            if (!cell.InBounds(map) || !cell.Standable(map) || cell.Roofed(map) || cell.Fogged(map) ||
                cell.GetTerrain(map).IsWater || cell.GetFirstPawn(map) != null || cell.GetEdifice(map) != null ||
                cell.GetZone(map) != null || map.areaManager.Home[cell] ||
                players.Any(p => p.Position.InHorDistOf(cell, 24f))) return false;
            bool shore = false;
            foreach (IntVec3 near in GenRadial.RadialCellsAround(cell, 8f, true))
            {
                if (!near.InBounds(map)) continue;
                if (map.areaManager.Home[near]) return false;
                if (near.GetTerrain(map).IsWater) shore = true;
            }
            return shore;
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nextCheck, "rcNuclearToadPopulationCheck", -1);
        }
    }

    public sealed class NuclearToad : Pawn
    {
        private static readonly Action<PawnRenderer, Graphic, Vector3> SetSilhouetteData =
            AccessTools.MethodDelegate<Action<PawnRenderer, Graphic, Vector3>>(
                AccessTools.Method(typeof(PawnRenderer), "SetSilhouetteData"));
        private int explodeAt = -1;
        private bool rewardGiven;
        private Thing target;
        private bool retaliationArmed;
        public bool Warning => explodeAt >= 0;
        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            // Old coast populations belonged to an enemy faction and could prime just
            // from proximity. Preserve only fuses explicitly armed by this version.
            if (Faction == Faction.OfAncientsHostile) SetFaction(null);
            if (!retaliationArmed) { explodeAt = -1; target = null; }
        }
        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            Thing attacker = dinfo.Instigator;
            if (!Spawned || Dead || Downed || Warning || totalDamageDealt <= 0f || attacker == this ||
                attacker is not (Pawn or Building) || !attacker.Spawned || attacker.Map != Map) return;
            target = attacker;
            retaliationArmed = true;
            explodeAt = Find.TickManager.TicksGame + 120;
            SummonCombat.Face(this, attacker.DrawPos);
        }
        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead) return;
            if (Downed) { Kill(null); return; }
            pather?.StopDead();
            int now = Find.TickManager.TicksGame;
            if (!Warning || now < explodeAt) return;
            // Once primed, stepping away does not reset the fuse. Killing it before the fuse ends disarms it.
            NuclearToadGlob.Burst(this, null, null, target, false);
            Kill(null);
        }
        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Dead || Destroyed) return;
            Map map = Map; IntVec3 cell = Position;
            if (!rewardGiven && map != null)
            {
                rewardGiven = true;
                if (Rand.Chance(.05f))
                {
                    Thing reward = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_CausticCroakerStaff"));
                    if (GenPlace.TryPlaceThing(reward, cell, map, ThingPlaceMode.Near)) reward.SetForbidden(false, false);
                }
            }
            base.Kill(dinfo, exactCulprit);
            Corpse?.Destroy(DestroyMode.Vanish);
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            float pulse = Warning ? .08f * (.5f + .5f * Mathf.Sin(Find.TickManager.TicksGame * .35f)) : 0;
            Vector3 position = drawLoc + new Vector3(0, .02f, 0);
            // Match the custom body position for the native distant-pawn pass.
            SetSilhouetteData(Drawer.renderer, graphic, position);
            Graphics.DrawMesh(Rotation == Rot4.West && graphic.WestFlipped ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(position, Quaternion.identity, new Vector3(1.15f + pulse, 1, 1.15f + pulse)),
                graphic.MatAt(Rotation, this), 0);
            if (Warning) GenDraw.DrawCircleOutline(drawLoc, .65f + pulse, SimpleColor.Red);
        }
        public override string GetInspectString() => base.GetInspectString() + (Warning ? "\n" + "RC_NuclearToadPrimed".Translate() : "");
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref explodeAt, "rcNuclearToadExplodeAt", -1);
            Scribe_Values.Look(ref rewardGiven, "rcNuclearToadRewardGiven");
            Scribe_Values.Look(ref retaliationArmed, "rcNuclearToadRetaliationArmed");
            Scribe_References.Look(ref target, "rcNuclearToadTarget");
        }
    }
    public sealed class JobGiver_NuclearToad : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(JobDefOf.Wait, 120);
    }
    [StaticConstructorOnStartup]
    internal static class NuclearToadHooks
    {
        static NuclearToadHooks() => new Harmony("cross.rimcalamity.nucleartoad").Patch(
            AccessTools.Method(typeof(JobDriver_Wait), "CheckForAutoAttack"),
            prefix: new HarmonyMethod(typeof(NuclearToadHooks), nameof(NoAutoAttack)));
        private static bool NoAutoAttack(JobDriver_Wait __instance) => __instance.pawn is not NuclearToad;
    }
    public static class NuclearToadDebug
    {
        [DebugAction("Rim Calamity", "Sulphurous Sea: rainy nuclear toad population check", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void SpawnRainyPack()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            int added = NuclearToadPopulation.TrySpawnPack(map);
            Messages.Message($"Nuclear toad population: added {added}; present {NuclearToadPopulation.Count(map)}. Requires Sulphurous Sea, rain, colonists and an unoccupied shore away from home.", MessageTypeDefOf.NeutralEvent);
        }
    }
}
