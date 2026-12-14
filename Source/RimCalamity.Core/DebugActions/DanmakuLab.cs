using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    /// 弹幕测试弹丸
    ///
    /// 原版 Bullet 的运动是「origin 直线插值到 destination」一条路，
    /// 弹速锁死在 def 的 projectile.speed 上，逐发不一样做不到
    /// 这里覆写 ExactPosition，改成「出生点 + 方向 × 已飞 tick 数 × 逐发弹速」，
    /// 于是角度和弹速都能一发一个数
    ///
    /// 碰撞 / 伤害 / 描边 / 拦截判定全部继承原版，不自己写
    public class DanmakuBullet : Bullet
    {
        // 存活登记表，屏上读数与性能归因都从这里拿数
        private static readonly HashSet<DanmakuBullet> live = new HashSet<DanmakuBullet>();

        private Vector3 launchPos;
        private Vector3 flightDir;
        private float speedPerTick;
        private float maxRange;
        private int totalTicks;
        private bool customMotion;

        // 逐发的自旋（扔敲击兽用）；拖尾只有测试弹幕接（见 SetTrail），扔敲击兽不落尾
        private float spinDegPerTick;
        private float spinPhase;
        private FleckDef trailFleck;
        private int trailTicks;

        // DIAG 拖尾不可见排查用，定位后整块删
        private static bool diagSetTrailNull, diagRejectBasic, diagRejectView, diagFirstSpawn;

        // 拖尾每 2 tick 在身后落一个渐隐副本，寿命内叠出约 3 格长的尾
        private const int TrailEveryTicks = 2;

        public static int LiveCount
        {
            get { return live.Count; }
        }

        public static List<DanmakuBullet> Snapshot()
        {
            return new List<DanmakuBullet>(live);
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);

            // 读档重建的不重复登记，否则反复存读会让计数一直虚涨
            if (!respawningAfterLoad)
                live.Add(this);
        }

        public override void DeSpawn(DestroyMode mode)
        {
            live.Remove(this);
            base.DeSpawn(mode);
        }

        /// 位置必须跟着 ticksToImpact 推，不能跟着 TicksGame 推
        ///
        /// 原版 TickInterval 是这么取位置的：先 ExactPosition() 存下「上一格位置」，
        /// 再 ticksToImpact -= delta，然后才取「这一格位置」，两次结果丢给拦截检测扫沿途格子
        /// 若按 TicksGame 算，一 tick 内两次取值一模一样，
        /// CheckForFreeInterceptBetween 开头那句「位置没变就返回」会把整段拦截检测跳过，
        /// 弹丸就穿墙了，而且省掉的正是每 tick 最贵的那段扫描，量出来的性能会偏乐观
        ///
        /// 挂在 ticksToImpact 上还有个好处：原版把飞行时间做成了 int 累减，
        /// 屏幕外 UpdateRateTicks 为 15 时按 delta 一次跳 15 tick 也是准的
        public override Vector3 ExactPosition
        {
            get
            {
                if (!customMotion)
                    return base.ExactPosition;

                float travelled = (totalTicks - ticksToImpact) * speedPerTick;

                if (travelled < 0f)
                    travelled = 0f;
                else if (travelled > maxRange)
                    travelled = maxRange;

                Vector3 pos = launchPos + flightDir * travelled;
                pos.y = def.Altitude;
                return pos;
            }
        }

        /// 贴边自毁，赶在原版拦截扫描踩出去之前
        ///
        /// CheckForFreeInterceptBetween 是沿本 tick 的位移按 0.2 格步进的，
        /// 步数取「位移长度 / 0.2」向下取整再加一，所以最后一格必定越过新位置最多 0.2 格
        /// 而 CheckForFreeIntercept 查这一格之前没有任何边界检查（直接 thingGrid.ThingsListAt），
        /// 于是弹丸落在离地图边界 0.2 格以内时，扫描会去查图外的格子，
        /// 爆一行「Got ThingsListAt out of bounds」——原版 ThingGrid 的 Log.ErrorOnce
        ///
        /// 指望原版的出界回收是没用的：那一步发生时弹丸自己还在图内，
        /// 越界的只是扫描多迈的半步，TickInterval 里那句 InBounds 判定从头到尾都过
        ///
        /// 所以自己在将要踏进边界一格以内时先收掉，反正再往前也是马上出界、
        /// 顺带省掉这段贴边飞行，离边界越近的射手打出去的有效航程越短
        /// ticksToImpact 借来算一步再放回去，base 里面自己会再减一次
        protected override void TickInterval(int delta)
        {
            if (customMotion && Spawned)
            {
                ticksToImpact -= delta;
                bool reachEdge = !InsideMapMargin(ExactPosition);
                ticksToImpact += delta;

                if (reachEdge)
                {
                    Destroy(DestroyMode.Vanish);
                    return;
                }

                if (trailFleck != null && DanmakuFx.TrailEnabled)
                {
                    trailTicks += delta;
                    if (trailTicks >= TrailEveryTicks)
                    {
                        // 余数留回去：delta 大时一采样只有一个点，但节奏不乱
                        trailTicks %= TrailEveryTicks;
                        SpawnTrailFleck();
                    }
                }
            }

            base.TickInterval(delta);
        }

        /// 身后落一个自己的渐隐副本当拖尾
        ///
        /// 贴图就是弹丸自己那张（FleckDef 指到同一张），颜色自动一致
        /// 屏幕外不落：全图清扫时弹幕还在飞，但没人看的方向不花这笔绘制钱
        private void SpawnTrailFleck()
        {
            Map map = Map;
            if (map == null || trailFleck == null)
            {
                // DIAG
                if (!diagRejectBasic)
                {
                    diagRejectBasic = true;
                    Log.Message("[danmaku-diag] 拖尾被拒：map=" + (map != null)
                        + " trailFleck=" + (trailFleck != null));
                }
                return;
            }

            // 视锥只对当前地图有效，后台地图坐标相同会误判成屏内
            if (map != Find.CurrentMap)
                return;

            Vector3 pos = ExactPosition;
            IntVec3 cell = pos.ToIntVec3();
            if (!cell.InBounds(map))
                return;

            CameraDriver cam = Find.CameraDriver;
            if (cam == null || !cam.CurrentViewRect.ExpandedBy(6).Contains(cell))
            {
                // DIAG
                if (!diagRejectView)
                {
                    diagRejectView = true;
                    Log.Message("[danmaku-diag] 拖尾被视锥拒：cell=" + cell + " camNull=" + (cam == null)
                        + " viewRect=" + (cam != null ? cam.CurrentViewRect.ToString() : "n/a"));
                }
                return;
            }

            FleckCreationData data = default(FleckCreationData);
            data.def = trailFleck;
            data.spawnPosition = pos;
            data.scale = Rand.Range(0.9f, 1.1f);
            // struct 的 default 是 0，而 FleckStatic.Setup 见到非 -1 的 ageTicksOverride
            // 会按「从那个 tick 出生」反推年龄：0 被算成从游戏开局活到现在，超过寿命即死
            // 这就是拖尾整条不可见的根因，原版工厂 FleckMaker.GetDataStatic 也在补这一行
            data.ageTicksOverride = -1;
            // 弹丸自身走原版 LookRotation(飞行方向)，图顶朝前
            // fleck 的 plane10 里图顶指向 (sinθ, cosθ)，对齐的换算就是 atan2(x, z)
            data.rotation = Mathf.Atan2(flightDir.x, flightDir.z) * Mathf.Rad2Deg;
            map.flecks.CreateFleck(data);

            // DIAG
            if (!diagFirstSpawn)
            {
                diagFirstSpawn = true;
                Log.Message("[danmaku-diag] 首枚拖尾 fleck 已生成 pos=" + pos
                    + " def=" + trailFleck.defName + " ageOverride=" + data.ageTicksOverride);
            }
        }

        /// 留一整格余量，够吞掉扫描那 0.2 格的越界步进
        private bool InsideMapMargin(Vector3 pos)
        {
            Map map = Map;
            return pos.x >= 1f && pos.z >= 1f
                && pos.x <= map.Size.x - 1f && pos.z <= map.Size.z - 1f;
        }

        /// 按「角度 + 射程 + 弹速」发射，而不是按目标格
        ///
        /// 原版 Launch 把 destination 定成 usedTarget 的格心再加 ±0.3 格随机偏移，
        /// 环状弹幕的均匀角度会被格子量化打散（射程 40 格时 1 格 ≈ 1.4°）
        /// 所以先正常 Launch 一遍拿到它的全部初始化（ticksToImpact / lifetime / 音效 / 目标），
        /// 随后把 origin / destination 覆写成精确值，真正的运动交给上面的 ExactPosition
        /// 这几个字段都是 protected，子类可以直接改
        public void LaunchAtAngle(Thing launcher, Vector3 originVec, float angleDeg, float rangeTiles,
            float speedTilesPerTick, ProjectileHitFlags hitFlags)
        {
            float rad = angleDeg * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));

            // Launch 需要一个图内的格子当目标。真终点飞出去无所谓，
            // 出界那一 tick 原版 TickInterval 会自己 Destroy，正好当自动回收
            IntVec3 proxyCell = (originVec + dir * rangeTiles).ToIntVec3();
            if (!proxyCell.InBounds(Map))
                proxyCell = originVec.ToIntVec3();

            LocalTargetInfo proxy = new LocalTargetInfo(proxyCell);
            Launch(launcher, originVec, proxy, proxy, hitFlags, false, null);

            launchPos = originVec;
            flightDir = dir;
            speedPerTick = Mathf.Max(0.001f, speedTilesPerTick);
            maxRange = rangeTiles;
            totalTicks = Mathf.Max(1, Mathf.CeilToInt(rangeTiles / speedPerTick));
            customMotion = true;

            // origin / destination 覆写后，原版的拦截距离衰减与终点判定才落在正确位置
            origin = originVec;
            destination = originVec + dir * rangeTiles;
            ticksToImpact = totalTicks;
            lifetime = totalTicks;
        }

        /// 自旋角速度（度/tick）与初始相位。相位一发一个数，一梭子扔出去才各滚各的
        ///
        /// 不用 def 的 spinRate，是因为原版那套按全局 TicksGame 取模算角度，
        /// 同一 tick 在场的弹丸全都一个朝向，一梭子敲击兽会像列队翻跟头
        public void SetSpin(float degPerTick, float phaseDeg)
        {
            spinDegPerTick = degPerTick;
            spinPhase = phaseDeg;
        }

        /// 拖尾 fleck 按发指定，只有测试弹幕接这条（扔敲击兽不调就不落尾）
        public void SetTrail(FleckDef def)
        {
            trailFleck = def;

            // DIAG def 解析失败在这条链上完全静默，这里报警一次
            if (def == null && !diagSetTrailNull)
            {
                diagSetTrailNull = true;
                Log.Message("[danmaku-diag] SetTrail 收到 null（皮肤 " + DanmakuFx.CurrentSkinLabel
                    + "）→ 拖尾链在绑定点已断");
            }
        }

        /// 绕竖轴自转，转的是「自己飞了多久」而不是全局时钟
        ///
        /// 原版 spinRate 走的是 DrawAt 里另一条分支（点 → 全局时钟），
        /// 我们覆写这个属性后，def 里 spinRate 留 0，旋转完全由这里说了算
        public override Quaternion ExactRotation
        {
            get
            {
                if (!customMotion || spinDegPerTick == 0f)
                    return base.ExactRotation;

                float spun = spinPhase + (totalTicks - ticksToImpact) * spinDegPerTick;
                return Quaternion.AngleAxis(spun, Vector3.up);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();

            // ticksToImpact 由原版 Projectile.ExposeData 负责存，
            // 所以读档后位置能直接接着算，这里只补自己的参数
            Scribe_Values.Look(ref launchPos, "launchPos");
            Scribe_Values.Look(ref flightDir, "flightDir");
            Scribe_Values.Look(ref speedPerTick, "speedPerTick");
            Scribe_Values.Look(ref maxRange, "maxRange");
            Scribe_Values.Look(ref totalTicks, "totalTicks");
            Scribe_Values.Look(ref customMotion, "customMotion");
            Scribe_Values.Look(ref spinDegPerTick, "spinDegPerTick");
            Scribe_Values.Look(ref spinPhase, "spinPhase");
            Scribe_Defs.Look(ref trailFleck, "trailFleck");
        }
    }

    /// 弹幕图案发射器
    ///
    /// 所有图案都归结为同一件事：从某点按某角度打一发，
    /// 所以性能开销只跟「同时在飞的弹丸数」有关，跟图案本身无关
    public static class DanmakuFx
    {
        private const string ThrumboBulletDefName = "HuntOfRimGods_ThrumboBullet";

        // 扔敲击兽：射程短、一只一拍，边飞边滚
        // 投掷速度必须与 def 里的 <speed> 对得上（def 写 15 = 0.15 格/tick），
        // 原版物化弧线的进度按 距离 / (def.speed / 100) 算，对不上弧线会缩在最后 tick 里弹一下
        private const float ThrowRange = 16f;
        private const float ThrowSpeed = 0.15f;
        private const float ThrowSpinDegPerTick = 2.5f;
        private const int ThrowBeatTicks = 12;

        // 幽灵弹：hitFlags 给 None，CanHit 直接返回 false，
        // 用来把「飞行 + 绘制」的开销和「碰撞判定」的开销分开量
        public static bool GhostMode;

        // 拖尾总开关（FX Lab 可切）：关掉就是纯弹丸，方便对照拖尾的绘制开销
        public static bool TrailEnabled = true;

        // 皮肤表：弹丸 def 与拖尾 fleck def 一一配对，索引即皮肤号
        // 贴图是外画的 Developer/danmaku_*，def 缺席时该皮肤整组静默不可用
        private struct Skin
        {
            public string label;
            public string bulletDef;
            public string trailDef;
        }

        private static readonly Skin[] skins = new[]
        {
            new Skin { label = "orb red",    bulletDef = "HuntOfRimGods_DanmakuBullet",        trailDef = "DanmakuTrailRed" },
            new Skin { label = "orb cyan",   bulletDef = "HuntOfRimGods_DanmakuBullet_Cyan",   trailDef = "DanmakuTrailCyan" },
            new Skin { label = "orb purple", bulletDef = "HuntOfRimGods_DanmakuBullet_Purple", trailDef = "DanmakuTrailPurple" },
            new Skin { label = "ring gold",  bulletDef = "HuntOfRimGods_DanmakuBullet_Ring",   trailDef = "DanmakuTrailGold" },
        };

        private static int skinIndex;

        public static int SkinCount
        {
            get { return skins.Length; }
        }

        public static string SkinLabelAt(int index)
        {
            return skins[index].label;
        }

        public static string CurrentSkinLabel
        {
            get { return skins[skinIndex].label; }
        }

        public static void SetSkin(int index)
        {
            if (index >= 0 && index < skins.Length)
                skinIndex = index;
        }

        // 射程 38 格 / 弹速 0.15 格每 tick，一发在天上约 254 tick（60 TPS 下四秒出头）
        // 慢弹是刻意的：弹速不到一格每 tick，绝大多数 tick 的起止位置落在同一格，
        // 原版拦截检测在那一句上直接早退，这就是「慢速弹幕比原版子弹便宜」的来源，改快之前先想想这条
        // 反过来也有代价：速度减半等于每发多待一倍时间，绕不过的那部分每 tick 固定开销也跟着翻倍
        private const float Range = 38f;
        private const float Speed = 0.15f;

        private static readonly ThingDef[] bulletDefCache = new ThingDef[skins.Length];
        private static readonly FleckDef[] trailDefCache = new FleckDef[skins.Length];
        private static ThingDef cachedThrumboDef;

        private static ThingDef ThrumboDef
        {
            get
            {
                if (cachedThrumboDef == null)
                    cachedThrumboDef = DefDatabase<ThingDef>.GetNamedSilentFail(ThrumboBulletDefName);
                return cachedThrumboDef;
            }
        }

        private static ThingDef CurrentBulletDef
        {
            get
            {
                int i = skinIndex;
                if (bulletDefCache[i] == null)
                    bulletDefCache[i] = DefDatabase<ThingDef>.GetNamedSilentFail(skins[i].bulletDef);
                return bulletDefCache[i];
            }
        }

        private static FleckDef CurrentTrailDef
        {
            get
            {
                int i = skinIndex;
                if (trailDefCache[i] == null)
                    trailDefCache[i] = DefDatabase<FleckDef>.GetNamedSilentFail(skins[i].trailDef);
                return trailDefCache[i];
            }
        }

        public static bool Available
        {
            get { return CurrentBulletDef != null; }
        }

        public static bool ThrumboAvailable
        {
            get { return ThrumboDef != null; }
        }

        private static void FireOne(Pawn shooter, float angleDeg)
        {
            DanmakuBullet bullet = FireOne(shooter, angleDeg, CurrentBulletDef, Range, Speed);
            if (bullet != null)
                bullet.SetTrail(CurrentTrailDef);
        }

        private static DanmakuBullet FireOne(Pawn shooter, float angleDeg, ThingDef def, float range, float speed)
        {
            if (shooter == null || !shooter.Spawned || def == null)
                return null;

            Map map = shooter.Map;
            Vector3 originVec = shooter.DrawPos;
            originVec.y = 0f;

            IntVec3 cell = originVec.ToIntVec3();
            if (!cell.InBounds(map))
                return null;

            DanmakuBullet bullet = (DanmakuBullet)ThingMaker.MakeThing(def);
            GenSpawn.Spawn(bullet, cell, map);

            // 射手自己不会被自己的弹丸打到（原版 CanHit 会把 launcher 排除掉）
            bullet.LaunchAtAngle(shooter, originVec, angleDeg, range, speed,
                GhostMode ? ProjectileHitFlags.None : ProjectileHitFlags.All);

            return bullet;
        }

        /// 自机狙：朝最近的玩家派系 pawn，一个都没有就朝地图中心
        private static float AimAngleAtNearestPlayer(Pawn shooter)
        {
            Map map = shooter.Map;
            List<Pawn> pawns = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer);

            Pawn best = null;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p == shooter || p.Dead)
                    continue;

                float distSq = (p.Position - shooter.Position).LengthHorizontalSquared;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = p;
                }
            }

            Vector3 targetVec = best != null ? best.DrawPos : map.Center.ToVector3Shifted();
            Vector3 delta = targetVec - shooter.DrawPos;
            return Mathf.Atan2(delta.z, delta.x) * Mathf.Rad2Deg;
        }

        /// 圆环：count 发均分一整圈
        public static void Ring(Pawn shooter, int count, float startAngle)
        {
            if (shooter == null || count < 1)
                return;

            float step = 360f / count;
            for (int i = 0; i < count; i++)
                FireOne(shooter, startAngle + step * i);
        }

        /// 扇形：count 发铺在 spreadDeg 度里，整体朝最近的自机
        public static void Fan(Pawn shooter, int count, float spreadDeg)
        {
            if (shooter == null || count < 1)
                return;

            float aim = AimAngleAtNearestPlayer(shooter);
            float start = aim - spreadDeg * 0.5f;
            float step = count > 1 ? spreadDeg / (count - 1) : 0f;

            for (int i = 0; i < count; i++)
                FireOne(shooter, start + step * i);
        }

        /// 螺旋：每 intervalTicks 一拍共 volleys 拍，每拍 arms 发，整拍再转 angleStep 度
        /// 拍子交给已有的 EffectLabSequencer，不另起调度器
        public static void Spiral(Pawn shooter, int arms, int volleys, int intervalTicks,
            float angleStep)
        {
            if (shooter == null || arms < 1 || volleys < 1)
                return;

            for (int v = 0; v < volleys; v++)
            {
                int volley = v;
                EffectLabSequencer.After(v * intervalTicks, delegate
                {
                    if (shooter == null || !shooter.Spawned)
                        return;

                    for (int a = 0; a < arms; a++)
                        FireOne(shooter, volley * angleStep + 360f / arms * a);
                });
            }
        }

        /// 压力测试：count 发铺成若干拍打出去
        /// 不在一 tick 内全部生成，是因为瞬间生成本身的开销会把测量结果带偏，
        /// 我们想知道的是「持续维持 N 发在飞」的代价
        public static void Barrage(Pawn shooter, int count)
        {
            if (shooter == null || count < 1)
                return;

            const int perVolley = 24;
            const int volleyGapTicks = 6;
            int volleys = Mathf.CeilToInt(count / (float)perVolley);

            for (int v = 0; v < volleys; v++)
            {
                int volley = v;
                EffectLabSequencer.After(v * volleyGapTicks, delegate
                {
                    if (shooter == null || !shooter.Spawned)
                        return;

                    int remaining = count - volley * perVolley;
                    int n = Mathf.Min(perVolley, remaining);
                    for (int i = 0; i < n; i++)
                        FireOne(shooter, 360f / n * i + volley * 13f);
                });
            }
        }

        /// 扔敲击兽：朝最近的自机一梭子扔几只出去，一只一拍
        ///
        /// 弹丸只是一张敲击兽贴图的弹幕，不是真 pawn —— 真 pawn 要走 PawnGroupMaker、要 tick、要 AI，
        /// 「几只敲击兽在场上跑」的成本和「几张图在天上飞」不是一个量级，这里要的只是那个画面
        ///
        /// 每只的落点单独瞄准（每拍现算一次角度）再叠几度抖动，一梭子大致糊在目标脚下
        public static void ThrumboVolley(Pawn shooter, int count)
        {
            if (shooter == null || count < 1 || ThrumboDef == null)
                return;

            for (int i = 0; i < count; i++)
            {
                EffectLabSequencer.After(i * ThrowBeatTicks, delegate
                {
                    if (shooter == null || !shooter.Spawned)
                        return;

                    float angle = AimAngleAtNearestPlayer(shooter) + Rand.Range(-5f, 5f);
                    DanmakuBullet thrumbo = FireOne(shooter, angle, ThrumboDef, ThrowRange, ThrowSpeed);
                    if (thrumbo != null)
                        thrumbo.SetSpin(Rand.Range(-ThrowSpinDegPerTick, ThrowSpinDegPerTick),
                            Rand.Range(0f, 360f));
                });
            }
        }

        /// 清空全场弹丸，用来一键回到空场基线
        public static int ClearAll()
        {
            List<DanmakuBullet> snapshot = DanmakuBullet.Snapshot();
            int removed = 0;
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] == null || snapshot[i].Destroyed)
                    continue;

                snapshot[i].Destroy(DestroyMode.Vanish);
                removed++;
            }
            return removed;
        }

        // DIAG 对照排：我们接线的拖尾 def 与三个原版 fleck 并排、每秒重喷一轮共 8 轮
        // 用来分辨「fleck 没生成」与「生成了但画不出来」，定位后整块删
        public static void DiagSpawnRow(Map map, IntVec3 cell)
        {
            string[] names =
            {
                "DanmakuTrailRed", "DanmakuTrailRed_NoInst", "DanmakuTrailRed_Plain",
                "ExplosionFlash", "DustPuffThick", "MicroSparks",
            };

            for (int i = 0; i < names.Length; i++)
            {
                FleckDef fd = DefDatabase<FleckDef>.GetNamedSilentFail(names[i]);
                string info;
                if (fd == null)
                {
                    info = "NULL（def 没加载）";
                }
                else
                {
                    GraphicData gd = fd.graphicData;
                    info = "ok sys=" + (fd.fleckSystemClass != null ? fd.fleckSystemClass.Name : "null")
                        + " tex=" + (gd != null ? gd.texPath : "?")
                        + " shader=" + (gd != null && gd.shaderType != null ? gd.shaderType.defName : "default")
                        + " inst=" + (gd != null && gd.renderInstanced);
                }
                Log.Message("[danmaku-diag] def " + names[i] + " => " + info);
            }

            Log.Message("[danmaku-diag] CurrentViewRect=" + Find.CameraDriver.CurrentViewRect
                + " 目标格=" + cell);

            for (int shot = 0; shot < 8; shot++)
            {
                int shotIndex = shot;
                EffectLabSequencer.After(shot * 60, delegate
                {
                    if (map == null || map.Disposed)
                        return;

                    for (int i = 0; i < names.Length; i++)
                    {
                        FleckDef fd = DefDatabase<FleckDef>.GetNamedSilentFail(names[i]);
                        if (fd == null)
                            continue;

                        IntVec3 row = cell + new IntVec3(0, 0, i * 2);
                        if (!row.InBounds(map))
                            continue;

                        for (int k = 0; k < 3; k++)
                        {
                            FleckCreationData data = default(FleckCreationData);
                            data.def = fd;
                            data.spawnPosition = (row + new IntVec3(k * 2 - 2, 0, 0)).ToVector3Shifted();
                            data.scale = 1f;
                            // 同上面拖尾：default 的 0 会即死，必须补 -1
                            data.ageTicksOverride = -1;
                            try
                            {
                                map.flecks.CreateFleck(data);
                            }
                            catch (Exception e)
                            {
                                Log.Message("[danmaku-diag] CreateFleck 抛异常（" + fd.defName + "）：" + e);
                            }
                        }
                    }

                    if (shotIndex == 0)
                        Log.Message("[danmaku-diag] 对照排第一轮已喷（目标格起往北 6 行，每行 3 发）");
                });
            }
        }
    }

    // Compatibility shell: old saves contain this GameComponent by name.
    // The retired FX-lab readout no longer registers a GUI or tick callback.
    public sealed class DanmakuReadout : GameComponent
    {
        public DanmakuReadout(Game game) { }
    }
}
