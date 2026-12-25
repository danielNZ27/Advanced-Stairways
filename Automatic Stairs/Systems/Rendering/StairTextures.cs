using Unity.Mathematics;
using UnityEngine;

namespace Automatic_Stairs
{
    internal static class StairTextures
    {
        // Two metres per tile. Generate once per surface, shared by every flight.
        internal static Texture2D Create(FinishType style)
        {
            const int size = 256;
            var pixels = new Color32[size * size];
            var random = new Unity.Mathematics.Random(193725);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = random.NextFloat(-1, 1);
                float shade;
                if (style == FinishType.Timber)
                {
                    int plank = y / 32;
                    float phase = 2 * math.PI * x / size;
                    float grain = y * 1.75f + math.sin(phase * 2 + plank) + 0.6f * math.sin(phase * 5 + y * 0.2f);
                    shade = (y % 32 == 0) ? 0.37f :
                        0.82f + 0.085f * math.sin(grain) + 0.06f * math.sin(plank * 13) + n * 0.04f;
                }
                else if (style == FinishType.Stone)
                {
                    int row = y / 32;
                    int col = (x + (row % 2) * 32) % size;
                    shade = (col % 64 == 0 || y % 32 == 0) ? 0.45f :
                        0.84f + 0.08f * math.sin(row * 79 + col / 64 * 13) + n * 0.075f;
                }
                else if (style == FinishType.Brick)
                {
                    int row = y / 16, col = (x + (row % 2) * 16) % size;
                    shade = (col % 32 < 2 || y % 16 < 2) ? 0.47f :
                        0.82f + 0.1f * math.sin(row * 33 + col / 32 * 71) + n * 0.07f;
                }
                else if (style == FinishType.Slate)
                {
                    int row = y / 64, col = (x + (row % 2) * 64) % size;
                    shade = (col % 128 < 2 || y % 64 < 2) ? 0.31f :
                        0.79f + 0.09f * math.sin(row * 19 + col / 128 * 23) +
                        0.036f * math.sin(0.6f * y + math.sin(x * 0.12f)) + n * 0.045f;
                }
                else if (style == FinishType.Terracotta)
                {
                    int u = x % 32, v = y % 32;
                    shade = u < 2 || v < 2 ? 0.52f :
                        0.84f + 0.075f * math.sin(y / 32 * 13 + x / 32 * 41) + n * 0.04f;
                    if (u == 2 || v == 2) shade = 0.98f;
                }
                else if (style == FinishType.Marble)
                {
                    float u = 2 * math.PI * x / size, v = 2 * math.PI * y / size;
                    float vein = math.abs(math.sin(2 * u - v + math.sin(u + 2 * v) +
                        0.31f * math.sin(4 * u + 6 * v) + 0.064f * math.sin(19 * u - 8 * v) + n * 0.037f));
                    shade = 0.955f - 0.26f * math.exp(-vein * 21) - 0.07f * math.exp(-vein * 4) + n * 0.018f;
                }
                else if (style == FinishType.CheckerPlate)
                {
                    int u = x % 16 - 8, v = y % 16 - 8;
                    int axis = ((x / 16 + y / 16) & 1) == 0 ? u + v : u - v;
                    shade = math.abs(axis) < 2 && u*u + v*v < 25 ? (axis >= 0 ? 1f : 0.51f) : 0.72f + n * 0.04f;
                }
                else shade = 0.96f + 0.04f * n;
                byte grey = (byte)(shade * 255);
                pixels[y * size + x] = new Color32(grey, grey, grey, 255);
            }
            var map = new Texture2D(size, size, TextureFormat.RGBA32, true) {
                name = "Stairs " + style, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            map.SetPixels32(pixels);
            map.Apply(true, true);
            return map;
        }

        internal static void Map(Mesh mesh, StairGeometry shape, float2 axis)
        {
            var uv = new Vector2[shape.Vertices.Count];
            var across = new float2(axis.y, -axis.x);
            var normals = mesh.normals;
            for (int i = 0; i < uv.Length; i++)
            {
                float3 p = shape.Vertices[i];
                float3 normal = normals[i];
                float u = math.dot(p.xz, across), v = math.dot(p.xz, axis);
                if (math.abs(normal.y) < 0.5f)
                {
                    if (math.abs(math.dot(normal.xz, across)) > 0.707f) u = v;
                    v = p.y;
                }
                uv[i] = new Vector2(u * 0.5f, v * 0.5f);
            }
            if (shape.LandingTop != null)
                foreach (int i in shape.LandingTop)
                    uv[i] = shape.LandingFinish.UV(shape.Origin.xz, shape.Vertices[i].xz);
            mesh.uv = uv;
        }
    }
}
