using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed partial class SkeletronHead : EvilBossPawn
    {
        private const float HoverSpeed = .061f;
        private const float ChargeSpeed = .105f;
        private const float NormalChargeSpeed = .088f;
        private static Material handArmorFill, handArmorEdge, spinArmorFill, spinArmorEdge;

        private int age;
        private int nextArmedSkullAt;
        private Dictionary<int,int> hits = new();
        private List<SkeletronHand> hands = new();
        private bool voodooRematch;
        private Pawn prey;
        internal Pawn Prey => prey;
        protected override float BaseBossHealth => 750f;
        public override bool ShowBossBar => true;
        private float EffectiveChargeSpeed => EncounterDifficulty == RCBossDifficulty.Normal ? NormalChargeSpeed : ChargeSpeed;
        internal bool HandArmorActive => EncounterDifficulty != RCBossDifficulty.Normal && HasLivingHands();
        internal bool DeathSpinArmorActive => EncounterDifficulty == RCBossDifficulty.Death && !HasLivingHands() && Spinning;

        internal bool Spinning
        {
            get
            {
                if (unarmedPhase != UnarmedPhase.Armed) return unarmedPhase == UnarmedPhase.Charge;
                if (EncounterDifficulty == RCBossDifficulty.Normal && !HasLivingHands())
                    return age % 270 >= 150;
                return age % 420 >= 300;
            }
        }

        private float HoverTilt => Mathf.Sin(age * .035f) * 7f;
        internal Vector3 SkullCenter => DrawPos + new Vector3(0f, 0f, .18f);
        private float SkullAngle => Spinning ? (unarmedPhase == UnarmedPhase.Charge ? phaseTicks : age) * 13f : HoverTilt;
        internal float SkullExtent(Vector3 outward)
        {
            // Project the opaque skull outline (220 x 310 pixels in a 320-square sprite) onto this direction.
            Vector3 local = Quaternion.AngleAxis(-SkullAngle, Vector3.up) * outward;
            return Mathf.Sqrt(1.24f * 1.24f * local.x * local.x + 1.75f * 1.75f * local.z * local.z);
        }
        public override string BattleStatus
        {
            get
            {
                string status = (unarmedPhase switch
                {
                    UnarmedPhase.Retreat => "RC_SkeletronRetreat",
                    UnarmedPhase.Volley => "RC_SkeletronSkullVolley",
                    _ => Spinning ? "RC_SkeletronSpin" : "RC_SkeletronHover"
                }).Translate();
                if (HandArmorActive) return status + "（头颅减伤90%）";
                if (DeathSpinArmorActive) return status + "（旋转减伤50%）";
                return status;
            }
        }

        public override float ReceiveBossDamage(float amount)
        {
            // 复仇与死亡：手掌未全破时头颅享 90% 免伤；死亡二阶段旋转状态下头颅享 50% 免伤
            if (HandArmorActive) amount *= .10f;
            else if (DeathSpinArmorActive) amount *= .50f;
            return base.ReceiveBossDamage(amount);
        }

        internal static SkeletronHead SpawnFight(Map map, IntVec3 cell, bool rematch,
            IntVec3? leftHand = null, IntVec3? rightHand = null)
        {
            var head = (SkeletronHead)PawnGenerator.GeneratePawn(
                DefDatabase<PawnKindDef>.GetNamed("RC_SkeletronKind"), Faction.OfInsects);
            head.voodooRematch = rematch;
            try
            {
                GenSpawn.Spawn(head, cell, map);
                head.SpawnHands(leftHand, rightHand);
                return head;
            }
            catch
            {
                if (head.Spawned) head.Destroy(DestroyMode.Vanish);
                throw;
            }
        }

        internal void SummonHands() => SpawnHands(null, null);

        private void SpawnHands(IntVec3? leftHand, IntVec3? rightHand)
        {
            var kind=DefDatabase<PawnKindDef>.GetNamed("RC_SkeletronHandKind");
            foreach(int side in new[]{-1,1})
            {
                var hand=(SkeletronHand)PawnGenerator.GeneratePawn(kind,Faction.OfInsects);
                hand.Attach(this,side);
                hand.SetEncounterDifficulty(EncounterDifficulty);
                IntVec3 start=(side < 0 ? leftHand : rightHand) ?? (Position + new IntVec3(side * 3, 0, -1));
                hands.Add(hand);
                GenSpawn.Spawn(hand, start.InBounds(Map) ? start : Position,Map);
            }
        }
        protected override void TickEncounter()
        {
            age++;
            if(age%30==1 || prey is not {Spawned:true,Dead:false,Downed:false} || prey.Map!=Map)
                prey = Target(voodooRematch ? float.MaxValue : 300f);
            if(prey==null)
            {
                if (voodooRematch && age % 180 == 0 && !Map.mapPawns.FreeColonistsSpawned.Any(p => !p.Downed))
                    Destroy(DestroyMode.Vanish);
                return;
            }
            bool handsAlive = HasLivingHands();
            // 普通难度：只在手掌拍击与低速头颅旋转撞击间切换，不进入骷髅弹幕二阶段
            if (EncounterDifficulty != RCBossDifficulty.Normal && (unarmedPhase != UnarmedPhase.Armed || !handsAlive))
            {
                TickUnarmedAttack();
                return;
            }
            bool spinning = Spinning;
            Vector3 goal=Flat(prey.DrawPos);
            if(!spinning) goal+=new Vector3(Mathf.Sin(age*.018f)*3.4f,0f,5.4f);
            Fly(goal, spinning ? EffectiveChargeSpeed : HoverSpeed);
            if(spinning)
            {
                Contact(1.6f,15f,hits,55);
                if (nextArmedSkullAt < age + 55) nextArmedSkullAt = age + 55;
            }
            else if (EncounterDifficulty != RCBossDifficulty.Normal && handsAlive)
            {
                // 复仇与死亡一阶段：手掌未击破时盘旋期间间歇性发射单个骷髅头弹幕
                if (nextArmedSkullAt <= 0) nextArmedSkullAt = age + 110;
                if (age >= nextArmedSkullAt)
                {
                    SkeletronSkullVolley.FireSingle(this, prey);
                    nextArmedSkullAt = age + Rand.RangeInclusive(105, 135);
                }
            }
        }
        private void Fly(Vector3 goal,float speed)
        {
            Vector3 next=Vector3.MoveTowards(flightPosition,goal,speed);
            if(next.ToIntVec3().InBounds(Map)) MoveTo(next);
        }
        protected override void SettleDefeatReward(Map m,IntVec3 cell)
        {
            if (voodooRematch)
                m.GetComponent<EvilBossRewards>().QueueSkeletron(cell, includeMementos: false, id: thingIDNumber);
            else
                m.GetComponent<DungeonCurse>().Defeat(this);
        }
        protected override void CleanupEncounter()
        {
            SkeletronSkullVolley.Clear(this);
            if(hands == null) return;
            foreach(var hand in hands)
                if(hand is { Spawned:true, Dead:false }) hand.Destroy(DestroyMode.Vanish);
            hands.Clear();
        }
        public override void DynamicDrawPhaseAt(DrawPhase phase,Vector3 drawLoc,bool flip=false)
        {
            if(!Spawned || Dead){base.DynamicDrawPhaseAt(phase,drawLoc,flip);return;}
            if(phase!=DrawPhase.Draw || Position.Fogged(Map)) return;
            if (HandArmorActive) DrawArmorAura(SkullCenter, isSpin: false);
            else if (DeathSpinArmorActive) DrawArmorAura(SkullCenter, isSpin: true);
            Graphic sprite=kindDef.lifeStages[0].bodyGraphicData.Graphic;
            EyeDrawing.Draw(SkullCenter + Vector3.up * .04f,sprite.MatSingle,sprite.drawSize.x,sprite.drawSize.y,SkullAngle);
        }

        private void DrawArmorAura(Vector3 center, bool isSpin)
        {
            handArmorFill ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.34f, .52f, .86f, .15f));
            handArmorEdge ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.68f, .86f, 1f, .62f));
            spinArmorFill ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.52f, .88f, 1f, .18f));
            spinArmorEdge ??= SolidColorMaterials.SimpleSolidColorMaterial(new Color(.86f, .96f, 1f, .76f));
            float radius = (isSpin ? 2.15f : 2.30f) + Mathf.Sin(Now * (isSpin ? .22f : .09f)) * .10f;
            Vector3 ringCenter = new Vector3(center.x, AltitudeLayer.MetaOverlays.AltitudeFor() - .01f, center.z);
            SlimeDrawing.DrawDisc(ringCenter, radius, isSpin ? spinArmorFill : handArmorFill);
            ringCenter.y += .004f;
            const int segments = 24;
            float spin = Now * (isSpin ? .12f : .02f);
            Vector3 prev = Vector3.zero;
            Material edge = isSpin ? spinArmorEdge : handArmorEdge;
            for (int i = 0; i <= segments; i++)
            {
                float a = spin + i * (2f * Mathf.PI / segments);
                Vector3 next = ringCenter + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                if (i > 0) SlimeDrawing.DrawStrip(prev, next, .08f, edge);
                prev = next;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref age,"rcSkeletronAge");
            Scribe_Values.Look(ref nextArmedSkullAt, "rcSkeletronNextArmedSkullAt");
            Scribe_Values.Look(ref voodooRematch, "rcSkeletronVoodooRematch");
            Scribe_Collections.Look(ref hands,"rcSkeletronHands",LookMode.Reference);
            Scribe_Collections.Look(ref hits,"rcSkeletronHeadHitCooldowns",LookMode.Value,LookMode.Value);
            ExposeUnarmedAttack();
            if(Scribe.mode==LoadSaveMode.PostLoadInit)
            {
                hands ??= new();
                hits ??= new();
            }
        }
    }
    public sealed partial class SkeletronHand : EvilBossPawn
    {
        private const float ReturnSpeed = .115f;
        private const float SwipeSpeed = .235f;
        private const float UpperArmLength = 3.10f;
        private const float ForearmLength = 2.80f;
        private const float HandDrawScale = 1.50f;
        private const float BoneWidthScale = 1.36f;
        private const float ShoulderClearance = .85f;
        // The centre of the carpal joint is 44% of the sprite height below its centre.
        private const float PalmToWrist = .44f;
        private SkeletronHead head;
        private int side, age;
        private Vector3 swipe;
        private Vector3 outwardDirection;
        private Dictionary<int,int> hits=new();
        protected override float BaseBossHealth => 190f;
        internal void Attach(SkeletronHead owner,int direction){head=owner;side=direction;age=side<0?0:90;}
        protected override void TickEncounter()
        {
            if (head is not { Spawned: true, Dead: false } || head.Map != Map) { Destroy(DestroyMode.Vanish); return; }
            TickHandBehavior();
            if (Spawned && !Dead) TickArmPose();
        }
        protected override void SettleDefeatReward(Map m,IntVec3 cell) { }

        private Mesh ArmMesh => side < 0 ? MeshPool.plane10Flip : MeshPool.plane10;

        public override void DynamicDrawPhaseAt(DrawPhase phase,Vector3 drawLoc,bool flip=false)
        {
            if(!Spawned || Dead){base.DynamicDrawPhaseAt(phase,drawLoc,flip);return;}
            if(phase!=DrawPhase.Draw || Position.Fogged(Map)) return;
            if (head is not { Spawned:true, Dead:false } || head.Map != Map) return;
            Graphic sprite = kindDef.lifeStages[0].bodyGraphicData.Graphic;
            Vector2 handSize = sprite.drawSize * HandDrawScale;
            float wristOffset = handSize.y * PalmToWrist;
            Vector3 palm = DrawPos;
            var pose = ArmPose(palm, wristOffset);
            DrawBone(pose.shoulder, pose.elbow, ArmMesh, SkeletronBoneArt.UpperArm, -.03f);
            DrawBone(pose.elbow, pose.wrist, ArmMesh, SkeletronBoneArt.Forearm, -.015f);
            Quaternion rotation = Quaternion.AngleAxis(Mathf.Atan2(pose.fingers.x, pose.fingers.z) * Mathf.Rad2Deg, Vector3.up);
            // The wrist is just left of centre in the unmirrored artwork.
            Vector3 handOrigin = palm + rotation * new Vector3(side * .015f * handSize.x, .025f, 0f);
            Graphics.DrawMesh(ArmMesh, Matrix4x4.TRS(handOrigin, rotation, new Vector3(handSize.x, 1f, handSize.y)),
                sprite.MatSingle, 0, null, 0);
        }
        private void DrawBone(Vector3 from, Vector3 to, Mesh mesh, Material material, float depth)
        {
            Vector3 axis = from - to; // The upper end of each bone is at the top of its sprite.
            float length = axis.magnitude;
            if (length < .01f) return;
            int steps = Mathf.CeilToInt(length * 2f);
            for (int i = 0; i <= steps; i++)
            {
                IntVec3 cell = Vector3.Lerp(from, to, (float)i / steps).ToIntVec3();
                if (!cell.InBounds(Map) || cell.Fogged(Map)) return;
            }
            float height = length + .10f; // Overlap rounded caps at each joint.
            float width = height * material.mainTexture.width / material.mainTexture.height * BoneWidthScale;
            Quaternion rotation = Quaternion.AngleAxis(Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg, Vector3.up);
            Vector3 center = (from + to) * .5f + Vector3.up * depth;
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(center, rotation, new Vector3(width, 1f, height)), material, 0, null, 0);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_References.Look(ref head,"rcSkeletronHead");
            Scribe_Values.Look(ref side,"rcSkeletronSide"); Scribe_Values.Look(ref age,"rcSkeletronHandAge");
            Scribe_Values.Look(ref swipe,"rcSkeletronSwipe");
            Scribe_Values.Look(ref outwardDirection, "rcSkeletronOutwardDirection");
            ExposeHandBehavior();
            ExposeArmPose();
        }
    }

    [StaticConstructorOnStartup]
    internal static class SkeletronBoneArt
    {
        internal static readonly Material UpperArm = MaterialPool.MatFrom("RimCalamity/Dungeon/SkeletronUpperArm", ShaderDatabase.Cutout);
        internal static readonly Material Forearm = MaterialPool.MatFrom("RimCalamity/Dungeon/SkeletronForearm", ShaderDatabase.Cutout);
    }
}
