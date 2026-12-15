using System;
using System.Threading.Tasks;

namespace Cityworks
{
    // Canyon country on the generator's height map: hills become stacks of flat benches and steep risers (mesas, buttes,
    // stepped canyon walls). The bench height wanders across the map so the steps don't line up. Above the sea only.
    // Runs on a worker thread: no Unity calls.
    internal static class Terraces
    {
        const int N = 8193;
        const float ToM = 1500f / 65535f;

        public static void Cut(ushort[] px, float step, float cliff, float sea, uint seed)
        {
            float floor = sea + 3f;
            Parallel.For(0, N, z =>
            {
                for (int x = 0, row = z * N; x < N; x++)
                {
                    float h = px[row + x] * ToM;
                    if (h <= floor) continue;
                    float s = step * (0.75f + 0.5f * Noise(x / 1500f, z / 1500f, seed + 31));
                    float t = (h - floor) / s + Noise(x / 900f, z / 900f, seed + 37) * 0.6f;
                    float i = (float)Math.Floor(t), f = t - i;
                    float riser = Math.Max(0f, Math.Min(1f, (f - (1f - cliff)) / cliff));      // the last `cliff` of each step climbs
                    riser = riser * riser * (3f - 2f * riser);
                    float stepped = floor + (i + riser - Noise(x / 900f, z / 900f, seed + 37) * 0.6f) * s;
                    float k = Math.Min(1f, (h - floor) / 8f);                                   // coasts keep their shape
                    px[row + x] = (ushort)Math.Max(0f, Math.Min(65535f, (h + (stepped - h) * k) / ToM));
                }
            });
        }

        static float Lerp(float p, float q, float t) => p + (q - p) * t;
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
