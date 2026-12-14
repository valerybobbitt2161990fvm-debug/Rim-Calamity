using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Material = UnityEngine.Material;
using MaterialPropertyBlock = UnityEngine.MaterialPropertyBlock;
using Graphics = UnityEngine.Graphics;

namespace RimCalamity
{
    // Only the active map draws these short-lived decorations. They do not enter saves.
    public sealed class EvilArmorVisuals : MapComponent
    {
        private const int MaxWearers = 10;
        private const int MaxGhostLayers = 3;
        private const int GhostLife = 36;
        private const int GhostFadeSteps = 8;
        private const int BubbleLife = 38;

        private readonly Dictionary<Pawn, Trail> trails = new(MaxWearers);
        private readonly List<Pawn> expired = new(MaxWearers);
        private readonly MaterialPropertyBlock bubbleProperties = new();
        private Material transparent;
        private Mesh ring, shine;
        private int previousTick = -1;
        private bool disabled, loggedShadow;

        public EvilArmorVisuals(Map map) : base(map) { }

        public override void MapComponentUpdate()
        {
            if (disabled) return;
            if (Find.CurrentMap != map || !WorldRendererUtility.DrawingMap || Find.CameraDriver == null || Find.TickManager == null)
            {
                trails.Clear();
                previousTick = -1;
                return;
            }
            try
            {
                int tick = Find.TickManager.TicksGame;
                CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(3);
                if (previousTick != tick)
                {
                    if (tick < previousTick || tick - previousTick > 120) trails.Clear();
                    previousTick = tick;
                    UpdateTrails(view, tick);
                }
                foreach (var pair in trails)
                {
                    if (Visible(pair.Key, view)) Draw(pair.Value, tick);
                }
            }
            catch (Exception exception)
            {
                disabled = true;
                trails.Clear();
                Log.Warning("[Rim Calamity] Armor movement visuals disabled on this map: " + exception);
            }
        }

        public override void MapRemoved()
        {
            trails.Clear();
            if (ring != null) UnityEngine.Object.Destroy(ring);
            if (shine != null) UnityEngine.Object.Destroy(shine);
            base.MapRemoved();
        }

        private bool Visible(Pawn pawn, CellRect view)
            => pawn.Spawned && pawn.Map == map && !pawn.Dead && !pawn.Downed &&
                view.Contains(pawn.Position) && !pawn.Position.Fogged(map) &&
                pawn.Drawer?.renderer != null && !pawn.IsPsychologicallyInvisible();

