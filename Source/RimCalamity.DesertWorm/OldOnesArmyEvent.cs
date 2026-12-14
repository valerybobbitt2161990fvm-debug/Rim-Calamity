using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public enum OoaEventState { Idle, Fighting, Intermission, Victory, Failed, Abandoned, Resolving }

    // First-pass T1 tuning, deliberately fixed and reviewable. No wealth, storyteller
    // threat points, player DPS sampling or mid-fight difficulty adjustments are used.
    [StaticConstructorOnStartup]
    public sealed partial class OldOnesArmyEvent : MapComponent
    {
        private const int BreakTicks = 1800, BlockGraceTicks = 600;
        private static readonly int[] Caps = { 6, 8, 10, 12, 14 };
        private static readonly int[][] Compositions = {
            new[] {12,0,0,0,0}, new[] {12,4,0,0,0}, new[] {12,4,4,0,0},
            new[] {14,4,4,2,0}, new[] {16,4,4,4,1} };
        private static readonly string[] Kinds = { "RC_EtherianGoblinKind", "RC_EtherianBomberKind",
            "RC_EtherianJavelinThrowerKind", "RC_EtherianWyvernKind", "RC_EtherianDarkMageKind" };
        private Building_EterniaCrystalStand crystal;
        private List<Pawn> enemies = new();
        private List<Thing> portals = new(), eventTowers = new();
        private List<string> queue = new();
        private IntVec3 leftPortal = IntVec3.Invalid, rightPortal = IntVec3.Invalid;
        private OoaEventState state;
        private OoaDifficulty difficulty = OoaDifficulty.Standard;
        private int encounterId, waveIndex, queueCursor, nextSpawnTick, nextWaveTick, nextSide, rewardMask;
        private int sharedMana, skeletonsSpawned, blockedSince = -1, abandonedSince = -1, spawnBlockedSince = -1;
        private float crystalHealth;
        private string lastResult;
        private int[] routeDistances;
        private int routeBuiltAt = -9999;
        private bool finishing;

        public OldOnesArmyEvent(Map map) : base(map) { }
        public bool Active => state is OoaEventState.Fighting or OoaEventState.Intermission or OoaEventState.Resolving;
        public OoaEventState State => state;
        public OoaDifficulty DifficultySnapshot => difficulty;
        public Building_EterniaCrystalStand Crystal => crystal;
        public int EncounterId => encounterId;
        public int WaveIndex => waveIndex;
        public int AliveCount => enemies.Count(p => p is { Spawned: true, Dead: false } && p.Map == map);
        public int AliveCap => waveIndex >= 1 && waveIndex <= 5 ? Caps[waveIndex - 1] : 0;
        public int RemainingToSpawn => Math.Max(0, queue.Count - queueCursor);
        public int CompletedWaves => Enumerable.Range(0, 5).Count(i => (rewardMask & (1 << i)) != 0);
        public float CrystalHealth => crystalHealth;
        public float CrystalMaxHealth => 250f;
        public int SharedMana => sharedMana;
        public int ActiveTowerCap => 4;
        public int RegisteredTowerCount => eventTowers.Count(t => t is { Spawned: true, Destroyed: false } && t.Map == map);
        public bool IsRegisteredTower(Thing tower) => Active && tower is { Spawned: true, Destroyed: false } &&
            tower.Map == map && eventTowers.Contains(tower);
        public int IntermissionRemaining => state == OoaEventState.Intermission ? Math.Max(0, nextWaveTick - Find.TickManager.TicksGame) : 0;
        public int BlockGraceRemaining => blockedSince < 0 ? 0 : Math.Max(0, blockedSince + BlockGraceTicks - Find.TickManager.TicksGame);
        public IntVec3 LeftPortal => leftPortal;
        public IntVec3 RightPortal => rightPortal;
        public string LastResult => lastResult ?? "尚未开启";
        public bool CanSummonSkeleton => Active && state == OoaEventState.Fighting && waveIndex == 5 && skeletonsSpawned < 8 &&
            AliveCount < AliveCap && enemies.Count(p => p is { Spawned: true, Dead: false } && p.kindDef.defName == "RC_EtherianSkeletonKind") < 4;
        public static float CountFactor(OoaDifficulty value) => value == OoaDifficulty.Relaxed ? .75f : value == OoaDifficulty.Challenge ? 1.25f : 1f;
        public static float IntervalFactor(OoaDifficulty value) => value == OoaDifficulty.Relaxed ? 1.2f : value == OoaDifficulty.Challenge ? .85f : 1f;
        public static string DifficultyLabel(OoaDifficulty value) => value == OoaDifficulty.Relaxed ? "宽松" : value == OoaDifficulty.Challenge ? "挑战" : "标准";

        public static List<string> WaveQueue(int wave, OoaDifficulty mode)
        {
            if (wave < 1 || wave > 5) return new();
            int[] counts = Compositions[wave - 1].Select((n, i) => i == 4 ? n : n == 0 ? 0 : Math.Max(1, Mathf.RoundToInt(n * CountFactor(mode)))).ToArray();
            var result = new List<string>();
            // Interleave support units; the mage joins during wave five, rather than
            // appearing alone after every supporting enemy has already died.
            while (counts.Take(4).Any(n => n > 0))
                for (int i = 0; i < 4; i++)
                    if (counts[i] > 0) { result.Add(Kinds[i]); counts[i]--; }
            if (counts[4] > 0) result.Insert(result.Count / 2, Kinds[4]);
            return result;
        }

        public bool TryStart(Building_EterniaCrystalStand stand, Pawn initiator, out string reason)
        {
            reason = null;
            if (Active || ResolutionVisible) { reason = "这张地图上的旧日军团挑战尚未结束"; return false; }
            if (OldOnesArmyProgress.Current?.Unlocked != true) { reason = "需要先击败世界吞噬者或克苏鲁之脑"; return false; }
            if (stand?.Spawned != true || stand.Map != map || stand.Faction != Faction.OfPlayer)
            { reason = "需要玩家拥有的埃特尼亚水晶座"; return false; }
            initiator ??= map.mapPawns.FreeColonistsSpawned.Where(CanInitiate).OrderBy(p => p.Position.DistanceToSquared(stand.Position))
                .FirstOrDefault(p => p.CanReach(stand, PathEndMode.Touch, Danger.Deadly));
            if (!CanInitiate(initiator) || initiator.Map != map || !initiator.CanReach(stand, PathEndMode.Touch, Danger.Deadly))
            { reason = "需要一名能到达水晶座的殖民者"; return false; }
            if (!TryPlanPortals(map, stand.Position, out IntVec3 left, out IntVec3 right, out reason)) return false;
            Thing core = FindChallengeCore(initiator);
            if (core == null) { reason = "需要1枚可取用的埃特尼亚水晶核心；背包或可到达的地图库存均可，禁止物品不会被消耗"; return false; }
            ThingDef portalDef = DefDatabase<ThingDef>.GetNamedSilentFail("RC_EtherianPortal");
            if (portalDef == null || Kinds.Any(k => DefDatabase<PawnKindDef>.GetNamedSilentFail(k) == null))
            { reason = "旧日军团定义不完整，无法开启挑战"; return false; }

            difficulty = RimCalamityCoreMod.Settings?.OldOnesArmyDifficulty ?? OoaDifficulty.Standard;
            if (!Enum.IsDefined(typeof(OoaDifficulty), difficulty)) difficulty = OoaDifficulty.Standard;
            crystal = stand; leftPortal = left; rightPortal = right;
            encounterId = OldOnesArmyProgress.Current.AllocateEncounterId();
            enemies.Clear(); portals.Clear(); eventTowers.Clear(); rewardMask = skeletonsSpawned = 0;
            crystalHealth = CrystalMaxHealth; sharedMana = 10; nextSide = 0;
            blockedSince = abandonedSince = spawnBlockedSince = -1; routeBuiltAt = -9999;
            state = OoaEventState.Fighting; lastResult = null;
            try
            {
                foreach (IntVec3 cell in new[] { left, right })
                {
                    var portal = (Thing_EtherianPortal)ThingMaker.MakeThing(portalDef);
                    portal.Bind(encounterId); GenSpawn.Spawn(portal, cell, map); portals.Add(portal);
                }
                core.SplitOff(1).Destroy(DestroyMode.Vanish);
                BeginWave(1);
                crystal.DirtyMapMesh(map);
            }
            catch (Exception ex)
            {
                Finish(OoaEventState.Failed, "挑战初始化失败；请查看日志", false);
                Log.Error("[RC] Old One's Army start failed: " + ex);
                reason = "旧日军团初始化失败"; return false;
            }
            Find.LetterStack.ReceiveLetter("旧日军团：第一阶", "保护埃特尼亚水晶，抵御五波敌人，当前档位：" + DifficultyLabel(difficulty) +
                "，两条入侵道路必须保持畅通；封路后有10秒恢复时间，否则挑战失败，每完成一波保留1枚护卫奖章",
                LetterDefOf.ThreatBig, crystal);
            return true;
        }
        private static bool CanInitiate(Pawn pawn) => pawn is { Spawned: true, Dead: false, Downed: false } &&
            pawn.Faction == Faction.OfPlayer && pawn.IsFreeColonist && !pawn.Suspended && pawn.MentalStateDef == null;
        private Thing FindChallengeCore(Pawn user)
        {
            Thing carried = user.inventory?.innerContainer.FirstOrDefault(t => t.def.defName == "RC_EterniaCrystal" && !t.Destroyed);
            if (carried != null) return carried;
            ThingDef definition = DefDatabase<ThingDef>.GetNamedSilentFail("RC_EterniaCrystal");
            return definition == null ? null : map.listerThings.ThingsOfDef(definition).Where(t => !t.IsForbidden(user) &&
                user.CanReach(t, PathEndMode.Touch, Danger.Deadly)).OrderBy(t => t.Position.DistanceToSquared(user.Position)).FirstOrDefault();
        }
        private void BeginWave(int wave)
        {
            waveIndex = wave; queue = WaveQueue(wave, difficulty); queueCursor = 0;
            nextSpawnTick = Find.TickManager.TicksGame + 120;
            state = OoaEventState.Fighting;
            Messages.Message("旧日军团第" + wave + "/5波：" + queue.Count + "名敌人，同时最多" + AliveCap + "名", crystal, MessageTypeDefOf.ThreatSmall, false);
        }
        public bool StartNextWaveEarly()
        {
            if (state != OoaEventState.Intermission || blockedSince >= 0 || !RoutesOpen(true)) return false;
            BeginWave(waveIndex + 1); return true;
        }
        public void Abandon() { if (Active && !Resolving) Finish(OoaEventState.Abandoned, "已放弃挑战；已完成波次的护卫奖章保留", true); }
        public bool IsEventEnemy(Pawn pawn) => pawn is OldOnesArmyEnemy enemy && enemy.EncounterId == encounterId;
        public void NotifyEnemyGone(Pawn pawn) { enemies.Remove(pawn); }
        public bool TryRegisterSummonedSkeleton(Pawn pawn)
        {
            if (!CanSummonSkeleton || pawn?.Spawned != true || pawn.Map != map || !IsEventEnemy(pawn) ||
                pawn.kindDef.defName != "RC_EtherianSkeletonKind" || enemies.Contains(pawn)) return false;
            enemies.Add(pawn); skeletonsSpawned++; return true;
        }
        public static bool HostileEventSource(Pawn source, Faction targetFaction)
        {
            // Native Thing.HostileTo rejects destroyed shooters. An already launched
            // event attack instead uses the shooter's still-current faction; conversion,
            // capture or changed relations must still prevent friendly damage.
            if (source is not OldOnesArmyEnemy || targetFaction == null ||
                source.Faction?.HostileTo(targetFaction) != true) return false;
            if (source.HostFaction != null && !source.HostFaction.HostileTo(targetFaction)) return false;
            return !targetFaction.IsPlayer || source.mindState?.WillJoinColonyIfRescued != true;
        }
        public void DamageCrystal(float amount, Pawn attacker)
        {
            // Keep already launched enemy shots valid after their shooter dies. Encounter
            // IDs are world-unique; a past encounter cannot damage a new crystal.
            if (!Active || Resolving || !IsEventEnemy(attacker) || !HostileEventSource(attacker, Faction.OfPlayer) ||
                !(amount > 0) || !float.IsFinite(amount)) return;
            crystalHealth = Math.Max(0f, crystalHealth - amount);
            if (crystalHealth <= 0f) Finish(OoaEventState.Failed, "埃特尼亚水晶已破碎，挑战失败；已完成波次的护卫奖章保留", true);
        }
        public bool CanDeployEventTower(Pawn owner, out string reason)
        {
            reason = null;
            if (Resolving) { reason = "挑战正在结算"; return false; }
            if (!Active || !RimCalamity.Framework.Summoning.SentryWorld.CanCommand(owner) || owner.Map != map)
            { reason = "需要由本地图上能行动的殖民者在旧日军团挑战期间部署"; return false; }
            if (RegisteredTowerCount >= ActiveTowerCap) { reason = "本场共享的4座旧日哨兵已满"; return false; }
            if (sharedMana < 10) { reason = "本场以太魔力不足10点"; return false; }
            return true;
        }
        public bool TrySpendEventMana(int cost)
        {
            if (!Active || Resolving || cost <= 0 || sharedMana < cost || RegisteredTowerCount >= ActiveTowerCap) return false;
            sharedMana -= cost; return true;
        }
        public void RefundEventMana(int amount) { if (Active && amount > 0) sharedMana += amount; }
        public bool RegisterEventTower(Thing tower)
        {
            if (!Active || Resolving || tower?.Spawned != true || tower.Map != map || eventTowers.Contains(tower) || RegisteredTowerCount >= ActiveTowerCap) return false;
            eventTowers.Add(tower); return true;
        }

        public override void MapComponentTick()
        {
            if (Resolving)
            {
                // A background map must not wait for its GUI to be drawn.
                if (Find.CurrentMap != map) { CompleteResolution(); resolutionElapsed = -1f; }
                return;
            }
            if (!Active || Find.TickManager.TicksGame % 30 != 0) return;
            int now = Find.TickManager.TicksGame;
            if (crystal?.Spawned != true || crystal.Map != map || crystal.Faction != Faction.OfPlayer)
            { Finish(OoaEventState.Failed, "埃特尼亚水晶座已被移除，挑战结束", true); return; }
            enemies.RemoveAll(p => p == null || p.Destroyed || !p.Spawned || p.Map != map || p.Dead);
            eventTowers.RemoveAll(t => t == null || t.Destroyed || !t.Spawned || t.Map != map);
            if (!map.mapPawns.FreeColonistsSpawned.Any(CanInitiate))
            {
                if (abandonedSince < 0) abandonedSince = now;
                if (now - abandonedSince >= BlockGraceTicks)
                { Finish(OoaEventState.Failed, "守卫者已全部撤离或失去行动能力，挑战结束", true); return; }
            }
            else abandonedSince = -1;
            if (!RoutesOpen())
            {
                if (blockedSince < 0)
                {
                    blockedSince = now;
                    Messages.Message("通往埃特尼亚水晶的道路被封闭！请在10秒内恢复两路通行", crystal, MessageTypeDefOf.ThreatBig, false);
                }
                if (now - blockedSince < BlockGraceTicks) return;
                // The shared field may be up to a second old. Never fail from that
                // cache when the player has reopened the road before the deadline.
                if (!RoutesOpen(true))
                { Finish(OoaEventState.Failed, "入侵道路持续封闭，挑战失败；已完成波次的护卫奖章保留", true); return; }
            }
            blockedSince = -1;
            if (state == OoaEventState.Intermission)
            { if (now >= nextWaveTick) BeginWave(waveIndex + 1); return; }
            if (queueCursor < queue.Count && now >= nextSpawnTick && AliveCount < AliveCap) SpawnBatch(now);
            if (!Active || state != OoaEventState.Fighting) return;
            if (queueCursor >= queue.Count && AliveCount == 0) CompleteWave(now);
        }
        private void SpawnBatch(int now)
        {
            int batch = Math.Min(waveIndex >= 4 ? 3 : 2, AliveCap - AliveCount), spawned = 0;
            IntVec3 portal = nextSide == 0 ? leftPortal : rightPortal;
            for (int i = 0; i < batch && queueCursor < queue.Count; i++)
            {
                IntVec3 cell = GenRadial.RadialCellsAround(portal, 2f, true).FirstOrDefault(c => OpenEventCell(map, c) &&
                    PathDistanceAt(c) >= 0 && c.GetFirstPawn(map) == null, IntVec3.Invalid);
                if (!cell.IsValid) break;
                var pawn = PawnGenerator.GeneratePawn(DefDatabase<PawnKindDef>.GetNamed(queue[queueCursor]), Faction.OfAncientsHostile) as OldOnesArmyEnemy;
                if (pawn == null) { Finish(OoaEventState.Failed, "敌人定义无效，挑战结束", true); return; }
                pawn.BindEvent(encounterId); GenSpawn.Spawn(pawn, cell, map); enemies.Add(pawn);
                queueCursor++; spawned++;
            }
            if (spawned > 0)
            { spawnBlockedSince = -1; nextSpawnTick = now + Mathf.RoundToInt(240f * IntervalFactor(difficulty)); nextSide = 1 - nextSide; }
            else
            {
                if (spawnBlockedSince < 0) spawnBlockedSince = now;
                if (now - spawnBlockedSince >= BlockGraceTicks)
                    Finish(OoaEventState.Failed, "传送门周围持续无法出兵，挑战结束", true);
            }
        }
        private void CompleteWave(int now)
        {
            int bit = 1 << (waveIndex - 1);
            if ((rewardMask & bit) == 0)
            {
                rewardMask |= bit;
                if (waveIndex < 5)
                { sharedMana += 10; crystalHealth = Math.Min(CrystalMaxHealth, crystalHealth + 15f); }
                map.GetComponent<BossRewardQueue>().QueueItem("RC_DefenderMedal", 1, crystal.Position, true);
            }
            if (waveIndex == 5)
            {
                Finish(OoaEventState.Victory, "第一阶旧日军团已被击退！五波共获得5枚护卫奖章，首次通关可在水晶座领取战争桌，并选择学徒围巾或侍卫护盾", true);
            }
            else
            {
                state = OoaEventState.Intermission; nextWaveTick = now + BreakTicks;
                Messages.Message("第" + waveIndex + "波完成：获得1枚护卫奖章与10点以太魔力，水晶恢复15耐久，30秒后进入下一波，也可在水晶座提前开始", crystal, MessageTypeDefOf.PositiveEvent, false);
            }
        }
        private void FinishImmediately(OoaEventState result, string message, bool announce)
        {
            if (finishing) return;
            finishing = true;
            state = result; lastResult = message; queue.Clear(); queueCursor = 0; sharedMana = 0;
            if (result == OoaEventState.Victory) OldOnesArmyProgress.Current.NotifyTierOneVictory();
            if (crystal?.Spawned == true) crystal.DirtyMapMesh(map);
            try
            {
                foreach (Pawn pawn in enemies.ToArray()) if (pawn is { Destroyed: false }) pawn.Destroy(DestroyMode.Vanish);
                foreach (Thing thing in portals.Concat(eventTowers).ToArray()) if (thing is { Destroyed: false }) thing.Destroy(DestroyMode.Vanish);
                enemies.Clear(); portals.Clear(); eventTowers.Clear();
            }
            finally { finishing = false; }
            if (announce) Messages.Message(message, crystal?.Spawned == true ? new TargetInfo(crystal) : new TargetInfo(map.Center, map),
                result == OoaEventState.Victory ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.NegativeEvent, false);
        }
        public void NotifyStandRemoved(Building_EterniaCrystalStand stand)
        { if (Active && crystal == stand) Finish(OoaEventState.Failed, "埃特尼亚水晶座被移除，挑战结束", true); }
        public override void MapRemoved()
        {
            if (Resolving) CompleteResolution();
            else if (Active) FinishImmediately(OoaEventState.Abandoned, "地图已被放弃", false);
            resolutionElapsed = -1f; base.MapRemoved();
        }

        private static Material crystalBarFilled, crystalBarEmpty;
        public override void MapComponentDraw()
        {
            if (!Active || crystal?.Spawned != true || crystal.Map != map || crystal.Position.Fogged(map)) return;
            crystalBarFilled ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.69f, .65f, 1f));
            crystalBarEmpty ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.12f, .09f, .19f));
            Vector3 center = crystal.DrawPos;
            center.y = AltitudeLayer.MetaOverlays.AltitudeFor(); center.z += 1.1f;
            GenDraw.DrawFillableBar(new GenDraw.FillableBarRequest {
                center = center, size = new Vector2(1.3f, .1f), fillPercent = Mathf.Clamp01(crystalHealth / CrystalMaxHealth),
                filledMat = crystalBarFilled, unfilledMat = crystalBarEmpty, margin = .035f, rotation = Rot4.North });
        }

        public static bool OpenEventCell(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map) || !cell.Walkable(map)) return false;
            return cell.GetEdifice(map) is not Building_Door door || door.Open && door.HoldOpen;
        }
        private static int[] BuildRoutes(Map map, IntVec3 stand)
        {
            int width = map.Size.x;
            var distances = Enumerable.Repeat(-1, width * map.Size.z).ToArray();
            var todo = new Queue<IntVec3>();
            foreach (IntVec3 direction in GenAdj.CardinalDirections)
            {
                IntVec3 cell = stand + direction;
                if (!OpenEventCell(map, cell)) continue;
                distances[cell.x + cell.z * width] = 0; todo.Enqueue(cell);
            }
            while (todo.Count > 0)
            {
                IntVec3 cell = todo.Dequeue(); int nextDistance = distances[cell.x + cell.z * width] + 1;
                foreach (IntVec3 direction in GenAdj.CardinalDirections)
                {
                    IntVec3 next = cell + direction;
                    if (!OpenEventCell(map, next) || next == stand) continue;
                    int index = next.x + next.z * width;
                    if (distances[index] >= 0) continue;
                    distances[index] = nextDistance; todo.Enqueue(next);
                }
            }
            return distances;
        }
        private void EnsureRoutes(bool force = false)
        {
            int now = Find.TickManager.TicksGame;
            if (crystal?.Spawned == true && (force || routeDistances == null || now < routeBuiltAt || now - routeBuiltAt >= 60))
            { routeDistances = BuildRoutes(map, crystal.Position); routeBuiltAt = now; }
        }
        public int PathDistanceAt(IntVec3 cell)
        {
            if (!cell.InBounds(map) || crystal?.Spawned != true) return -1;
            EnsureRoutes(); return routeDistances == null ? -1 : routeDistances[cell.x + cell.z * map.Size.x];
        }
        public bool RoutesOpen(bool force = false)
        {
            EnsureRoutes(force);
            return leftPortal.IsValid && rightPortal.IsValid && PathDistanceAt(leftPortal) >= 0 && PathDistanceAt(rightPortal) >= 0;
        }
        public const int PortalMinDistance = 60, PortalMaxDistance = 80;
        public static bool TryPlanPortals(Map map, IntVec3 stand, out IntVec3 left, out IntVec3 right, out string reason)
        {
            left = right = IntVec3.Invalid; reason = null;
            if (map == null || !stand.InBounds(map)) { reason = "水晶座不在有效地图上"; return false; }
            int[] routes = BuildRoutes(map, stand);
            bool Clear(IntVec3 center) => CellRect.CenteredOn(center, 1).Cells.All(c => c.InBounds(map) && !c.Fogged(map) &&
                !c.Roofed(map) && OpenEventCell(map, c) && c.GetEdifice(map) == null) && routes[center.x + center.z * map.Size.x] >= 0;
            IntVec3 FindSide(int sign)
            {
                for (int distance = PortalMinDistance; distance <= PortalMaxDistance; distance++)
                    for (int offset = 0; offset <= 8; offset++)
                        foreach (int z in offset == 0 ? new[] { 0 } : new[] { offset, -offset })
                        {
                            IntVec3 cell = stand + new IntVec3(sign * distance, 0, z);
                            if (Clear(cell)) return cell;
                        }
                return IntVec3.Invalid;
            }
            left = FindSide(-1); right = FindSide(1);
            if (left.IsValid && right.IsValid) return true;
            reason = $"水晶座东西两侧各需{PortalMinDistance}–{PortalMaxDistance}格处的露天3×3传送门空间，且两侧都要有实际可走到水晶四邻的道路，墙与关闭的门会阻挡；门须保持敞开";
            return false;
        }
        public override void ExposeData()
        {
            base.ExposeData();
            ExposeResolution();
            Scribe_References.Look(ref crystal, "ooaCrystal");
            Scribe_Collections.Look(ref enemies, "ooaEnemies", LookMode.Reference);
            Scribe_Collections.Look(ref portals, "ooaPortals", LookMode.Reference);
            Scribe_Collections.Look(ref eventTowers, "ooaTowers", LookMode.Reference);
            Scribe_Collections.Look(ref queue, "ooaQueue", LookMode.Value);
            Scribe_Values.Look(ref state, "ooaState"); Scribe_Values.Look(ref difficulty, "ooaDifficulty", OoaDifficulty.Standard);
            Scribe_Values.Look(ref encounterId, "ooaEncounterId"); Scribe_Values.Look(ref waveIndex, "ooaWave");
            Scribe_Values.Look(ref queueCursor, "ooaQueueCursor"); Scribe_Values.Look(ref nextSpawnTick, "ooaNextSpawn");
            Scribe_Values.Look(ref nextWaveTick, "ooaNextWave"); Scribe_Values.Look(ref nextSide, "ooaNextSide");
            Scribe_Values.Look(ref rewardMask, "ooaRewardMask"); Scribe_Values.Look(ref sharedMana, "ooaSharedMana");
            Scribe_Values.Look(ref skeletonsSpawned, "ooaSkeletonsSpawned"); Scribe_Values.Look(ref crystalHealth, "ooaCrystalHealth");
            Scribe_Values.Look(ref blockedSince, "ooaBlockedSince", -1); Scribe_Values.Look(ref abandonedSince, "ooaAbandonedSince", -1);
            Scribe_Values.Look(ref spawnBlockedSince, "ooaSpawnBlockedSince", -1); Scribe_Values.Look(ref lastResult, "ooaLastResult");
            Scribe_Values.Look(ref leftPortal, "ooaLeftPortal", IntVec3.Invalid); Scribe_Values.Look(ref rightPortal, "ooaRightPortal", IntVec3.Invalid);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                enemies ??= new(); portals ??= new(); eventTowers ??= new(); queue ??= new();
                enemies.RemoveAll(p => p == null); portals.RemoveAll(p => p == null); eventTowers.RemoveAll(p => p == null);
                queueCursor = Math.Max(0, Math.Min(queueCursor, queue.Count)); routeDistances = null; routeBuiltAt = -9999;
            }
        }
    }

    public sealed class EterniaCrystalGraphics : DefModExtension
    {
        public GraphicData installedGraphic;
    }

    public sealed class Building_EterniaCrystalStand : Building
    {
        private int previewUntil;
        private IntVec3 previewLeft = IntVec3.Invalid, previewRight = IntVec3.Invalid;
        public OldOnesArmyEvent Event => Map?.GetComponent<OldOnesArmyEvent>();
        // The consumed core remains installed throughout fighting and intermission.
        // Derive this from the saved event so old saves need no extra state migration.
        public bool CrystalInstalled => Event is { Active: true } e && e.Crystal == this;
        public override Graphic Graphic => CrystalInstalled && def.GetModExtension<EterniaCrystalGraphics>()?.installedGraphic is GraphicData installed
            ? installed.GraphicColoredFor(this) : base.Graphic;
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (Event is { Active: true } e && e.Crystal == this) { absorbed = true; return; }
            base.PreApplyDamage(ref dinfo, out absorbed);
        }
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        { Event?.NotifyStandRemoved(this); base.DeSpawn(mode); }
        public override string GetInspectString()
        {
            string text = base.GetInspectString(); OldOnesArmyEvent e = Event;
            if (e?.Resolving == true && e.Crystal == this) return InspectLines(text + "挑战结果已确定");
            if (e?.Active == true && e.Crystal == this)
                return InspectLines(text + "\n第一阶 · " + OldOnesArmyEvent.DifficultyLabel(e.DifficultySnapshot) + " · 第" + e.WaveIndex + "/5波" +
                    "\n水晶耐久：" + e.CrystalHealth.ToString("0") + "/250（不能手动维修；波间恢复15）" +
                    "\n场上敌人：" + e.AliveCount + "/" + e.AliveCap + "；待出兵：" + e.RemainingToSpawn +
                    "\n以太魔力：" + e.SharedMana + "；共享哨兵：" + e.RegisteredTowerCount + "/4" +
                    (e.IntermissionRemaining > 0 ? "\n下一波：" + (e.IntermissionRemaining / 60f).ToString("0") + "秒" : "") +
                    (e.BlockGraceRemaining > 0 ? "\n封路倒计时：" + (e.BlockGraceRemaining / 60f).ToString("0") + "秒" : ""));
            return InspectLines(text + "\n水晶座：未装入水晶，\n旧日军团第一阶：五波守卫战，\n" + (OldOnesArmyProgress.Current?.Unlocked == true ?
                "消耗并装入1枚挑战水晶核心开始，双路封闭超过10秒将失败" : "击败世界吞噬者或克苏鲁之脑后解锁") +
                (e?.Crystal == this ? "\n" + e.LastResult : ""));
        }
        private static string InspectLines(string text) => string.Join("\n", text.Split('\n')
            .Select(line => line.TrimEnd('\r')).Where(line => !string.IsNullOrWhiteSpace(line)));
        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
            if (Faction != Faction.OfPlayer || !Spawned) yield break;
            OldOnesArmyEvent e = Event; OldOnesArmyProgress progress = OldOnesArmyProgress.Current;
            if (e.Active && e.Crystal == this)
            {
                if (e.Resolving) yield break;
                if (e.State == OoaEventState.Intermission)
                    yield return new Command_Action { defaultLabel = "提前下一波", defaultDesc = "跳过剩余的30秒波间准备；两条道路必须畅通", icon = def.uiIcon,
                        action = () => { if (!e.StartNextWaveEarly()) Messages.Message("请先恢复两条入侵道路", this, MessageTypeDefOf.RejectInput, false); } };
                yield return new Command_Action { defaultLabel = "放弃挑战", defaultDesc = "收回本场敌人、传送门与事件哨兵；已获得的护卫奖章保留，核心不返还", icon = def.uiIcon,
                    action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("放弃本次挑战？已完成波次的奖励保留，核心不会返还", e.Abandon)) };
                yield break;
            }
            var start = new Command_Action { defaultLabel = "开启第一阶", defaultDesc = "消耗并装入1枚可取用的埃特尼亚水晶核心；水晶250耐久、不能手动维修；双路封闭10秒将失败", icon = def.uiIcon,
                action = () => { if (!e.TryStart(this, null, out string reason)) Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false); } };
            if (progress?.Unlocked != true) start.Disable("需要击败世界吞噬者或克苏鲁之脑");
            else if (e.Active) start.Disable("本地图已有挑战");
            yield return start;
            yield return new Command_Action { defaultLabel = "预览传送门", defaultDesc = "检查两侧露天空间与实际通路，沙袋、路障与陷阱允许保留；关闭的门与墙不算通路", icon = def.uiIcon, action = Preview };
            if (progress?.Unlocked == true && !progress.StarterRewardClaimed)
                yield return new Command_Action { defaultLabel = "领取初始奖章", defaultDesc = "每个存档仅一次：领取10枚护卫奖章", icon = def.uiIcon,
                    action = () => progress.TryClaimStarterRewards(Map, Position) };
            if (progress?.TierOneCleared == true && !progress.FirstVictoryRewardClaimed)
                yield return new Command_Action { defaultLabel = "领取首胜奖励", defaultDesc = "每个世界仅一次：战争桌一张，另选学徒围巾或侍卫护盾", icon = def.uiIcon, action = () =>
                {
                    var options = new List<FloatMenuOption>();
                    foreach (string name in new[] { "RC_ApprenticeScarf", "RC_SquireShield" })
                    {
                        ThingDef accessory = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                        if (accessory != null) options.Add(new FloatMenuOption("战争桌 + " + accessory.LabelCap,
                            () => progress.TryClaimFirstVictoryRewards(Map, Position, accessory)));
                    }
                    Find.WindowStack.Add(new FloatMenu(options));
                } };
        }
        private void Preview()
        {
            if (!OldOnesArmyEvent.TryPlanPortals(Map, Position, out previewLeft, out previewRight, out string reason))
                Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
            previewUntil = (Find.TickManager?.TicksGame ?? 0) + 600;
        }
        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            if (!Spawned) return;
            if (Event?.Active == true && Event.Crystal == this)
            { DrawPortalPreview(Event.LeftPortal); DrawPortalPreview(Event.RightPortal); }
            else if ((Find.TickManager?.TicksGame ?? 0) <= previewUntil)
            { DrawPortalPreview(previewLeft); DrawPortalPreview(previewRight); }
        }
        private void DrawPortalPreview(IntVec3 cell)
        { if (cell.IsValid) { GenDraw.DrawFieldEdges(CellRect.CenteredOn(cell, 1).Cells.ToList(), Color.cyan); GenDraw.DrawLineBetween(DrawPos, cell.ToVector3Shifted()); } }
    }

    public sealed partial class Thing_EtherianPortal : Thing
    {
        private int encounterId;
        public void Bind(int id) => encounterId = id;
        public int EncounterId => encounterId;
        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed) => absorbed = true;
        protected override void Tick()
        {
            if (this.IsHashIntervalTick(60) && (Map?.GetComponent<OldOnesArmyEvent>() is not { Active: true } e || e.EncounterId != encounterId)) Destroy();
        }
        public override void ExposeData() { base.ExposeData(); Scribe_Values.Look(ref encounterId, "ooaPortalEncounter"); }
    }
}
