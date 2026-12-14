using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class SulphurousSeaCreatureSettings : DefModExtension
    {
        public bool acidImmune = true;
        public bool amphibious;
        public bool allowDeepWater = true;
        public bool stationary;
        public float shoreRadius = 6f;
        public float swimSpeed = 1f;
        public float landSpeed = 0.8f;
        public float injuredSpeedFactor = 1f;
        public float retaliationDamage = 6f;
        public float retaliationRange = 1.35f;
        public int retaliationCooldown = 120;
        public float populationWeight = 1f;
    }

    // Native Pawn health/corpses and saves, with local habitat-limited movement. No global pathing changes.
    public sealed class SulphurousSeaCreature : Pawn
    {
        private static readonly Action<PawnRenderer, Graphic, Vector3> SetSilhouetteData =
            AccessTools.MethodDelegate<Action<PawnRenderer, Graphic, Vector3>>(
                AccessTools.Method(typeof(PawnRenderer), "SetSilhouetteData"));
        private Vector3 swimPosition, swimGoal;
        private bool movementInitialized;
        private int movementMapId = -1;
        private int nextWanderTick, provokedUntilTick, nextAttackTick;
        private bool lootDropped;
        private Thing provoker;
        public SulphurousSeaCreatureSettings Settings => def.GetModExtension<SulphurousSeaCreatureSettings>();
        public Thing Provoker => provoker;
        public bool IsProvoked => provoker != null && provokedUntilTick > (Find.TickManager?.TicksGame ?? 0);
        public override Vector3 DrawPos => Spawned && movementInitialized && !Dead && !Downed
            ? new Vector3(swimPosition.x, AltitudeLayer.Pawn.AltitudeFor(), swimPosition.z) : base.DrawPos;

        public static bool CanOccupy(Map map, IntVec3 cell, SulphurousSeaCreatureSettings settings)
        {
            if (map == null || settings == null || !cell.InBounds(map)) return false;
            TerrainDef terrain = cell.GetTerrain(map);
            if (terrain == null) return false;
            string name = terrain.defName;
            bool water = SulphurousSeaEnvironment.AcidWater(terrain);
            if (water)
            {
                if (!settings.allowDeepWater && name != "RC_SulphurousWaterShallow") return false;
            }
            else
            {
                // Neither bridges nor player floors are natural shoreline habitat.
                if (!settings.amphibious || (name != "RC_SulphurousSand" && name != "RC_SulphurousGravel")) return false;
                bool nearWater = false;
                foreach (IntVec3 near in GenRadial.RadialCellsAround(cell, settings.shoreRadius, false))
                    if (near.InBounds(map) && SulphurousSeaEnvironment.AcidWater(near.GetTerrain(map))) { nearWater = true; break; }
                if (!nearWater) return false;
            }
            if (map.areaManager.Home[cell]) return false;
            RoofDef roof = map.roofGrid.RoofAt(cell);
            if (roof != null && !roof.isNatural) return false;
            foreach (Thing thing in cell.GetThingList(map))
                if (thing is Building_Door || thing.def.passability == Traversability.Impassable) return false;
            return true;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            pather?.StopDead();
            if (Faction != null) SetFaction(null);
            if (!movementInitialized || movementMapId != map.uniqueID || swimPosition.ToIntVec3() != Position)
                ResetMovement();
            if (!respawningAfterLoad && !ValidProvoker()) ClearProvocation();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            ClearProvocation();
            movementInitialized = false;
            base.DeSpawn(mode);
        }

        public override void PostMapInit()
        {
            // No ground path from a foreign/legacy job may resume before our first tick on a loaded deep-water cell.
            pather?.StopDead();
            base.PostMapInit();
        }

        private void ResetMovement()
        {
            swimPosition = swimGoal = Flat(Position.ToVector3Shifted());
            movementInitialized = true;
            movementMapId = Map.uniqueID;
            nextWanderTick = 0;
            ClearProvocation();
        }

        protected override void Tick()
        {
            if (Spawned && !Dead && !Downed && !Suspended)
            {
                if (CurJobDef?.defName != "RC_SulphurousFaunaIdle") StartIdle();
                pather?.StopDead();
            }
            base.Tick();
            if (!Spawned || Dead || Downed || Suspended || Settings == null) return;
            if (CurJobDef?.defName != "RC_SulphurousFaunaIdle") StartIdle();
            if (movementMapId != Map.uniqueID || swimPosition.ToIntVec3() != Position) ResetMovement();
            pather?.StopDead();
            int now = Find.TickManager.TicksGame;
            if (provoker != null && !ValidProvoker()) ClearProvocation();
            if (provoker != null)
            {
                Vector3 delta = Flat(provoker.DrawPos) - swimPosition;
                if (delta.sqrMagnitude <= Settings.retaliationRange * Settings.retaliationRange &&
                    GenSight.LineOfSight(Position, provoker.Position, Map, true))
                {
                    if (now >= nextAttackTick)
                    {
                        nextAttackTick = now + Settings.retaliationCooldown;
                        Thing victim = provoker;
                        Rotation = Rot4.FromAngleFlat(delta.AngleFlat());
                        victim.TakeDamage(new DamageInfo(Settings.stationary ? DamageDefOf.Stab : DamageDefOf.Bite,
                            Settings.retaliationDamage, 0.05f, -1f, this));
                    }
                    return;
                }
                if (!Settings.stationary) TickMovement(Flat(provoker.DrawPos), now, pursuing: true);
            }
            else if (!Settings.stationary)
            {
                if (now >= nextWanderTick || (swimGoal - swimPosition).sqrMagnitude < .12f) ChooseWanderGoal(now);
                TickMovement(swimGoal, now, pursuing: false);
            }
        }

        private bool ValidProvoker()
        {
            if (provoker == null || !Spawned || provoker.Destroyed || !provoker.Spawned || provoker.Map != Map ||
                Find.TickManager.TicksGame >= provokedUntilTick || provoker.Position.DistanceToSquared(Position) > 18 * 18 ||
                (provoker is Pawn pawn && (pawn.Dead || pawn.Downed)) || Map.areaManager.Home[provoker.Position]) return false;
            return true;
        }

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            // The idle JobDef disables vanilla fleeing, including damage dealt before the pawn's first tick.
            if (Spawned && !Dead && !Downed && CurJobDef?.defName != "RC_SulphurousFaunaIdle") StartIdle();
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (totalDamageDealt > 0 && dinfo.Def.ExternalViolenceFor(this)) RespondToAttack(dinfo.Instigator);
        }

        public void RespondToAttack(Thing attacker)
        {
            if (!Spawned || Dead || Downed || attacker == null || attacker == this || !attacker.Spawned ||
                attacker.Map != Map || (attacker is not Pawn && attacker is not Building_Turret)) return;
            provoker = attacker;
            provokedUntilTick = Find.TickManager.TicksGame + 1800;
            nextAttackTick = Math.Max(nextAttackTick, Find.TickManager.TicksGame + 30);
            nextWanderTick = 0;
            if (!ValidProvoker()) ClearProvocation();
        }

        public void ClearProvocation()
        {
            provoker = null;
            provokedUntilTick = 0;
            swimGoal = swimPosition;
        }

        private void StartIdle()
        {
            jobs?.StartJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_SulphurousFaunaIdle")), JobCondition.InterruptForced);
            pather?.StopDead();
        }

        public bool SegmentClear(Vector3 from, Vector3 to)
        {
            int steps = Math.Max(1, Mathf.CeilToInt((to - from).magnitude / .2f));
            for (int i = 1; i <= steps; i++)
            {
                Vector3 point = Vector3.Lerp(from, to, i / (float)steps);
                if (!CanOccupy(Map, point.ToIntVec3(), Settings)) return false;
                // Keep the body away from wall corners; the center alone permits diagonal clipping.
                const float clearance = .22f;
                if (!CanOccupy(Map, (point + new Vector3(clearance, 0, clearance)).ToIntVec3(), Settings) ||
                    !CanOccupy(Map, (point + new Vector3(clearance, 0, -clearance)).ToIntVec3(), Settings) ||
                    !CanOccupy(Map, (point + new Vector3(-clearance, 0, clearance)).ToIntVec3(), Settings) ||
                    !CanOccupy(Map, (point - new Vector3(clearance, 0, clearance)).ToIntVec3(), Settings)) return false;
            }
            return true;
        }

        private void TickMovement(Vector3 goal, int now, bool pursuing)
        {
            Vector3 delta = goal - swimPosition;
            if (delta.sqrMagnitude < .01f) return;
            float speed = SulphurousSeaEnvironment.AcidWater(Position.GetTerrain(Map)) ? Settings.swimSpeed : Settings.landSpeed;
            if (health.summaryHealth.SummaryHealthPercent < .65f) speed *= Settings.injuredSpeedFactor;
            speed *= Math.Max(.15f, health.capacities.GetLevel(PawnCapacityDefOf.Moving));
            float distance = Math.Min(speed / 60f, delta.magnitude);
            Vector3 direction = delta.normalized;
            Vector3 point = swimPosition + direction * distance;
            if (!SegmentClear(swimPosition, point))
            {
                if (!pursuing) nextWanderTick = now + 30;
                return;
            }
            swimPosition = point;
            if (point.ToIntVec3() != Position) Position = point.ToIntVec3();
            Rotation = Rot4.FromAngleFlat(direction.AngleFlat());
        }

        private void ChooseWanderGoal(int now)
        {
            nextWanderTick = now + Rand.Range(180, 420);
            swimGoal = swimPosition;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                float angle = Rand.Range(0f, Mathf.PI * 2f);
                Vector3 point = swimPosition + new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * Rand.Range(1.5f, 5f);
                if (!SegmentClear(swimPosition, point)) continue;
                swimGoal = point;
                return;
            }
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Dead) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            Graphic graphic = ageTracker.CurKindLifeStage.bodyGraphicData.Graphic;
            Vector2 size = graphic.drawSize;
            Vector3 position = DrawPos;
            // Custom body drawing bypasses RenderPawnAt, which normally fills
            // this data before the native zoomed-out silhouette pass.
            SetSilhouetteData(Drawer.renderer, graphic, position);
            Graphics.DrawMesh(Rotation == Rot4.West && graphic.WestFlipped ? MeshPool.plane10Flip : MeshPool.plane10,
                Matrix4x4.TRS(position, Quaternion.identity, new Vector3(size.x, 1, size.y)), graphic.MatAt(Rotation, this), 0);
        }

        public override void Kill(DamageInfo? dinfo = null, Hediff exactCulprit = null)
        {
            Map map = Map;
            IntVec3 cell = Position;
            base.Kill(dinfo, exactCulprit);
            if (!Dead || lootDropped || map == null || !cell.InBounds(map)) return;
            lootDropped = true;

            string dropDefName = def?.defName switch
            {
                "RC_AquaticUrchin" => Rand.Chance(.20f) ? "RC_UrchinStinger" : null,
                "RC_Gnasher" => Rand.Chance(.20f) ? "RC_ContaminatedBile" : null,
                _ => null
            };
            if (dropDefName == null) return;
            ThingDef dropDef = DefDatabase<ThingDef>.GetNamedSilentFail(dropDefName);
            if (dropDef == null) return;
            Thing loot = ThingMaker.MakeThing(dropDef);
            loot.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Outsider);
            if (GenPlace.TryPlaceThing(loot, cell, map, ThingPlaceMode.Near))
                loot.SetForbidden(false, false);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lootDropped, "sulphurLootDropped");
            Scribe_Values.Look(ref movementInitialized, "sulphurMovementInitialized");
            Scribe_Values.Look(ref movementMapId, "sulphurMovementMapId", -1);
            Scribe_Values.Look(ref swimPosition, "sulphurSwimPosition");
            Scribe_Values.Look(ref swimGoal, "sulphurSwimGoal");
            Scribe_Values.Look(ref nextWanderTick, "sulphurNextWanderTick");
            Scribe_Values.Look(ref provokedUntilTick, "sulphurProvokedUntilTick");
            Scribe_Values.Look(ref nextAttackTick, "sulphurNextAttackTick");
            Scribe_References.Look(ref provoker, "sulphurProvoker");
        }
        private static Vector3 Flat(Vector3 value) => new(value.x, 0f, value.z);
    }

    public sealed class JobGiver_SulphurousSeaCreature : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RC_SulphurousFaunaIdle"));
    }

    public sealed class JobDriver_SulphurousFaunaIdle : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;
        protected override IEnumerable<Toil> MakeNewToils() { yield return Toils_General.Wait(180); }
    }
}
