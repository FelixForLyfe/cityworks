using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Cityworks
{
    /// <summary>
    /// The new map's height pixels while the game makes it: 8193 x 8193, one per metre, before rivers are guided and the
    /// ground is eroded (so rivers and erosion follow your shapes). Heights are metres, 0 to 1500.
    /// Runs on a worker thread: no Unity objects here (log with <see cref="CwLog"/>, which is thread safe).
    /// </summary>
    public sealed class HeightField
    {
        /// <summary>Pixels per side.</summary>
        public const int N = 8193;
        /// <summary>Metres per pixel unit (0..65535 = 0..1500 m).</summary>
        public const float MetresPerUnit = 1500f / 65535f;
        /// <summary>The raw pixels, row by row (index z * N + x, row 0 = north edge). Change them in place.</summary>
        public ushort[] Pixels { get; internal set; }
        /// <summary>The sea level in metres.</summary>
        public float SeaLevel { get; internal set; }
        /// <summary>The map's seed: use it so the same seed gives the same map.</summary>
        public uint Seed { get; internal set; }
        /// <summary>The Cityworks map theme chosen ("" for none).</summary>
        public string Theme { get; internal set; }

        /// <summary>Height in metres at pixel column x, row z (row 0 = north edge; see <see cref="ToPixel"/>).</summary>
        public float this[int x, int z]
        {
            get => Pixels[z * N + x] * MetresPerUnit;
            set => Pixels[z * N + x] = (ushort)Math.Max(0f, Math.Min(65535f, value / MetresPerUnit + 0.5f));
        }
        /// <summary>World position (metres, map centre is 0) of pixel column x, row z. Rows run north to south: row 0 is the north edge.</summary>
        public static (float x, float z) ToWorld(int x, int z) => (x - (N - 1) / 2f, (N - 1) / 2f - z);
        /// <summary>Pixel (column, row) of a world position.</summary>
        public static (int x, int z) ToPixel(float worldX, float worldZ) => ((int)Math.Round(worldX + (N - 1) / 2f), (int)Math.Round((N - 1) / 2f - worldZ));
    }

    /// <summary>
    /// An ordered pipeline of height-map shapers for new maps. Every mod adds its pass; they run one after another in
    /// <c>order</c> (lower first) on the generator's worker thread. Cityworks' own map themes use it: terraces 100, dunes 200,
    /// landforms 300. A pass that throws is logged and skipped; the map is still made.
    /// <code>
    /// HeightPass.Add("my.mod.crater", 400, f => { for (int z = 4000; z &lt; 4200; z++) for (int x = 4000; x &lt; 4200; x++) f[x, z] -= 20f; });
    /// </code>
    /// Maps made from a heightmap image skip this (the game does not guide rivers there).
    /// </summary>
    public static class HeightPass
    {
        static readonly List<(string id, int order, Action<HeightField> shape)> passes = new();

        /// <summary>Adds (or replaces, by id) a pass.</summary>
        public static void Add(string id, int order, Action<HeightField> shape)
        {
            lock (passes)
            {
                passes.RemoveAll(p => p.id == id);
                int at = passes.FindIndex(p => p.order > order);
                if (at < 0) passes.Add((id, order, shape)); else passes.Insert(at, (id, order, shape));
            }
        }

        /// <summary>Removes a pass.</summary>
        public static void Remove(string id) { lock (passes) passes.RemoveAll(p => p.id == id); }

        /// <summary>The passes in the order they run.</summary>
        public static IReadOnlyList<string> Ids { get { lock (passes) return passes.ConvertAll(p => $"{p.order} {p.id}"); } }

        internal static void Run(ushort[] pixels, float sea, uint seed, string theme)
        {
            if (pixels == null || pixels.Length != HeightField.N * HeightField.N) return;
            List<(string id, int order, Action<HeightField> shape)> now; lock (passes) now = new(passes);
            var f = new HeightField { Pixels = pixels, SeaLevel = sea, Seed = seed, Theme = theme ?? "" };
            foreach (var p in now)
            {
                var w = Stopwatch.StartNew();
                try { p.shape(f); CwLog.Info($"height pass {p.id}: {w.ElapsedMilliseconds} ms"); }
                catch (Exception e) { CwLog.Error("height pass " + p.id, e); }
            }
        }
    }
}
