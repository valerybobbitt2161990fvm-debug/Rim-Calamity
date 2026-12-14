using System.Collections.Generic;
using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public enum BrainIllusionAction { None, Transform, Hidden, Windup, Charge, Recovery }

    public sealed class BrainOfCthulhu : EvilBossPawn
    {
        public const int GuardLimit = 8;
        private List<EvilCreeper> guards = new List<EvilCreeper>();
        private bool guardsCreated;
        private bool secondPhase;
        private int nextTeleport;
        private int teleportAt = -1;
        private IntVec3 teleportCell = IntVec3.Invalid;
        private Dictionary<int, int> hits = new Dictionary<int, int>();
        private List<EvilBrainDecoy> decoys = new();
        private BrainIllusionAction illusionAction;
        private int actionStarted;
        private int chargeDuration = 42;
        private int previousVictim = -1;
        private Pawn roundVictim;
        private Vector3 chargeStart, chargeEnd;
        public const int DecoyCount = 4;
        public const int ConcealTicks = 42;
        public const int WindupTicks = 54;
        public const int RecoveryTicks = 75;
        internal int GuardCap => EncounterDifficulty == RCBossDifficulty.Death ? 12 : GuardLimit;
        private int DecoyLimit => EncounterDifficulty == RCBossDifficulty.Normal ? 0 : DecoyCount;
        private float ChargeSpeed => EncounterDifficulty == RCBossDifficulty.Death ? .50f : .45f;
        internal bool IchorShotsApply => EncounterDifficulty != RCBossDifficulty.Normal;
        protected override float BaseBossHealth => 500f;
        public override bool ShowBossBar => true;
        public int LivingGuards => guards.FindAll(p => p != null && p.Spawned && !p.Dead && p.Map == Map).Count;
        public bool SecondPhase => secondPhase;
        public bool IsRevealed => !secondPhase || illusionAction is BrainIllusionAction.Windup or BrainIllusionAction.Charge or BrainIllusionAction.Recovery;
        public BrainIllusionAction IllusionAction => illusionAction;
        public float ChargeProgress => illusionAction == BrainIllusionAction.Charge ? Mathf.Clamp01((Now - actionStarted) / (float)Math.Max(1, chargeDuration)) : illusionAction == BrainIllusionAction.Recovery ? 1f : 0f;
        public override string BattleStatus => secondPhase
            ? (DecoyLimit == 0 ? (IsRevealed ? "现身冲撞" : "隐匿潜伏") : (IsRevealed ? "幻象追猎：手动攻击有眼的真身" : "幻象隐匿"))
            : "护卫保护：" + LivingGuards + "/" + GuardCap;
        public override float ReceiveBossDamage(float amount) => secondPhase && IsRevealed ? base.ReceiveBossDamage(amount) : 0f;

        protected override void TickEncounter()
        {
            if (!guardsCreated) CreateGuards();
            if (guardsCreated && !secondPhase && LivingGuards == 0)
            {
                secondPhase = true;
            }
            if (secondPhase)
            {
                if (illusionAction == BrainIllusionAction.None) BeginIllusions();
                TickIllusions();
                return;
            }
            Pawn victim = Target();
            if (teleportAt >= 0)
            {
                if (Now < teleportAt) return;
                if (Open(teleportCell, Map))
                {
                    if (Map.flecks != null) FleckMaker.ThrowDustPuff(flightPosition, Map, 1.5f);
                    MoveTo(teleportCell.ToVector3Shifted());
                    if (Map.flecks != null) FleckMaker.ThrowDustPuff(flightPosition, Map, 1.5f);
                }
                teleportAt = -1;
                nextTeleport = Now + 300;
            }
            if (victim == null) return;
            if (Now >= nextTeleport)
            {
                var candidates = new List<IntVec3>();
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(victim.Position, 12, true))
                    if (cell.DistanceToSquared(victim.Position) >= 6 * 6 && Open(cell, Map) && cell.GetFirstPawn(Map) == null) candidates.Add(cell);
                if (candidates.Count > 0)
                {
                    teleportCell = candidates.RandomElement();
                    teleportAt = Now + 45; // Visible destination pulse, no despawn/threat reset.
                    return;
                }
                nextTeleport = Now + 60;
            }
            Vector3 goal = victim.DrawPos;
            goal += new Vector3(Mathf.Sin(Now * .008f) * 8f, 0, Mathf.Cos(Now * .008f) * 8f);
            Advance(goal, .045f);
        }

        private void BeginIllusions()
        {
            teleportAt = -1;
            illusionAction = BrainIllusionAction.Transform;
            actionStarted = Now;
            EvilBrainTargeting.OnSecondPhase(this);
            EnsureDecoys();
            Puff(flightPosition, 2f);
        }

        private void EnsureDecoys()
        {
            decoys.RemoveAll(d => d == null || d.Destroyed || d.Dead || !d.Spawned || d.Map != Map);
            if (DecoyLimit == 0)
            {
                // 普通难度不出现假身，顺手清掉旧版本存档里已经生成的
                foreach (EvilBrainDecoy decoy in decoys) if (decoy != null && !decoy.Destroyed) decoy.Destroy(DestroyMode.Vanish);
                decoys.Clear();
                return;
            }
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("RC_BrainDecoyKind");
            if (kind == null) return;
            for (int slot = 0; slot < DecoyLimit; slot++)
            {
                if (decoys.Exists(d => d.Slot == slot)) continue;
                var decoy = (EvilBrainDecoy)PawnGenerator.GeneratePawn(kind, Faction);
                decoy.SetOwner(this, slot);
                GenSpawn.Spawn(decoy, Position, Map);
                decoy.SetRoute(flightPosition, flightPosition);
                decoys.Add(decoy);
            }
        }

        private Pawn ChooseRoundVictim()
        {
            var candidates = new List<Pawn>();
            foreach (Pawn p in Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                if (!p.Dead && !p.Downed && this.HostileTo(p) && (Flat(p.DrawPos) - flightPosition).sqrMagnitude <= 14400f) candidates.Add(p);
            if (candidates.Count > 1) candidates.RemoveAll(p => p.thingIDNumber == previousVictim);
            return candidates.Count == 0 ? null : candidates.RandomElement();
        }

        private void BeginRound()
        {
            EnsureDecoys();
            roundVictim = ChooseRoundVictim();
            if (roundVictim == null)
            {
                illusionAction = BrainIllusionAction.Recovery;
                actionStarted = Now;
                chargeStart = chargeEnd = flightPosition;
                return;
            }
            previousVictim = roundVictim.thingIDNumber;
            var candidates = new List<IntVec3>();
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(roundVictim.Position, 15f, true))
                if (cell.DistanceToSquared(roundVictim.Position) >= 36 && Open(cell, Map) && cell.GetFirstPawn(Map) == null &&
                    ClearRoute(cell.ToVector3Shifted(), Flat(roundVictim.DrawPos))) candidates.Add(cell);
            candidates.Shuffle();
            var starts = new List<Vector3>();
            foreach (float separation in new[] { 4.5f, 2.75f, 1.5f })
            {
                foreach (IntVec3 cell in candidates)
                {
                    Vector3 point = Flat(cell.ToVector3Shifted());
                    if (starts.Exists(p => (p - point).sqrMagnitude < separation * separation)) continue;
                    starts.Add(point);
                    if (starts.Count == DecoyLimit + 1) break;
                }
                if (starts.Count == DecoyLimit + 1) break;
            }
            // A cramped or newly walled-in room may not have enough approaches.
            // Keep existing on-map positions rather than teleporting through an obstacle.
            while (starts.Count < DecoyLimit + 1) starts.Add(flightPosition);
            int trueSlot = Rand.Range(0, starts.Count);
            chargeStart = starts[trueSlot]; starts.RemoveAt(trueSlot);
            Puff(flightPosition, 1.3f);
            MoveTo(chargeStart);
            chargeEnd = chargeStart;
            for (int i = 0; i < decoys.Count; i++) decoys[i].SetRoute(starts[i], starts[i]);
            illusionAction = BrainIllusionAction.Hidden;
            actionStarted = Now;
            EvilBrainTargeting.OnConceal(this);
        }

        private void RevealRound()
        {
            Vector3 aim = roundVictim != null && roundVictim.Spawned && !roundVictim.Dead && roundVictim.Map == Map
                ? Flat(roundVictim.DrawPos) : flightPosition + heading * 8f;
            chargeStart = flightPosition;
            chargeEnd = DashEnd(chargeStart, aim);
            float maxDistance = (chargeEnd - chargeStart).magnitude;
            foreach (EvilBrainDecoy decoy in decoys)
            {
                Vector3 start = Flat(decoy.DrawPos);
                Vector3 end = DashEnd(start, aim);
                decoy.SetRoute(start, end);
                maxDistance = Math.Max(maxDistance, (end - start).magnitude);
                Puff(start, 1f);
            }
            chargeDuration = Mathf.Clamp(Mathf.CeilToInt(maxDistance / ChargeSpeed), 24, 60);
            illusionAction = BrainIllusionAction.Windup;
            actionStarted = Now;
            Puff(flightPosition, 1f);
        }

        private void TickIllusions()
        {
            int elapsed = Now - actionStarted;
            switch (illusionAction)
            {
                case BrainIllusionAction.Transform:
                    if (elapsed >= 90) BeginRound();
                    break;
                case BrainIllusionAction.Hidden:
                    if (elapsed >= ConcealTicks) RevealRound();
                    break;
                case BrainIllusionAction.Windup:
                    if (elapsed >= WindupTicks)
                    {
                        illusionAction = BrainIllusionAction.Charge;
                        actionStarted = Now;
                    }
                    break;
                case BrainIllusionAction.Charge:
                    Vector3 before = flightPosition;
                    Vector3 after = Vector3.Lerp(chargeStart, chargeEnd, ChargeProgress);
                    if (ClearRoute(before, after))
                    {
                        heading = (chargeEnd - chargeStart).normalized;
                        MoveTo(after);
                        ApplyChargeHit(before, after);
                    }
                    else chargeStart = chargeEnd = flightPosition;
                    if (elapsed >= chargeDuration)
                    {
                        illusionAction = BrainIllusionAction.Recovery;
                        actionStarted = Now;
                    }
                    break;
                case BrainIllusionAction.Recovery:
                    if (elapsed >= RecoveryTicks) BeginRound();
                    break;
            }
            foreach (EvilBrainDecoy decoy in decoys)
                if (decoy != null && decoy.Spawned && !decoy.Dead) decoy.UpdateRoute(ChargeProgress);
        }

        private bool ClearRoute(Vector3 start, Vector3 end)
        {
            int steps = Math.Max(1, Mathf.CeilToInt((end - start).magnitude * 4f));
            for (int i = 0; i <= steps; i++)
                if (!Open(Vector3.Lerp(start, end, i / (float)steps).ToIntVec3(), Map)) return false;
            return true;
        }

        private Vector3 DashEnd(Vector3 start, Vector3 aim)
        {
            Vector3 delta = aim - start;
            Vector3 direction = delta.sqrMagnitude > .01f ? delta.normalized : heading;
            float reach = Math.Min(delta.magnitude + 5.5f, 24f);
            Vector3 end = start;
            for (float distance = .25f; distance <= reach; distance += .25f)
            {
                Vector3 next = start + direction * distance;
                if (!Open(next.ToIntVec3(), Map)) break;
                end = next;
            }
            return end;
        }

        private void ApplyChargeHit(Vector3 start, Vector3 end)
        {
            Vector3 line = end - start;
            foreach (Pawn p in new List<Pawn>(Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)))
            {
                if (p.Dead || p.Downed || !this.HostileTo(p) || hits.TryGetValue(p.thingIDNumber, out int next) && Now < next) continue;
                Vector3 position = Flat(p.DrawPos);
                float t = line.sqrMagnitude < .0001f ? 0 : Mathf.Clamp01(Vector3.Dot(position - start, line) / line.sqrMagnitude);
                if ((position - (start + line * t)).sqrMagnitude > 1.65f * 1.65f || !GenSight.LineOfSight(Position, p.Position, Map, true)) continue;
                hits[p.thingIDNumber] = Now + 90;
                p.TakeDamage(new DamageInfo(DamageDefOf.Blunt, 10f, 0f, -1f, this));
            }
        }

        private void Puff(Vector3 point, float size)
        {
            if (Map.flecks != null) FleckMaker.ThrowDustPuff(point, Map, size);
        }
        private void CreateGuards()
        {
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("RC_CreeperKind");
            if (kind == null) return;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Position, 9f, true))
            {
                if (guards.Count >= GuardCap) break;
                if (cell.DistanceToSquared(Position) < 9 || !Open(cell, Map) || cell.GetFirstPawn(Map) != null) continue;
                var guard = (EvilCreeper)PawnGenerator.GeneratePawn(kind, Faction);
                guard.SetOwner(this, guards.Count);
                guard.SetEncounterDifficulty(EncounterDifficulty);
                GenSpawn.Spawn(guard, cell, Map);
                guards.Add(guard);
            }
            // The summon site has a five-cell clearing. Keep trying only if no
            // guard could be placed; never replenish a guard already defeated.
            guardsCreated = guards.Count > 0;
            nextTeleport = Now + 240;
        }
        protected override void CleanupEncounter()
        {
            foreach (EvilCreeper guard in guards) if (guard != null && !guard.Destroyed) guard.Destroy(DestroyMode.Vanish);
            guards.Clear();
            foreach (EvilBrainDecoy decoy in decoys) if (decoy != null && !decoy.Destroyed) decoy.Destroy(DestroyMode.Vanish);
            decoys.Clear();
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase != DrawPhase.Draw || Position.Fogged(Map)) return;
            if (secondPhase && !IsRevealed && illusionAction != BrainIllusionAction.Transform) return;
            Vector3 point = DrawPos; point.z += .3f + Mathf.Sin(Now * .045f) * .08f;
            float pulse = teleportAt >= 0 || illusionAction is BrainIllusionAction.Transform or BrainIllusionAction.Windup ? 1f + .05f * Mathf.Sin(Now * .3f) : 1f;
            EvilBossDrawing.Sprite(point, "RimCalamity/EvilCaverns/" + (secondPhase ? "BrainPhase2" : "Brain"), 4.6f * pulse, 0);
            if (!secondPhase && teleportAt >= 0 && teleportCell.InBounds(Map)) GenDraw.DrawRadiusRing(teleportCell, 2f, Color.red);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref guards, "evilBrainGuards", LookMode.Reference);
            Scribe_Values.Look(ref guardsCreated, "evilBrainGuardsCreated");
            Scribe_Values.Look(ref secondPhase, "evilBrainSecondPhase");
            Scribe_Values.Look(ref nextTeleport, "evilBrainNextTeleport");
            Scribe_Values.Look(ref teleportAt, "evilBrainTeleportAt", -1);
            Scribe_Values.Look(ref teleportCell, "evilBrainTeleportCell", IntVec3.Invalid);
            Scribe_Collections.Look(ref hits, "evilBrainContacts", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref decoys, "evilBrainDecoys", LookMode.Reference);
            Scribe_Values.Look(ref illusionAction, "evilBrainIllusionAction");
            Scribe_Values.Look(ref actionStarted, "evilBrainActionStarted");
            Scribe_Values.Look(ref chargeDuration, "evilBrainChargeDuration", 42);
            Scribe_Values.Look(ref previousVictim, "evilBrainPreviousVictim", -1);
            Scribe_References.Look(ref roundVictim, "evilBrainRoundVictim");
            Scribe_Values.Look(ref chargeStart, "evilBrainChargeStart");
            Scribe_Values.Look(ref chargeEnd, "evilBrainChargeEnd");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { guards ??= new List<EvilCreeper>(); hits ??= new Dictionary<int, int>(); decoys ??= new List<EvilBrainDecoy>(); chargeDuration = Math.Max(1, chargeDuration); }
        }
    }
    public sealed class EvilCreeper : EvilBossPawn
    {
        private BrainOfCthulhu owner;
        private int slot;
        private int nextIchorShot = -1;
        protected override float BaseBossHealth => 20f;
        public void SetOwner(BrainOfCthulhu brain, int index) { owner = brain; slot = index; }
        protected override void TickEncounter()
        {
            if (owner == null || !owner.Spawned || owner.Dead || owner.Map != Map) { Destroy(); return; }
            // 死亡难度护卫增至12只，环带相位按实际上限均分，避免前8只与后4只完全重叠
            Vector3 goal = owner.FlightPosition + new Vector3(Mathf.Sin(Now * .012f + slot * Mathf.PI * 2f / Mathf.Max(1, owner.GuardCap)) * 5.5f, 0, Mathf.Cos(Now * .012f + slot * Mathf.PI * 2f / Mathf.Max(1, owner.GuardCap)) * 5.5f);
            Advance(goal, .10f);
            if (nextIchorShot < 0) nextIchorShot = Now + 60 + slot * 27;
            if (Now >= nextIchorShot)
            {
                Pawn target = Target(40f);
                if (target != null && GenSight.LineOfSight(Position, target.Position, Map, true))
                {
                    EvilBrainIchor.Launch(this, target, owner.IchorShotsApply);
                    nextIchorShot = Now + Rand.RangeInclusive(240, 360);
                }
                else nextIchorShot = Now + 60;
            }
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned) { base.DynamicDrawPhaseAt(phase, drawLoc, flip); return; }
            if (phase == DrawPhase.Draw && !Position.Fogged(Map)) EvilBossDrawing.Sprite(DrawPos, "RimCalamity/EvilCaverns/Creeper", 1.1f, heading.AngleFlat());
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref owner, "evilCreeperOwner"); Scribe_Values.Look(ref slot, "evilCreeperSlot");
            Scribe_Values.Look(ref nextIchorShot, "evilCreeperIchorShot", -1);
        }
    }
}
