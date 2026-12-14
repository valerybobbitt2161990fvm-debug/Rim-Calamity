using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class Thing_SlimeGodCore
    {
        private enum ComboPhase { None, Recall, Flank, Telegraph, Charge }
        private const int SkillsBeforeCombo = 4;
        private const int RecallTicks = 42;
        private const int FlankTicks = 38;
        private const int WarningTicks = 96;
        private const int ChargeTicks = 32;
        private const int ChargesPerCombo = 2;
        private ComboPhase comboPhase;
        private int skillsFinished, phaseStart, chargesFinished, nextPairCheck;
        private Thing_SlimeGodPaladin first, second;
        private Pawn chargeTarget;
        private Vector3 firstOrigin, secondOrigin, firstFlank, secondFlank, firstEnd, secondEnd;
        private Vector3 firstPos, secondPos;
        private HashSet<int> firstHits = new(), secondHits = new();

        internal bool Controls(Thing_SlimeGodPaladin p) =>
            comboPhase != ComboPhase.None && (p == first || p == second);

        internal Vector3 ComboGround(Thing_SlimeGodPaladin p) => p == first ? firstPos : secondPos;

        internal float ComboLift(Thing_SlimeGodPaladin p)
        {
            if (comboPhase == ComboPhase.Recall && hasRecallOrigins)
            {
                float shrink = Mathf.Clamp01((Find.TickManager.TicksGame - phaseStart) / (float)GuardFadeOut);
                return (p == first ? firstRecallLift : secondRecallLift) * (1f - shrink);
            }
            if (comboPhase != ComboPhase.Flank) return 0;
            float t = Mathf.Clamp01((Find.TickManager.TicksGame - phaseStart) / (float)FlankTicks);
            return 2.7f * Mathf.Sin(Mathf.PI * t);
        }

        internal void RecordSkill(Thing_SlimeGodPaladin p)
        {
            if (EncounterDifficulty == RCBossDifficulty.Death && comboPhase == ComboPhase.None && p.core == this && !p.IsMinion)
                skillsFinished = Mathf.Min(skillsFinished + 1, SkillsBeforeCombo);
        }

        private bool Ready(Thing_SlimeGodPaladin p) =>
            p != null && p.Spawned && p.Map == Map && !p.Dead && p.core == this && !p.IsMinion;

        private bool TryRecall(int now)
        {
            // A size-matched pair owns the combo. All other pawns keep running their own AI.
            UpdateGuards(now);
            if (retreatStarted >= 0) return false;
            var pool = guards.FindAll(p => p.IsSplit);
            if (pool.Count < 2) pool = guards.FindAll(p => !p.IsSplit);
            if (pool.Count < 2) return false;
            var meeting = Thing_SlimeGodPaladin.FindLanding(Position, Map, 4);
            if (!meeting.IsValid) return false;
            int i = Rand.Range(0, pool.Count);
            first = pool[i];
            pool.RemoveAt(i);
            second = pool.RandomElement();
            skillsFinished = chargesFinished = 0;
            chargeTarget = target;
            first.GetRecallPose(out firstOrigin, out firstRecallLift);
            second.GetRecallPose(out secondOrigin, out secondRecallLift);
            first.InterruptForCombo();
            second.InterruptForCombo();
            hasRecallOrigins = true;
            firstPos = firstOrigin;
            secondPos = secondOrigin;
            ground = meeting.ToVector3Shifted();
            Position = meeting;
            SetPhase(ComboPhase.Recall, now);
            return true;
        }

        private bool TickCombo(int now)
        {
            if (EncounterDifficulty != RCBossDifficulty.Death)
            {
                if (comboPhase != ComboPhase.None) FinishCombo();
                return false;
            }
            if (comboPhase == ComboPhase.None)
            {
                if (skillsFinished < SkillsBeforeCombo || now < nextPairCheck) return false;
                nextPairCheck = now + 30;
                return TryRecall(now);
            }
            if (!Ready(first) || !Ready(second))
            {
                FinishCombo();
                return false;
            }
            int age = now - phaseStart;
            switch (comboPhase)
            {
                case ComboPhase.Recall:
                    if (hasRecallOrigins && age >= GuardFadeOut && (firstPos != ground || secondPos != ground))
                        SetPositions(ground, ground);
                    if (age >= RecallTicks) StartFlank(now, true);
                    break;
                case ComboPhase.Flank:
                    SetPositions(Vector3.Lerp(firstOrigin, firstFlank, age / (float)FlankTicks),
                        Vector3.Lerp(secondOrigin, secondFlank, age / (float)FlankTicks));
                    if (age >= FlankTicks) SetPhase(ComboPhase.Telegraph, now);
                    break;
                case ComboPhase.Telegraph:
                    if (age >= WarningTicks)
                    {
                        firstHits.Clear();
                        secondHits.Clear();
                        SetPhase(ComboPhase.Charge, now);
                    }
                    break;
                case ComboPhase.Charge:
                    float t = Mathf.Clamp01(age / (float)ChargeTicks);
                    Vector3 a = Vector3.Lerp(firstFlank, firstEnd, t);
                    Vector3 b = Vector3.Lerp(secondFlank, secondEnd, t);
                    if (!OpenForDash(a.ToIntVec3()) || !OpenForDash(b.ToIntVec3())) { FinishCombo(); break; }
                    SetPositions(a, b);
                    first.HitCombo(a, firstHits);
                    second.HitCombo(b, secondHits);
                    if (age >= ChargeTicks)
                    {
                        chargesFinished++;
                        if (chargesFinished == ChargesPerCombo) FinishCombo();
                        else StartFlank(now, false);
                    }
                    break;
            }
            return true;
        }

        private void SetPositions(Vector3 a, Vector3 b)
        {
            firstPos = a;
            secondPos = b;
            first.PlaceForCombo(a);
            second.PlaceForCombo(b);
        }

        private void SetPhase(ComboPhase phase, int now)
        {
            comboPhase = phase;
            phaseStart = now;
        }

        private bool OpenForDash(IntVec3 c) => c.InBounds(Map) && !c.CloseToEdge(Map, 1) && c.Walkable(Map)
            && c.GetEdifice(Map)?.def.passability != Traversability.Impassable;

        private bool LaneOpen(IntVec3 center, IntVec3 dir, int span)
        {
            for (int i = -span; i <= span; i++)
                if (!OpenForDash(center + dir * i)) return false;
            return true;
        }

        private bool PlanCharge(IntVec3 center)
        {
            int start = Rand.Range(0, 3);
            // Opposing flanks on one axis, or two upper flanks converging diagonally.
            // 拉大双守卫协同就位间距（完整圣卫13格/分体11格起），给玩家更宽阔的走位空间
            for (int span = first.IsSplit ? 11 : 13; span >= 3; span -= 2)
            for (int i = 0; i < 3; i++)
            {
                int layout = (start + i) % 3;
                IntVec3 a = layout == 0 ? IntVec3.West : layout == 1 ? IntVec3.North : new IntVec3(-1,0,1);
                IntVec3 b = layout == 0 ? IntVec3.East : layout == 1 ? IntVec3.South : new IntVec3(1,0,1);
                int n = layout == 2 ? Mathf.Max(3, Mathf.RoundToInt(span * .76f)) : span;
                if (!LaneOpen(center, a, n) || !LaneOpen(center, b, n)) continue;
                firstFlank = (center + a * n).ToVector3Shifted();
                secondFlank = (center + b * n).ToVector3Shifted();
                firstEnd = (center - a * n).ToVector3Shifted();
                secondEnd = (center - b * n).ToVector3Shifted();
                // When returning for the second pass, prefer the more distant of the two flanks.
                if ((firstFlank-firstPos).sqrMagnitude < (secondFlank-firstPos).sqrMagnitude)
                {
                    (firstFlank, secondFlank) = (secondFlank, firstFlank);
                    (firstEnd, secondEnd) = (secondEnd, firstEnd);
                }
                return true;
            }
            return false;
        }

        private void StartFlank(int now, bool blink)
        {
            if (chargeTarget == null || !chargeTarget.Spawned || chargeTarget.Map != Map || chargeTarget.Downed || chargeTarget.Dead)
                chargeTarget = target;
            if (chargeTarget == null || !PlanCharge(chargeTarget.Position)) { FinishCombo(); return; }
            if (blink)
            {
                IntVec3 portal = Thing_SlimeGodPaladin.FindLanding(chargeTarget.Position + IntVec3.North * 3, Map, 4);
                if (!portal.IsValid) { FinishCombo(); return; }
                blinkFrom = ground;
                blinkStarted = now;
                ground = portal.ToVector3Shifted();
                blinkTo = ground;
                Position = portal;
                SetPositions(ground, ground);
            }
            firstOrigin = firstPos;
            secondOrigin = secondPos;
            SetPhase(ComboPhase.Flank, now);
        }

        private void FinishCombo()
        {
            comboPhase = ComboPhase.None;
            hasRecallOrigins = false;
            blinkStarted = -1;
            if (Ready(first)) first.ResumeAfterCombo();
            if (Ready(second)) second.ResumeAfterCombo();
            first = second = null;
            chargeTarget = null;
            nextShot = Find.TickManager.TicksGame + 70;
        }

        internal void DrawComboWarnings()
        {
            if (comboPhase != ComboPhase.Telegraph || !Ready(first) || !Ready(second)) return;
            float t = Mathf.Clamp01((Find.TickManager.TicksGame - phaseStart) / (float)WarningTicks);
            float firstRadius = first.BodyWidth * .5f;
            float secondRadius = second.BodyWidth * .5f;
            if ((firstFlank - secondEnd).sqrMagnitude < .01f && (secondFlank - firstEnd).sqrMagnitude < .01f)
            {
                // Keep the widest pair on the actual outside boundary. Inset the second pair just enough
                // to read both colours, including when two identical fragments charge along the same path.
                float minLineSeparation = Mathf.Min(.50f, Mathf.Max(firstRadius, secondRadius) * .30f);
                if (firstRadius > secondRadius || (firstRadius == secondRadius && first.thingIDNumber < second.thingIDNumber))
                    secondRadius = Mathf.Min(secondRadius, firstRadius - minLineSeparation);
                else
                    firstRadius = Mathf.Min(firstRadius, secondRadius - minLineSeparation);
            }
            if (!first.Position.Fogged(Map))
                SlimeGodChargeLine.DrawPair(firstFlank, firstEnd, firstRadius, first.IsRed, t);
            if (!second.Position.Fogged(Map))
                SlimeGodChargeLine.DrawPair(secondFlank, secondEnd, secondRadius, second.IsRed, t);
        }

        private void ExposeCombo()
        {
            Scribe_Values.Look(ref comboPhase, "slimeComboPhase");
            Scribe_Values.Look(ref skillsFinished, "slimeSkillsFinished");
            Scribe_Values.Look(ref phaseStart, "slimeComboStarted");
            Scribe_Values.Look(ref chargesFinished, "slimeChargesFinished");
            Scribe_Values.Look(ref nextPairCheck, "slimeNextPairCheck");
            Scribe_References.Look(ref first, "slimeFirstCharger");
            Scribe_References.Look(ref second, "slimeSecondCharger");
            Scribe_References.Look(ref chargeTarget, "slimeChargeTarget");
            Scribe_Values.Look(ref firstOrigin, "slimeFirstOrigin");
            Scribe_Values.Look(ref secondOrigin, "slimeSecondOrigin");
            Scribe_Values.Look(ref firstFlank, "slimeFirstFlank");
            Scribe_Values.Look(ref secondFlank, "slimeSecondFlank");
            Scribe_Values.Look(ref firstEnd, "slimeFirstEnd");
            Scribe_Values.Look(ref secondEnd, "slimeSecondEnd");
            Scribe_Values.Look(ref firstPos, "slimeFirstPos");
            Scribe_Values.Look(ref secondPos, "slimeSecondPos");
            Scribe_Values.Look(ref hasRecallOrigins, "slimeHasRecallOrigins");
            Scribe_Values.Look(ref firstRecallLift, "slimeFirstRecallLift");
            Scribe_Values.Look(ref secondRecallLift, "slimeSecondRecallLift");
            Scribe_Values.Look(ref blinkStarted, "slimeBlinkStarted", -1);
            Scribe_Values.Look(ref blinkFrom, "slimeBlinkFrom");
            Scribe_Values.Look(ref blinkTo, "slimeBlinkTo");
            Scribe_Collections.Look(ref firstHits, "slimeFirstHits", LookMode.Value);
            Scribe_Collections.Look(ref secondHits, "slimeSecondHits", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { firstHits ??= new(); secondHits ??= new(); }
        }
    }
}
