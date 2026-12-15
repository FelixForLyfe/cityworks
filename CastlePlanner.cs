using System;
using System.Collections.Generic;
using System.Linq;

namespace Cityworks
{
    /// <summary>
    /// Plans a castle on the tiles the player painted, the way the game fills a lot: the castle stands on the BUILDING
    /// tiles and only there; walkway, vegetation and empty tiles stay the game's (paving, trees, grass). The building tiles
    /// are cut into rectangles, biggest first, and each gets the kit part that fits it: a three-deep strip the palas, a
    /// two-deep strip a knights' house, the chapel, the keep or the gatehouse on the street, two by two a tower, a one-deep
    /// run a curtain wall with towers at its ends, a lone tile a tower. Each part turns its court front to the side with
    /// the most open ground. Coordinates are the kit's: metres, x across the lot, y from the front (-y, the street) to the
    /// back, rotation in degrees counter-clockwise. No Unity types, so it runs in tests as is.
    /// </summary>
    internal sealed class CastlePlanner
    {
        internal struct Tile { public float x, y; public bool building, walk; }
        internal struct Piece { public string name; public float x, y, rot, sx; public bool mirror; }
        internal struct Seat { public float x, y, z, face; }      // face: the direction the visitor looks, degrees from +x
        internal sealed class Plan
        {
            public readonly List<Piece> pieces = new();
            public readonly List<Seat> seats = new();
            public string summary;
        }

        internal const float MinW = 12f, MinD = 12f;

        readonly Random rng;
        readonly Func<string, float[]> box;               // a kit part's footprint (x0, x1, y0, y1), null when the kit lacks it
        readonly Plan plan = new();
        string towerKind = "corner_tower", gateKind = "gatehouse_W18", houseSuffix = "", squareKind = "square_tower";
        int pst = 5; bool palasDone, gateDone, chapelDone, keepDone;

        CastlePlanner(int seed, Func<string, float[]> box) { rng = new Random(seed); this.box = box ?? (_ => null); }

        bool Has(string n) => box(n) != null;
        string Pick(params string[] names) { var ok = names.Where(Has).ToArray(); return ok.Length == 0 ? names[0] : ok[rng.Next(ok.Length)]; }
        double R() => rng.NextDouble();

        /// <summary>A castle on the painted tiles (centres in the kit's frame), floors 5 to 7 (the palas's storeys), or
        /// null when no tile is painted as building.</summary>
        internal static Plan Make(float W, float D, IList<Tile> tiles, int floors, int seed, Func<string, float[]> box = null)
        {
            if (tiles == null || !tiles.Any(t => t.building)) return null;
            return new CastlePlanner(seed, box).Run(tiles, floors);
        }

        // the grid: 0 outside the lot, 1 building, 2 walkway, 3 other ground (vegetation, empty), 4 the court terrace; `left` the building
        // tiles no part has taken yet
        int nx, ny; float x0, y0, s; int[,] kind; bool[,] left;
        static readonly (int di, int dj)[] Dirs = { (0, -1), (1, 0), (0, 1), (-1, 0) };