        private void UpdateTrails(CellRect view, int tick)
        {
            expired.Clear();
            foreach (var pair in trails)
            {
                if (!Visible(pair.Key, view) ||
                    (pair.Value.Shadow ? !EvilArmorEffects.HasShadowSet(pair.Key) : !EvilArmorEffects.HasCrimsonSet(pair.Key)) ||
                    (pair.Key.pather?.Moving != true && tick - pair.Value.LastEmission > BubbleLife))
                    expired.Add(pair.Key);
            }
            foreach (Pawn pawn in expired) trails.Remove(pawn);
            expired.Clear();

            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.apparel == null || !Visible(pawn, view)) continue;
                Vector3 position = pawn.DrawPos;
                if (!trails.TryGetValue(pawn, out Trail trail))
                {
                    if (trails.Count >= MaxWearers) continue;
                    bool shadow = EvilArmorEffects.HasShadowSet(pawn);
                    if (!shadow && (pawn.pather?.Moving != true || !EvilArmorEffects.HasCrimsonSet(pawn))) continue;
                    trail = new Trail(shadow, position, tick);
                    trails.Add(pawn, trail);
                    continue;
                }
                if (!trail.Shadow && pawn.pather?.Moving != true) continue;
                Vector3 movement = position - trail.LastPosition;
                movement.y = 0;
                if (movement.sqrMagnitude > 4f)
                {
                    // Do not stretch a trail across a teleport or large camera/tick gap.
                    trails[pawn] = new Trail(trail.Shadow, position, tick);
                    continue;
                }
                if (movement.sqrMagnitude < .0324f || tick - trail.LastEmission < (trail.Shadow ? 7 : 8)) continue;
                if (trail.Shadow)
                {
                    GhostFrame frame = trail.Ghosts[trail.Next++ % trail.Ghosts.Length];
                    SaveGhost(pawn, position - movement.normalized * .44f, frame, tick);
                }
                else
                {
                    int serial = trail.Next++;
                    Vector3 perpendicular = new Vector3(movement.z, 0f, -movement.x).normalized;
                    float side = (serial & 1) == 0 ? 1f : -1f;
                    trail.Bubbles[serial % trail.Bubbles.Length] = new Bubble(tick,
                        position - movement.normalized * .22f + perpendicular * (.25f * side),
                        side, .16f + .036f * (serial % 3));
                }
                trail.LastPosition = position;
                trail.LastEmission = tick;
            }
        }

        private void SaveGhost(Pawn pawn, Vector3 position, GhostFrame frame, int tick)
        {
            frame.Count = 0;
            frame.Tick = tick;
            if (pawn.story?.bodyType == null) return;
            PawnRenderer renderer = pawn.Drawer.renderer;
            Rot4 facing = pawn.Rotation;
            Mesh body = HumanlikeMeshPoolUtility.GetHumanlikeBodySetForPawn(pawn).MeshAt(facing);
            Mesh head = HumanlikeMeshPoolUtility.GetHumanlikeHeadSetForPawn(pawn).MeshAt(facing);
            Vector3 headOffset = renderer.BaseHeadOffsetAt(facing);
            Vector3 bodyPos = new Vector3(position.x, AltitudeLayer.Pawn.AltitudeFor() - .05f, position.z);
            Vector3 headPos = new Vector3(position.x + headOffset.x, bodyPos.y + .015f, position.z + headOffset.z);
            string bodyType = pawn.story.bodyType.defName;
            string fallback = pawn.gender == Gender.Female ? "Female" : "Male";
            string direction = facing == Rot4.North ? "north" : facing == Rot4.South ? "south" : "east";

            // Draw only the three armor sprites. Their transparent areas stay empty
            // regardless of which mod draws the wearer's head, face or body.
            AddLayer(frame, body, ShadowTexture("Greaves", direction, bodyType, fallback), bodyPos + new Vector3(0f, .005f, 0f));
            AddLayer(frame, body, ShadowTexture("Armor", direction, bodyType, fallback), bodyPos + new Vector3(0f, .010f, 0f));
            AddLayer(frame, head, ShadowTexture("Helmet", direction, null, null), headPos + new Vector3(0f, .005f, 0f));
            if (!loggedShadow && Prefs.DevMode && frame.Count > 0)
            {
                loggedShadow = true;
                Log.Message($"[Rim Calamity] Shadow armor trail emitted ({frame.Count} visible layers).");
            }
        }

        private static Texture2D ShadowTexture(string piece, string direction, string bodyType, string fallback)
        {
            const string path = "RimCalamity/EvilArmor/Shadow/";
            if (bodyType == null) return ContentFinder<Texture2D>.Get($"{path}{piece}_{direction}", false);
            return ContentFinder<Texture2D>.Get($"{path}{piece}_{bodyType}_{direction}", false) ??
                ContentFinder<Texture2D>.Get($"{path}{piece}_{fallback}_{direction}", false);
        }

        private static void AddLayer(GhostFrame frame, Mesh mesh, Texture texture, Vector3 position)
        {
            if (mesh == null || texture is not Texture2D sprite || frame.Count >= MaxGhostLayers) return;
            frame.Layers[frame.Count++] = new GhostLayer(mesh, sprite, position);
        }

        private void Draw(Trail trail, int tick)
        {
            transparent ??= MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, Color.white);
            if (trail.Shadow)
            {
                foreach (GhostFrame frame in trail.Ghosts)
                {
                    int age = tick - frame.Tick;
                    if (frame.Count == 0 || age < 0 || age >= GhostLife) continue;
                    // A bounded palette lets MaterialPool reuse the materials for each
                    // sprite; binding the texture in the material is the normal map path.
                    int step = Mathf.CeilToInt((GhostLife - age) * GhostFadeSteps / (float)GhostLife);
                    Color tint = new Color(1f, .64f, 1f, .84f * step / GhostFadeSteps);
                    for (int i = 0; i < frame.Count; i++)
                    {
                        GhostLayer layer = frame.Layers[i];
                        if (!layer.Position.ToIntVec3().InBounds(map) || layer.Position.ToIntVec3().Fogged(map)) continue;
                        var material = MaterialPool.MatFrom(layer.Texture, ShaderDatabase.Transparent, tint);
                        Graphics.DrawMesh(layer.Mesh, Matrix4x4.TRS(layer.Position, Quaternion.identity, Vector3.one), material, 0);
                    }
                }
                return;
            }
            foreach (Bubble bubble in trail.Bubbles)
            {
                int age = tick - bubble.Tick;
                if (bubble.Diameter <= 0f || age < 0 || age >= BubbleLife) continue;
                float t = age / (float)BubbleLife;
                float alpha = .76f * Mathf.Min(1f, .24f + t * 5f) * (1f - t);
                Vector3 point = bubble.Position + new Vector3(.17f * t * bubble.Side + .04f * Mathf.Sin(t * 5f), 0f, .57f * t);
                if (!point.ToIntVec3().InBounds(map) || point.ToIntVec3().Fogged(map)) continue;
                point.y = AltitudeLayer.MoteOverhead.AltitudeFor();
                float size = bubble.Diameter * (1f + .28f * t);
                Matrix4x4 transform = Matrix4x4.TRS(point, Quaternion.identity, new Vector3(size, 1f, size));
                ring ??= Arc("Crimson bubble", 0f, 360f, 20, .5f, .413f);
                shine ??= Arc("Crimson bubble glint", 49f, 118f, 6, .383f, .303f);
                bubbleProperties.SetColor("_Color", new Color(.90f, .13f, .25f, alpha));
                Graphics.DrawMesh(ring, transform, transparent, 0, null, 0, bubbleProperties);
                bubbleProperties.SetColor("_Color", new Color(1f, .57f, .64f, alpha));
                Graphics.DrawMesh(shine, transform, transparent, 0, null, 0, bubbleProperties);
            }
        }

        private static Mesh Arc(string name, float from, float to, int segments, float outer, float inner)
        {
            var vertices = new Vector3[(segments + 1) * 2];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float angle = Mathf.Lerp(from, to, i / (float)segments) * Mathf.Deg2Rad;
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                int v = i * 2;
                vertices[v] = direction * outer;
                vertices[v + 1] = direction * inner;
                uv[v] = uv[v + 1] = new Vector2(.5f, .5f);
                if (i == segments) continue;
                int j = i * 6;
                triangles[j] = v;
                triangles[j + 1] = v + 1;
                triangles[j + 2] = v + 2;
                triangles[j + 3] = v + 2;
                triangles[j + 4] = v + 1;
                triangles[j + 5] = v + 3;
            }
            var mesh = new Mesh { name = name, vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private sealed class Trail
        {
            internal readonly bool Shadow;
            internal readonly GhostFrame[] Ghosts;
            internal readonly Bubble[] Bubbles;
            internal Vector3 LastPosition;
            internal int Next, LastEmission;

            internal Trail(bool shadow, Vector3 position, int tick)
            {
                Shadow = shadow;
                LastPosition = position;
                LastEmission = tick - 8;
                if (shadow) Ghosts = new[] { new GhostFrame(), new GhostFrame(), new GhostFrame(), new GhostFrame() };
                else Bubbles = new Bubble[4];
            }
        }

        private sealed class GhostFrame
        {
            internal int Count, Tick;
            internal readonly GhostLayer[] Layers = new GhostLayer[MaxGhostLayers];
        }

        private readonly record struct GhostLayer(Mesh Mesh, Texture2D Texture, Vector3 Position);
        private readonly record struct Bubble(int Tick, Vector3 Position, float Side, float Diameter);
    }
}
