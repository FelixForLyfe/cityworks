using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Cityworks
{
    // A theme's landforms on the generator's height map, on top of the map's own hills (its height settings stay):
    //   fjords  - drowned valley networks: a winding inlet branching into arms and fingers that run on inland as dry valleys
    //   cliffs  - stretches of coast rise as hills cut off by the sea, with coves, headlands and sea stacks between
    //   dome    - inselbergs, kopjes, granite domes;  mesa - flat-topped buttes with a talus apron;
    //   tower   - steep round karst towers;           knoll - small ice-smoothed rock knobs, steep on one side
    //   erosion - "share" sets the strength of the rain erosion run over everything the others changed (default 1, 0 = off)
    // Placement is random per map seed. Worked on a 4 m grid and added to the 1 m pixels, so their own detail stays.
    // Pure C# with no Unity calls: it runs on the generator's worker thread, and offline in tools/landlab for quick previews.
    public static class Landforms
    {
        public const int N = 8193, C = 2049; public const float Cell = 4f;
        const float ToM = 1500f / 65535f;

        [Serializable] public class Def { public string type = ""; public float density = 0.2f, share = 0.4f, count = 3f, branches = 1f, depth = 30f, walls = 70f, face = 8f, stacks = 1f; public float[] radius, height, length, width; }

        public static readonly List<(string type, float x, float z, float size)> Spots = new();   // what was made where (world metres), for a look
        public static string DumpTo;                                                               // a folder: the map's 4 m grid is saved there first

        public static string Shape(ushort[] px, Def[] defs, float sea, uint seed, string name = "")
        {
            var H = new float[C * C];
            Parallel.For(0, C, cz => { for (int cx = 0; cx < C; cx++) H[cz * C + cx] = px[Math.Min(cz * 4, N - 1) * N + Math.Min(cx * 4, N - 1)] * ToM; });
            if (!string.IsNullOrEmpty(DumpTo)) Dump(H, sea, seed, name);
            var log = new List<string>();
            float[] T = Grid(H, defs, sea, seed, log);
            // add the change, bilinear from the 4 m grid
            Parallel.For(0, N, z =>
            {
                float fz = z / 4f; int z0 = Math.Min((int)fz, C - 2); float tz = fz - z0;
                for (int x = 0, row = z * N; x < N; x++)
                {
                    float fx = x / 4f; int x0 = Math.Min((int)fx, C - 2); float tx = fx - x0;
                    int i = z0 * C + x0;
                    float dd = Lerp(Lerp(T[i] - H[i], T[i + 1] - H[i + 1], tx), Lerp(T[i + C] - H[i + C], T[i + C + 1] - H[i + C + 1], tx), tz);
                    if (dd != 0f) px[row + x] = (ushort)Math.Max(0f, Math.Min(65535f, px[row + x] + dd / ToM));
                }
            });
            return string.Join(", ", log);
        }

        static void Dump(float[] H, float sea, uint seed, string name)
        {
            System.IO.Directory.CreateDirectory(DumpTo);
            var b = new byte[H.Length * 4]; Buffer.BlockCopy(H, 0, b, 0, b.Length);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(DumpTo, $"heights_{name}.f32"), b);
            System.IO.File.WriteAllText(System.IO.Path.Combine(DumpTo, $"heights_{name}.txt"), $"{sea.ToString(System.Globalization.CultureInfo.InvariantCulture)} {seed}");
        }

        // the landforms on a C x C grid of heights in metres (4 m cells); returns the new grid
        public static float[] Grid(float[] H, Def[] defs, float sea, uint seed, List<string> log)
        {
            lock (Spots) Spots.Clear();
            var T = (float[])H.Clone();
            uint k = 0; float erosion = 1f;
            foreach (Def d in Order(defs))
            {
                uint s = seed * 7919u + ++k * 104729u;
                switch (d.type)
                {
                    case "fjords": log.Add($"{Fjords(T, d, sea, s)} fjords"); break;
                    case "cliffs": log.Add($"cliffs on {Cliffs(T, d, sea, s):P0} of the coast"); break;
                    case "dome": case "mesa": case "tower": case "knoll": case "drumlin": log.Add($"{Hills(T, d, sea, s)} {d.type}s"); break;
                    case "erosion": erosion = d.share; break;
                    default: log.Add($"unknown landform '{d.type}'"); break;
                }
            }
            if (erosion > 0f) log.Add($"erosion {Erode(T, H, sea, erosion, seed + 77u)} drops");
            log.Add($"slopes capped on {Steepest(T, H, sea, seed + 91u)} cells");
            return T;
        }

        // fjords cut first, so cliffs and hills see the new coast
        static IEnumerable<Def> Order(Def[] defs)
        {
            foreach (Def d in defs) if (d.type == "fjords") yield return d;
            foreach (Def d in defs) if (d.type == "cliffs") yield return d;
            foreach (Def d in defs) if (d.type != "fjords" && d.type != "cliffs") yield return d;
        }

        // metres to the nearest sea cell (0 on the sea); the sea is low ground joined to the map's edge, so lakes and river
        // beds below sea level inland are not sea
        static float[] SeaDistance(float[] T, float sea)
        {
            var D = new float[C * C];
            for (int i = 0; i < D.Length; i++) D[i] = 1e9f;
            var q = new Queue<int>();
            void Seed(int i) { if (D[i] != 0f && T[i] <= sea) { D[i] = 0f; q.Enqueue(i); } }
            for (int k = 0; k < C; k++) { Seed(k); Seed((C - 1) * C + k); Seed(k * C); Seed(k * C + C - 1); }
            while (q.Count > 0)
            {
                int i = q.Dequeue(), x = i % C, z = i / C;
                if (x > 0) Seed(i - 1); if (x < C - 1) Seed(i + 1); if (z > 0) Seed(i - C); if (z < C - 1) Seed(i + C);
            }
            Chamfer(D);
            return D;
        }

        // two-pass chamfer distance in metres from the cells holding 0
        static void Chamfer(float[] D)
        {
            const float a = Cell, b = Cell * 1.4142f;
            for (int z = 0; z < C; z++) for (int x = 0; x < C; x++)
                {
                    int i = z * C + x; float v = D[i]; if (v == 0f) continue;
                    if (x > 0) v = Math.Min(v, D[i - 1] + a);
                    if (z > 0) { v = Math.Min(v, D[i - C] + a); if (x > 0) v = Math.Min(v, D[i - C - 1] + b); if (x < C - 1) v = Math.Min(v, D[i - C + 1] + b); }
                    D[i] = v;
                }
            for (int z = C - 1; z >= 0; z--) for (int x = C - 1; x >= 0; x--)
                {
                    int i = z * C + x; float v = D[i]; if (v == 0f) continue;
                    if (x < C - 1) v = Math.Min(v, D[i + 1] + a);
                    if (z < C - 1) { v = Math.Min(v, D[i + C] + a); if (x < C - 1) v = Math.Min(v, D[i + C + 1] + b); if (x > 0) v = Math.Min(v, D[i + C - 1] + b); }
                    D[i] = v;
                }
        }

        static float Pick(float[] r, float t, float dflt) => r == null || r.Length == 0 ? dflt : r.Length == 1 ? r[0] : r[0] + (r[1] - r[0]) * t;

        // ---- fjords: a drowned river network. From the sea a trunk winds inland; arms branch off it and twigs off the arms,
        // each at a sharp angle pointing inland. Every valley floor climbs as it goes, so the water runs out partway and the
        // valley carries on dry: long winding inlets that fray into fingers, then into hanging side valleys.
        class Reach { public List<(float x, float z)> p; public float w, walls, b0, b1, band; public int level, mouth; public uint seed; }

        static int Fjords(float[] T, Def d, float sea, uint seed)
        {
            float[] D = SeaDistance(T, sea);
            var starts = new List<int>();
            const int margin = 150;   // 600 m from the map edge
            for (int z = margin; z < C - margin; z += 3) for (int x = margin; x < C - margin; x += 3)
                {
                    int i = z * C + x;
                    if (D[i] > 0f && D[i] <= Cell * 1.5f && Hash(x, z, seed) < 0.02f) starts.Add(i);
                }
            Shuffle(starts, seed);
            const int Q = 4; int qc = C / Q + 1; var occ = new int[qc * qc];   // 16 m cells already taken by a valley: its number + 1
            var all = new List<Reach>();
            int made = 0; var mouths = new List<(int x, int z)>();
            foreach (int st in starts)
            {
                if (made >= (int)d.count) break;
                int sx = st % C, sz = st / C;
                bool near = false; foreach (var m in mouths) if (Math.Abs(m.x - sx) + Math.Abs(m.z - sz) < 400) near = true;   // 1.6 km apart
                if (near || occ[sz / Q * qc + sx / Q] != 0) continue;
                uint fs = seed + (uint)made * 7919u;
                float len = Pick(d.length, Hash(sx, sz, seed + 1), 2500f), w = Pick(d.width, Hash(sx, sz, seed + 2), 120f);
                float gx = Grad(D, sx, sz, true), gz = Grad(D, sx, sz, false), g = (float)Math.Sqrt(gx * gx + gz * gz);
                if (g < 1e-3f) continue;
                gx /= g; gz /= g;
                var trunk = new List<(float x, float z)>();
                float bx = sx - gx * 75f, bz = sz - gz * 75f;   // begin 300 m out at sea: the trough runs out under the water
                for (int k = 0; k < 38; k++) { trunk.Add((bx, bz)); bx += gx * 2f; bz += gz * 2f; }
                if (!Trace(D, occ, trunk, gx, gz, len, fs, 0.5f, 1f, len * 0.4f, -1)) continue;
                var root = new Reach { p = trunk, w = w, walls = d.walls, b0 = sea - d.depth, b1 = sea + 3f, band = 600f + d.walls * 3f, level = 0, mouth = 38, seed = fs };
                Mark(occ, root, all.Count);
                mouths.Add((sx, sz)); made++;
                var mid = trunk[38 + (trunk.Count - 38) / 3]; Spot("fjords", mid.x, mid.z, w);
                var queue = new Queue<Reach>(); queue.Enqueue(root); all.Add(root); var ids = new Dictionary<Reach, int> { [root] = all.Count - 1 };
                while (queue.Count > 0)
                {
                    var par = queue.Dequeue(); if (par.level >= 2) continue;
                    int n = par.p.Count, first = par.mouth + (int)((n - par.mouth) * 0.12f);
                    float side = Hash(n, par.level, par.seed) < 0.5f ? -1f : 1f; int b = 0;
                    float gap = (par.level == 0 ? 520f : 380f) / Math.Max(0.2f, d.branches);   // metres along the parent between branches
                    for (float at = first * 2f * Cell + gap * (0.3f + 0.5f * Hash(b, 1, par.seed)); ; b++)
                    {
                        int j = (int)(at / (2f * Cell)); if (j >= n - 8) break;
                        at += gap * (0.6f + 0.8f * Hash(b, 2, par.seed));
                        uint bs = par.seed * 31u + 101u * (uint)(b + 1);
                        if (Hash(b, 3, bs) < 0.3f) side = -side;   // now and then two on the same side
                        side = -side;
                        float tj = (j - par.mouth) / (float)Math.Max(1, n - 1 - par.mouth);
                        var (hx, hz) = Heading(par.p, j);
                        float a = side * (0.5f + 0.6f * Hash(b, 4, bs)), ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                        float remain = (n - j) * 2f * Cell;
                        float blen = par.level == 0 ? Math.Max(700f, remain * (0.4f + 0.45f * Hash(b, 5, bs))) : 300f + 700f * Hash(b, 5, bs);
                        float bw = par.w * (1f - 0.35f * tj) * (par.level == 0 ? 0.5f + 0.25f * Hash(b, 6, bs) : 0.45f + 0.2f * Hash(b, 6, bs));
                        var path = new List<(float x, float z)> { par.p[j] };
                        if (!Trace(D, occ, path, hx * ca - hz * sa, hx * sa + hz * ca, blen, bs, par.level == 0 ? 0.25f : 0.1f, par.level == 0 ? 0.9f : 0.7f, Math.Min(blen * 0.5f, 250f), ids[par]))
                            continue;
                        float floor = par.b0 + (par.b1 - par.b0) * (float)Math.Pow(Math.Max(0f, tj), par.level == 1 ? 1.5 : 2.5);
                        var r = new Reach { p = path, w = Math.Max(Cell * 6f, bw), walls = par.walls * (par.level == 0 ? 0.85f : 0.7f), b0 = floor,
                            b1 = sea + (par.level == 0 ? 2f + 8f * Hash(b, 7, bs) : 12f + 25f * Hash(b, 7, bs)), band = par.band * 0.6f, level = par.level + 1, mouth = 0, seed = bs };
                        Mark(occ, r, all.Count); ids[r] = all.Count; all.Add(r); queue.Enqueue(r);
                    }
                }
            }
            Carve(T, D, all, sea);
            return made;
        }

        static void Mark(int[] occ, Reach r, int id)
        {
            const int Q = 4; int qc = C / Q + 1, rad = Math.Max(2, (int)((r.w * 0.5f + 40f) / (Q * Cell)));
            for (int k = r.mouth; k < r.p.Count; k++)
            {
                int cx = (int)r.p[k].x / Q, cz = (int)r.p[k].z / Q;
                for (int z = Math.Max(0, cz - rad); z <= Math.Min(qc - 1, cz + rad); z++)
                    for (int x = Math.Max(0, cx - rad); x <= Math.Min(qc - 1, cx + rad); x++) if (occ[z * qc + x] == 0) occ[z * qc + x] = id + 1;
            }
        }

        static (float x, float z) Heading(List<(float x, float z)> p, int i)
        {
            int a = Math.Max(0, i - 3), b = Math.Min(p.Count - 1, i + 3);
            float x = p[b].x - p[a].x, z = p[b].z - p[a].z, l = (float)Math.Sqrt(x * x + z * z);
            return l < 1e-3f ? (1f, 0f) : (x / l, z / l);
        }

        // Walks on from the path's last point: about the start direction, pulled inland by `pull`, swinging on two wavelengths
        // with a sharp elbow now and then (old fault lines). Stops at the map edge, near other water, or where another valley
        // than its parent (`own`) already runs.
        static bool Trace(float[] D, int[] occ, List<(float x, float z)> path, float dx, float dz, float len, uint seed, float pull, float swing, float min, int own)
        {
            const int Q = 4; int qc = C / Q + 1;
            var (x, z) = path[path.Count - 1];
            float b0x = dx, b0z = dz, ph = (seed % 628) / 100f;
            const float step = 2f; float walked = 0f;   // 8 m
            while (walked < len)
            {
                int ix = Math.Max(3, Math.Min(C - 4, (int)x)), iz = Math.Max(3, Math.Min(C - 4, (int)z));
                float ux = Grad(D, ix, iz, true), uz = Grad(D, ix, iz, false), ul = (float)Math.Sqrt(ux * ux + uz * uz);
                if (ul > 1e-3f) { ux /= ul; uz /= ul; } else { ux = b0x; uz = b0z; }
                float bx = b0x + (ux - b0x) * pull, bz = b0z + (uz - b0z) * pull, bl = (float)Math.Sqrt(bx * bx + bz * bz);
                if (bl < 1e-3f) { bx = dx; bz = dz; } else { bx /= bl; bz /= bl; }
                int seg = (int)(walked / 600f);
                float bend = swing * ((Noise(walked / 1100f, 0.5f, seed) - 0.5f) * 1.6f + 0.4f * (float)Math.Sin(walked / 380f + ph) + (Noise(walked / 220f, 3.5f, seed + 1) - 0.5f) * 0.9f
                    + (Hash(seg, 7, seed) < 0.3f ? (Hash(seg, 8, seed) < 0.5f ? -0.6f : 0.6f) : 0f));
                float cb = (float)Math.Cos(bend), sb = (float)Math.Sin(bend);
                float tx = bx * cb - bz * sb, tz = bx * sb + bz * cb;
                dx += (tx - dx) * 0.16f; dz += (tz - dz) * 0.16f; float dl = (float)Math.Sqrt(dx * dx + dz * dz); dx /= dl; dz /= dl;
                x += dx * step; z += dz * step; walked += step * Cell;
                if (x < 100 || z < 100 || x > C - 101 || z > C - 101) break;
                if (walked > 400f && D[(int)z * C + (int)x] < 60f) break;   // nearing other water: stop short of cutting through
                int o = occ[(int)z / Q * qc + (int)x / Q]; if (o != 0 && o != own + 1) break;   // another valley: come no closer
                path.Add((x, z));
            }
            return walked >= min;
        }

        static float Grad(float[] D, int x, int z, bool alongX)
        {
            x = Math.Max(3, Math.Min(C - 4, x)); z = Math.Max(3, Math.Min(C - 4, z));
            return alongX ? D[z * C + x + 3] - D[z * C + x - 3] : D[(z + 3) * C + x] - D[(z - 3) * C + x];
        }

        // All valleys at once: each one's cross-section is a flat floor (under water while it lies below the sea), walls steep at
        // the floor easing to high shoulders, then ridged mountains falling away to the map's own ground. Where valleys meet,
        // the lowest wins, so one never fills another. Distances by a nearest-point sweep over each valley's box.
        static void Carve(float[] T, float[] D, List<Reach> all, float sea)
        {
            var P = new float[C * C]; for (int i = 0; i < P.Length; i++) P[i] = float.NaN;
            var keep = new bool[C * C];   // sea that a valley's outer wall reaches but should leave alone
            var touched = new bool[C * C];
            foreach (var v in all)
            {
                int n = v.p.Count; float total = Math.Max(1, n - 1 - v.mouth);
                float reach = (v.w + v.walls * 1.6f + v.band) / Cell + 2f;
                float minx = float.MaxValue, minz = float.MaxValue, maxx = float.MinValue, maxz = float.MinValue;
                foreach (var (px, pz) in v.p) { minx = Math.Min(minx, px); maxx = Math.Max(maxx, px); minz = Math.Min(minz, pz); maxz = Math.Max(maxz, pz); }
                int x0 = Math.Max(0, (int)(minx - reach)), x1 = Math.Min(C - 1, (int)(maxx + reach)), z0 = Math.Max(0, (int)(minz - reach)), z1 = Math.Min(C - 1, (int)(maxz + reach));
                int W = x1 - x0 + 1, H = z1 - z0 + 1; var src = new int[W * H]; var d2 = new float[W * H];
                for (int i = 0; i < src.Length; i++) { src[i] = -1; d2[i] = float.MaxValue; }
                for (int k = 0; k < n; k++)
                {
                    int x = (int)Math.Round(v.p[k].x) - x0, z = (int)Math.Round(v.p[k].z) - z0;
                    if (x < 0 || z < 0 || x >= W || z >= H) continue;
                    float ex = x + x0 - v.p[k].x, ez = z + z0 - v.p[k].z, e = ex * ex + ez * ez;
                    if (e < d2[z * W + x]) { d2[z * W + x] = e; src[z * W + x] = k; }
                }
                void Try(int x, int z, int nx, int nz)
                {
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) return;
                    int s = src[nz * W + nx]; if (s < 0) return;
                    float ex = x + x0 - v.p[s].x, ez = z + z0 - v.p[s].z, e = ex * ex + ez * ez;
                    if (e < d2[z * W + x]) { d2[z * W + x] = e; src[z * W + x] = s; }
                }
                for (int z = 0; z < H; z++)
                {
                    for (int x = 0; x < W; x++) { Try(x, z, x - 1, z); Try(x, z, x - 1, z - 1); Try(x, z, x, z - 1); Try(x, z, x + 1, z - 1); }
                    for (int x = W - 1; x >= 0; x--) Try(x, z, x + 1, z);
                }
                for (int z = H - 1; z >= 0; z--)
                {
                    for (int x = W - 1; x >= 0; x--) { Try(x, z, x + 1, z); Try(x, z, x + 1, z + 1); Try(x, z, x, z + 1); Try(x, z, x - 1, z + 1); }
                    for (int x = 0; x < W; x++) Try(x, z, x - 1, z);
                }
                float scale = v.level == 0 ? 1f : v.level == 1 ? 0.7f : 0.5f;
                for (int z = 0; z < H; z++) for (int x = 0; x < W; x++)
                    {
                        int s = src[z * W + x]; if (s < 0) continue;
                        int gx = x + x0, gz = z + z0, i = gz * C + gx;
                        float r = (float)Math.Sqrt(d2[z * W + x]) * Cell, t = Math.Max(0f, (s - v.mouth) / total);
                        r += (Fbm(gx / 30f, gz / 30f, v.seed + 41, 3) - 0.5f) * v.w * 0.35f;              // ragged shores, small bays and spurs
                        float B = v.b0 + (v.b1 - v.b0) * (float)Math.Pow(t, v.level == 2 ? 1.5 : 2.5), E = Math.Max(B, sea) + 0.5f;
                        float half = v.w * (1f - 0.8f * (float)Math.Pow(t, 2)) * (0.75f + 0.5f * Noise(t * 6f, 2.5f, v.seed + 51)) * 0.5f
                            * Math.Max(0.2f, 1f - Math.Max(0f, B - sea) / 12f);   // narrowing to a point, and to a river gorge once above the sea
                        float open = v.level == 0 ? Smooth(0f, 0.15f, t) : 1f, coast = Smooth(0f, 200f, D[i]);
                        float peaks = v.walls * (0.45f + 0.35f * Fbm(gx / 90f, gz / 90f, v.seed + 47, 4) + 0.3f * Ridged(gx / 300f, gz / 300f, v.seed + 48) + 0.6f * Noise(gx / 250f, gz / 250f, v.seed + 46)) * (0.3f + 0.7f * open);
                        float run = peaks * (1.0f + 0.5f * Noise(gx / 20f, gz / 20f, v.seed + 49)) * (0.8f + 0.2f * scale);   // the wall's width: ~45 degrees, uneven
                        float rim = half + run, band = v.band;
                        float h;
                        if (r < half)                                                                                    // the floor: flat, steep sides
                        {
                            h = Math.Min(T[i], B + (E - B) * (float)Math.Pow(r / half, 3)); touched[i] = true;
                            if (s < v.mouth && D[i] <= 0f) h = T[i] + (h - T[i]) * Smooth(0f, v.mouth, s);           // out at sea the trough shoals into the sea floor
                        }
                        else if (r < rim)
                        {
                            float u = (r - half) / run; h = E + Math.Max(peaks, (T[i] - E) * 0.9f) * (1f - (float)Math.Pow(1f - u, 1.8));   // the wall
                            if (T[i] <= sea && D[i] <= 0f) { keep[i] = true; h = T[i]; } else touched[i] = true;   // walls stop at the shore: none out in the sea
                        }
                        else if (r < rim + band)
                        {
                            if (T[i] <= sea) continue;                                                   // never fill the sea
                            float u = (r - rim) / band;
                            float m = Math.Max(E, sea) + peaks * (1f - Smooth(0f, 1f, u)) * (0.85f + 0.3f * Fbm(gx / 50f, gz / 50f, v.seed + 53, 3));
                            h = Math.Max(T[i], SoftMax(T[i], m * coast + T[i] * (1f - coast), 10f));
                        }
                        else continue;
                        P[i] = float.IsNaN(P[i]) ? h : Math.Min(P[i], h);
                    }
            }
            for (int i = 0; i < P.Length; i++) if (!float.IsNaN(P[i])) T[i] = keep[i] && !touched[i] ? T[i] : P[i];
        }

        // ---- cliffs: coastal hills that the sea has cut off, on some stretches; coves and beaches between, stacks off headlands
        static float Cliffs(float[] T, Def d, float sea, uint seed)
        {
            float[] D = SeaDistance(T, sea);
            float inland = Pick(d.width, 0.5f, 300f), face = Math.Max(Cell * 1.5f, d.face);
            var o = (float[])T.Clone();
            float Patch(int x, int z) => Smooth(1f - d.share - 0.07f, 1f - d.share + 0.07f, Fbm(x / 140f, z / 140f, seed, 2) * 0.7f + Noise(x / 35f, z / 35f, seed + 5) * 0.3f);   // ~600 m stretches, coves between
            Parallel.For(0, C, z =>
            {
                for (int x = 0; x < C; x++)
                {
                    int i = z * C + x; float dist = D[i];
                    if (dist <= 0f || dist > inland * 1.3f) continue;
                    float p = Patch(x, z); if (p <= 0f) continue;
                    float hgt = Pick(d.height, Fbm(x / 45f, z / 45f, seed + 3, 3), 30f) * p;
                    // the land behind: rolling, rising a little inland, then easing back into the map's own ground
                    float hills = hgt * (0.75f + 0.5f * Fbm(x / 25f, z / 25f, seed + 4, 3)) * (0.85f + 0.3f * Smooth(0f, inland * 0.5f, dist));
                    float fade = 1f - Smooth(inland * 0.6f, inland * 1.3f, dist);
                    // the face: set back unevenly (headlands, notches), steep, with a lip
                    float fl = face * (0.7f + 3.5f * Noise(x / 40f, z / 40f, seed + 6) * Noise(x / 40f, z / 40f, seed + 6));   // sheer here, a steep rocky slope there
                    float back = (Fbm(x / 6f, z / 6f, seed + 7, 3) - 0.3f) * face * 2.2f;
                    float cut = (float)Math.Pow(Smooth(0f, fl, dist - Cell - Math.Max(0f, back)), 0.55);
                    float target = sea + hills * fade * cut;
                    if (target > o[i]) T[i] = target;
                }
            });
            int coast = 0, cliff = 0, stacks = 0;
            for (int z = 8; z < C - 8; z += 3) for (int x = 8; x < C - 8; x += 3)
                {
                    int i = z * C + x; if (D[i] <= face + Cell || D[i] > face + Cell * 3f) continue;   // just behind the face
                    coast++;
                    if (T[i] > o[i] + 4f) { cliff++; if (cliff % 60 == 1) Spot("cliffs", x, z, 0f); }
                    // sea stacks: rock towers a little off the cliff foot
                    if (d.stacks > 0f && T[i] > sea + 12f && Hash(x, z, seed + 11) < 0.012f * d.stacks)
                    {
                        float gx = Grad(D, x, z, true), gz = Grad(D, x, z, false), g = (float)Math.Sqrt(gx * gx + gz * gz); if (g < 1e-3f) continue;
                        float off = 6f + Hash(x, z, seed + 12) * 14f;
                        int sx = (int)(x - gx / g * off), sz = (int)(z - gz / g * off);
                        if (sx < 4 || sz < 4 || sx > C - 5 || sz > C - 5 || T[sz * C + sx] > sea) continue;
                        float R = 6f + Hash(x, z, seed + 13) * 12f, Ht = (T[i] - sea) * (0.5f + 0.4f * Hash(x, z, seed + 14));
                        StampStack(T, sx, sz, R, Ht, sea, seed + (uint)stacks); stacks++;
                    }
                }
            return coast == 0 ? 0f : (float)cliff / coast;
        }

        static void StampStack(float[] T, int cx, int cz, float R, float Ht, float sea, uint seed)
        {
            int ext = (int)(R * 1.4f / Cell) + 1;
            for (int z = cz - ext; z <= cz + ext; z++) for (int x = cx - ext; x <= cx + ext; x++)
                {
                    float r = (float)Math.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)) * Cell / R;
                    r *= 0.8f + 0.4f * Noise(x / 2.5f, z / 2.5f, seed);
                    if (r >= 1f) continue;
                    float h = sea - 2f + (Ht + 2f) * (float)Math.Pow(1f - Math.Pow(r, 6), 0.3) * (0.92f + 0.08f * Noise(x / 1.5f, z / 1.5f, seed + 1));
                    int i = z * C + x; if (h > T[i]) T[i] = h;
                }
        }

        // ---- scattered hills on a jittered grid, on land away from the sea, added on top of the ground they stand on
        static int Hills(float[] T, Def d, float sea, uint seed)
        {
            float[] D = SeaDistance(T, sea);
            float spacing = (float)Math.Sqrt(1f / Math.Max(0.001f, d.density)) * 1000f / Cell;   // grid cells per feature
            var add = new float[C * C];
            int made = 0;
            for (float gz = spacing * 0.5f; gz < C; gz += spacing)
                for (float gx = spacing * 0.5f; gx < C; gx += spacing)
                {
                    int hx = (int)gx, hz = (int)gz;
                    if (Hash(hx, hz, seed) > 0.85f) continue;
                    int cx = (int)(gx + (Hash(hx, hz, seed + 1) - 0.5f) * spacing * 0.8f), cz = (int)(gz + (Hash(hx, hz, seed + 2) - 0.5f) * spacing * 0.8f);
                    if (cx < 40 || cz < 40 || cx > C - 41 || cz > C - 41) continue;
                    float R = Pick(d.radius, Hash(hx, hz, seed + 3), 120f), Ht = Pick(d.height, Hash(hx, hz, seed + 4), 50f);
                    if (D[cz * C + cx] < R * 1.3f || T[cz * C + cx] < sea + 4f) continue;
                    float lo = float.MaxValue, hi = float.MinValue;
                    if (d.type == "mesa" || d.type == "tower" || d.type == "dome")      // on rugged ground they would stack into peaks: flat ground only
                    {
                        int rr = (int)(R / Cell);
                        for (int a = 0; a < 16; a++) { int sx = cx + (int)(Math.Cos(a * 0.3927) * rr), sz = cz + (int)(Math.Sin(a * 0.3927) * rr); if (sx < 0 || sz < 0 || sx >= C || sz >= C) continue; float v = T[sz * C + sx]; lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                        if (hi - lo > Ht * (d.type == "dome" ? 1f : 0.35f)) continue;   // a dome may stand on rolling ground: it rises from the lowest point around it, not on top of the hill
                    }
                    float ang = Hash(hx, hz, seed + 5) * 6.2832f, stretch = 1f + Hash(hx, hz, seed + 6) * (d.type == "knoll" ? 0.9f : 0.6f);
                    if (d.type == "drumlin") { ang = Hash(0, 0, seed + 5) * 6.2832f + (Hash(hx, hz, seed + 5) - 0.5f) * 0.35f; stretch = 2.2f + Hash(hx, hz, seed + 6) * 1.2f; }   // all along the old ice flow
                    if (d.type == "knoll" || d.type == "tower")
                    {
                        int parts = (d.type == "tower" ? 3 : 2) + (int)(Hash(hx, hz, seed + 7) * 4f);   // a small group of rock knobs, or of karst towers
                        for (int q = 0; q < parts; q++)
                        {
                            float qa = Hash(hx + q, hz, seed + 8) * 6.2832f, qd = q == 0 ? 0f : R * (0.8f + Hash(hx, hz + q, seed + 9) * 1.4f);
                            Stamp(add, d.type, cx + (float)Math.Cos(qa) * qd / Cell, cz + (float)Math.Sin(qa) * qd / Cell, R * (q == 0 ? 1f : 0.45f + 0.5f * Hash(hx + q, hz + q, seed + 10)), Ht * (q == 0 ? 1f : 0.4f + 0.5f * Hash(hx - q, hz, seed + 11)), ang + q, stretch, seed + (uint)q);
                        }
                    }
                    else Stamp(add, d.type, cx, cz, R, Ht, ang, stretch, seed + (uint)made, d.type == "dome" ? T : null, lo);
                    Spot(d.type, cx, cz, R);
                    made++;
                }
            Parallel.For(0, C * C, i => { if (add[i] > 0f && D[i] > 0f) T[i] += add[i] * Smooth(0f, 60f, D[i]); });
            return made;
        }

        static void Stamp(float[] add, string type, float cx, float cz, float R, float Ht, float ang, float stretch, uint seed, float[] ground = null, float baseH = 0f)
        {
            float ext = (type == "mesa" ? 1.6f : 1.15f) * R * stretch / Cell;
            float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
            float top = Ht * (0.96f + 0.04f * Hash((int)cx, (int)cz, seed));
            for (int z = Math.Max(0, (int)(cz - ext)); z <= Math.Min(C - 1, (int)(cz + ext)); z++)
                for (int x = Math.Max(0, (int)(cx - ext)); x <= Math.Min(C - 1, (int)(cx + ext)); x++)
                {
                    float wx = (Fbm(x * Cell / (R * 0.8f), z * Cell / (R * 0.8f), seed + 31, 3) - 0.5f) * R * 0.7f, wz = (Fbm(x * Cell / (R * 0.8f), z * Cell / (R * 0.8f), seed + 37, 3) - 0.5f) * R * 0.7f;
                    float ux = (x - cx) * Cell + wx, uz = (z - cz) * Cell + wz;
                    float u = ux * ca + uz * sa, v = -ux * sa + uz * ca;
                    if (type == "knoll" && u > 0f) u *= 1.9f;
                    if (type == "drumlin" && u < 0f) u *= 1.5f;   // blunt up-ice end, long tapered tail
                    if (type == "tower") u *= 1f + 0.25f * (float)Math.Sin(Math.Atan2(v, u) * 3 + seed % 7);
                    if (type == "dome") u *= 1f + 0.1f * (float)Math.Sin(Math.Atan2(v, u) * 2 + seed % 7);   // three lobes made domes into pyramids   // lobes and spurs                                              // the plucked lee side is steep
                    float r = (float)Math.Sqrt(u * u / (stretch * stretch) + v * v) / R;
                    r *= 0.8f + 0.4f * Fbm(x * Cell / (R * 0.5f), z * Cell / (R * 0.5f), seed + 21, 3);     // an irregular outline
                    float h;
                    switch (type)
                    {
                        case "mesa":
                            if (r < 0.82f) h = top - Ht * 0.04f * Noise(x / 9f, z / 9f, seed + 23);
                            else if (r < 1f) h = Ht * (0.38f + 0.62f * (float)Math.Pow(1f - (r - 0.82f) / 0.18f, 0.35));
                            else if (r < 1.55f) { float s = (r - 1f) / 0.55f; h = Ht * 0.38f * (1f - s) * (1f - s); }
                            else h = 0f;
                            break;
                        case "drumlin": h = r < 1f ? Ht * (float)Math.Pow(1f - r * r, 1.6) * (0.95f + 0.1f * Fbm(x * Cell / R, z * Cell / R, seed + 25, 2)) : 0f; break;
                        case "tower": h = r < 1f ? Math.Min(Ht, R * 0.9f) * (float)Math.Pow(1f - (float)Math.Pow(r, 3), 0.55) * (0.8f + 0.4f * Fbm(x * Cell / (R * 0.3f), z * Cell / (R * 0.3f), seed + 27, 3)) : 0f; break;   // rounded, uneven, forested tops; taller than 0.9 R the slope cap grinds them to cones
                        case "dome": h = r < 1f ? Math.Min(Ht, R * 0.55f) * (float)Math.Pow(1f - (float)Math.Pow(r, 3.5), 0.5) * (0.93f + 0.14f * Fbm(x * Cell / (R * 0.5f), z * Cell / (R * 0.5f), seed + 25, 3)) : 0f; break;   // inselberg: steep flanks, broad rounded top, no taller than half its width
                        default: h = r < 1f ? Ht * (float)Math.Pow(1f - (float)Math.Pow(r, 2.2), 0.75) * (0.85f + 0.3f * Fbm(x * Cell / (R * 0.35f), z * Cell / (R * 0.35f), seed + 25, 4)) : 0f; break;   // knoll
                    }
                    int i = z * C + x;
                    if (ground != null && h > 0f) h = baseH + h - ground[i];   // a hull over the ground: what is already higher stays
                    if (h > add[i]) add[i] = h;
                }
        }

        // ---- rain erosion where the landforms changed the ground: drops run downhill, pick up soil on steep ground and drop it
        // where they slow (gullies, fans, scree); then loose slopes steeper than ~50 degrees slump a little. Real rock faces stay.
        static int Erode(float[] T, float[] H, float sea, float strength, uint seed)
        {
            var mask = new float[C * C]; int count = 0;
            var D = new float[C * C];
            for (int i = 0; i < D.Length; i++) { bool ch = Math.Abs(T[i] - H[i]) > 0.5f; D[i] = ch ? 0f : 1e9f; if (ch) count++; }
            if (count == 0) return 0;
            Chamfer(D);
            for (int i = 0; i < mask.Length; i++) mask[i] = 1f - Smooth(10f, 40f, D[i]);   // fades out 40 m past the change
            int drops = (int)Math.Min(1500000, count * 0.6f * strength);
            const float inertia = 0.3f, capacityK = 3f, minSlope = 0.01f, depositK = 0.3f, erodeK = 0.15f, evaporate = 0.015f, gravity = 4f;
            uint rng = seed | 1u;
            float Rand() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng & 0xFFFFFF) / 16777216f; }
            int done = 0;
            for (int tries = 0; tries < drops * 20 && done < drops; tries++)
            {
                float px = 2 + Rand() * (C - 5), pz = 2 + Rand() * (C - 5);
                if (mask[(int)pz * C + (int)px] < 0.5f) continue;
                done++;
                float dx = 0, dz = 0, speed = 1f, water = 1f, sed = 0f;
                for (int life = 0; life < 45; life++)
                {
                    int ix = (int)px, iz = (int)pz; float fx = px - ix, fz = pz - iz;
                    if (ix < 2 || iz < 2 || ix > C - 3 || iz > C - 3) break;
                    int i = iz * C + ix;
                    float h00 = T[i], h10 = T[i + 1], h01 = T[i + C], h11 = T[i + C + 1];
                    float gx = (h10 - h00) * (1 - fz) + (h11 - h01) * fz, gz = (h01 - h00) * (1 - fx) + (h11 - h10) * fx;
                    float h = h00 * (1 - fx) * (1 - fz) + h10 * fx * (1 - fz) + h01 * (1 - fx) * fz + h11 * fx * fz;
                    if (h < sea - 1f) break;                                         // into the sea
                    dx = dx * inertia - gx * (1 - inertia); dz = dz * inertia - gz * (1 - inertia);
                    float len = (float)Math.Sqrt(dx * dx + dz * dz); if (len < 1e-6f) break;
                    dx /= len; dz /= len;
                    float nx = px + dx, nz = pz + dz;
                    int jx = (int)nx, jz = (int)nz; if (jx < 2 || jz < 2 || jx > C - 3 || jz > C - 3) break;
                    float ffx = nx - jx, ffz = nz - jz; int j = jz * C + jx;
                    float nh = T[j] * (1 - ffx) * (1 - ffz) + T[j + 1] * ffx * (1 - ffz) + T[j + C] * (1 - ffx) * ffz + T[j + C + 1] * ffx * ffz;
                    float dh = nh - h;
                    float cap = Math.Max(-dh / Cell, minSlope) * speed * water * capacityK;
                    if (sed > cap || dh > 0)
                    {
                        float put = dh > 0 ? Math.Min(dh, sed) : (sed - cap) * depositK;
                        sed -= put;
                        T[i] += put * (1 - fx) * (1 - fz); T[i + 1] += put * fx * (1 - fz); T[i + C] += put * (1 - fx) * fz; T[i + C + 1] += put * fx * fz;
                    }
                    else
                    {
                        float steep = -dh / Cell;   // tan of the slope along the path
                        float take = Math.Min((cap - sed) * erodeK * mask[i] * strength * (1f - Smooth(0.6f, 1.0f, steep)), -dh);
                        float per = take / 9f;   // a 3x3 brush keeps the gullies smooth
                        for (int oz = -1; oz <= 1; oz++) for (int ox = -1; ox <= 1; ox++) T[i + oz * C + ox] -= per;
                        sed += take;
                    }
                    speed = (float)Math.Sqrt(Math.Max(0f, speed * speed - dh * gravity));
                    water *= 1 - evaporate;
                    px = nx; pz = nz;
                }
            }
            const float talus = Cell * 1.2f;   // ~50 degrees
            for (int it = 0; it < 6; it++)
                for (int z = 1; z < C - 1; z++) for (int x = 1; x < C - 1; x++)
                    {
                        int i = z * C + x; if (mask[i] < 0.5f) continue;
                        int lo = i; float drop = 0f, dd;
                        if ((dd = T[i] - T[i - 1]) > drop) { drop = dd; lo = i - 1; }
                        if ((dd = T[i] - T[i + 1]) > drop) { drop = dd; lo = i + 1; }
                        if ((dd = T[i] - T[i - C]) > drop) { drop = dd; lo = i - C; }
                        if ((dd = T[i] - T[i + C]) > drop) { drop = dd; lo = i + C; }
                        if (drop <= talus || drop > talus * 2.2f) continue;           // gentle, or a real rock face: leave it
                        float mv = (drop - talus) * 0.25f * mask[i]; T[i] -= mv; T[lo] += mv;
                    }
            return done;
        }

        // No face steeper than ~52-64 degrees (varying along it): the game's terrain texture smears into vertical streaks on
        // anything steeper. The top is cut back more than the foot is filled, and the foot never rises out of the water.
        static int Steepest(float[] T, float[] H, float sea, uint seed)
        {
            var D = new float[C * C]; int count = 0;
            for (int i = 0; i < D.Length; i++) { bool ch = Math.Abs(T[i] - H[i]) > 0.5f; D[i] = ch ? 0f : 1e9f; if (ch) count++; }
            if (count == 0) return 0;
            Chamfer(D);
            var cap = new float[C * C];
            for (int z = 0; z < C; z++) for (int x = 0; x < C; x++)
                { int i = z * C + x; cap[i] = D[i] > 60f ? -1f : Cell * (1.28f + 0.77f * Fbm(x * Cell / 70f, z * Cell / 70f, seed, 3)); }
            int[] off = { -1, 1, -C, C, -C - 1, -C + 1, C - 1, C + 1 };
            float[] len = { 1, 1, 1, 1, 1.4142f, 1.4142f, 1.4142f, 1.4142f };
            int touched = 0;
            for (int it = 0; it < 80; it++)
            {
                float worst = 0f;
                for (int z = 1; z < C - 1; z++) for (int x = 1; x < C - 1; x++)
                    {
                        int i = z * C + x; if (cap[i] < 0f) continue;
                        for (int k = 0; k < 8; k++)
                        {
                            int j = i + off[k]; float ex = T[i] - T[j] - cap[i] * len[k];
                            if (ex <= 0.05f) continue;
                            if (ex > worst) worst = ex;
                            float up = T[j] < sea ? 0f : ex * 0.15f;
                            T[i] -= ex * 0.35f; T[j] += up;
                            if (it == 0) touched++;
                        }
                    }
                if (worst < 0.3f) break;
            }
            return touched;
        }

        static void Spot(string type, float cx, float cz, float size) { lock (Spots) Spots.Add((type, cx * Cell - (N - 1) / 2f, (N - 1) / 2f - cz * Cell, size)); }   // pixel rows run north to south

        static void Shuffle(List<int> l, uint seed)
        {
            for (int i = l.Count - 1; i > 0; i--) { int j = (int)(Hash(i, 7, seed) * (i + 1)) % (i + 1); (l[i], l[j]) = (l[j], l[i]); }
        }

        static float SoftMax(float a, float b, float k) { float h = Math.Max(0f, Math.Min(1f, 0.5f + 0.5f * (b - a) / k)); return a + (b - a) * h + k * h * (1f - h) * 0.5f; }
        static float Smooth(float e0, float e1, float v) { float t = Math.Max(0f, Math.Min(1f, (v - e0) / (e1 - e0))); return t * t * (3f - 2f * t); }
        static float Lerp(float p, float q, float t) => p + (q - p) * t;
        static float Fbm(float x, float y, uint seed, int oct)
        {
            float s = 0f, a = 0.5f, w = 0f;
            for (int o = 0; o < oct; o++) { s += Noise(x, y, seed + (uint)o * 13u) * a; w += a; x *= 2.03f; y *= 2.03f; a *= 0.5f; }
            return s / w;
        }
        // sharp ridges and peaks
        static float Ridged(float x, float y, uint seed)
        {
            float s = 0f, a = 0.55f, w = 0f;
            for (int o = 0; o < 4; o++) { float r = 1f - Math.Abs(Noise(x, y, seed + (uint)o * 17u) * 2f - 1f); s += r * r * a; w += a; x *= 2.1f; y *= 2.1f; a *= 0.5f; }
            return s / w;
        }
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