        Plan Run(IList<Tile> tiles, int floors)
        {
            var xs = tiles.Select(t => t.x).Distinct().OrderBy(v => v).ToList();
            s = 6f; for (int k = 1; k < xs.Count; k++) if (xs[k] - xs[k - 1] > 0.5f) s = Math.Min(s, xs[k] - xs[k - 1]);
            x0 = tiles.Min(t => t.x); y0 = tiles.Min(t => t.y);
            nx = (int)Math.Round((tiles.Max(t => t.x) - x0) / s) + 1; ny = (int)Math.Round((tiles.Max(t => t.y) - y0) / s) + 1;
            kind = new int[nx, ny]; left = new bool[nx, ny];
            foreach (Tile t in tiles)
            {
                int i = (int)Math.Round((t.x - x0) / s), j = (int)Math.Round((t.y - y0) / s);
                kind[i, j] = t.building ? 1 : t.walk ? 2 : 3; left[i, j] = t.building;
            }
            // the castle's own style: one roof kind for its towers, one gatehouse, plain or crow-stepped houses
            towerKind = Pick("corner_tower", "corner_tower_needle", "corner_tower_tent", "corner_tower_haube", "corner_tower_flat");
            gateKind = Pick("gatehouse_W18", "gatehouse_W18_gabled", "gatehouse_W18_spires");
            houseSuffix = Has("knights_house_L12_stepped") && R() < 0.5 ? "_stepped" : "";
            squareKind = Pick("square_tower", "square_tower_tent", "square_tower_haube", "square_tower_flat");
            pst = floors >= 6 ? 6 : 5;

            Passages(); Court(); Corners();
            for (int guard = 0; guard < 400 && Largest(out int i0, out int j0, out int w, out int h); guard++) Place(i0, j0, w, h);

            // visitors stand on the walkway next to the castle, looking at it
            foreach (var (i, j) in Cells().Where(c => kind[c.i, c.j] == 2).OrderBy(_ => R()).ToList())
            {
                var near = Dirs.FirstOrDefault(d => In(i + d.di, j + d.dj) && kind[i + d.di, j + d.dj] == 1);
                if (near.di == 0 && near.dj == 0) continue;
                var (cx, cy) = Centre(i, j);
                plan.seats.Add(new Seat { x = cx - near.di * 1.5f, y = cy - near.dj * 1.5f, z = 0f, face = (float)(Math.Atan2(near.dj, near.di) * 180 / Math.PI) });
                if (plan.seats.Count >= 14) break;
            }
            plan.summary = $"{nx}x{ny} tiles of {s:0} m, floors {floors}, {Cells().Count(c => kind[c.i, c.j] == 1)} building: " +
                           string.Join(" ", plan.pieces.GroupBy(p => p.name).Select(g => g.Count() > 1 ? $"{g.Key}x{g.Count()}" : g.Key)) + $", {plan.pieces.Count} pieces";
            return plan;
        }

        bool B(int i, int j) => In(i, j) && (kind[i, j] >= 5 || kind[i, j] == 1);       // a gate passage (5) and the path on through the castle (6) count as the wing they cross
        int Run(int i, int j, int di, int dj) { int n = 0; while (B(i, j)) { n++; i += di; j += dj; } return n; }   // building tiles from here on

        // A big painted area is a castle around a court: the tiles more than two in from its sides (three from its back,
        // where the palas goes) are the court terrace, as long as that leaves a court of at least two by two
        void Court()
        {
            var deep = new bool[nx, ny];
            foreach (var (i, j) in Cells())
                deep[i, j] = (kind[i, j] == 1 || kind[i, j] == 6) && Run(i, j, 0, -1) > 2 && Run(i, j, -1, 0) > 2 && Run(i, j, 1, 0) > 2 && Run(i, j, 0, 1) > 3;
            var keep = new bool[nx, ny];
            foreach (var (i, j) in Cells())
                if (deep[i, j])
                    for (int a = -1; a <= 0; a++) for (int b = -1; b <= 0; b++)          // a 2x2 block of deep tiles holds it
                            if (In(i + a, j + b) && In(i + a + 1, j + b + 1) && deep[i + a, j + b] && deep[i + a + 1, j + b] && deep[i + a, j + b + 1] && deep[i + a + 1, j + b + 1])
                                keep[i, j] = true;
            int n = 0;
            foreach (var (i, j) in Cells()) if (keep[i, j]) { left[i, j] = false; n++; }
            if (n == 0) return;
            foreach (var (i, j) in Cells()) if (keep[i, j]) kind[i, j] = 4;
            // the terrace: the kit's biggest court that fits each rectangle of court tiles, its stair to the front
            var free = (bool[,])keep.Clone();
            for (int guard = 0; guard < 20; guard++)
            {
                int bi = 0, bj = 0, bw = 0, bh = 0, best = 0;
                foreach (var (i, j) in Cells())
                {
                    if (!free[i, j]) continue;
                    int maxH = int.MaxValue;
                    for (int w = 1; i + w - 1 < nx && free[i + w - 1, j]; w++)
                    {
                        int h = 0; while (j + h < ny && h < maxH && free[i + w - 1, j + h]) h++;
                        maxH = Math.Min(maxH, h);
                        if (w * maxH > best) { best = w * maxH; bi = i; bj = j; bw = w; bh = maxH; }
                    }
                }
                if (best == 0) break;
                for (int i = bi; i < bi + bw; i++) for (int j = bj; j < bj + bh; j++) free[i, j] = false;
                var fit = new[] { (36, 36), (24, 36), (30, 30), (24, 30), (24, 24), (18, 24), (18, 18), (12, 18), (12, 12) }
                    .FirstOrDefault(c => c.Item1 <= bw * s + 0.1f && c.Item2 <= bh * s + 0.1f && Has($"court_{c.Item1}x{c.Item2}"));
                if (fit.Item1 == 0) continue;
                int cw = (int)Math.Round(fit.Item1 / s), ch = (int)Math.Round(fit.Item2 / s);
                Fit($"court_{fit.Item1}x{fit.Item2}", bi + (bw - cw) / 2, bj + (bh - ch) / 2, cw, ch, (0, -1), false);
            }
        }

