using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    public sealed class QueenBeeNest : Building
    {
        private QueenBeePawn legacyQueen;
        private bool legacyDefeated;
        internal QueenBeePawn LegacyQueen => legacyQueen;
        internal bool LegacyDefeated => legacyDefeated;

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving) return;

            // Before the egg could break, the egg itself held the encounter state.
            Scribe_References.Look(ref legacyQueen, "rcQueenBeeNestPawn");
            Scribe_Values.Look(ref legacyDefeated, "rcQueenBeeNestDefeated");
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            // Legacy eggs had no health field, which Verse loads as -1.
            if (respawningAfterLoad && HitPoints < 0) HitPoints = MaxHitPoints;
            base.SpawnSetup(map, respawningAfterLoad);
        }

        public override string GetInspectString() =>
            (base.GetInspectString() + "\n" + "RC_QueenBee_StatusDormant".Translate()).Trim();

        internal AcceptanceReport CanDisturb(Pawn pawn)
        {
            if (pawn?.Faction != Faction.OfPlayer || !pawn.Spawned || !Spawned || pawn.Map != Map ||
                !QueenBeeEncounter.AppliesTo(Map)) return "RC_QueenBee_NeedHive".Translate().ToString();
            if (pawn.WorkTagIsDisabled(WorkTags.Violent)) return "RC_QueenBee_NeedViolent".Translate().ToString();
            return Map.GetComponent<QueenBeeEncounter>().CanAwaken();
        }

        internal void Disturb(Pawn pawn)
        {
            if (CanDisturb(pawn).Accepted) Map.GetComponent<QueenBeeEncounter>().TryAwaken(this);
        }

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (Spawned && QueenBeeEncounter.AppliesTo(Map) &&
                (!PlayerDamage(dinfo) || !Map.GetComponent<QueenBeeEncounter>().CanAwaken().Accepted))
            {
                absorbed = true;
                return;
            }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }

        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (PlayerDamage(dinfo) && Spawned && QueenBeeEncounter.AppliesTo(Map))
            {
                if (!Map.GetComponent<QueenBeeEncounter>().TryAwaken(this)) HitPoints = 1;
                return;
            }
            base.Kill(dinfo, exactCulprit);
        }

        private static bool PlayerDamage(DamageInfo? dinfo) =>
            dinfo?.Instigator?.Faction is Faction faction && faction == Faction.OfPlayer;
    }

    public sealed class QueenBeeEncounter : MapComponent
    {
        private QueenBeePawn queen;
        private bool defeated;

        public QueenBeeEncounter(Map map) : base(map) { }

        internal static bool AppliesTo(Map map) =>
            map?.Parent?.MapGeneratorDef?.defName == GenStep_GiantBeeHive.MapDefName;

        internal AcceptanceReport CanAwaken()
        {
            if (!AppliesTo(map)) return "RC_QueenBee_NeedHive".Translate().ToString();
            if (defeated) return "RC_QueenBee_StatusDefeated".Translate().ToString();

            ThingDef queenRace = DefDatabase<ThingDef>.GetNamed("RC_QueenBee");
            if (map.listerThings.ThingsOfDef(queenRace).Any(thing => thing is QueenBeePawn { Spawned: true, Dead: false }))
                return "RC_QueenBee_StatusActive".Translate().ToString();
            return true;
        }

        internal bool TryAwaken(QueenBeeNest egg)
        {
            if (!egg.Spawned || egg.Map != map || !CanAwaken().Accepted) return false;

            IntVec3 center = egg.Position;
            IntVec3 preferred = center + new IntVec3(0, 0, 4);
            IntVec3[] openEdges = GenAdj.CellsAdjacentCardinal(egg).Where(cell => EvilBossPawn.Open(cell, map)).ToArray();
            IntVec3 arrival = GenRadial.RadialCellsAround(center, 9f, true)
                .Where(cell => EvilBossPawn.Open(cell, map) && cell.DistanceToSquared(center) >= 9 &&
                    cell.GetTerrain(map) is { IsWater: false } terrain && terrain.defName != "RC_HiveHoney" &&
                    cell.GetFirstPawn(map) == null && openEdges.Any(edge => GenSight.LineOfSight(edge, cell, map, true)))
                .OrderBy(cell => cell.DistanceToSquared(preferred))
                .FirstOrDefault(IntVec3.Invalid);
            if (!arrival.IsValid)
            {
                Messages.Message("RC_QueenBee_NoArrival".Translate(), egg, MessageTypeDefOf.RejectInput, false);
                return false;
            }

            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed("RC_QueenBeeKind");
            var summoned = (QueenBeePawn)PawnGenerator.GeneratePawn(kind, Faction.OfInsects);
            GenSpawn.Spawn(summoned, arrival, map, Rot4.South);
            if (!summoned.Spawned) return false;

            summoned.SetHiveCenter(center);
            queen = summoned;
            egg.Destroy(DestroyMode.Vanish);
            Find.LetterStack.ReceiveLetter("RC_QueenBee_AwakenedTitle".Translate(),
                "RC_QueenBee_AwakenedText".Translate(), LetterDefOf.ThreatBig, summoned);
            return true;
        }

        public override void FinalizeInit()
        {
            if (!AppliesTo(map)) return;

            ThingDef eggDef = DefDatabase<ThingDef>.GetNamed("RC_QueenBeeNest");
            foreach (QueenBeeNest egg in map.listerThings.ThingsOfDef(eggDef).OfType<QueenBeeNest>().ToList())
            {
                if (egg.LegacyDefeated) defeated = true;
                else if (egg.LegacyQueen is { Spawned: true, Dead: false } active && active.Map == map) queen = active;
                else continue;
                egg.Destroy(DestroyMode.Vanish);
            }
        }

        internal bool TryRecordDefeat(QueenBeePawn pawn)
        {
            if (defeated || queen != pawn) return false;
            defeated = true;
            queen = null;
            return true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref queen, "rcQueenBeeEncounterPawn");
            Scribe_Values.Look(ref defeated, "rcQueenBeeEncounterDefeated");
        }
    }

    public sealed class CompProperties_DisturbQueenBeeNest : CompProperties_UseEffect
    {
        public CompProperties_DisturbQueenBeeNest() => compClass = typeof(CompUseEffect_DisturbQueenBeeNest);
    }

    public sealed class CompUseEffect_DisturbQueenBeeNest : CompUseEffect
    {
        public override AcceptanceReport CanBeUsedBy(Pawn pawn)
        {
            AcceptanceReport report = base.CanBeUsedBy(pawn);
            return report.Accepted && parent is QueenBeeNest nest ? nest.CanDisturb(pawn) : report;
        }

        public override void DoEffect(Pawn usedBy)
        {
            if (parent is QueenBeeNest nest) nest.Disturb(usedBy);
        }
    }

    public sealed class QueenBeeProgression : GameComponent
    {
        private bool queenBeeDefeated;

        public QueenBeeProgression(Game game) { }

        public static bool QueenBeeDefeated => Current.Game?.GetComponent<QueenBeeProgression>()?.queenBeeDefeated == true;

        internal static void RecordDefeat(QueenBeePawn pawn, Map map)
        {
            if (!QueenBeeEncounter.AppliesTo(map) || !map.GetComponent<QueenBeeEncounter>().TryRecordDefeat(pawn)) return;

            QueenBeeRewards.Enqueue(map, pawn.thingIDNumber, pawn.Position);
            QueenBeeProgression progress = Current.Game?.GetComponent<QueenBeeProgression>();
            if (progress == null || progress.queenBeeDefeated) return;
            progress.queenBeeDefeated = true;
            Find.LetterStack.ReceiveLetter("RC_QueenBee_VictoryTitle".Translate(),
                "RC_QueenBee_VictoryText".Translate(), LetterDefOf.PositiveEvent, new TargetInfo(pawn.Position, map));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref queenBeeDefeated, "rcQueenBeeDefeated");
        }
    }
}
