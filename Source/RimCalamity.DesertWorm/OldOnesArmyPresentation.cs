using System;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimCalamity
{
    public sealed partial class OldOnesArmyEnemy
    {
        // Native post-tick job facing runs AFTER our movement tick. Keep the art heading with
        // the event controller instead of reading that unrelated native job's Rotation at draw time.
        private int visualFacing = -1;
        private int hurtAt = -1000, impactAt = -1000, attackReleasedAt = -1000;
        private Vector3 recoilDirection;
        public Rot4 VisualFacing => visualFacing < 0 ? Rotation : new Rot4(visualFacing);

        public override void PostApplyDamage(DamageInfo dinfo, float totalDamageDealt)
        {
            base.PostApplyDamage(dinfo, totalDamageDealt);
            if (!Spawned || Dead || totalDamageDealt <= 0f || !dinfo.Def.harmsHealth || !dinfo.Def.ExternalViolenceFor(this)) return;
            int now = Find.TickManager.TicksGame;
            hurtAt = now;
            recoilDirection = dinfo.Instigator?.Spawned == true && dinfo.Instigator.Map == Map
                ? (DrawPos - dinfo.Instigator.DrawPos).Yto0().normalized
                : Quaternion.AngleAxis(dinfo.Angle < 0 ? 0 : dinfo.Angle, Vector3.up) * Vector3.forward;
            // Recoil below changes only the render position. No stun, path displacement, attack
            // delay, or movement-speed change, including hits from melee summons.
            if (now - impactAt < 6) return;
            impactAt = now;
            OldOnesArmyPresentation.Impact(DrawPos - recoilDirection * .16f, Map);
            if (dinfo.Instigator is RimCalamity.Framework.Summoning.ISummonedSource)
                OldOnesArmyPresentation.ContactSound(this, false);
        }

        private void ContactFeedback(Thing victim)
        {
            Vector3 point = Vector3.Lerp(DrawPos, victim.DrawPos, .72f);
            OldOnesArmyPresentation.Impact(point, Map);
            OldOnesArmyPresentation.ContactSound(victim, victim is not Pawn);
        }

        private Vector3 CombatDrawOffset(int now, out float tilt)
        {
            Vector3 offset = Vector3.zero;
            tilt = 0;
            Vector3 toward = (attackPoint - position).normalized;
            float side = toward.x < 0 ? -1 : 1;
            if (attackAt > now)
            {
                float windup = 1f - Mathf.Clamp01((attackAt - now) / (float)Math.Max(1, AttackWindup));
                offset -= toward * (.11f * windup);
                tilt = -side * 7f * windup;
            }
            else if (now >= attackReleasedAt && now - attackReleasedAt < 16 && Config.role != "Wyvern")
            {
                float swing = 1f - (now - attackReleasedAt) / 16f;
                offset += toward * (!UsesProjectile ? .28f : .16f) * swing * swing;
                tilt = side * 11f * swing;
            }
            int sinceHit = now - hurtAt;
            if (sinceHit >= 0 && sinceHit < 14)
            {
                float recover = 1f - sinceHit / 14f;
                offset += recoilDirection * (.15f * recover * recover);
                tilt += (recoilDirection.x < 0 ? -1 : 1) * 8f * recover;
            }
            return offset;
        }

        private void DrawCombatBody(Graphic graphic)
        {
            int now = Find.TickManager.TicksGame;
            Vector3 at = DrawPos + CombatDrawOffset(now, out float tilt); at.y += .02f;
            if (Config.role == "Wyvern" || Config.role == "DarkMage") at.z += .12f + Mathf.Sin((now + thingIDNumber) * .055f) * .05f;
            else if (moving) at.z += Mathf.Abs(Mathf.Sin(now * .16f)) * .035f;
            Rot4 facing = VisualFacing;
            bool multi = graphic is Graphic_Multi;
            bool mirror = multi ? (facing == Rot4.West && graphic.WestFlipped || facing == Rot4.East && graphic.EastFlipped) : facesWest;
            float hurt = Mathf.Clamp01(1f - (now - hurtAt) / 14f);
            Color tint = Color.Lerp(Color.white, new Color(1f, .22f, .18f), hurt * .85f);
            if (facing == Rot4.North) DrawHeldWeapon(at, tilt, facing, now, tint);
            OldOnesArmyPresentation.DrawTinted(mirror ? MeshPool.plane10Flip : MeshPool.plane10,
                at, tilt, Config.drawSize, Config.drawSize, multi ? graphic.MatAt(facing, this) : graphic.MatSingle, tint);
            if (facing != Rot4.North) DrawHeldWeapon(at, tilt, facing, now, tint);
        }

        private void DrawHeldWeapon(Vector3 bodyAt, float bodyTilt, Rot4 facing, int now, Color tint)
        {
            ThingWithComps held = equipment?.Primary;
            if (Config.weapon == null || held == null || held.Destroyed) return;
            bool bomb = Config.role == "Bomber";
            Vector3 at = bodyAt;
            float side = facing == Rot4.West || facing == Rot4.North ? -1f : 1f;
            at.x += side * (bomb ? .29f : .30f);
            at.z += facing == Rot4.North ? .09f : facing == Rot4.South ? -.21f : -.11f;
            // Keep the north-facing javelin behind the body, but expose its shaft beside
            // the arm and its tip above the helmet instead of burying both in the sprite.
            if (!bomb && facing == Rot4.North) { at.x -= .12f; at.z += .07f; }
            at.y += facing == Rot4.North ? -.01f : .015f;
            Vector3 aim = (attackPoint - position).Yto0();
            bool attacking = attackAt > now || now >= attackReleasedAt && now - attackReleasedAt < 16;
            float angle = bomb ? bodyTilt : (attacking && aim.sqrMagnitude > .001f ? aim.AngleFlat() : facing.AsAngle) - 45f + bodyTilt;
            if (attackAt > now)
            {
                float windup = 1f - Mathf.Clamp01((attackAt - now) / (float)Math.Max(1, AttackWindup));
                at.z += .10f * windup;
                angle -= side * (bomb ? 14f : 18f) * windup;
            }
            Vector2 size = held.def.graphicData.drawSize;
            // Equipment supplies the actual graphic. These are shared native meshes and
            // cached Graphic materials; drawing creates no mesh, material or collection.
            OldOnesArmyPresentation.DrawTinted(MeshPool.plane10, at, angle, size.x, size.y,
                held.Graphic.MatSingle, tint);
        }
    }

    public sealed partial class Thing_EtherianPortal
    {
        private const int Columns = 8, Rows = 12;
        private Mesh flowingFrame;
        private Vector3[] frameVertices;
        private int meshTick = int.MinValue;

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!Spawned || Position.Fogged(Map)) return;
            int now = Find.TickManager.TicksGame;
            if (flowingFrame == null) CreateFrame();
            if (meshTick != now)
            {
                meshTick = now;
                float time = now / 60f + thingIDNumber % 31;
                for (int y = 0; y <= Rows; y++)
                    for (int x = 0; x <= Columns; x++)
                    {
                        float u = x / (float)Columns, v = y / (float)Rows;
                        float envelope = Mathf.Sin(v * Mathf.PI);
                        float ripple = Mathf.Sin(v * 13f - time * 4f + u * 3f) * .018f * envelope;
                        frameVertices[y * (Columns + 1) + x] = new Vector3(
                            (u - .5f) * (1f + .04f * Mathf.Sin(time * 2.6f)) + ripple, 0,
                            -.5f + v * (1f + .025f * Mathf.Sin(time * 2.6f + .7f)));
                    }
                flowingFrame.vertices = frameVertices;
                flowingFrame.RecalculateBounds();
            }
            Vector2 size = def.graphicData.drawSize;
            Graphics.DrawMesh(flowingFrame, Matrix4x4.TRS(drawLoc, Quaternion.identity, new Vector3(size.x, 1, size.y)), Graphic.MatSingle, 0);
            // Only the light INSIDE the opening spins. The upright frame stays anchored on the ground.
            Vector3 center = drawLoc; center.y += .014f; center.z += size.y * .015f;
            OldOnesArmyPresentation.PortalSwirl(center, size, now / 60f + thingIDNumber % 31);
        }

        private void CreateFrame()
        {
            frameVertices = new Vector3[(Columns + 1) * (Rows + 1)];
            var uv = new Vector2[frameVertices.Length];
            var triangles = new int[Columns * Rows * 6];
            for (int y = 0; y <= Rows; y++)
                for (int x = 0; x <= Columns; x++) uv[y * (Columns + 1) + x] = new Vector2(x / (float)Columns, y / (float)Rows);
            int index = 0;
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Columns; x++)
                {
                    int i = y * (Columns + 1) + x;
                    triangles[index++] = i; triangles[index++] = i + Columns + 1; triangles[index++] = i + 1;
                    triangles[index++] = i + 1; triangles[index++] = i + Columns + 1; triangles[index++] = i + Columns + 2;
                }
            flowingFrame = new Mesh { name = "Etherian flowing portal", vertices = frameVertices, uv = uv, triangles = triangles };
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            base.DeSpawn(mode);
            if (flowingFrame != null) UnityEngine.Object.Destroy(flowingFrame);
            flowingFrame = null; frameVertices = null; meshTick = int.MinValue;
        }
    }

    [StaticConstructorOnStartup]
    internal static class OldOnesArmyPresentation
    {
        private static readonly Material ink = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, Color.white);
        private static readonly MaterialPropertyBlock properties = new();
        private static readonly Mesh curl = MakeCurl();
        private static readonly SoundDef fleshContact = DefDatabase<SoundDef>.GetNamed("Pawn_Melee_Punch_HitPawn");
        private static readonly SoundDef hardContact = DefDatabase<SoundDef>.GetNamed("Pawn_Melee_Punch_HitBuilding_Stone");

        internal static void DrawTinted(Mesh mesh, Vector3 center, float angle, float width, float height, Material mat, Color color)
        {
            properties.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(center, Quaternion.Euler(0, angle, 0), new Vector3(width, 1, height)), mat, 0, null, 0, properties);
        }
        internal static void ContactSound(Thing target, bool hard)
        {
            if (target?.Spawned == true) (hard ? hardContact : fleshContact).PlayOneShot(SoundInfo.InMap(target));
        }
        internal static void Impact(Vector3 point, Map map)
        {
            if (map?.flecks == null || !point.ToIntVec3().InBounds(map)) return;
            FleckMaker.Static(point, map, FleckDefOf.ExplosionFlash, .23f);
            FleckMaker.ThrowDustPuff(point, map, .23f);
        }
        internal static void DeathPuff(Vector3 point, Map map, bool skeleton)
        {
            if (map?.flecks == null) return;
            FleckMaker.ThrowDustPuff(point, map, skeleton ? .65f : .5f);
            FleckMaker.ThrowLightningGlow(point, map, .35f);
        }

        internal static void PortalSwirl(Vector3 center, Vector2 size, float time)
        {
            // Elliptical transform outside rotation keeps every curl within the tall opening.
            Matrix4x4 ellipse = Matrix4x4.TRS(center, Quaternion.identity, new Vector3(size.x * .205f, 1, size.y * .30f));
            for (int i = 0; i < 3; i++)
            {
                float pulse = .5f + .5f * Mathf.Sin(time * 3f + i * 2f);
                properties.SetColor(ShaderPropertyIDs.Color, Color.Lerp(new Color(.48f, .12f, .8f, .55f), new Color(.92f, .46f, 1f, .8f), pulse));
                Graphics.DrawMesh(curl, ellipse * Matrix4x4.Rotate(Quaternion.Euler(0, -time * 72f + i * 120f, 0)), ink, 0, null, 0, properties);
            }
        }
        private static Mesh MakeCurl()
        {
            const int steps = 32;
            var vertices = new Vector3[(steps + 1) * 2]; var uv = new Vector2[vertices.Length]; var indices = new int[steps * 6];
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps, angle = (t * 185f) * Mathf.Deg2Rad;
                float radius = .18f + t * .72f, width = .055f * Mathf.Sin(t * Mathf.PI);
                Vector3 dir = new(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                vertices[i * 2] = dir * (radius - width); vertices[i * 2 + 1] = dir * (radius + width);
                if (i == steps) continue;
                int n = i * 6, v = i * 2;
                indices[n] = v; indices[n + 1] = v + 2; indices[n + 2] = v + 1;
                indices[n + 3] = v + 2; indices[n + 4] = v + 3; indices[n + 5] = v + 1;
            }
            var result = new Mesh { name = "Etherian portal energy curl", vertices = vertices, uv = uv, triangles = indices };
            result.RecalculateNormals(); result.RecalculateBounds(); return result;
        }
    }
}
