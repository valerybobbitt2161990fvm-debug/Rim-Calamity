using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class WallOfFleshMouth
    {
        private List<WallOfFleshTongue> tongues = new();

        private bool CanPull(Pawn pawn) => pawn is { Spawned: true, Dead: false } &&
            pawn.Map == Map && pawn.Faction == Faction.OfPlayer &&
            (pawn.Position.x + .5f - rootX) * direction < -Settings.bodyWidth * .5f - Settings.pullBehindMargin;

        internal Vector3 TongueOrigin(int slot) => slot == 0
            ? DrawPos + Vector3.right * (direction * Settings.mouthSize * .40f)
            : PartPosition(slot) + Vector3.right * (direction * Settings.eyeSize * .43f);

        private int TongueSlot(Pawn pawn)
        {
            int best = 0;
            float distance = (TongueOrigin(0) - pawn.DrawPos).sqrMagnitude;
            foreach (int slot in new[] { -1, 1 })
            {
                float next = (TongueOrigin(slot) - pawn.DrawPos).sqrMagnitude;
                if (next < distance) { distance = next; best = slot; }
            }
            return best;
        }

        internal bool FindPullLanding(Pawn pawn, int slot, out IntVec3 cell)
        {
            Vector3 origin = TongueOrigin(slot);
            IntVec3 preferred = new IntVec3(Mathf.RoundToInt(rootX + direction * Settings.pullFrontDistance),
                0, Mathf.Clamp(Mathf.RoundToInt(origin.z), 1, Map.Size.z - 2));
            return WallOfFleshPullLanding.Find(pawn, Map, preferred, rootX, direction,
                Settings.bodyWidth * .5f + 4f, out cell);
        }

        private void TickTongues()
        {
            for (int i = tongues.Count - 1; i >= 0; i--)
            {
                WallOfFleshTongue tongue = tongues[i];
                // Crossing back to the front during extension cancels this grab.
                if (!CanPull(tongue.target)) { tongues.RemoveAt(i); continue; }
                if (++tongue.age < Mathf.Max(1, Settings.pullExtendTicks)) continue;
                if (FindPullLanding(tongue.target, tongue.slot, out IntVec3 cell))
                {
                    Pawn pawn = tongue.target;
                    IntVec3 start = pawn.Position;
                    var flyer = (WallOfFleshPullFlyer)PawnFlyer.MakeFlyer(
                        DefDatabase<ThingDef>.GetNamed("RC_WofFleshPull"), pawn, cell, null, null, true);
                    if (flyer != null)
                    {
                        flyer.Configure(this, tongue.slot, cell);
                        GenSpawn.Spawn(flyer, start, Map);
                    }
                }
                tongues.RemoveAt(i);
            }
            if (age % Mathf.Max(1, Settings.pullScanInterval) != 0) return;
            // Includes player animals/mechs as well as colonists; wild animals and enemies are excluded.
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
                if (CanPull(pawn) && !tongues.Any(t => t.target == pawn))
                {
                    int slot = TongueSlot(pawn);
                    if (FindPullLanding(pawn, slot, out _))
                        tongues.Add(new WallOfFleshTongue { target = pawn, slot = slot });
                }
        }

        private void DrawTongues()
        {
            foreach (WallOfFleshTongue tongue in tongues)
            {
                if (tongue.target is not { Spawned: true } || tongue.target.Map != Map) continue;
                Vector3 origin = TongueOrigin(tongue.slot);
                float t = Mathf.Clamp01(tongue.age / (float)Mathf.Max(1, Settings.pullExtendTicks));
                WallOfFleshDrawing.DrawTendon(origin, Vector3.Lerp(origin, tongue.target.DrawPos, t * t * (3f - 2f * t)), age, Map, .18f);
            }
        }

        private void ReleaseTongues()
        {
            tongues.Clear();
            if (Map == null) return;
            // A flyer owns a real pawn. Let it finish landing, never destroy it with boss projectiles.
            foreach (var flyer in Map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("RC_WofFleshPull")).OfType<WallOfFleshPullFlyer>())
                if (flyer.Owner == this) flyer.ReleaseOwner();
        }

        private void ExposeTongues()
        {
            Scribe_Collections.Look(ref tongues, "wofTongues", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) tongues ??= new();
        }
    }

    public sealed class WallOfFleshTongue : IExposable
    {
        public Pawn target;
        public int slot, age;
        public void ExposeData()
        {
            Scribe_References.Look(ref target, "target");
            Scribe_Values.Look(ref slot, "slot");
            Scribe_Values.Look(ref age, "age");
        }
    }

    internal static class WallOfFleshPullLanding
    {
        internal static bool Safe(Pawn pawn, Map map, IntVec3 cell, float wallX, int direction, float clearance)
        {
            if (pawn == null || map == null || !cell.InBounds(map) ||
                (cell.x + .5f - wallX) * direction < clearance || !cell.Standable(map) || !cell.WalkableBy(map, pawn)) return false;
            TerrainDef terrain = cell.GetTerrain(map);
            if (terrain == null || terrain.passability == Traversability.Impassable ||
                terrain.defName is "RC_UnderworldLava" or "RC_BrimstoneLava" or "RC_SkyIslandVoid") return false;
            if (cell.GetEdifice(map) is Building_Door door && !door.Open) return false;
            return !cell.GetThingList(map).Any(t => t is Fire || t is Pawn other && other != pawn);
        }

        internal static bool Find(Pawn pawn, Map map, IntVec3 preferred, float wallX, int direction, float clearance, out IntVec3 result)
        {
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(preferred, 14f, true))
                if (Safe(pawn, map, cell, wallX, direction, clearance)) { result = cell; return true; }
            // Unusual player construction can block the entire preferred area. Never land inside it.
            result = IntVec3.Invalid;
            int best = int.MaxValue;
            foreach (IntVec3 cell in map.AllCells)
            {
                int distance = (cell - preferred).LengthHorizontalSquared;
                if (distance >= best || !Safe(pawn, map, cell, wallX, direction, clearance)) continue;
                best = distance; result = cell;
            }
            return result.IsValid;
        }
    }

    // Native saved pawn ownership preserves jobs, drafting, carried items and smooth drawing.
    public sealed class WallOfFleshPullFlyer : PawnFlyer
    {
        private static readonly AccessTools.FieldRef<PawnFlyer, IntVec3> Destination =
            AccessTools.FieldRefAccess<PawnFlyer, IntVec3>("destCell");
        private WallOfFleshMouth owner;
        private int slot, direction = 1, travelTicks = 30;
        private float wallX, clearance;
        private IntVec3 requested;
        public WallOfFleshMouth Owner => owner;

        internal void Configure(WallOfFleshMouth wall, int originSlot, IntVec3 destination)
        {
            owner = wall; slot = originSlot; requested = destination;
            wallX = wall.Root.x; direction = wall.Direction;
            clearance = wall.Settings.bodyWidth * .5f + 4f;
            travelTicks = Mathf.Max(1, wall.Settings.pullTravelTicks);
        }

        internal void ReleaseOwner() => owner = null;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!respawningAfterLoad) ticksFlightTime = travelTicks;
        }

        protected override void TickInterval(int delta)
        {
            if (owner is { Spawned: true, Dead: false } && owner.Map == Map) wallX = owner.Root.x;
            if (FlyingPawn != null && !WallOfFleshPullLanding.Safe(FlyingPawn, Map, Destination(this), wallX, direction, clearance))
            {
                if (WallOfFleshPullLanding.Find(FlyingPawn, Map, requested, wallX, direction, clearance, out IntVec3 cell)) Destination(this) = cell;
                else return; // Keep the held pawn safe if every legal landing is temporarily blocked.
            }
            base.TickInterval(delta);
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            base.DynamicDrawPhaseAt(phase, drawLoc, flip);
            if (phase == DrawPhase.Draw && Spawned && owner is { Spawned: true, Dead: false } && owner.Map == Map)
                WallOfFleshDrawing.DrawTendon(owner.TongueOrigin(slot), DrawPos, owner.Age, Map, .18f);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref owner, "wofPullOwner");
            Scribe_Values.Look(ref slot, "wofPullSlot");
            Scribe_Values.Look(ref direction, "wofPullDirection", 1);
            Scribe_Values.Look(ref travelTicks, "wofPullTravelTicks", 30);
            Scribe_Values.Look(ref wallX, "wofPullWallX");
            Scribe_Values.Look(ref clearance, "wofPullClearance");
            Scribe_Values.Look(ref requested, "wofPullRequested");
        }
    }

    public sealed class WallOfFleshPullWorker : PawnFlyerWorker
    {
        public WallOfFleshPullWorker(PawnFlyerProperties properties) : base(properties) { }
        public override float AdjustedProgress(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }
        public override float GetHeight(float t) => 0f;
    }
}
