using UnityEngine;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class JungleFaunaWings
    {
        private const int FrameCount = 24;
        private const int BatGrid = 32;
        private static readonly Mesh[,] BatFrames = BuildFrames(false);
        private static readonly Mesh[,] HornetFrames = BuildFrames(true);

        internal static Mesh MeshFor(bool hornet, int ticks, int pawnId, bool west)
        {
            int period = hornet ? 12 : 30;
            int phase = (ticks % period + pawnId % period * 7) % period;
            return (hornet ? HornetFrames : BatFrames)[west ? 1 : 0, phase * FrameCount / period];
        }

        private static Mesh[,] BuildFrames(bool hornet)
        {
            var frames = new Mesh[2, FrameCount];
            for (int facing = 0; facing < 2; facing++)
                for (int frame = 0; frame < FrameCount; frame++)
                {
                    float fold = .5f - .5f * Mathf.Cos(frame * Mathf.PI * 2f / FrameCount);
                    frames[facing, frame] = hornet ? BuildHornet(fold, facing == 1) : BuildBat(fold, facing == 1);
                }
            return frames;
        }

        private static Mesh BuildBat(float fold, bool west)
        {
            int rowLength = BatGrid + 1;
            var vertices = new Vector3[rowLength * rowLength];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[BatGrid * BatGrid * 6];
            for (int row = 0; row <= BatGrid; row++)
                for (int column = 0; column <= BatGrid; column++)
                {
                    float x = column * 256f / BatGrid;
                    float y = row * 256f / BatGrid;
                    int index = row * rowLength + column;
                    uv[index] = TexturePoint(x, y);

                    // The torso and ears occupy x=104..160 in the source sprite.
                    float distance = x < 104f ? 104f - x : Mathf.Max(0f, x - 160f);
                    float bend = distance * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(distance / 18f)) * fold;
                    float bentX = x + (x < 104f ? 1f : -1f) * bend * .22f;
                    vertices[index] = PlanePoint(bentX, y + bend * 1.05f, west);
                    if (row == BatGrid || column == BatGrid) continue;
                    int triangle = (row * BatGrid + column) * 6;
                    triangles[triangle] = index;
                    triangles[triangle + 1] = index + 1;
                    triangles[triangle + 2] = index + rowLength;
                    triangles[triangle + 3] = index + 1;
                    triangles[triangle + 4] = index + rowLength + 1;
                    triangles[triangle + 5] = index + rowLength;
                }
            return MakeMesh("Jungle bat wing flap", vertices, uv, triangles, west);
        }

        private static Mesh BuildHornet(float fold, bool west)
        {
            // Cut the drawing plane through the transparent gap around the wing.
            // The first five points are the moving wing; the remaining polygons are
            // the stationary head and abdomen using the same unmodified texture.
            Vector2[] source =
            {
                new(0, 0), new(143, 0), new(143, 94), new(120, 106), new(0, 106),
                new(143, 0), new(256, 0), new(256, 256), new(143, 256),
                new(0, 106), new(143, 106), new(143, 256), new(0, 256),
                new(120, 106), new(143, 94), new(143, 106)
            };
            int[] triangles =
            {
                0, 1, 2, 0, 2, 3, 0, 3, 4,
                5, 6, 7, 5, 7, 8,
                9, 10, 11, 9, 11, 12,
                13, 14, 15
            };
            var vertices = new Vector3[source.Length];
            var uv = new Vector2[source.Length];
            float angle = -48f * fold * Mathf.Deg2Rad;
            float cosine = Mathf.Cos(angle);
            float sine = Mathf.Sin(angle);
            var hinge = new Vector2(137f, 98f);
            for (int i = 0; i < source.Length; i++)
            {
                Vector2 point = source[i];
                uv[i] = TexturePoint(point.x, point.y);
                if (i < 5)
                {
                    Vector2 relative = point - hinge;
                    relative.x *= 1f - .18f * fold;
                    point = hinge + new Vector2(relative.x * cosine - relative.y * sine,
                        relative.x * sine + relative.y * cosine);
                }
                vertices[i] = PlanePoint(point.x, point.y, west);
                if (i < 5) vertices[i].y -= .003f;
            }
            return MakeMesh("Jungle hornet wing flap", vertices, uv, triangles, west);
        }

        private static Vector2 TexturePoint(float x, float y) => new(x / 256f, 1f - y / 256f);

        private static Vector3 PlanePoint(float x, float y, bool west) =>
            new((x / 256f - .5f) * (west ? -1f : 1f), 0f, .5f - y / 256f);

        private static Mesh MakeMesh(string name, Vector3[] vertices, Vector2[] uv, int[] triangles, bool west)
        {
            if (west)
                for (int i = 0; i < triangles.Length; i += 3)
                    (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
            var mesh = new Mesh { name = name, vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
