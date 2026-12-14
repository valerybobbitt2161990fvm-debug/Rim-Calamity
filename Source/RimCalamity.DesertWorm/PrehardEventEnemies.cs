using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    public sealed class PrehardEventEnemyProperties : DefModExtension
    {
        public string role = "Melee";
        public ThingDef weapon;
        public float blastRadius = 2.3f, blastDamage = 8f, triggerRange = 3.5f;
        public int warningTicks = 120;
        public float auraRadius = 2.5f, auraDamage = 1.5f;
        public int auraInterval = 60;
    }

    // The common body is a single native health pool. Injuries, armor and damage feedback stay
    // native, while one wound must not independently disable every organ sharing that pool.
    public sealed class Hediff_PreHardEventIntegrity : Hediff
    {
        public override bool Visible => false;
        public override bool CauseDeathNow() => base.CauseDeathNow() ||
            pawn is PrehardEventEnemy && Part != null && pawn.health.hediffSet.GetPartHealth(Part) <= 0f;
    }

    public sealed class PrehardEventEnemy : Pawn
    {
        private int encounter, detonateAt = -1, nextAuraTick, lastAuraTick = -1000;
        private PrehardEventKind eventKind;
        private bool credited, weaponIssued, detonated;
        private PrehardEventEnemyProperties config;
        public int Encounter => encounter;
        public PrehardEventKind EventKind => eventKind;
        public bool IsDetonated => detonated;
        public bool IsArmedToExplode => detonateAt >= 0;
        public PrehardEventEnemyProperties Config => config ??= def.GetModExtension<PrehardEventEnemyProperties>();
        public void Bind(int id, PrehardEventKind kind) { encounter = id; eventKind = kind; }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            var integrity = DefDatabase<HediffDef>.GetNamed("RC_PreHardEventIntegrity");
            if (health.hediffSet.GetFirstHediffOfDef(integrity) == null) health.AddHediff(integrity, RaceProps.body.corePart);
            // This is an actual equipment item: native verbs, hold pose, dropping and salvage.
            // The saved guard prevents a disarmed pawn or a loaded corpse from minting another.
            if (!weaponIssued)
            {
                weaponIssued = true;
                if (Config?.weapon != null && equipment != null && equipment.Primary == null)
                    equipment.AddEquipment((ThingWithComps)ThingMaker.MakeThing(Config.weapon));
            }
            if (!respawningAfterLoad) nextAuraTick = Find.TickManager.TicksGame + 60 + thingIDNumber % 60;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Dead || Downed || Config == null) return;
            int now = Find.TickManager.TicksGame;
            if (Config.role == "Radiator")
            {
                if (now >= nextAuraTick) { nextAuraTick = now + Math.Max(30, Config.auraInterval); PulseAura(now); }
                return;
            }
            if (Config.role != "Toad") return;
            if (detonateAt >= 0)
            {
                pather?.StopDead();
                if (now >= detonateAt) Detonate();
                return;
            }
            if ((now + thingIDNumber) % 15 != 0) return;
            foreach (var c in GenRadial.RadialCellsAround(Position, Config.triggerRange, true))
            {
                if (!c.InBounds(Map)) continue;
                bool threat = false;
                foreach (var thing in c.GetThingList(Map))
                    if (BlastTarget(thing) && GenSight.LineOfSight(Position, thing.Position, Map, true)) { threat = true; break; }
                if (threat)
                {
                    detonateAt = now + Config.warningTicks;
                    pather?.StopDead();
                    break;
                }
            }
        }
        private bool BlastTarget(Thing victim) => victim != null && victim != this && victim.Spawned && victim.Map == Map &&
            victim is not RimCalamity.Framework.Summoning.ISummonedSource && this.HostileTo(victim) &&
            (victim is Pawn p ? !p.Dead && !p.Downed : victim is Building_Turret);
        private void PulseAura(int now)
        {
            lastAuraTick = now;
            // One bounded local pass per second, staggered per pawn. No global pawn list or
            // persistent toxin stacks; leaving the aura stops further radiation immediately.
            foreach (var cell in GenRadial.RadialCellsAround(Position, Config.auraRadius, true))
            {
                if (!cell.InBounds(Map)) continue;
                var things = cell.GetThingList(Map);
                // Damage can kill/despawn a victim, so traverse backwards without copying.
                for (int i = things.Count - 1; i >= 0; i--)
                {
                    if (i >= things.Count || things[i] is not Pawn victim || !victim.RaceProps.IsFlesh || !BlastTarget(victim) ||
                        !GenSight.LineOfSight(Position, victim.Position, Map, true)) continue;
                    float amount = Config.auraDamage * (1f - Mathf.Clamp01(victim.GetStatValue(StatDefOf.ToxicResistance)));
                    if (amount > 0) victim.TakeDamage(new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_BeaconRadiationDamage"), amount, 0f, -1, this));
                }
            }
        }
        private void Detonate()
        {
            if (detonated || !Spawned) return;
            detonated = true;
            Map map = Map; IntVec3 center = Position;
            var victims = new HashSet<Thing>();
            foreach (var c in GenRadial.RadialCellsAround(center, Config.blastRadius, true))
                if (c.InBounds(map)) foreach (var t in c.GetThingList(map))
                    if (BlastTarget(t) && GenSight.LineOfSight(center, t.Position, map, true)) victims.Add(t);
            foreach (var victim in victims)
                if (BlastTarget(victim))
                {
                    float damage = Config.blastDamage;
                    if (victim is Pawn p) damage *= 1f - Mathf.Clamp01(p.GetStatValue(StatDefOf.ToxicResistance));
                    if (damage > 0) victim.TakeDamage(new DamageInfo(DefDatabase<DamageDef>.GetNamed("RC_BeaconRadiationDamage"), damage, .05f, -1, this));
                }
            FleckMaker.ThrowDustPuff(DrawPos, map, 1.2f);
            FleckMaker.ThrowLightningGlow(DrawPos, map, 1.3f);
            Kill(null);
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            base.DynamicDrawPhaseAt(phase, drawLoc, flip);
            if (phase != DrawPhase.Draw || !Spawned || Dead || Position.Fogged(Map)) return;
            int sinceAura = Find.TickManager.TicksGame - lastAuraTick;
            if (detonateAt >= 0) DrawRadius(Config.blastRadius, new Color(1f, .58f, .12f, .75f));
            else if (Config.role == "Radiator" && sinceAura >= 0 && sinceAura < 24)
                DrawRadius(Config.auraRadius, new Color(.68f, .76f, .26f, .48f * (1f - sinceAura / 24f)));
        }
        private void DrawRadius(float radius, Color color)
        {
            // Shared immutable 48-segment mesh and material; no per-frame mesh/list/material.
            var properties = CoastalSentryVisuals.PulseProperties;
            properties.SetColor(ShaderPropertyIDs.Color, color);
            var at = DrawPos; at.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            Graphics.DrawMesh(CoastalSentryVisuals.Ring, Matrix4x4.TRS(at, Quaternion.identity, new Vector3(radius, 1, radius)),
                CoastalSentryVisuals.PulseMaterial, 0, null, 0, properties);
        }
        public override void Kill(DamageInfo? dinfo, Hediff exactCulprit = null)
        {
            if (Dead) return;
            Map deathMap = Map; IntVec3 at = Position;
            base.Kill(dinfo, exactCulprit);
            if (!Dead || credited) return;
            credited = true;
            deathMap?.GetComponent<PrehardEventMap>()?.Killed(this, at);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref encounter, "rcPrehardEncounter"); Scribe_Values.Look(ref eventKind, "rcPrehardEventKind");
            Scribe_Values.Look(ref credited, "rcPrehardKillCredited"); Scribe_Values.Look(ref weaponIssued, "rcPrehardWeaponIssued");
            Scribe_Values.Look(ref detonateAt, "rcPrehardDetonateAt", -1); Scribe_Values.Look(ref detonated, "rcPrehardDetonated");
            Scribe_Values.Look(ref nextAuraTick, "rcPrehardAuraNext"); Scribe_Values.Look(ref lastAuraTick, "rcPrehardAuraLast", -1000);
        }
    }
}
