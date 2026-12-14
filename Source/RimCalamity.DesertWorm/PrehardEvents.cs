using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimCalamity
{
    public enum PrehardEventKind { None, BloodMoon, GoblinArmy, AcidRain }

    // Manual challenges share progression and an encounter serial; there is no automatic scheduler.
    public sealed class PrehardEventWorld : GameComponent
    {
        public bool KingSlimeDefeated, EyeDefeated, EvilDefeated;
        public int NextEncounter = 1;
        public PrehardEventWorld(Game game) { }
        public static PrehardEventWorld Current => Verse.Current.Game?.GetComponent<PrehardEventWorld>();
        public bool KingSlimeUnlocked
        {
            get
            {
                if (KingSlimeDefeated || Research("HORG_Research_KingSlime") ||
                    AccessoryCraftProgress.Current?.HasVictory("RC_Reward_KingSlime") == true)
                {
                    KingSlimeDefeated = true;
                    return true;
                }
                foreach (Map map in Find.Maps)
                {
                    BossRewardQueue rewards = map.GetComponent<BossRewardQueue>();
                    if (rewards?.HasSettledTable("RC_Reward_KingSlime") == true)
                    {
                        KingSlimeDefeated = true;
                        break;
                    }
                }
                return KingSlimeDefeated;
            }
        }
        public bool EyeUnlocked
        {
            get
            {
                if (EyeDefeated || Research("HORG_Research_EyeOfCthulhu")) return true;
                // Old saves may have settled the boss reward without reading its lore.
                // Inspect those ledgers only when a player checks a manual challenge.
                foreach (Map map in Find.Maps)
                {
                    BossRewardQueue rewards = map.GetComponent<BossRewardQueue>();
                    if (rewards?.HasSettledTable("RC_Reward_EyeOfCthulhu") == true ||
                        rewards?.HasSettledTable("RC_Reward_WallOfFleshEquipment") == true)
                    { EyeDefeated = true; break; }
                }
                return EyeDefeated;
            }
        }
        public bool EvilUnlocked => EvilDefeated || OldOnesArmyProgress.Current?.Unlocked == true;
        private static bool Research(string name) => DefDatabase<ResearchProjectDef>.GetNamedSilentFail(name)?.IsFinished == true;
        public static bool Busy => Find.Maps.Any(m => m.GetComponent<PrehardEventMap>() is { } e && (e.Active || e.Retreating) || m.GetComponent<OldOnesArmyEvent>()?.Active == true);
        public void BossWon(string name)
        {
            if (name == "RC_Reward_KingSlime") KingSlimeDefeated = true;
            if (name == "RC_Reward_EyeOfCthulhu" || name == "RC_Reward_WallOfFleshEquipment") EyeDefeated = true;
            if (name == "RC_Reward_EaterOfWorlds" || name == "RC_Reward_BrainOfCthulhu") EvilDefeated = true;
        }
        public override void ExposeData()
        {
            Scribe_Values.Look(ref KingSlimeDefeated, "rcEventKingSlime");
            Scribe_Values.Look(ref EyeDefeated, "rcEventEye"); Scribe_Values.Look(ref EvilDefeated, "rcEventEvil");
            Scribe_Values.Look(ref NextEncounter, "rcEventSerial", 1);
        }
    }

    public sealed class PrehardEventMap : MapComponent
    {
        private PrehardEventKind kind;
        private OoaDifficulty difficulty;
        private int encounter, startedAt, nextSpawn, emptySince = -1, blockedSince = -1, spawned, defeated, target, cap;
        private List<Pawn> enemies = new();
        private IntVec3 entry = IntVec3.Invalid;
        private Lord lord;
        private Faction faction;
        private WeatherDef previousWeather;
        private GameCondition atmosphere;
        private bool ending;
        public PrehardEventMap(Map map) : base(map) { }
        public bool Active => kind != PrehardEventKind.None;
        public bool Retreating => !Active && lord?.LordJob is LordJob_BloodMoonRetreat && lord.ownedPawns.Any(p => p.Spawned && !p.Dead && p.Map == map && p.Faction == lord.faction);
        public PrehardEventKind Kind => kind;
        public int Encounter => encounter;
        public int Defeated => defeated;
        public int Target => target;
        public int SpawnedCount => spawned;
        public int Cap => cap;
        public int Alive => enemies.Count(p => p is { Spawned: true, Dead: false } && p.Map == map);
        public OoaDifficulty Difficulty => difficulty;
        public static string Name(PrehardEventKind value) => value switch { PrehardEventKind.BloodMoon => "血月", PrehardEventKind.GoblinArmy => "哥布林入侵", PrehardEventKind.AcidRain => "酸雨：第一阶", _ => "无事件" };
        public static bool Night(Map m) => GenLocalDate.HourInteger(m) >= 18 || GenLocalDate.HourInteger(m) < 6;
        public static bool Surface(Map m) => m != null && (!m.IsPocketMap || m.Biome.defName == "RC_SulphurousSea") &&
            m.Parent is not UnderworldSite && m.Biome.defName != "RC_SunkenSea" && m.weatherManager.curWeather.defName != "Underground";
        public string StartBlock(PrehardEventKind value)
        {
            if (value == PrehardEventKind.None) return "无效事件";
            if (!Surface(map)) return "只能在地表地图开启";
            if (!map.mapPawns.FreeColonistsSpawned.Any(p => !p.Dead && !p.Downed)) return "需要本地图上有能行动的殖民者";
            if (PrehardEventWorld.Busy) return "另一场 RC 事件或敌人撤退尚未结束";
            if (map.weatherDecider.ForcedWeather != null) return "本地图正受其他强制天气影响";
            if (value == PrehardEventKind.BloodMoon && !Night(map)) return "血月只能在18时至次日6时之间开启";
            if (value == PrehardEventKind.GoblinArmy && PrehardEventWorld.Current?.KingSlimeUnlocked != true) return "需要先击败史莱姆王";
            if (value == PrehardEventKind.AcidRain && map.Biome.defName != "RC_SulphurousSea") return "酸雨只能在硫磺海地表开启";
            if (value == PrehardEventKind.AcidRain && PrehardEventWorld.Current?.EyeUnlocked != true) return "需要先击败克苏鲁之眼";
            return null;
        }
        // Blood Moon has no encounter-wide budget; zero is not a finite kill objective.
        public static int Budget(PrehardEventKind value, OoaDifficulty mode) => value == PrehardEventKind.BloodMoon ? 0 :
            Mathf.RoundToInt((value == PrehardEventKind.GoblinArmy ? 36 : 32) * OldOnesArmyEvent.CountFactor(mode));
        public bool TryStart(PrehardEventKind value, out string reason)
        {
            reason = StartBlock(value); if (reason != null) return false;
            if (!TryEntry(out var cell)) { reason = "找不到远离殖民者的安全地图边缘入口"; return false; }
            faction = EventFaction();
            if (faction == null) { reason = "事件派系不可用"; return false; }
            difficulty = RimCalamityCoreMod.Settings?.PrehardEventDifficulty ?? OoaDifficulty.Standard;
            if (!Enum.IsDefined(typeof(OoaDifficulty), difficulty)) difficulty = OoaDifficulty.Standard;
            kind = value; encounter = PrehardEventWorld.Current.NextEncounter++;
            entry = cell; startedAt = Find.TickManager.TicksGame; nextSpawn = startedAt + 600;
            target = Budget(value, difficulty); cap = value == PrehardEventKind.GoblinArmy ? 10 : 8;
            spawned = defeated = 0; enemies.Clear(); emptySince = blockedSince = -1;
            try
            {
                lord = LordMaker.MakeNewLord(faction, new LordJob_AssaultColony(faction, canKidnap:false, canTimeoutOrFlee:false, canSteal:false), map);
                previousWeather = map.weatherManager.curWeather;
                if (kind != PrehardEventKind.GoblinArmy)
                {
                    var def = DefDatabase<GameConditionDef>.GetNamed(kind == PrehardEventKind.BloodMoon ? "RC_BloodMoonSky" : "RC_AcidRainSky");
                    atmosphere = GameConditionMaker.MakeCondition(def, 60000); map.gameConditionManager.RegisterCondition(atmosphere);
                }
            }
            catch (Exception ex)
            {
                Finish(false, "事件初始化失败", false);
                reason = "事件初始化失败，道具未消耗；请查看日志";
                Log.Error("[RC] Prehard event initialization failed: " + ex); return false;
            }
            Find.LetterStack.ReceiveLetter(Name(kind), "入侵者将在10秒后从地图边缘出现，档位：" + RCModSettings.DifficultyLabel(difficulty) +
                (kind == PrehardEventKind.BloodMoon ? "；持续补怪，总数量不限" : "；本场最多" + target + "名") + "，同时最多" + cap + "名，" +
                (kind == PrehardEventKind.BloodMoon ? "坚持到次日6时，血月消散，余下敌人撤向地图边缘" : "击败本场全部入侵者即可结束") + "可以保留墙体和阵地；敌人会沿道路进攻，必要时攻击障碍，撤离全部殖民者20秒后事件停止", LetterDefOf.ThreatBig, new TargetInfo(entry, map));
            return true;
        }
        public static Faction EventFaction()
        {
            var def = DefDatabase<FactionDef>.GetNamed("RC_EventInvaders");
            var result = Find.FactionManager.FirstFactionOfDef(def);
            if (result == null)
            {
                result = FactionGenerator.NewGeneratedFaction(new FactionGeneratorParms(def)); Find.FactionManager.Add(result);
                // 1.7's FactionAdded only allocates an EMPTY target set. Existing player pawns
                // and turrets must be registered once, otherwise invaders see only later spawns.
                foreach (Map existing in Find.Maps) existing.attackTargetsCache.Notify_FactionHostilityChanged(result, Faction.OfPlayer);
            }
            return result;
        }
        private bool SafeEntry(IntVec3 c, List<IntVec3> players)
        {
            if (!c.InBounds(map) || !c.Standable(map) || c.Roofed(map) || c.GetEdifice(map) != null || map.areaManager.Home[c]) return false;
            for (int i = 0; i < players.Count; i++) if (players[i].InHorDistOf(c, 30f)) return false;
            return true;
        }
        private List<IntVec3> PlayerPositions() => map.mapPawns.PawnsInFaction(Faction.OfPlayer).Select(p => p.Position).ToList();
        private bool CanReachDefenders(IntVec3 cell) => map.mapPawns.FreeColonistsSpawned.Any(p =>
            map.reachability.CanReach(cell, p, PathEndMode.Touch, TraverseParms.For(TraverseMode.PassAllDestroyableThings, Danger.Deadly)));
        private bool TryEntry(out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            var players = PlayerPositions();
            for (int i = 0; i < 200; i++)
            {
                int side = Rand.Range(0, 4);
                var c = side < 2 ? new IntVec3(side == 0 ? 2 : map.Size.x - 3, 0, Rand.Range(3, map.Size.z - 3)) : new IntVec3(Rand.Range(3, map.Size.x - 3), 0, side == 2 ? 2 : map.Size.z - 3);
                if (!SafeEntry(c, players) || !CanReachDefenders(c)) continue;
                cell = c; return true;
            }
            return false;
        }
        public static string EnemyFor(PrehardEventKind value, int index)
        {
            string[] names = value == PrehardEventKind.GoblinArmy ? new[] { "GoblinPeon", "GoblinWarrior", "GoblinPeon", "GoblinArcher", "GoblinThief", "GoblinSorcerer" } :
                value == PrehardEventKind.AcidRain ? new[] { "AcidEel", "Skyfin", "AcidEel", "Radiator", "EventNuclearToad" } :
                new[] { "EventShambler", "EventShambler", "Drippler", "EventShambler", "ZombieMerman", "Drippler", "EventShambler", "WanderingEyeFish" };
            return "RC_" + names[index % names.Length] + "Kind";
        }
        public override void MapComponentTick()
        {
            if (!Active) return;
            int now = Find.TickManager.TicksGame;
            if (now % 30 != 0) return;
            if (kind == PrehardEventKind.BloodMoon && !Night(map)) { Finish(true, "天亮了，血月消散", true); return; }
            if (now - startedAt >= 60000) { Finish(false, "事件持续过久，余下敌人撤离", true); return; }
            if (!map.mapPawns.FreeColonistsSpawned.Any(p => !p.Dead && !p.Downed))
            {
                if (emptySince < 0) emptySince = now;
                if (now - emptySince >= 1200) Finish(false, "守卫者已全部撤离或失去行动能力", true);
                return;
            }
            emptySince = -1;
            faction ??= EventFaction();
            enemies.RemoveAll(p => p == null || p.Destroyed || p.Dead || !p.Spawned || p.Map != map || p.Faction != faction);
            if (enemies.Count > 0) EnsureAssaultLord();
            if (spawned >= target && enemies.Count == 0 && kind != PrehardEventKind.BloodMoon)
            { Finish(defeated >= target, defeated >= target ? "所有入侵者均已击败" : "部分入侵者离场，本次挑战未完成", true); return; }
            if (now < nextSpawn || (kind != PrehardEventKind.BloodMoon && spawned >= target) || enemies.Count >= cap) return;
            nextSpawn = now + Mathf.RoundToInt(240 * OldOnesArmyEvent.IntervalFactor(difficulty));
            IntVec3 at = IntVec3.Invalid;
            var players = PlayerPositions();
            foreach (var c in GenRadial.RadialCellsAround(entry, 9, true))
                if (SafeEntry(c, players) && c.GetFirstPawn(map) == null) { at = c; break; }
            if (!at.IsValid || !CanReachDefenders(at))
            {
                if (blockedSince < 0) blockedSince = now;
                if (now - blockedSince >= 1800) Finish(false, "地图入口持续被占用，事件结束", true);
                return;
            }
            blockedSince = -1;
            string next = EnemyFor(kind, spawned);
            bool waterMonster = next == "RC_ZombieMermanKind" || next == "RC_WanderingEyeFishKind";
            if (waterMonster)
            {
                // Water creatures enter from an unoccupied shore, never beside a colonist. Bounded random sampling only at this spawn.
                IntVec3 shore = IntVec3.Invalid;
                for (int i = 0; i < 120; i++)
                {
                    var c = new IntVec3(Rand.Range(2, map.Size.x - 2), 0, Rand.Range(2, map.Size.z - 2));
                    if (!SafeEntry(c, players) || c.GetFirstPawn(map) != null || c.Fogged(map)) continue;
                    if (GenAdj.CellsAdjacent8Way(c, Rot4.North, IntVec2.One).Any(n => n.InBounds(map) && n.GetTerrain(map).IsWater)) { shore = c; break; }
                }
                if (shore.IsValid && CanReachDefenders(shore)) at = shore;
                else next = "RC_DripplerKind";
            }
            Pawn pawn = null;
            try
            {
                if (next == "RC_EventShamblerKind" && ModsConfig.AnomalyActive)
                {
                    pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, faction);
                    MutantUtility.SetFreshPawnAsMutant(pawn, DefDatabase<MutantDef>.GetNamed("Shambler"));
                    EventButchery.MarkBloodMoonShambler(pawn);
                    pawn.SetFaction(faction);
                }
                else
                {
                    if (next == "RC_EventShamblerKind") next = "RC_DripplerKind";
                    pawn = PawnGenerator.GeneratePawn(DefDatabase<PawnKindDef>.GetNamed(next), faction);
                    ((PrehardEventEnemy)pawn).Bind(encounter, kind);
                }
                EnsureAssaultLord();
                GenSpawn.Spawn(pawn, at, map); enemies.Add(pawn); lord.AddPawn(pawn); spawned++;
            }
            catch (Exception ex)
            {
                if (pawn != null && !pawn.Destroyed) { pawn.equipment?.DestroyAllEquipment(); pawn.Destroy(DestroyMode.Vanish); }
                Finish(false, "入侵者生成失败，已停止本场事件", true);
                Log.Error("[RC] Prehard event spawn failed: " + ex);
            }
        }
        public bool Owns(Pawn pawn) => Active && enemies.Contains(pawn);
        private void EnsureAssaultLord()
        {
            // The native manager removes an empty assault lord when its last pawn is killed.
            // Replenishment must never add pawns to that detached (and unsaved) instance.
            if (lord != null && map.lordManager.lords.Contains(lord)) return;
            foreach (var pawn in enemies) pawn.GetLord()?.RemovePawn(pawn);
            lord = LordMaker.MakeNewLord(faction, new LordJob_AssaultColony(faction, canKidnap: false, canTimeoutOrFlee: false, canSteal: false), map, enemies);
        }
        public void Killed(Pawn pawn, IntVec3 cell)
        {
            if (ending || !Owns(pawn) || pawn.Faction != faction) return;
            enemies.Remove(pawn); defeated++;
            if (pawn is PrehardEventEnemy detonating && detonating.IsDetonated) return;
            var rewards = map.GetComponent<BossRewardQueue>();
            if (kind == PrehardEventKind.AcidRain)
            {
                rewards.QueueItem("RC_SulphuricScale", Rand.RangeInclusive(1, 2), cell, true);
                if (pawn is PrehardEventEnemy enemy && enemy.Config.role == "Toad" && Rand.Chance(.1f)) rewards.QueueItem("RC_CausticCroakerStaff", 1, cell, true);
            }
            else if (kind == PrehardEventKind.GoblinArmy)
            {
                // Adapt the rare spear to the smaller 36-enemy encounter; reusable balls stay rare.
                if (Rand.Chance(.02f)) rewards.QueueItem("RC_Harpoon", 1, cell, true);
                if (Rand.Chance(.05f)) rewards.QueueItem("RC_SpikyBall", Rand.RangeInclusive(1, 5), cell, true);
            }
            else if (kind == PrehardEventKind.BloodMoon)
            {
                if (Rand.Chance(.03f)) rewards.QueueItem("RC_BloodyTear", 1, cell, true);
                if (Rand.Chance(.08f)) rewards.QueueItem("MedicineHerbal", 1, cell, true);
                if ((pawn.def.defName == "RC_ZombieMerman" || pawn.def.defName == "RC_WanderingEyeFish") && Rand.Chance(.125f)) rewards.QueueItem("RC_BloodRainBow", 1, cell, true);
            }
        }
        public void Finish(bool won, string reason, bool announce)
        {
            if (!Active || ending) return;
            ending = true; var old = kind;
            // Stop spawning and crediting kills before sending survivors home or cleaning up.
            kind = PrehardEventKind.None;
            atmosphere?.End(); atmosphere = null;
            if (old == PrehardEventKind.AcidRain && map.weatherManager.curWeather.defName == "RC_AcidRainWeather" && previousWeather != null) map.weatherManager.TransitionTo(previousWeather);
            if (old == PrehardEventKind.BloodMoon) BeginBloodMoonRetreat();
            else
            {
                foreach (var p in enemies.ToArray())
                    if (p is { Spawned: true, Dead: false } && p.Map == map && p.Faction == faction) { p.equipment?.DestroyAllEquipment(); p.Destroy(DestroyMode.Vanish); }
                enemies.Clear();
                if (lord != null && lord.ownedPawns.Count == 0 && map.lordManager.lords.Contains(lord)) map.lordManager.RemoveLord(lord);
                lord = null;
            }
            if (won)
            {
                var where = map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position ?? entry;
                var q = map.GetComponent<BossRewardQueue>();
                if (old == PrehardEventKind.BloodMoon && defeated >= 8) q.QueueItem("RC_BloodyTear", 1, where, true);
                if (old == PrehardEventKind.GoblinArmy) { q.QueueItem("Silver", 80, where, true); q.QueueItem("RC_GoblinBattleStandard", 1, where, true); }
                if (old == PrehardEventKind.AcidRain) q.QueueItem("RC_CausticTear", 1, where, true);
            }
            if (announce) Find.LetterStack.ReceiveLetter(Name(old) + (won ? "结束" : "中止"), reason +
                (old == PrehardEventKind.BloodMoon ? "\n累计击败：" + defeated + "，余下敌人正在撤退" : "\n击败：" + defeated + "/" + target + "。") +
                "已经掉落的物品保留", won ? LetterDefOf.PositiveEvent : LetterDefOf.NeutralEvent, new TargetInfo(entry, map));
            ending = false;
        }
        private void BeginBloodMoonRetreat()
        {
            var survivors = enemies.Where(p => p is { Spawned: true, Dead: false } && p.Map == map && p.Faction == faction && !p.IsPrisoner).ToList();
            enemies.Clear();
            foreach (var p in survivors) p.GetLord()?.RemovePawn(p);
            if (lord != null && lord.ownedPawns.Count == 0 && map.lordManager.lords.Contains(lord)) map.lordManager.RemoveLord(lord);
            lord = survivors.Count == 0 ? null : LordMaker.MakeNewLord(faction, new LordJob_BloodMoonRetreat(), map, survivors);
            foreach (var p in survivors)
            {
                p.mindState.enemyTarget = null;
                p.mindState.meleeThreat = null;
                p.jobs?.ClearQueuedJobs();
                if (p.CurJob != null) p.jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
                p.stances?.CancelBusyStanceHard();
            }
        }
        public override void MapComponentOnGUI()
        {
            if ((!Active && !Retreating) || Find.CurrentMap != map || !WorldRendererUtility.DrawingMap) return;
            var rect = new Rect(UI.screenWidth - 300, 150, 282, 77);
            var font = Text.Font; var color = GUI.color;
            try
            {
                Text.Font = GameFont.Small; Widgets.DrawWindowBackground(rect);
                string text = !Active ? "血月已结束 · 敌人撤退中\n剩余 " + lord.ownedPawns.Count + " 名\n撤退结束后可开启下一场事件" :
                    Name(kind) + " · " + RCModSettings.DifficultyLabel(difficulty) +
                    (kind == PrehardEventKind.BloodMoon ? "\n累计击败 " + defeated : "\n击败 " + defeated + "/" + target) + "   场上 " + Alive + "/" + cap +
                    (kind == PrehardEventKind.BloodMoon ? "\n持续补怪至次日6时" : "\n击退全部入侵者");
                Widgets.Label(rect.ContractedBy(8), text);
            }
            finally { Text.Font = font; GUI.color = color; }
        }
        public override void ExposeData()
        {
            Scribe_Values.Look(ref kind, "rcInvasionKind"); Scribe_Values.Look(ref difficulty, "rcInvasionDifficulty"); Scribe_Values.Look(ref encounter, "rcInvasionId");
            Scribe_Values.Look(ref startedAt, "rcInvasionStarted"); Scribe_Values.Look(ref nextSpawn, "rcInvasionNextSpawn"); Scribe_Values.Look(ref emptySince, "rcInvasionEmpty", -1); Scribe_Values.Look(ref blockedSince, "rcInvasionBlocked", -1);
            Scribe_Values.Look(ref spawned, "rcInvasionSpawned"); Scribe_Values.Look(ref defeated, "rcInvasionKilled"); Scribe_Values.Look(ref target, "rcInvasionTarget"); Scribe_Values.Look(ref cap, "rcInvasionCap"); Scribe_Values.Look(ref entry, "rcInvasionEntry");
            Scribe_Collections.Look(ref enemies, "rcInvaders", LookMode.Reference); Scribe_References.Look(ref lord, "rcInvasionLord"); Scribe_References.Look(ref atmosphere, "rcInvasionAtmosphere"); Scribe_Defs.Look(ref previousWeather, "rcInvasionPreviousWeather");
            Scribe_References.Look(ref faction, "rcInvasionFaction");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                enemies ??= new();
                if (kind == PrehardEventKind.BloodMoon) target = 0;
            }
        }
    }
    // Reuse native exit-path jobs, including support for shamblers getting up after being downed.
    public sealed class LordJob_BloodMoonRetreat : LordJob_ExitMapBest
    {
        private int cleanupAt = -1;
        public LordJob_BloodMoonRetreat() : base(LocomotionUrgency.Jog, canDig: true, canDefendSelf: false) { }
        public override bool CanBlockHostileVisitors => false;
        public override bool ValidateAttackTarget(Pawn searcher, Thing target) => false;
        public override bool ShouldRemovePawn(Pawn pawn, PawnLostCondition reason) => reason != PawnLostCondition.Incapped && base.ShouldRemovePawn(pawn, reason);
        public override void Notify_AddedToLord() { cleanupAt = Find.TickManager.TicksGame + 15000; }
        public override ThinkResult Notify_DutyResult(ThinkResult result, Pawn pawn, JobIssueParams issueParams)
        {
            if (result.IsValid || pawn.Downed) return result;
            // A blocked exit must not fall through to the creature's attack/wander tree.
            var wait = JobMaker.MakeJob(JobDefOf.Wait, 120);
            return new ThinkResult(wait, pawn.mindState.duty.def.thinkNode);
        }
        public override void LordJobTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now % 120 != 0 || now < cleanupAt) return;
            // Bounded failsafe for permanently trapped or incapacitated survivors; no loot.
            foreach (var pawn in lord.ownedPawns.ToArray())
                if (pawn is { Spawned: true, Dead: false } && pawn.Map == Map && pawn.Faction == lord.faction && !pawn.IsPrisoner)
                { pawn.equipment?.DestroyAllEquipment(); pawn.Destroy(DestroyMode.Vanish); }
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref cleanupAt, "rcBloodMoonRetreatCleanupAt", -1);
        }
    }
    [StaticConstructorOnStartup]
    internal static class PrehardEventHooks
    {
        static PrehardEventHooks()
        {
            var h = new Harmony("cross.rimcalamity.prehardevents");
            h.Patch(AccessTools.Method(typeof(BossRewardQueue), "TryAward"), postfix:new HarmonyMethod(typeof(PrehardEventHooks), nameof(Won)));
            h.Patch(AccessTools.Method(typeof(OldOnesArmyEvent), "TryStart"), prefix:new HarmonyMethod(typeof(PrehardEventHooks), nameof(BlockOverlap)));
            h.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.Kill)), prefix:new HarmonyMethod(typeof(PrehardEventHooks), nameof(BeforeKill)), postfix:new HarmonyMethod(typeof(PrehardEventHooks), nameof(AfterKill)));
            h.Patch(AccessTools.Method(typeof(JobGiver_ReactToCloseMeleeThreat), "TryGiveJob"), prefix:new HarmonyMethod(typeof(PrehardEventHooks), nameof(RetreatBeforeMelee)));
        }
        private static bool RetreatBeforeMelee(Pawn pawn, ref Job __result)
        {
            if (pawn.GetLord()?.LordJob is not LordJob_BloodMoonRetreat) return true;
            __result = null; return false;
        }
        private static void BeforeKill(Pawn __instance, out (PrehardEventMap eventMap, IntVec3 cell) __state)
        {
            __state = default;
            if (__instance.Dead || !__instance.Spawned) return;
            var evt = __instance.Map.GetComponent<PrehardEventMap>();
            if (evt.Active && evt.Owns(__instance)) __state = (evt, __instance.Position);
        }
        private static void AfterKill(Pawn __instance, (PrehardEventMap eventMap, IntVec3 cell) __state)
        { if (__instance.Dead) __state.eventMap?.Killed(__instance, __state.cell); }
        private static void Won(BossRewardTableDef __0, bool __result) { if (__result) PrehardEventWorld.Current?.BossWon(__0.defName); }
        private static bool BlockOverlap(ref bool __result, ref string reason)
        {
            if (!Find.Maps.Any(m => m.GetComponent<PrehardEventMap>() is { } e && (e.Active || e.Retreating))) return true;
            __result = false; reason = "血月、哥布林入侵、酸雨或敌人撤退尚未结束"; return false;
        }
        [DebugAction("Rim Calamity", "肉前事件：开启", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void StartDebug() => Find.WindowStack.Add(new FloatMenu(new[] { PrehardEventKind.BloodMoon, PrehardEventKind.GoblinArmy, PrehardEventKind.AcidRain }.Select(k => new FloatMenuOption(PrehardEventMap.Name(k), () => { if (!Find.CurrentMap.GetComponent<PrehardEventMap>().TryStart(k, out var why)) Messages.Message(why, MessageTypeDefOf.RejectInput, false); })).ToList()));
        [DebugAction("Rim Calamity", "肉前事件：停止", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void StopDebug() => Find.CurrentMap.GetComponent<PrehardEventMap>().Finish(false, "开发者停止事件", true);
    }
}