        // the castle's outer corners carry towers that tie its wings together: a big tower where the wings are two deep
        void Corners()
        {
            int bx = Cells().Where(c => B(c.i, c.j)).Select(c => c.i).DefaultIfEmpty().Max() - Cells().Where(c => B(c.i, c.j)).Select(c => c.i).DefaultIfEmpty().Min() + 1;
            int by = Cells().Where(c => B(c.i, c.j)).Select(c => c.j).DefaultIfEmpty().Max() - Cells().Where(c => B(c.i, c.j)).Select(c => c.j).DefaultIfEmpty().Min() + 1;
            if (bx < 6 || by < 6) return;          // a small castle keeps its few tiles for halls
            foreach (var (i, j) in Cells().ToList())
            {
                if (!left[i, j]) continue;
                foreach (var (dx, dy) in new[] { (1, 1), (-1, 1), (1, -1), (-1, -1) })
                {   // open to the outside on both sides away from (dx, dy): an outer corner
                    if (B(i - dx, j) || B(i, j - dy)) continue;
                    if (Run(i, j, dx, 0) < 3 || Run(i, j, 0, dy) < 3) continue;   // only where two wings meet; a strip's end is no corner
                    bool two = In(i + dx, j + dy) && left[i + dx, j] && left[i, j + dy] && left[i + dx, j + dy] && B(i + dx, j + dy)
                               && kind[i + dx, j + dy] == 1 && Run(i, j, dx, 0) >= 4 && Run(i, j, 0, dy) >= 4;
                    var front = dy > 0 ? Dirs[0] : Dirs[2];
                    if (two)
                    {
                        int ci = Math.Min(i, i + dx), cj = Math.Min(j, j + dy);
                        Use(ci, cj, 2, 2);
                        Fit(dy < 0 || !Has("round_tower_big") ? squareKind : "round_tower_big", ci, cj, 2, 2, front, false);   // tall square towers at the back, round bastions in front
                    }
                    else { Use(i, j, 1, 1); Fit(towerKind, i, j, 1, 1, front, false); }
                    break;
                }
            }
        }

        // a path painted through a wing or a wall gets a gate passage over it: the arch the people walk through, the wing's
        // roof running on over it (two tiles deep), or a gate tower in a wall (one)
        void Passages()
        {
            var done = new bool[nx, ny];
            foreach (var (i, j) in Cells())
            {
                if (done[i, j] || kind[i, j] != 2) continue;
                foreach (var (di, dj) in new[] { (0, 1), (1, 0) })           // the path's direction; building on both its sides
                {
                    bool Through(int a, int b) => In(a, b) && kind[a, b] == 2 && B(a - dj, b - di) && B(a + dj, b + di);
                    if (!Through(i, j)) continue;
                    int n = 0; while (Through(i + n * di, j + n * dj)) { done[i + n * di, j + n * dj] = true; n++; }
                    string name = n == 1 ? "passage_D6" : "passage_D9";
                    if (!Has(name)) break;
                    int len = Math.Min(n, 2), k = B(i - di, j - dj) ? n - len : 0;   // a long path: the passage at its outer end
                    for (int q = 0; q < n; q++) kind[i + q * di, j + q * dj] = 6;   // the rest runs on inside (into the court)
                    if (dj == 1) Fit(name, i, j + k, 1, len, (0, -1), false); else Fit(name, i + k, j, len, 1, (1, 0), false);
                    for (int q = k; q < k + len; q++) kind[i + q * di, j + q * dj] = 5;
                    if (dj == 1) gateDone = true;                              // a path in from the street is the castle's gate
                    break;
                }
            }
        }

