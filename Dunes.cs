using System;
using System.Threading.Tasks;

namespace Cityworks
{
    // An erg on the generator's height map: the land is first pressed toward a low plain, then wind-blown dunes rise on it:
    // long windward slopes, a sharp brink and a 34° slip face, crests that wander, fork and vary in height, small dunes on
    // the big ones. Only above the sea, so beaches keep their shape. Runs on a worker thread: no Unity calls.
    internal static class Dunes
    {
        const int N = 8193, C = 2049;                     // pixels per side; coarse grid every 4 px
        const float ToM = 1500f / 65535f;

        public static float Raise(ushort[] px, float height, float length, float windDeg, float flatten, float sea, uint seed)
        {
            float floor = sea + 2f;
            // flatten: keep the coast, press everything above it (hills fade into the plain over the first 15 m)
            if (flatten > 0f)
                Parallel.For(0, N, z =>
                {
                    for (int x = 0, row = z * N; x < N; x++)
                    {
                        float h = px[row + x] * ToM;
                        if (h <= floor) continue;
                        float k = 1f - flatten * Smooth(0f, 15f, h - floor);
                        px[row + x] = (ushort)((floor + (h - floor) * k) / ToM);
                    }
                });
            // where dunes may stand, from the (flattened) heights on the coarse grid
            var mask = new float[C * C];
            float H(int cx, int cz) => px[Math.Min(cz * 4, N - 1) * N + Math.Min(cx * 4, N - 1)] * ToM;
            Parallel.For(0, C, cz =>
            {
                for (int cx = 0; cx < C; cx++)
                {
                    float slope = Math.Max(Math.Abs(H(Math.Min(cx + 2, C - 1), cz) - H(Math.Max(cx - 2, 0), cz)), Math.Abs(H(cx, Math.Min(cz + 2, C - 1)) - H(cx, Math.Max(cz - 2, 0)))) / 16f;
                    mask[cz * C + cx] = Smooth(sea + 1.5f, sea + 7f, H(cx, cz)) * (1f - Smooth(0.35f, 0.8f, slope));
                }
            });
            float a = windDeg * (float)Math.PI / 180f;
            float units = height / ToM;
            Parallel.For(0, N, z =>
            {
                int row = z * N;
                for (int x = 0; x < N; x++)
                {
                    float fx = x / 4f, fz = z / 4f;
                    int x0 = Math.Min((int)fx, C - 2), z0 = Math.Min((int)fz, C - 2);
                    float tx = fx - x0, tz = fz - z0;
                    float m = Lerp(Lerp(mask[z0 * C + x0], mask[z0 * C + x0 + 1], tx), Lerp(mask[(z0 + 1) * C + x0], mask[(z0 + 1) * C + x0 + 1], tx), tz);
                    if (m <= 0f) continue;
                    // two crest sets a little apart in angle and spacing; taking the higher of them makes crests fork and join
                    float d1 = Field(x, z, a, length, seed), d2 = Field(x, z, a + 0.42f, length * 1.31f, seed + 101);
                    float w = Noise(x / 1300f, z / 1300f, seed + 5);
                    float big = Math.Max(d1 * (0.55f + 0.45f * w), d2 * (1f - 0.55f * w));
                    float small = Field(x, z, a - 0.2f, length * 0.23f, seed + 202) * 0.13f;       // small dunes riding on the big ones
                    float amp = 0.45f + 0.55f * Noise(x / 900f, z / 900f, seed + 13);              // fields of tall and low dunes
                    float h = units * m * (amp * big + small);
                    px[row + x] = (ushort)Math.Min(65535f, px[row + x] + h);
                }
            });
            int land = 0, dune = 0;
            for (int i = 0; i < mask.Length; i += 7) { if (px[Math.Min(i / C * 4, N - 1) * N + Math.Min(i % C * 4, N - 1)] * ToM > sea + 1.5f) land++; if (mask[i] > 0.5f) dune++; }
            return land == 0 ? 0f : (float)dune / land;   // share of the land under full dunes
        }

        // one crest set: wind direction a, spacing len, crests meander and the spacing breathes
        static float Field(int x, int z, float a, float len, uint seed)
        {
            float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            float u = x * ca + z * sa, v = -x * sa + z * ca;
            float warp = (Noise(v / (len * 2.2f), u / (len * 4f), seed) - 0.5f) * 1.1f + (Noise(v / (len * 0.8f), u / (len * 1.5f), seed + 3) - 0.5f) * 0.35f;
            return Ridge(u / len + warp);
        }

        // across one dune: a long convex windward rise, a sharp brink, then a straight 34° slip face over the last 12 %
        static float Ridge(float t)
        {
            t -= (float)Math.Floor(t);
            if (t < 0.88f) { float s = t / 0.88f; return 1f - (1f - s) * (1f - s); }
            return (1f - t) / 0.12f;
        }

        static float Smooth(float e0, float e1, float v) { float t = Math.Max(0f, Math.Min(1f, (v - e0) / (e1 - e0))); return t * t * (3f - 2f * t); }
        static float Lerp(float p, float q, float t) => p + (q - p) * t;

        // smooth value noise 0..1
        static float Noise(float x, float y, uint seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            return Lerp(Lerp(Hash(ix, iy, seed), Hash(ix + 1, iy, seed), fx), Lerp(Hash(ix, iy + 1, seed), Hash(ix + 1, iy + 1, seed), fx), fy);
        }

        static float Hash(int x, int y, uint seed)
        {
            uint h = (uint)x * 0x9E3779B1u ^ (uint)y * 0x85EBCA77u ^ seed * 0xC2B2AE3Du;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 13;
            return (h & 0xFFFFFF) / 16777215f;
        }
    }
}
