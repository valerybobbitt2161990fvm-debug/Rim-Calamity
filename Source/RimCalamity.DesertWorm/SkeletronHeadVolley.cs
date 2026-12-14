using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class SkeletronHead
    {
        private enum UnarmedPhase { Armed, Retreat, Volley, Charge }

        private const float RetreatDistance = 11f;
        private const float RetreatSpeed = .095f;
        private const int MinRetreatTicks = 24;
        private const int MaxRetreatTicks = 150;
        private const int VolleyWindupTicks = 24;
        private const int VolleyIntervalTicks = 28;
        private const int RapidStreamIntervalTicks = 12;
        private const int RapidStreamCount = 10;
        private const int FanBurstCount = 3;
        private const int PostVolleyTicks = 18;
        private const int UnarmedChargeTicks = 120;
        private static readonly float[] RetreatAngles = { 0f, 35f, -35f, 70f, -70f, 105f, -105f, 145f, -145f, 180f };

        private UnarmedPhase unarmedPhase;
        private int phaseTicks, volleysRemaining, nextVolleyAction;
        private bool rapidStreamVolley;
        private Vector3 retreatPoint;

        private bool HasLivingHands()
        {
            foreach (var hand in hands)
                if (hand is { Spawned: true, Dead: false } && hand.Map == Map) return true;
            return false;
        }

        private void TickUnarmedAttack()
        {
            phaseTicks++;
            switch (unarmedPhase)
            {
                case UnarmedPhase.Armed:
                    BeginRetreat();
                    break;
                case UnarmedPhase.Retreat:
                    Fly(retreatPoint, RetreatSpeed);
                    if (phaseTicks >= MaxRetreatTicks || (phaseTicks >= MinRetreatTicks &&
                        (flightPosition - retreatPoint).sqrMagnitude < .04f))
                    {
                        // If the target followed the retreat, try one more lane within the same time budget.
                        if (phaseTicks < MaxRetreatTicks &&
                            Vector3.Distance(flightPosition, Flat(prey.DrawPos)) < RetreatDistance - 2f)
                        {
                            retreatPoint = FindRetreatPoint();
                            if ((flightPosition - retreatPoint).sqrMagnitude >= .04f) break;
                        }
                        unarmedPhase = UnarmedPhase.Volley;
                        phaseTicks = 0;
                        nextVolleyAction = VolleyWindupTicks;
                    }
                    break;
                case UnarmedPhase.Volley:
                    if (phaseTicks < nextVolleyAction) break;
                    if (volleysRemaining > 0)
                    {
                        // 复仇与死亡二阶段：在「三次三发扇射」与「连续十发速射」之间随机切换
                        if (rapidStreamVolley)
                            SkeletronSkullVolley.FireSingle(this, prey);
                        else
                            SkeletronSkullVolley.Fire(this, prey);
                        volleysRemaining--;
                        int interval = rapidStreamVolley ? RapidStreamIntervalTicks : VolleyIntervalTicks;
                        nextVolleyAction = phaseTicks + (volleysRemaining > 0 ? interval : PostVolleyTicks);
                    }
                    else
                    {
                        unarmedPhase = UnarmedPhase.Charge;
                        phaseTicks = 0;
                    }
                    break;
                case UnarmedPhase.Charge:
                    Fly(Flat(prey.DrawPos), EffectiveChargeSpeed);
                    Contact(1.6f, 15f, hits, 55);
                    if (phaseTicks >= UnarmedChargeTicks) BeginRetreat();
                    break;
            }
        }

        private void BeginRetreat()
        {
            unarmedPhase = UnarmedPhase.Retreat;
            phaseTicks = 0;
            rapidStreamVolley = Rand.Bool;
            volleysRemaining = rapidStreamVolley ? RapidStreamCount : FanBurstCount;
            retreatPoint = FindRetreatPoint();
        }

        private Vector3 FindRetreatPoint()
        {
            Vector3 target = Flat(prey.DrawPos);
            Vector3 away = flightPosition - target;
            if (away.sqrMagnitude >= RetreatDistance * RetreatDistance && Open(Position, Map) &&
                GenSight.LineOfSight(Position, prey.Position, Map, true)) return flightPosition;
            away = away.sqrMagnitude > .001f ? away.normalized : Vector3.forward;

            // At the edge of the map or beside the dungeon wall, try another open firing lane.
            for (float radius = RetreatDistance; radius >= 3f; radius -= 3f)
            {
                foreach (float angle in RetreatAngles)
                {
                    Vector3 point = target + Quaternion.AngleAxis(angle, Vector3.up) * away * radius;
                    IntVec3 cell = point.ToIntVec3();
                    if (Open(cell, Map) && GenSight.LineOfSight(Position, cell, Map, true) &&
                        GenSight.LineOfSight(cell, prey.Position, Map, true)) return point;
                }
            }
            return flightPosition;
        }

        private void ExposeUnarmedAttack()
        {
            Scribe_Values.Look(ref unarmedPhase, "rcSkeletronUnarmedPhase");
            Scribe_Values.Look(ref phaseTicks, "rcSkeletronUnarmedTicks");
            Scribe_Values.Look(ref volleysRemaining, "rcSkeletronRemainingVolleys");
            Scribe_Values.Look(ref nextVolleyAction, "rcSkeletronVolleyActionAt");
            Scribe_Values.Look(ref rapidStreamVolley, "rcSkeletronRapidStream");
            Scribe_Values.Look(ref retreatPoint, "rcSkeletronRetreatPoint");
        }
    }
}
