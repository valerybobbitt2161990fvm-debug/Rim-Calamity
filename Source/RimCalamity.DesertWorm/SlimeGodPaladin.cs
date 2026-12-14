using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class SlimeGodBodySettings : DefModExtension
    {
        public float health;
        public float impactDamage;
        public float drawSize;
        public bool red;
        public bool split;
        public bool minion;
    }

    public enum SlimeGodMotion { Resting, Crouch, Leaping, CastingSpears }

    public class Thing_SlimeGodPaladin : RoyalSlimePawn
    {
        public const float SplitHealthFraction = .50f;
        public const float CrimsonMinionHealthInterval = .15f;
        public const float EbonianMinionHealthInterval = .20f;
        public const float FullSlamRange = 42f;
        public const float SplitSlamRange = 26f;
        public const int SpearCastDuration = 90;
        public Thing_SlimeGodCore core;
        private SlimeGodMotion motion;
        private Vector3 origin, landing;
        private int phaseStart, duration, nextAction, hops, nextMinion = 1;
        private bool slam;
        private bool spearsReady;
        private bool equalHealthPools;
        private Pawn preferredTarget;
        private Vector3 attackDirection;
        private float remainingHealthAdjustment;
        private HashSet<int> hitDuringHop = new();
        private SlimeGodBodySettings Body => def.GetModExtension<SlimeGodBodySettings>();
        public bool IsRed => Body.red;
        public bool IsSplit => Body.split;
        public bool IsMinion => Body.minion;
        protected override float BaseBossHealth => Body.health;
        internal float BodyWidth => Body.drawSize;
        internal Pawn PreferredTarget => preferredTarget;

        public static Thing_SlimeGodPaladin Spawn(Thing_SlimeGodCore core, IntVec3 cell, bool red, bool split = false)
        {
            string name = (split ? "RC_Split" : "RC_") + (red ? "CrimulanPaladin" : "EbonianPaladin");
            return SpawnMember(core, cell, name, 0f);
        }

        private static Thing_SlimeGodPaladin SpawnMember(Thing_SlimeGodCore core, IntVec3 cell, string name, float lostHealth)
        {
            if (core?.Map == null || !Walkable(cell, core.Map)) return null;
            var kind = DefDatabase<PawnKindDef>.GetNamed(name + "Kind");
            var pawn = (Thing_SlimeGodPaladin)PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
            pawn.core = core;
            pawn.SetEncounterDifficulty(core.EncounterDifficulty);
            pawn.remainingHealthAdjustment = lostHealth;
            GenSpawn.Spawn(pawn, cell, core.Map);
            return pawn;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            // Capture the old pool before RoyalSlimePawn clamps it to the new maximum.
            float previousHealth = CurrentBossHealth;
            base.SpawnSetup(map, respawningAfterLoad);
            if (respawningAfterLoad && !equalHealthPools && !IsMinion)
            {
                float oldMax = (IsRed ? 780f : 840f) * (IsSplit ? .25f : 1f);
                float scaledHealth = Mathf.Clamp01(previousHealth / oldMax) * MaxBossHealth;
                ReceiveBossDamage(CurrentBossHealth - scaledHealth);
            }
            equalHealthPools = true;
            if (respawningAfterLoad) return;
            nextAction = Now + Rand.RangeInclusive(25, 65);
            if (remainingHealthAdjustment > 0) ReceiveBossDamage(remainingHealthAdjustment);
            remainingHealthAdjustment = 0;
        }

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (!IsMinion && IsRed && core?.Spawned == true && !OppositeColorAlive()) dinfo.SetAmount(dinfo.Amount * .84f);
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (Spawned && !Dead && core?.Spawned == true && !IsMinion) ShedSlimes();
        }

        private bool OppositeColorAlive()
        {
            foreach (var pawn in Map.mapPawns.AllPawnsSpawned)
                if (pawn is Thing_SlimeGodPaladin p && !p.IsMinion && p.core == core && !p.Dead && p.IsRed != IsRed) return true;
            return false;
        }

        private void ShedSlimes()
        {
            // 普通难度血量降低时不脱落小史莱姆；复仇与死亡难度正常分裂出小史莱姆
            if (EncounterDifficulty != RCBossDifficulty.Normal)
            {
                float lostFraction = 1f - CurrentBossHealth / MaxBossHealth;
                float interval = IsRed ? CrimsonMinionHealthInterval : EbonianMinionHealthInterval;
                while (lostFraction >= nextMinion * interval)
                {
                    nextMinion++;
                    int count = IsRed ? 1 : Rand.RangeInclusive(1, 2);
                    for (int i = 0; i < count; i++)
                    {
                        IntVec3 near = Position + GenAdj.AdjacentCells.RandomElement();
                        IntVec3 cell = FindLanding(near, Map, 2);
                        if (cell.IsValid)
                            SpawnMember(core, cell, IsRed ? "RC_CrimulanSlimeSpawn" : "RC_EbonianSlimeSpawn", 0f);
                    }
                }
            }

            if (IsSplit || CurrentBossHealth > MaxBossHealth * SplitHealthFraction || CurrentBossHealth <= 0) return;
            string kind = IsRed ? "RC_SplitCrimulanPaladin" : "RC_SplitEbonianPaladin";
            IntVec3 left = FindLanding(Position + IntVec3.West * 2, Map, 4);
            IntVec3 right = FindLanding(Position + IntVec3.East * 2, Map, 4);
            if (!left.IsValid || !right.IsValid) return;
            float adjustment = Mathf.Max(0f, MaxBossHealth * .25f - CurrentBossHealth * .5f);
            SpawnMember(core, left, kind, adjustment);
            SpawnMember(core, right, kind, adjustment);
            FleckMaker.ThrowDustPuff(Position.ToVector3Shifted(), Map, 1.8f);
            Destroy(DestroyMode.Vanish);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead) return;
            if (core?.Spawned != true || core.Map != Map) { Destroy(); return; }
            if (CurrentBossHealth <= 0) { Kill(null); return; }
            pather?.StopDead();
            if (core.Controls(this)) return;
            if (motion == SlimeGodMotion.Resting)
            {
                if (Now >= nextAction)
                {
                    if (!IsMinion) ShedSlimes();
                    if (Spawned) BeginMove();
                }
                return;
            }
            int age = Now - phaseStart;
            if (motion == SlimeGodMotion.CastingSpears)
            {
                if (age >= duration)
                {
                    Rest(32);
                    core.RecordSkill(this);
                }
                return;
            }
            if (motion == SlimeGodMotion.Crouch)
            {
                if (age >= duration)
                {
                    motion = SlimeGodMotion.Leaping;
                    phaseStart = Now;
                    duration = slam ? 66 : (IsMinion ? 23 : 38);
                }
                return;
            }
            Vector3 point = Vector3.Lerp(origin, landing, Mathf.Clamp01(age / (float)duration));
            if (!point.ToIntVec3().InBounds(Map)) { Rest(30); return; }
            // Slams rise above obstacles. Ground hops stop at the last passable cell.
            if (!slam && !Walkable(point.ToIntVec3(), Map)) { Rest(22); return; }
            if (slam && age >= duration && !Walkable(landing.ToIntVec3(), Map))
            {
                IntVec3 clear = FindLanding(point.ToIntVec3(), Map, 5);
                if (!clear.IsValid) clear = FindLanding(origin.ToIntVec3(), Map, 5);
                if (clear.IsValid) MoveGround(clear.ToVector3Shifted());
                Rest(30);
                return;
            }
            bool reachedNewCell = point.ToIntVec3() != Position;
            if (Walkable(point.ToIntVec3(), Map)) MoveGround(point);
            if (!slam && (reachedNewCell || age == 1))
                ImpactPawns(point, IsMinion ? .85f : 1.35f,
                    Body.impactDamage * .68f, hitDuringHop);
            if (age < duration) return;
            float radius = IsMinion ? 1.15f : slam ? (IsSplit ? 1.65f : 2.30f) : 1.55f;
            ImpactPawns(landing, radius, Body.impactDamage * (slam ? 1f : .68f), hitDuringHop);
            Rest(IsMinion ? 53 : slam ? 65 : 33);
            if (slam)
            {
                FleckMaker.ThrowDustPuff(landing, Map, IsSplit ? 1.5f : 2.7f);
                SlimeGodGlobs.Slam(this, attackDirection);
                if (!OppositeColorAlive())
                {
                    if (preferredTarget?.Map == Map && preferredTarget.Position.DistanceToSquared(Position) <= 26 * 26)
                        SlimeGodGlobs.FireAimed(this, preferredTarget, IsRed);
                }
                spearsReady = EncounterDifficulty != RCBossDifficulty.Normal;
                core.RecordSkill(this);
            }
        }

        private Pawn ChooseTarget()
        {
            Pawn best = null;
            int bestClaims = int.MaxValue, bestOppositeClaims = int.MaxValue, bestDistance = int.MaxValue;
            foreach (Pawn candidate in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (candidate.Dead || candidate.Downed || !this.HostileTo(candidate)) continue;
                int claims = 0, oppositeClaims = 0;
                if (!IsMinion)
                {
                    foreach (Pawn p in Map.mapPawns.AllPawnsSpawned)
                    {
                        if (p is not Thing_SlimeGodPaladin other || other == this || other.core != core ||
                            other.IsMinion || other.Dead || other.preferredTarget != candidate) continue;
                        claims++;
                        if (other.IsRed != IsRed) oppositeClaims++;
                    }
                }
                int distance = candidate.Position.DistanceToSquared(Position);
                if (claims > bestClaims || (claims == bestClaims && oppositeClaims > bestOppositeClaims) ||
                    (claims == bestClaims && oppositeClaims == bestOppositeClaims && distance >= bestDistance)) continue;
                best = candidate;
                bestClaims = claims;
                bestOppositeClaims = oppositeClaims;
                bestDistance = distance;
            }
            return best;
        }

        private void BeginMove()
        {
            preferredTarget = ChooseTarget();
            if (preferredTarget == null) { nextAction = Now + 50; return; }
            if (spearsReady && EncounterDifficulty != RCBossDifficulty.Normal)
            {
                spearsReady = false;
                if (SlimeGodSpears.Cast(this, preferredTarget))
                {
                    motion = SlimeGodMotion.CastingSpears;
                    slam = false;
                    duration = SpearCastDuration;
                    phaseStart = Now;
                    return;
                }
            }
            Vector3 start = Position.ToVector3Shifted(), targetPos = preferredTarget.Position.ToVector3Shifted();
            Vector3 offset = (targetPos - start).Yto0();
            attackDirection = offset.sqrMagnitude > .01f ? offset.normalized : Vector3.forward;
            slam = !IsMinion && (hops >= (IsRed ? 3 : 2) || offset.magnitude > 30f);
            float step = slam ? (IsSplit ? SplitSlamRange : FullSlamRange) : IsMinion ? 3.5f : IsRed ? 10f : 8.5f;
            Vector3 ground = start + Vector3.ClampMagnitude(offset, step);
            IntVec3 end = FindLanding(ground.ToIntVec3(), Map, 3);
            if (!end.IsValid) { nextAction = Now + 25; return; }
            if (!IsMinion && !IsRed && !slam && hops == 1 && GenSight.LineOfSight(Position, preferredTarget.Position, Map, true))
                SlimeGodGlobs.Shotgun(this, preferredTarget);
            if (slam) hops = 0;
            else ++hops;
            hitDuringHop.Clear();
            origin = start;
            landing = end.ToVector3Shifted();
            motion = SlimeGodMotion.Crouch;
            phaseStart = Now;
            duration = slam ? 50 : (IsMinion ? 9 : 23);
        }

        private void Rest(int ticks)
        {
            motion = SlimeGodMotion.Resting;
            nextAction = Now + ticks;
        }

        internal void InterruptForCombo()
        {
            preferredTarget = null;
            motion = SlimeGodMotion.Resting;
            slam = false;
            hitDuringHop.Clear();
            pather?.StopDead();
        }

        internal void ResumeAfterCombo() => Rest(45);

        internal void GetRecallPose(out Vector3 ground, out float lift)
        {
            ground = Position.ToVector3Shifted();
            lift = 0f;
            if (motion != SlimeGodMotion.Leaping || duration <= 0) return;
            float t = Mathf.Clamp01((Now - phaseStart) / (float)duration);
            ground = Vector3.Lerp(origin, landing, t);
            lift = Mathf.Sin(t * Mathf.PI) * (slam ? 3f : 1f);
        }

        internal void PlaceForCombo(Vector3 point)
        {
            if (point.ToIntVec3().InBounds(Map)) MoveGround(point);
        }

        internal void HitCombo(Vector3 point, HashSet<int> hitIds) =>
            ImpactPawns(point, BodyWidth * .5f, Body.impactDamage, hitIds);

        private static bool Walkable(IntVec3 cell, Map map) =>
            cell.InBounds(map) && !cell.CloseToEdge(map, 1) && cell.Walkable(map) &&
            (cell.GetEdifice(map) is not Building b || (b.def.passability != Traversability.Impassable && b is not Building_Door { Open: false }));

        internal static IntVec3 FindLanding(IntVec3 desired, Map map, int radius)
        {
            foreach (var candidate in GenRadial.RadialCellsAround(desired, radius, true))
                if (Walkable(candidate, map)) return candidate;
            return IntVec3.Invalid;
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            float t = duration > 0 ? Mathf.Clamp01((Now - phaseStart) / (float)duration) : 0;
            bool controlled = core?.Spawned == true && core.Controls(this);
            bool jumping = motion == SlimeGodMotion.Leaping;
            Vector3 ground = controlled ? core.ComboGround(this) : jumping ? Vector3.Lerp(origin, landing, t) : Position.ToVector3Shifted();
            Vector2 warp = controlled ? core.WarpScale(this, Now) : Vector2.one;
            if (warp.x <= .002f) return;
            if (controlled) ground += core.WarpDrawOffset(this, Now);
            ground.y = AltitudeLayer.Shadows.AltitudeFor() + .02f;
            float size = Body.drawSize;
            SlimeDrawing.Draw(ground, SlimeGodInk.SoftShadow, size * .85f * warp.x, size * .38f * warp.x);
            if (slam && motion != SlimeGodMotion.Resting && landing.ToIntVec3().InBounds(Map) && !landing.ToIntVec3().Fogged(Map))
            {
                Vector3 warning = landing;
                warning.y = AltitudeLayer.MetaOverlays.AltitudeFor();
                SlimeDrawing.DrawDisc(warning, IsSplit ? 1.65f : 2.30f, IsRed ? SlimeGodInk.RedWarning : SlimeGodInk.PurpleWarning);
            }
            float lift = controlled ? core.ComboLift(this) : jumping ? Mathf.Sin(t * Mathf.PI) * (slam ? 3.0f : IsMinion ? .4f : 1.0f) : 0;
            ground.y = AltitudeLayer.Pawn.AltitudeFor() + .04f;
            ground.z += lift;
            float squash = motion == SlimeGodMotion.Crouch ? .16f * t : -.04f * lift;
            var graphic = kindDef.lifeStages[0].bodyGraphicData.Graphic;
            SlimeDrawing.Draw(ground + Vector3.up * .006f, graphic.MatSingle,
                size * (1 + squash) * warp.x, size * (1 - squash) * warp.y);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref core, "slimeGodCore");
            Scribe_References.Look(ref preferredTarget, "slimeGodPreferredTarget");
            Scribe_Values.Look(ref spearsReady, "slimeGodSpearsReady");
            Scribe_Values.Look(ref equalHealthPools, "slimeGodEqualHealthPools");
            Scribe_Values.Look(ref motion, "slimeGodMotion");
            Scribe_Values.Look(ref origin, "slimeGodOrigin");
            Scribe_Values.Look(ref landing, "slimeGodLanding");
            Scribe_Values.Look(ref phaseStart, "slimeGodPhaseStart");
            Scribe_Values.Look(ref duration, "slimeGodDuration");
            Scribe_Values.Look(ref nextAction, "slimeGodNextAction");
            Scribe_Values.Look(ref hops, "slimeGodHops");
            Scribe_Values.Look(ref nextMinion, "slimeGodNextMinion", 1);
            Scribe_Values.Look(ref slam, "slimeGodSlam");
            Scribe_Values.Look(ref attackDirection, "slimeGodAttackDirection");
            Scribe_Collections.Look(ref hitDuringHop, "slimeGodHopHits", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) hitDuringHop ??= new();
        }
    }

    [StaticConstructorOnStartup]
    internal static class SlimeGodInk
    {
        internal static readonly Material SoftShadow = MaterialPool.MatFrom("Things/Mote/DustPuff",
            ShaderDatabase.Transparent, new Color(.055f, .035f, .07f, .34f));
        internal static readonly Material RedWarning = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.95f, .10f, .16f, .25f));
        internal static readonly Material PurpleWarning = SolidColorMaterials.SimpleSolidColorMaterial(new Color(.65f, .14f, .85f, .26f));
    }
}
