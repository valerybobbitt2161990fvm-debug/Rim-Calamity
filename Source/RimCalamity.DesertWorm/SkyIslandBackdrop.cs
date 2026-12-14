using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    // Far scenery and cloud parallax adapted from YeXiaoYang's RimSkyBlock: Skyland (3734224496).
    public sealed class MapDrawLayer_SkyIslandBackdrop : MapDrawLayer
    {
        private const string IslandGenerator = "RC_SkyIslandPocket";
        private const string GroundTexture = "RimCalamity/SkyIsland/DistantGround";
        private const string CloudTexture = "RimCalamity/SkyIsland/CloudVeil";
        private const float GroundCameraFollow = 0.62f;
        private const float CloudCameraFollow = 0.30f;
        private const int GroundRenderQueue = 1980;
        private const int CloudRenderQueue = 1981;

        private static Material groundMaterial;
        private static Material cloudMaterial;
        private static float groundAspect;
        private static float cloudAspect;
        private Vector3 groundSize;
        private Vector3 cloudSize;

        // RimWorld discovers global draw layers through their public Map constructor.
        public MapDrawLayer_SkyIslandBackdrop(Map map) : base(map) { }

        public override bool Visible => AppliesTo(Map);

        internal static bool AppliesTo(Map map) =>
            map != null && !map.Disposed && map.info?.parent?.MapGeneratorDef?.defName == IslandGenerator;

        public override void Regenerate()
        {
            Dirty = false;
            if (!Visible) return;

            if (groundMaterial == null)
            {
                Texture2D ground = ContentFinder<Texture2D>.Get(GroundTexture, false);
                groundAspect = ground != null ? ground.width / (float)ground.height : 1f;
                groundMaterial = MaterialPool.MatFrom(
                    ground ?? BaseContent.WhiteTex, ShaderDatabase.Transparent,
                    ground != null ? Color.white : new Color(.38f, .57f, .68f), GroundRenderQueue);

                Texture2D clouds = ContentFinder<Texture2D>.Get(CloudTexture, false);
                if (clouds != null)
                {
                    cloudAspect = clouds.width / (float)clouds.height;
                    cloudMaterial = MaterialPool.MatFrom(clouds, ShaderDatabase.Transparent,
                        Color.white, CloudRenderQueue);
                }
            }

            groundSize = SizeToCoverMap(groundAspect);
            if (cloudMaterial != null)
                cloudSize = SizeToCoverMap(cloudAspect);
        }

        public override void DrawLayer()
        {
            if (!Visible) return;
            if (groundSize.x <= 0f) Regenerate();

            Vector3 mapCenter = new Vector3(Map.Size.x * .5f, 0f, Map.Size.z * .5f);
            Camera camera = Find.Camera;
            Vector3 offset = camera != null ? camera.transform.position - mapCenter : Vector3.zero;
            offset.y = 0f;
            float altitude = AltitudeLayer.BelowTerrain.AltitudeFor();

            DrawPlane(groundMaterial, groundSize, mapCenter + offset * GroundCameraFollow, altitude - .30f);
            if (cloudMaterial != null)
                DrawPlane(cloudMaterial, cloudSize, mapCenter + offset * CloudCameraFollow, altitude - .20f);
        }

        private Vector3 SizeToCoverMap(float aspect)
        {
            // Leave enough margin for parallax at the map edge and keep the artwork's aspect ratio.
            float width = 2f * Mathf.Max(Map.Size.x, Map.Size.z * aspect);
            return new Vector3(width, 1f, width / aspect);
        }

        private static void DrawPlane(Material material, Vector3 size, Vector3 center, float altitude)
        {
            center.y = altitude;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(center, Quaternion.identity, size), material, 0);
        }
    }

    [StaticConstructorOnStartup]
    internal static class SkyIslandTerrainRendering
    {
        static SkyIslandTerrainRendering()
        {
            new Harmony("cross.rimcalamity.skyIslandRendering").Patch(
                AccessTools.DeclaredMethod(typeof(SectionLayer_Terrain), nameof(SectionLayer_Terrain.Regenerate)),
                postfix: new HarmonyMethod(typeof(SkyIslandTerrainRendering), nameof(HideVoidMask)));
        }

        private static void HideVoidMask(SectionLayer_Terrain __instance, Map ___map)
        {
            if (!MapDrawLayer_SkyIslandBackdrop.AppliesTo(___map)) return;

            // dontRender terrain still receives the native shadow mask mesh.
            foreach (LayerSubMesh mesh in __instance.subMeshes)
                if (mesh.material == MatBases.ShadowMask)
                    mesh.disabled = true;
        }
    }
}
