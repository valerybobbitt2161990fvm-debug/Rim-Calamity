using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Uses the native IOpenable/Open job and ThingOwner save format. Loot is created
    // once, then physically held in the crate until opened or destroyed.
    public sealed class SunkenSeaLabCache : Building_Crate
    {
        private bool contentsInitialized;
        private string contentKind;
        private bool jungleLogStocked;

        public void InitializeContents(string kind)
        {
            if (contentsInitialized) return;
            contentKind = kind;
            contentsInitialized = true;
            if (kind == "schematic") AddItem("RC_SchematicSunkenSea", 1);
            else if (kind == "log") AddItem("RC_MarineBiologyLog", 1);
            else if (kind == "skyArchive")
            {
                AddItem("RC_LowOrbitStudyLog", 1);
                AddItem("RC_SchematicPlanetoid", 1);
            }
            else if (kind == "jungleArchive")
            {
                AddItem("RC_SchematicJungle", 1);
                StockJungleLog();
            }
            else if (kind == "skySupplies")
            {
                AddItem("RC_DubiousPlating", 8);
                AddItem("RC_MysteriousCircuitry", 6);
            }
            else
            {
                AddItem("RC_DubiousPlating", 14);
                AddItem("RC_MysteriousCircuitry", 10);
            }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (!contentsInitialized && !respawningAfterLoad)
                InitializeContents(def.defName switch
                {
                    "RC_LabArchive" => "schematic",
                    "RC_DraedonSkyArchive" => "skyArchive",
                    "RC_DraedonJungleArchive" => "jungleArchive",
                    "RC_DraedonSkySupplies" => "skySupplies",
                    _ => "supplies"
                });
            // Archives from older saves can be reopened for the new log, even
            // when the original schematic was already collected.
            if (def.defName == "RC_DraedonJungleArchive")
                StockJungleLog();
        }

        private void StockJungleLog()
        {
            if (jungleLogStocked) return;
            jungleLogStocked = AddItem("RC_PlagueNanomachineLog", 1);
            if (jungleLogStocked) BroadcastCompSignal("CrateContentsChanged");
        }

        private bool AddItem(string defName, int count)
        {
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(defName));
            item.stackCount = count;
            if (innerContainer.TryAdd(item)) return true;
            item.Destroy();
            return false;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref contentsInitialized, "labContentsInitialized");
            Scribe_Values.Look(ref contentKind, "labContentKind");
            Scribe_Values.Look(ref jungleLogStocked, "labJungleLogStocked");
        }
    }

    public sealed class CompProperties_LabDocument : CompProperties_UseEffect
    {
        public string title;
        public string text;
        public ResearchProjectDef research;
        public CompProperties_LabDocument() { compClass = typeof(CompUseEffect_LabDocument); }
    }

    public sealed class CompUseEffect_LabDocument : CompUseEffect
    {
        public override void DoEffect(Pawn user)
        {
            if (user?.Faction != Faction.OfPlayer) return;
            var document = (CompProperties_LabDocument)props;
            if (document.research != null && !document.research.IsFinished)
            {
                Find.ResearchManager.FinishProject(document.research, doCompletionDialog: false);
                Messages.Message("RC_LabDocument_ResearchRecorded".Translate(document.research.LabelCap), parent,
                    MessageTypeDefOf.PositiveEvent);
            }

            // Read the active language directly rather than depending on inherited comp-list indices.
            string key = parent.def.defName + "_Document";
            if ((parent.def == DraedonDecryptionDefOf.RC_SchematicPlanetoid &&
                    DraedonDecryptionDefOf.RC_Research_PlanetoidSchematic.IsFinished) ||
                (parent.def == DraedonDecryptionDefOf.RC_SchematicJungle &&
                    DraedonDecryptionDefOf.RC_Research_JungleSchematic.IsFinished))
                key += "_Decrypted";

            string title = (key + "_Title").TryTranslate(out TaggedString translatedTitle)
                ? translatedTitle.Resolve() : document.title;
            string text = (key + "_Text").TryTranslate(out TaggedString translatedText)
                ? translatedText.Resolve() : document.text;
            Find.WindowStack.Add(new Dialog_MessageBox(text, title: title));
        }
    }

    public sealed class SunkenSeaWaterTurret : Building_TurretGun
    {
        private bool salvageDropped;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref salvageDropped, "labTurretSalvageDropped");
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            Map oldMap = Map;
            IntVec3 oldCell = Position;
            bool salvage = !salvageDropped && oldMap != null &&
                (mode == DestroyMode.KillFinalize || mode == DestroyMode.Deconstruct);
            if (salvage) salvageDropped = true;
            base.Destroy(mode);
            if (!salvage) return;
            Drop("RC_DubiousPlating", 8, oldMap, oldCell);
            Drop("RC_MysteriousCircuitry", 6, oldMap, oldCell);
        }

        private static void Drop(string defName, int count, Map map, IntVec3 cell)
        {
            Thing item = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(defName));
            item.stackCount = count;
            GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near);
        }
    }

    [StaticConstructorOnStartup]
    internal static class SunkenSeaLabTargeting
    {
        static SunkenSeaLabTargeting()
        {
            new Harmony("cross.rimcalamity.sunkenlab.targets").Patch(
                AccessTools.Method(typeof(Building_TurretGun), "IsValidTarget"),
                postfix: new HarmonyMethod(typeof(SunkenSeaLabTargeting), nameof(PlayerTargetsOnly)));
        }

        private static void PlayerTargetsOnly(Building_TurretGun __instance, Thing t, ref bool __result)
        {
            if ((__instance is SunkenSeaWaterTurret ||
                 __instance.def.defName is "RC_DraedonSkyTurret" or "RC_DraedonJungleTurret") &&
                t?.Faction != Faction.OfPlayer) __result = false;
        }
    }
}
