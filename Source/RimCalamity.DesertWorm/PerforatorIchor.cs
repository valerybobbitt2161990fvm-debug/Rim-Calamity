using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class PerforatorIchorGlob : EvilBrainIchorBolt
    {
        private Faction sourceFaction;

        internal void LaunchSpray(Pawn shooter, Vector3 start, IntVec3 end)
        {
            sourceFaction = shooter.Faction;
            applyIchor = BossDifficultyRules.DifficultyOf(shooter) != RCBossDifficulty.Normal;
            var target = new LocalTargetInfo(end);
            Launch(shooter, start, target, target, ProjectileHitFlags.NonTargetWorld, true);
        }

        protected override void ImpactSomething()
        {
            // The glob can cross pawns while airborne. Check for direct hits
            // when it reaches the landing cell.
            HitFlags |= ProjectileHitFlags.NonTargetPawns;
            base.ImpactSomething();
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            IntVec3 cell = blockedByShield || map == null || sourceFaction == null
                ? IntVec3.Invalid : LandingCell(hitThing, map);

            if (!blockedByShield && hitThing is Pawn victim && launcher != null && launcher.HostileTo(victim) &&
                !EvilBrainIchor.HasActiveShield(victim) && !PerforatorIchorContacts.TryHit(victim, map))
                hitThing = null;

            base.Impact(hitThing, blockedByShield);
            if (cell.IsValid) PerforatorIchorPool.Place(map, cell, sourceFaction, BossDifficultyRules.DifficultyOf(launcher));
        }

        private IntVec3 LandingCell(Thing hitThing, Map map)
        {
            Vector3 point = hitThing != null ? hitThing.Position.ToVector3Shifted() : ExactPosition;
            Vector3 backwards = (origin - destination).Yto0().normalized;
            for (int step = 0; step <= 8; step++)
            {
                IntVec3 cell = (point + backwards * (step * .25f)).ToIntVec3();
                if (EvilBossPawn.Open(cell, map)) return cell;
            }
            return IntVec3.Invalid;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref sourceFaction, "sourceFaction");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) HitFlags = ProjectileHitFlags.NonTargetWorld;
        }
    }

    public sealed class PerforatorIchorPool : Thing
    {
        private const int Lifetime = 180;
        private static readonly Color SplashColor = new(1f, .74f, .13f, .86f);
        private readonly List<Pawn> contacts = new();
        private Faction sourceFaction;
        private int expiresAt;
        private RCBossDifficulty encounterDifficulty;

        internal static void Place(Map map, IntVec3 cell, Faction faction, RCBossDifficulty difficulty = RCBossDifficulty.Normal)
        {
            PerforatorIchorPool pool = null;
            foreach (Thing thing in cell.GetThingList(map))
            {
                if (thing is not PerforatorIchorPool existing || existing.sourceFaction != faction) continue;
                pool = existing;
                break;
            }
            if (pool == null)
            {
                pool = (PerforatorIchorPool)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RC_PerforatorIchorPool"));
                pool.sourceFaction = faction;
                pool.encounterDifficulty = difficulty;
                GenSpawn.Spawn(pool, cell, map);
            }
            else
            {
                pool.encounterDifficulty = difficulty;
            }
            pool.expiresAt = Find.TickManager.TicksGame + Lifetime;
            pool.DamageContacts();
            if (Find.CurrentMap == map && map.flecks != null)
                FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), map, .78f, SplashColor);
        }

        protected override void Tick()
        {
            if (Find.TickManager.TicksGame >= expiresAt || !EvilBossPawn.Open(Position, Map))
            {
                Destroy();
                return;
            }
            DamageContacts();
        }

        private void DamageContacts()
        {
            Map map = Map;
            foreach (Thing thing in Position.GetThingList(map))
                if (thing is Pawn pawn && pawn.HostileTo(sourceFaction)) contacts.Add(pawn);

            foreach (Pawn pawn in contacts)
            {
                if (pawn.Dead || pawn.Downed || pawn.Map != map || pawn.Position != Position ||
                    !PerforatorIchorContacts.TryHit(pawn, map)) continue;
                pawn.TakeDamage(new DamageInfo(DamageDefOf.Burn, BossDifficultyRules.ScaleDamage(6f, encounterDifficulty), 0f));
                if (encounterDifficulty != RCBossDifficulty.Normal) EvilBrainIchor.Apply(pawn);
            }
            contacts.Clear();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Material material = Graphic.MatSingle;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(drawLoc, Quaternion.Euler(0f, 60f, 0f),
                new Vector3(1.10f, 1f, .54f)), material, 0);
            Vector3 lobe = drawLoc + new Vector3(.16f, .001f, -.08f);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(lobe, Quaternion.Euler(0f, -28f, 0f),
                new Vector3(.62f, 1f, .43f)), material, 0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref sourceFaction, "sourceFaction");
            Scribe_Values.Look(ref expiresAt, "expiresAt");
            Scribe_Values.Look(ref encounterDifficulty, "rcBossDifficulty", RCBossDifficulty.Normal);
        }
    }

    public sealed class PerforatorIchorContacts : MapComponent
    {
        private const int HitCooldown = 60;
        private Dictionary<int, int> nextHitByPawn = new();
        private readonly List<int> expired = new();

        public PerforatorIchorContacts(Map map) : base(map) { }

        internal static bool TryHit(Pawn pawn, Map map)
        {
            var contacts = map?.GetComponent<PerforatorIchorContacts>();
            if (contacts == null) return true;
            int now = Find.TickManager.TicksGame;
            int id = pawn.thingIDNumber;
            if (contacts.nextHitByPawn.TryGetValue(id, out int nextHit) && now < nextHit) return false;
            contacts.nextHitByPawn[id] = now + HitCooldown;
            return true;
        }

        public override void MapComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now % HitCooldown == 0 && nextHitByPawn.Count > 0) Prune(now);
        }

        private void Prune(int now)
        {
            foreach (KeyValuePair<int, int> pair in nextHitByPawn)
                if (now >= pair.Value) expired.Add(pair.Key);
            foreach (int id in expired) nextHitByPawn.Remove(id);
            expired.Clear();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving) Prune(Find.TickManager.TicksGame);
            Scribe_Collections.Look(ref nextHitByPawn, "nextHitByPawn", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) nextHitByPawn ??= new();
        }
    }
}
