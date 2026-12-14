using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RimCalamity
{
    // Future bosses can inherit the empty XML template and explicitly supply beliefs
    public sealed class OldGodIdeologyTemplateDef : Def
    {
        public CultureDef culture;
        public IdeoIconDef icon;
        public string adjective;
        public string memberName;
        public List<MemeDef> memes = new List<MemeDef>();
        public List<PreceptDef> precepts = new List<PreceptDef>();
        public bool devOnly = true;
    }

    public sealed class OldGodIdeologyExtension : DefModExtension
    {
        public OldGodIdeologyTemplateDef template;
    }

    public sealed class OldGodTemplateIdeo : Ideo, IExposable
    {
        public new void ExposeData()
        {
            // Native PostLoadInit invents ritual seats and hidden rituals for otherwise empty ideos
            // All fields and cross-references still use native serialization in the other passes
            if (Scribe.mode == LoadSaveMode.PostLoadInit) RecachePrecepts();
            else base.ExposeData();
        }
    }

    public sealed class GameComponent_OldGodIdeologies : GameComponent
    {
        // IDs tolerate native pruning of unused ideologies without dangling Scribe references
        private Dictionary<string, int> ids = new Dictionary<string, int>();
        private readonly HashSet<int> configured = new HashSet<int>();
        public GameComponent_OldGodIdeologies(Game game) { }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref ids, "horgIdeologyTemplates", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && ids == null)
                ids = new Dictionary<string, int>();
        }

        public static Ideo ForKind(PawnKindDef kind)
        {
            if (!ModsConfig.IdeologyActive || Current.Game == null || Find.IdeoManager == null) return null;
            var template = kind?.GetModExtension<OldGodIdeologyExtension>()?.template;
            return template == null ? null : Current.Game.GetComponent<GameComponent_OldGodIdeologies>().Resolve(template);
        }

        private Ideo Resolve(OldGodIdeologyTemplateDef template)
        {
            if (ids.TryGetValue(template.defName, out int id))
            {
                Ideo existing = Find.IdeoManager.IdeosListForReading.FirstOrDefault(i => i.id == id);
                if (existing != null)
                {
                    Configure(existing, template);
                    return existing;
                }
            }
            // Do not call GenerateIdeo/Init: those add random memes, roles and apparel precepts
            Ideo ideo = new OldGodTemplateIdeo();
            ideo.id = Find.UniqueIDsManager.GetNextIdeoID();
            ideo.foundation = new IdeoFoundation_Deity();
            ideo.foundation.def = DefDatabase<IdeoFoundationDef>.GetNamed("Deity");
            ideo.foundation.ideo = ideo;
            ideo.culture = template.culture;
            ideo.iconDef = template.icon;
            ideo.name = template.label;
            ideo.adjective = template.adjective ?? template.label;
            ideo.memberName = template.memberName ?? template.label;
            ideo.leaderTitleMale = ideo.leaderTitleFemale = ideo.memberName;
            ideo.description = template.description;
            ideo.descriptionLocked = true;
            ideo.memes.AddRange(template.memes);
            foreach (PreceptDef def in template.precepts)
                ideo.AddPrecept(PreceptMaker.MakePrecept(def));
            ideo.RecachePrecepts();
            Configure(ideo, template);
            Find.IdeoManager.Add(ideo);
            ids[template.defName] = ideo.id;
            return ideo;
        }

        private void Configure(Ideo ideo, OldGodIdeologyTemplateDef template)
        {
            ideo.hidden = template.devOnly;
            if (!configured.Add(ideo.id)) return;
            if (ideo.culture != template.culture)
            {
                ideo.culture = template.culture;
                ideo.style?.RecalculateAvailableStyleItems();
            }
        }
    }
}