        IEnumerable<(int i, int j)> Cells() { for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++) yield return (i, j); }
        bool In(int i, int j) => i >= 0 && j >= 0 && i < nx && j < ny;
        (float, float) Centre(float i, float j) => (x0 + i * s, y0 + j * s);
        void Use(int i0, int j0, int w, int h) { for (int i = i0; i < i0 + w; i++) for (int j = j0; j < j0 + h; j++) left[i, j] = false; }

        // the largest rectangle of building tiles not yet used; on a tie the squarer one
        bool Largest(out int bi, out int bj, out int bw, out int bh)
        {
            bi = bj = bw = bh = 0; int best = 0, bestMin = 0;
            for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++)
                {
                    if (!left[i, j]) continue;
                    int maxH = int.MaxValue;
                    for (int w = 1; i + w - 1 < nx && left[i + w - 1, j]; w++)
                    {
                        int h = 0; while (j + h < ny && h < maxH && left[i + w - 1, j + h]) h++;
                        maxH = Math.Min(maxH, h);
                        int a = w * maxH, mn = Math.Min(w, maxH);
                        if (a > best || a == best && mn > bestMin) { best = a; bestMin = mn; bi = i; bj = j; bw = w; bh = maxH; }
                    }
                }
            return best > 0;
        }

        // how open the ground is beyond one side of cells [i0, i0+w) x [j0, j0+h): walkway most, the lot's edge least
        float Open(int i0, int j0, int w, int h, (int di, int dj) d)
        {
            float o = 0;
            for (int i = i0; i < i0 + w; i++) for (int j = j0; j < j0 + h; j++)
                {
                    int a = i + d.di, b = j + d.dj;
                    if (a >= i0 && a < i0 + w && b >= j0 && b < j0 + h) continue;
                    o += !In(a, b) || kind[a, b] == 0 ? (d.dj == -1 ? 0.4f : 0f) : kind[a, b] == 2 || kind[a, b] == 4 ? 2f : kind[a, b] == 3 ? 1f : 0f;
                }
            return o;
        }

        static float Rot((int di, int dj) d) => d.dj == -1 ? 0f : d.di == 1 ? 90f : d.dj == 1 ? 180f : -90f;

        // a part with its footprint centred on cells [i0, i0+w) x [j0, j0+h), its -y side towards `front`; its length (the
        // kit's x) squeezed, never stretched, to the cells it stands on
        void Fit(string name, int i0, int j0, int w, int h, (int di, int dj) front, bool squeeze = true)
        {
            float[] b = box(name) ?? new[] { -3f, 3f, -3f, 3f };
            float len = (front.dj != 0 ? w : h) * s, sx = squeeze ? Math.Min(1f, len / (b[1] - b[0])) : 1f;
            float cx = (b[0] + b[1]) / 2 * sx, cy = (b[2] + b[3]) / 2, rot = Rot(front);
            double a = rot * Math.PI / 180; float c = (float)Math.Cos(a), sn = (float)Math.Sin(a);
            var (mx, my) = Centre(i0 + (w - 1) / 2f, j0 + (h - 1) / 2f);
            plan.pieces.Add(new Piece { name = name, x = mx - (cx * c - cy * sn), y = my - (cx * sn + cy * c), rot = rot, sx = sx });
        }

        void Place(int i0, int j0, int w, int h)
        {
            bool alongX = w >= h; int L = alongX ? w : h, T = alongX ? h : w;
            var sides = alongX ? new[] { Dirs[0], Dirs[2] } : new[] { Dirs[1], Dirs[3] };
            var front = sides.OrderByDescending(d => Open(i0, j0, w, h, d)).First();
            (int di, int dj) back = (-front.di, -front.dj);

            // the strip a part takes: `depth` rows on the rectangle's back side, `len` cells from its low end
            (int i, int j, int w, int h) Strip(int depth, int len)
            {
                if (alongX) return (i0, back.dj == 1 ? j0 + h - depth : j0, len, depth);
                return (back.di == 1 ? i0 + w - depth : i0, j0, depth, len);
            }
            bool OnStreet((int i, int j, int w, int h) r) => alongX && front.dj == -1 && (r.j == 0 || kind[r.i, r.j - 1] != 1 && Open(r.i, r.j, r.w, r.h, (0, -1)) > 0);

            if (T >= 3 && L >= 3 && !palasDone)
            {   // the palas: three rows deep, up to 42 m; a fourth row in front of it holds its stair tower
                int len = Math.Min(L, 7); var r = Strip(3, len); Use(r.i, r.j, r.w, r.h); palasDone = true;
                Fit($"palas_L{len * 6}_st{pst}", r.i, r.j, r.w, r.h, front);
                if (T >= 4)
                {
                    var (fi, fj) = alongX ? (r.i + len / 2, front.dj == -1 ? r.j - 1 : r.j + 3) : (front.di == -1 ? r.i - 1 : r.i + 3, r.j + len / 2);
                    if (In(fi, fj) && left[fi, fj]) { left[fi, fj] = false; Fit($"stair_tower_H{(pst == 5 ? 34 : 40)}", fi, fj, 1, 1, front, false); }
                }
                return;
            }
            if (T >= 2)
            {
                int len = Math.Min(L, 6); var r = Strip(2, len); Use(r.i, r.j, r.w, r.h);
                if (len == 2)
                {   // two by two: a tower of one of the big kinds, or the bower
                    string n = Has("round_tower_big") && R() < 0.4 ? "round_tower_big" : Has("bower_st5") && R() < 0.3 ? "bower_st5" : squareKind;
                    Fit(n, r.i, r.j, 2, 2, front, false);
                    return;
                }
                if (OnStreet(r) && !gateDone && len <= 4)
                {   // the gatehouse on the street
                    gateDone = true; Fit(len == 3 ? "gatehouse_W12" : gateKind, r.i, r.j, r.w, r.h, (0, -1));
                    return;
                }
                if (len == 3 && !keepDone && Has("keep_round_H32") && r.j + r.h > ny / 2 && R() < 0.35)
                {   // the keep (only in the back half, where it does not hide the court) stands lengthwise, its door and stair to the more open end
                    keepDone = true;
                    var ends = alongX ? new[] { Dirs[1], Dirs[3] } : new[] { Dirs[0], Dirs[2] };
                    var end = ends.OrderByDescending(d => Open(r.i, r.j, r.w, r.h, d)).First();
                    Fit(pst == 6 && Has("keep_round_H38") ? "keep_round_H38" : "keep_round_H32", r.i, r.j, r.w, r.h, end, false);
                    return;
                }
                if (len == 3 && !chapelDone && Has("chapel_L18") && R() < 0.4)
                {
                    chapelDone = true; Fit("chapel_L18", r.i, r.j, r.w, r.h, front);
                    return;
                }
                Fit($"knights_house_L{len * 6}{houseSuffix}", r.i, r.j, r.w, r.h, front);
                return;
            }
            if (L == 1) { Use(i0, j0, 1, 1); Fit(towerKind, i0, j0, 1, 1, front, false); return; }
            {   // a run of curtain wall, its battered outside to the closed side, a tower on each end
                int len = Math.Min(L, 6); var r = Strip(1, len); Use(r.i, r.j, r.w, r.h);
                var outside = Open(r.i, r.j, r.w, r.h, front) >= Open(r.i, r.j, r.w, r.h, back) ? back : front;
                Fit($"curtain_wall_L{len * 6}", r.i, r.j, r.w, r.h, outside);
                foreach (int e in new[] { 0, len - 1 })
                {
                    var (ti, tj) = alongX ? (r.i + e, r.j) : (r.i, r.j + e);
                    var (tx, ty) = Centre(ti, tj);
                    if (!plan.pieces.Any(p => (p.name.Contains("tower") || p.name.StartsWith("passage")) && Math.Abs(p.x - tx) < 7f && Math.Abs(p.y - ty) < 7f)) Fit(towerKind, ti, tj, 1, 1, outside, false);
                }
            }
        }
    }
}
