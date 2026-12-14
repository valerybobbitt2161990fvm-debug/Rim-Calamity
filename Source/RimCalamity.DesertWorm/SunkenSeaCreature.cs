using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public static class SunkenSeaCreatureCatalog
    {
        public static readonly string[] KindNames = {
            "RC_GhostBell", "RC_PrismBack", "RC_EutrophicRay",
            "RC_SeaMinnow", "RC_BabyGhostBell", "RC_SeaFloaty"
        };

        // Share this with the one-time map population pass. Neither deep water,
        // lab interiors nor rock walls are traversable, even during a ray dash.
        public static bool CanSwim(Map map, IntVec3 cell)
        {
            if (map == null || !cell.InBounds(map)) return false;
            TerrainDef terrain = cell.GetTerrain(map);
            if (terrain == null || terrain.passability == Traversability.Impassable) return false;
            string name = terrain.defName;
            if (name != "RC_SeaBed" && name != "RC_SeaSand" &&
                name != "RC_SeaShallows" && name != "RC_SeaRockFloor") return false;
            RoofDef roof = map.roofGrid.RoofAt(cell);
            if (roof != null && !roof.isNatural) return false;
            foreach (Thing thing in cell.GetThingList(map))
                if (thing.def.passability == Traversability.Impassable || thing is Building_Door) return false;
            return true;
        }

        public static bool IsHarmlessKind(string kind) => kind == "RC_SeaMinnow" ||
            kind == "RC_BabyGhostBell" || kind == "RC_SeaFloaty";
    }

    // Native Pawn damage, corpses, injuries and save lifecycle; deliberately no
    // old-god extension, boss health pool, hidden pawn or custom injury interception.
    public sealed class SunkenSeaCreature : Pawn
    {
        private Vector3 swimPosition, swimGoal, heading = Vector3.forward, chargeHeading;
        private bool swimInitialized;
        private bool summonerLootRolled;
        private int nextWanderTick, aggroUntilTick, fleeUntilTick, chargeStartTick, nextChargeTick;
        private byte chargeState; // 0 swimming, 1 visible anticipation, 2 committed dash
        private Thing provoker;
        private Dictionary<int, int> contactCooldowns = new();
        private readonly List<Pawn> contacts = new();
        private readonly List<int> expiredContacts = new();
        public const int ContactCooldownTicks = 120;
        public const int RayAnticipationTicks = 48;
        public const int RayDashTicks = 28;
        public const float RayDashSpeed = 18f;
        public bool IsRay => kindDef?.defName == "RC_EutrophicRay";
        public bool IsAggressive => IsRay && aggroUntilTick > (Find.TickManager?.TicksGame ?? 0);
        public bool IsWindingUp => chargeState == 1;
        private string Kind => kindDef?.defName;
        private float SwimSpeed => Kind == "RC_SeaMinnow" ? 2.1f :
            Kind == "RC_EutrophicRay" ? 1.65f : Kind == "RC_PrismBack" ? 0.65f : 0.85f;
        private float Clearance => Kind == "RC_PrismBack" || IsRay ? 0.35f : 0.12f;

        public override Vector3 DrawPos => Spawned && swimInitialized && !Dead
            ? new Vector3(swimPosition.x, AltitudeLayer.Pawn.AltitudeFor(), swimPosition.z)
            : base.DrawPos;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!swimInitialized || (Flat(Position.ToVector3Shifted()) - swimPosition).sqrMagnitude > 9f)
            {
                swimPosition = Flat(Position.ToVector3Shifted());
                swimGoal = swimPosition;
                swimInitialized = true;
            }
            if (!respawningAfterLoad)
            {
                heading = RandomHeading();
                nextWanderTick = Find.TickManager.TicksGame + Rand.Range(1, 90);
            }
            // Neutral means ordinary drafted pawns do not acquire the wildlife as
            // hostiles. Only a provoked adult ray joins the hostile insect faction.
            SetEcologicalFaction(IsAggressive);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead || Downed || Suspended) return;
            int now = Find.TickManager.TicksGame;
            if ((Flat(Position.ToVector3Shifted()) - swimPosition).sqrMagnitude > 9f)
                swimPosition = Flat(Position.ToVector3Shifted()); // external teleport/editor
            if (IsRay && aggroUntilTick != 0 && now >= aggroUntilTick)
            {
                aggroUntilTick = 0;
                chargeState = 0;
                provoker = null;
                SetEcologicalFaction(false);
            }
            if (!TickRay(now)) TickSwim(now);
            if (this.IsHashIntervalTick(10)) ApplyContactDamage(now);
            if (this.IsHashIntervalTick(600))
            {
                expiredContacts.Clear();
                foreach (var item in contactCooldowns) if (item.Value <= now) expiredContacts.Add(item.Key);
                foreach (int id in expiredContacts) contactCooldowns.Remove(id);
            }
        }

        private void SetEcologicalFaction(bool aggressive)
        {
            Faction desired = aggressive ? Faction.OfInsects : null;
            if (Faction != desired) SetFaction(desired);
        }

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Spawned || Dead || totalDamageDealt <= 0f || dinfo.Instigator == null) return;
            RespondToAttack(dinfo.Instigator, Find.TickManager.TicksGame);
        }

        internal void RespondToAttack(Thing attacker, int now)
        {
            if (IsRay)
            {
                provoker = attacker;
                aggroUntilTick = now + 2700;
                SetEcologicalFaction(true);
                nextChargeTick = Math.Max(nextChargeTick, now + 15);
            }
            else if (Kind == "RC_SeaFloaty" || Kind == "RC_SeaMinnow" || Kind == "RC_BabyGhostBell")
            {
                provoker = attacker;
                fleeUntilTick = now + 360;
                nextWanderTick = 0;
            }
            // Ghost Bell and Prism-Back never retaliate or become manhunters.
        }

        private bool TickRay(int now)
        {
            if (!IsAggressive) return false;
            if (chargeState == 1)
            {
                if (now - chargeStartTick >= RayAnticipationTicks)
                {
                    chargeState = 2;
                    chargeStartTick = now;
                }
                return true;
            }
            if (chargeState == 2)
            {
                if (now - chargeStartTick >= RayDashTicks || !MoveAlong(chargeHeading, RayDashSpeed / 60f))
                {
                    chargeState = 0;
                    nextChargeTick = now + 150;
                    nextWanderTick = 0;
                }
                return true;
            }
            if (now < nextChargeTick || provoker == null || !provoker.Spawned || provoker.Map != Map ||
                provoker.Destroyed || provoker is Pawn victim && (victim.Dead || victim.Downed)) return false;
            Vector3 difference = Flat(provoker.DrawPos) - swimPosition;
            float distance = difference.magnitude;
            if (distance > 16f || distance < 0.1f) return false;
            Vector3 aim = difference / distance;
            // A solid divider prevents a charge from starting. No through-wall targeting.
            if (!SegmentClear(swimPosition, swimPosition + aim * Math.Min(distance, 8.4f))) return false;
            chargeHeading = aim;
            heading = aim;
            chargeState = 1;
            chargeStartTick = now;
            return true;
        }

        private void TickSwim(int now)
        {
            bool fleeing = now < fleeUntilTick && provoker != null && provoker.Spawned && provoker.Map == Map;
            if (now >= nextWanderTick || (swimGoal - swimPosition).sqrMagnitude < 0.16f)
                ChooseSwimGoal(now, fleeing);
            Vector3 delta = swimGoal - swimPosition;
            if (delta.sqrMagnitude < 0.01f) return;
            float speed = SwimSpeed * (fleeing ? 2.8f : 1f);
            Vector3 direction = delta.normalized;
            heading = Vector3.RotateTowards(heading, direction, 0.07f, 0f).normalized;
            if (!MoveAlong(heading, Math.Min(speed / 60f, delta.magnitude))) nextWanderTick = 0;
        }

        private void ChooseSwimGoal(int now, bool fleeing)
        {
            nextWanderTick = now + Rand.Range(150, 360);
            swimGoal = swimPosition;
            for (int attempt = 0; attempt < 14; attempt++)
            {
                Vector3 direction = RandomHeading();
                if (fleeing)
                {
                    Vector3 away = (swimPosition - Flat(provoker.DrawPos)).normalized;
                    direction = (away * 2f + direction).normalized;
                }
                Vector3 point = swimPosition + direction * Rand.Range(2f, 7f);
                if (!SegmentClear(swimPosition, point)) continue;
                swimGoal = point;
                return;
            }
            nextWanderTick = now + 90; // bounded retries in narrow cavities
        }

        private bool MoveAlong(Vector3 direction, float distance)
        {
            Vector3 point = swimPosition + direction * distance;
            if (!SegmentClear(swimPosition, point)) return false;
            swimPosition = point;
            IntVec3 cell = point.ToIntVec3();
            if (cell != Position) Position = cell; // native thing grid/attack target location
            if (direction.sqrMagnitude > 0.01f) Rotation = Rot4.FromAngleFlat(direction.AngleFlat());
            return true;
        }

        internal bool SegmentClear(Vector3 from, Vector3 to)
        {
            int steps = Math.Max(1, Mathf.CeilToInt((to - from).magnitude / 0.25f));
            for (int i = 1; i <= steps; i++)
            {
                Vector3 p = Vector3.Lerp(from, to, i / (float)steps);
                if (!SunkenSeaCreatureCatalog.CanSwim(Map, p.ToIntVec3()) ||
                    !SunkenSeaCreatureCatalog.CanSwim(Map, (p + new Vector3(Clearance, 0, Clearance)).ToIntVec3()) ||
                    !SunkenSeaCreatureCatalog.CanSwim(Map, (p + new Vector3(-Clearance, 0, Clearance)).ToIntVec3()) ||
                    !SunkenSeaCreatureCatalog.CanSwim(Map, (p + new Vector3(Clearance, 0, -Clearance)).ToIntVec3()) ||
                    !SunkenSeaCreatureCatalog.CanSwim(Map, (p - new Vector3(Clearance, 0, Clearance)).ToIntVec3())) return false;
            }
            return true;
        }

        public static float ContactDamageFor(string kind, bool rayDashing) => kind == "RC_GhostBell" ? 4f :
            kind == "RC_PrismBack" ? 5f : kind == "RC_EutrophicRay" && rayDashing ? 9f : 0f;

        private void ApplyContactDamage(int now)
        {
            float damage = ContactDamageFor(Kind, chargeState == 2);
            if (damage <= 0f) return;
            float radius = Kind == "RC_PrismBack" ? 0.8f : IsRay ? 0.9f : 1.05f;
            contacts.Clear();
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (pawn == this || pawn.Dead || pawn.Downed || pawn.Faction != Faction.OfPlayer) continue;
                if (contactCooldowns.TryGetValue(pawn.thingIDNumber, out int next) && now < next) continue;
                if ((Flat(pawn.DrawPos) - swimPosition).sqrMagnitude > radius * radius) continue;
                if (!GenSight.LineOfSight(Position, pawn.Position, Map)) continue;
                contacts.Add(pawn);
            }
            foreach (Pawn pawn in contacts)
            {
                if (!Spawned || Dead) break;
                if (!pawn.Spawned || pawn.Dead || pawn.Map != Map) continue;
                contactCooldowns[pawn.thingIDNumber] = now + ContactCooldownTicks;
                DamageDef damageDef = DamageDefOf.Stab;
                // EMP does not injure ordinary flesh; use a dedicated electrical Burn
                // worker so the quoted four damage actually applies to colonists.
                if (Kind == "RC_GhostBell") damageDef = DefDatabase<DamageDef>.GetNamed("RC_GhostBellShock");
                pawn.TakeDamage(new DamageInfo(damageDef, damage, 0f, -1f, this));
            }
            contacts.Clear();
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (phase != DrawPhase.Draw) return;
            Graphic graphic = kindDef?.lifeStages?[0]?.bodyGraphicData?.Graphic;
            if (graphic == null) return;
            Vector2 size = graphic.drawSize;
            Vector3 point = Spawned && !Dead ? DrawPos : drawLoc;
            bool floating = Kind != "RC_PrismBack";
            float time = (Find.TickManager?.TicksGame ?? 0) + thingIDNumber * 11;
            if (floating && !Dead) point.z += Mathf.Sin(time * 0.035f) * 0.07f;
            float anticipation = IsWindingUp ? 1f + Mathf.Sin(time * 0.65f) * 0.055f : 1f;
            size *= anticipation;
            float angle = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(point, Quaternion.Euler(0, angle, 0), new Vector3(size.x, 1f, size.y)),
                graphic.MatSingle, 0, null, 0);
            if (IsWindingUp && Spawned)
            {
                Vector3 end = point + chargeHeading * 7f;
                GenDraw.DrawLineBetween(point, end, SimpleColor.Cyan, 0.12f);
            }
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Dead || Destroyed) return;
            Map map = Map;
            IntVec3 cell = Position;
            base.Kill(dinfo, exactCulprit);
            if (!Dead || summonerLootRolled || map == null) return;
            summonerLootRolled = true;
            SummonerAccessoryLoot.DropGhostBellLoot(this, map, cell);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref summonerLootRolled, "rcSummonerLootRolled");
            Scribe_Values.Look(ref swimInitialized, "seaSwimInitialized");
            Scribe_Values.Look(ref swimPosition, "seaSwimPosition");
            Scribe_Values.Look(ref swimGoal, "seaSwimGoal");
            Scribe_Values.Look(ref heading, "seaSwimHeading", Vector3.forward);
            Scribe_Values.Look(ref chargeHeading, "seaChargeHeading");
            Scribe_Values.Look(ref nextWanderTick, "seaNextWanderTick");
            Scribe_Values.Look(ref aggroUntilTick, "seaAggroUntilTick");
            Scribe_Values.Look(ref fleeUntilTick, "seaFleeUntilTick");
            Scribe_Values.Look(ref chargeState, "seaChargeState");
            Scribe_Values.Look(ref chargeStartTick, "seaChargeStartTick");
            Scribe_Values.Look(ref nextChargeTick, "seaNextChargeTick");
            Scribe_References.Look(ref provoker, "seaProvoker");
            Scribe_Collections.Look(ref contactCooldowns, "seaContactCooldowns", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) contactCooldowns ??= new();
        }

        private static Vector3 Flat(Vector3 value) => new(value.x, 0f, value.z);
        private static Vector3 RandomHeading()
        {
            float angle = Rand.Range(0f, Mathf.PI * 2f);
            return new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
        }
    }

    public sealed class JobGiver_SunkenSeaCreature : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn) => JobMaker.MakeJob(JobDefOf.Wait, 180);
    }
}
