using System;
using System.Collections.Generic;
using System.Linq;

namespace Cityworks
{
    /// <summary>
    /// Plans a castle the way the real ones stand, from the lot the player drew: the building tiles mark out the castle's
    /// rectangle (the street row stays a forecourt), and the castle closes around a court inside it. A tower holds every
    /// outer corner; the gatehouse stands in the front where the path comes in from the street, or in the middle; the
    /// palas (the great hall) runs across the back, with a bower or a hall at its ends on a wide castle; knights' houses or
    /// curtain walls make the sides and the front, a long wall split evenly with a tower between; the court gets a raised
    /// upper terrace against the palas and a paved lower court inside the gate with a fountain. The plan also says how the
    /// lot's tiles must be painted to match (building under the castle, walkway on the court and through the gate), and
    /// planning that paint again gives the same castle. Coordinates are the kit's: metres, x across the lot, y from the
    /// front (-y, the street) to the back, rotation in degrees counter-clockwise. No Unity types, so it runs in tests as is.
    /// </summary>
    internal sealed class CastlePlanner
    {
        internal struct Tile { public float x, y; public bool building, walk; public int gi, gj; }
        internal struct Piece { public string name; public float x, y, rot, sx; public bool mirror; }
        internal struct Seat { public float x, y, z, face; }      // face: the direction the visitor looks, degrees from +x
        internal struct Paint { public int gi, gj; public bool building; }
        internal sealed class Plan
        {
            public readonly List<Piece> pieces = new();
            public readonly List<Seat> seats = new();
            public readonly List<Paint> paint = new();             // lot tiles to repaint so the game's ground matches the castle
            public readonly List<(int gi, int gj)> castle = new(); // the lot tiles inside the castle's walls
            public readonly List<(int gi, int gj)> approach = new(); // the path from the gate to the street
            public string summary;
        }

        internal const int MinCellsX = 5, MinCellsY = 6;

        readonly Random rng;
        readonly Func<string, float[]> box;               // a kit part's footprint (x0, x1, y0, y1), null when the kit lacks it
        readonly Plan plan = new();
        string towerKind, squareKind, houseSuffix;
        int pst; bool chapelDone; int[] gatePass = new int[0];

        CastlePlanner(int seed, Func<string, float[]> box) { rng = new Random(seed); this.box = box ?? (_ => new[] { -3f, 3f, -3f, 3f }); }

        bool Has(string n) => box(n) != null;
        string Pick(params string[] names) { var ok = names.Where(Has).ToArray(); return ok.Length == 0 ? names[0] : ok[rng.Next(ok.Length)]; }
        double R() => rng.NextDouble();

        /// <summary>A castle on the lot's tiles (centres in the kit's frame), floors 5 to 7 (the palas's storeys), or null
        /// when the painted castle is under 5 by 6 tiles.</summary>
        internal static Plan Make(float W, float D, IList<Tile> tiles, int floors, int seed, Func<string, float[]> box = null)
        {
            if (tiles == null || !tiles.Any(t => t.building)) return null;
            return new CastlePlanner(seed, box).Run(tiles, floors);
        }

        // the lot's grid: kind 0 no tile, 1 building, 2 walkway, 3 other ground
        int nx, ny; float x0, y0, s; int[,] kind; (int gi, int gj)[,] gidx;
        // the castle's rectangle in grid cells, and the piece on each of its cells (-1: court paving)
        int ci0, cj0, W, D; int[,] occ;

        Plan Run(IList<Tile> tiles, int floors)
        {
            var xs = tiles.Select(t => t.x).Distinct().OrderBy(v => v).ToList();
            s = 6f; for (int k = 1; k < xs.Count; k++) if (xs[k] - xs[k - 1] > 0.5f) s = Math.Min(s, xs[k] - xs[k - 1]);
            x0 = tiles.Min(t => t.x); y0 = tiles.Min(t => t.y);
            nx = (int)Math.Round((tiles.Max(t => t.x) - x0) / s) + 1; ny = (int)Math.Round((tiles.Max(t => t.y) - y0) / s) + 1;
            kind = new int[nx, ny]; gidx = new (int, int)[nx, ny];
            foreach (Tile t in tiles)
            {
                int i = (int)Math.Round((t.x - x0) / s), j = (int)Math.Round((t.y - y0) / s);
                kind[i, j] = t.building ? 1 : t.walk ? 2 : 3; gidx[i, j] = (t.gi, t.gj);
            }
            if (!Rect()) return null;

            // the castle's own style: one roof kind for its small towers, one for its square ones, plain or crow-stepped houses
            towerKind = Pick("corner_tower_needle");      // slender towers under steep needle spires, as on the Bavarian romantic castles
            squareKind = Pick("square_tower", "square_tower_flat", "square_tower_flat");
            houseSuffix = Has("knights_house_L12_stepped") && R() < 0.5 ? "_stepped" : "";
            pst = floors >= 6 && W >= 8 && D >= 9 ? 6 : 5;                  // a small castle keeps its palace low
            occ = new int[W, D]; for (int a = 0; a < W; a++) for (int b = 0; b < D; b++) occ[a, b] = -1;

            Compose();
            WallEnds();
            Join();
            Ground();
            plan.summary = $"{nx}x{ny} tiles of {s:0} m, castle {W}x{D} at {ci0},{cj0}, floors {floors}: " +
                           string.Join(" ", plan.pieces.GroupBy(p => p.name).Select(g => g.Count() > 1 ? $"{g.Key}x{g.Count()}" : g.Key)) + $", {plan.pieces.Count} pieces";
            return plan;
        }

        // The castle's rectangle: around the building tiles, less the street row when the castle would stand right on the
        // street, less any side with missing tiles (a lot cut by a curved road)
        bool Rect()
        {
            int i0 = nx, i1 = -1, j0 = ny, j1 = -1;
            for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++)
                    if (kind[i, j] == 1) { i0 = Math.Min(i0, i); i1 = Math.Max(i1, i); j0 = Math.Min(j0, j); j1 = Math.Max(j1, j); }
            if (i1 < 0 || i1 - i0 + 1 < MinCellsX || j1 - j0 + 1 < MinCellsY) { i0 = 0; i1 = nx - 1; j0 = 0; j1 = ny - 1; }   // too little painted: the whole lot
            if (!Best(i0, i1, j0, j1) && !Best(0, nx - 1, 0, ny - 1)) return false;
            if (cj0 == 0 && D > MinCellsY) { cj0 = 1; D--; }         // a forecourt on the street: the approach and the car park
            return true;
        }

        // the biggest rectangle of existing tiles inside [i0, i1] x [j0, j1] (a lot by a curved road misses some), the one
        // nearer the street and the middle on a tie
        bool Best(int i0, int i1, int j0, int j1)
        {
            int best = -1;
            for (int a0 = i0; a0 <= i1; a0++) for (int b0 = j0; b0 <= j1; b0++)
                {
                    if (kind[a0, b0] == 0) continue;
                    int maxB = j1;
                    for (int a1 = a0; a1 <= i1 && kind[a1, b0] != 0; a1++)
                    {
                        int b = b0; while (b + 1 <= maxB && kind[a1, b + 1] != 0) b++;
                        maxB = Math.Min(maxB, b);
                        int w = a1 - a0 + 1, d = maxB - b0 + 1, score = w * d * 1000 - b0 * 10 - Math.Abs(a0 + a1 - i0 - i1);
                        if (w >= MinCellsX && d >= MinCellsY && score > best) { best = score; ci0 = a0; cj0 = b0; W = w; D = d; }
                    }
                }
            return best >= 0;
        }

        static readonly (int di, int dj) Front = (0, -1), Back = (0, 1), Left = (-1, 0), Right = (1, 0);

        void Compose()
        {
            bool big = W >= 9 && D >= 9;
            int b = D >= 8 ? 3 : 2;                                  // the back wing: the palas, three deep
            int sl = W >= 10 ? 2 : W == 9 ? (R() < 0.5 ? 2 : 1) : 1, sr = W >= 10 ? 2 : W == 9 ? 3 - sl : 1;
            // a corner tower as wide as the wings it joins: 2x2 on a big castle or beside a hall, 1x1 where two walls meet
            int cL = big ? 2 : sl, cR = big ? 2 : sr;
            bool frontHalls = W >= 12 && D >= 12 && R() < 0.5;
            bool keep = big && D >= 11 && W >= 10 && Has("keep_round_H38") && R() < 0.5;
            int keepSide = rng.Next(2);

            // the gate: where the path comes in from the street, else in the middle
            int gw = W - cL - cR >= 6 && Has("gatehouse_W18") ? 4 : 3;
            float gx = GateHint();
            int g0 = Math.Max(cL, Math.Min(W - cR - gw, (int)Math.Round(gx - (gw - 1) / 2f)));
            Put(gw == 4 ? Pick("gatehouse_W18_gabled", "gatehouse_W18_gabled", "gatehouse_W18_spires") : "gatehouse_W12", g0, 0, gw, 2, Front, false);
            gatePass = gw == 4 ? new[] { g0 + 1, g0 + 2 } : new[] { g0 + 1 };

            // the corners: round bastions in front, tall square towers (or the keep) at the back
            for (int side = 0; side < 2; side++)
            {
                int c = side == 0 ? cL : cR, a = side == 0 ? 0 : W - c;
                Put(c == 2 && Has("round_tower_big") ? "round_tower_big" : towerKind, a, 0, c, c, Front, false);
                if (keep && side == keepSide && c == 2 && b == 3) Put(pst == 6 ? "keep_round_H38" : "keep_round_H32", a, D - 3, 2, 3, Front, false);
                else Put(c == 2 ? squareKind : towerKind, a, D - c, c, c, Front, false);
            }
            keep = keep && (keepSide == 0 ? cL : cR) == 2 && b == 3;
            int backL = cL, backR = cR;
            int topL = keep && keepSide == 0 ? D - 3 : D - cL, topR = keep && keepSide == 1 ? D - 3 : D - cR;

            // the back: the palas across the middle, a bower or a hall at each end of a wide one
            int Lb = W - backL - backR;
            if (b == 3 && Lb >= 3)
            {
                int e = Lb <= 7 ? 0 : Math.Max(2, (Lb - 7 + 1) / 2), p = Lb - 2 * e;
                Put($"palas_L{p * 6}_st{pst}", backL + e, D - 3, p, 3, Front, true);
                if (e > 0)
                    foreach (int a in new[] { backL, backL + e + p })
                    {
                        if (e == 2 && Has("bower_st5")) Put("bower_st5", a, D - 3, 2, 3, Front, false);
                        else Hall(a, D - 2, e, 2, Front, false);
                    }
            }
            else if (Lb >= 2) Hall(backL, D - 2, Lb, 2, Front, false);     // the main hall, never the chapel
            else if (Lb == 1) Wall(backL, D - 1, 1, 1, Back);

            // the sides, from the front corner to the back corner
            Side(0, cL, topL, sl, Right, Left);
            Side(W - sr, cR, topR, sr, Left, Right);

            // the front, either side of the gate: halls on a big castle, else curtain walls
            foreach (var (a0, a1) in new[] { (cL, g0), (g0 + gw, W - cR) })
            {
                int L = a1 - a0; if (L <= 0) continue;
                if (frontHalls && L >= 2) Hall(a0, 0, L, 2, Back);
                else Walls(a0, 0, L, true, Front);
            }

            // the court: the upper terrace against the palas, the paved lower court inside the gate with its fountain
            int ca0 = sl, ca1 = W - sr, cb0 = 2, cb1 = D - b;
            int cw = ca1 - ca0, cd = cb1 - cb0;
            if (cw >= 2 && cd >= 4)
            {   // a paved row stays in front of the palas and one inside the gate
                // a garden needs 18 m for its four beds round the fountain (a narrower terrace is a bare slab: the paved
                // court and its fountain do better); centred on the gate's cells when the sizes allow, else the bigger
                var fits = new[] { (36, 36), (24, 36), (30, 30), (24, 30), (24, 24), (18, 24), (18, 18) }
                    .Where(c => Has($"court_{c.Item1}x{c.Item2}") && c.Item1 / 6 <= cw && c.Item2 / 6 <= cd - 2)
                    .OrderByDescending(c => c.Item1 * c.Item2 + ((cw - c.Item1 / 6) % 2 == 0 ? 150 : 0)).ToList();
                if (fits.Count > 0)
                {
                    int tw = fits[0].Item1 / 6, td = fits[0].Item2 / 6;
                    Put($"court_{tw * 6}x{td * 6}", ca0 + (cw - tw) / 2, cb1 - 1 - td, tw, td, Front, false, true);
                }
            }
            // the stair tower in the inner corner between the palas and a side hall, where the court leaves room
            string stair = $"stair_tower_H{(pst == 5 ? 34 : 40)}";
            if (b == 3 && Has(stair))
            {
                int side = rng.Next(2), a = side == 0 ? ca0 : ca1 - 1;
                if ((side == 0 ? sl : sr) == 2 && Free(a, cb1 - 1)) Put(stair, a, cb1 - 1, 1, 1, Front, false);
            }
            // the fountain on the gate's axis in the lower court
            int fa = (int)Math.Round(g0 + (gw - 1) / 2f), fb = cb0 + 1;
            if (Has("fountain") && fa > ca0 && fa < ca1 - 1 && Free(fa, fb) && Free(fa, fb - 1) && Free(fa, fb + 1))
                Put("fountain", fa, fb, 1, 1, Front, false);
        }

        // the gate's column from the paint: a walkway run in the castle's front row, else in the row in front of it
        float GateHint()
        {
            foreach (int j in new[] { cj0, cj0 - 1 })
            {
                if (j < 0) continue;
                var runs = new List<(int a, int b)>();
                for (int i = ci0; i < ci0 + W; i++)
                    if (kind[i, j] == 2) { if (runs.Count > 0 && runs[runs.Count - 1].b == i - 1) runs[runs.Count - 1] = (runs[runs.Count - 1].a, i); else runs.Add((i, i)); }
                if (runs.Count == 0) continue;
                var best = runs.OrderBy(r => Math.Abs((r.a + r.b) / 2f - ci0 - (W - 1) / 2f)).First();
                return (best.a + best.b) / 2f - ci0;
            }
            return (W - 1) / 2f;
        }

        // a side wing: halls two deep facing the court, or a curtain wall one deep
        void Side(int a, int j0, int j1, int depth, (int, int) court, (int, int) outside)
        {
            int L = j1 - j0; if (L <= 0) return;
            if (depth == 2 && L >= 2) Hall(a, j0, 2, L, court);
            else Walls(a, j0, L, false, outside);
        }

        // halls along a run, evenly split into lengths of at most six cells, the chapel once where one is three long
        void Hall(int a0, int b0, int w, int h, (int di, int dj) court, bool chapel = true)
        {
            // a range longer than the longest hall breaks with a tower on its outer side, as walls do: two houses never
            // stand end to end
            bool alongX = court.dj != 0; int L = alongX ? w : h, d = alongX ? h : w;
            int n = L <= 6 ? 1 : (int)Math.Ceiling((L + 1) / 7.0), left = L - (n - 1), at = 0;
            for (int k = 0; k < n; k++)
            {
                int len = left / (n - k); left -= len;
                var (i, j, ww, hh) = alongX ? (a0 + at, b0, len, d) : (a0, b0 + at, d, len);
                if (len == 1) Wall(i, j, ww, hh, (-court.di, -court.dj));
                else if (len == 3 && chapel && !chapelDone && Has("chapel_L18") && R() < 0.5) { chapelDone = true; Put("chapel_L18", i, j, ww, hh, court, true); }
                else Put($"knights_house_L{len * 6}{houseSuffix}", i, j, ww, hh, court, true);
                at += len;
                if (k < n - 1)
                {   // the tower in the outer row; the cell behind it stays court
                    var (ti, tj) = alongX ? (a0 + at, court.dj > 0 ? b0 : b0 + d - 1) : (court.di > 0 ? a0 : a0 + d - 1, b0 + at);
                    Put(towerKind, ti, tj, 1, 1, (-court.di, -court.dj), false); at++;
                }
            }
        }

        // curtain walls along a run, a tower between pieces of at most six cells
        void Walls(int a0, int b0, int L, bool alongX, (int, int) outside)
        {
            int n = L <= 6 ? 1 : (int)Math.Ceiling((L + 1) / 7.0), wallLeft = L - (n - 1), at = 0;
            for (int k = 0; k < n; k++)
            {
                int len = wallLeft / (n - k); wallLeft -= len;
                var (i, j, w, h) = alongX ? (a0 + at, b0, len, 1) : (a0, b0 + at, 1, len);
                Wall(i, j, w, h, outside);
                at += len;
                if (k < n - 1) { var (ti, tj) = alongX ? (a0 + at, b0) : (a0, b0 + at); Put(towerKind, ti, tj, 1, 1, outside, false); at++; }
            }
        }

        readonly List<(int id, int i, int j, int w, int h)> walls = new();
        void Wall(int i, int j, int w, int h, (int, int) outside)
        {
            if (Has($"curtain_wall_L{Math.Max(w, h) * 6}")) walls.Add((plan.pieces.Count, i, j, w, h));
            Put($"curtain_wall_L{Math.Max(w, h) * 6}", i, j, w, h, outside, true);
        }

        static bool IsRound(string n) => n.StartsWith("round_tower") || n.StartsWith("corner_tower") || n.StartsWith("keep");
        static bool Solid(string n) => !n.StartsWith("court") && n != "fountain" && !n.StartsWith("stair_tower");

        // does the part's ground footprint (a circle for round towers) cover the point
        bool Covers(Piece p, float x, float y)
        {
            float[] b = box(p.name);
            double r = p.rot * Math.PI / 180; float c = (float)Math.Cos(r), sn = (float)Math.Sin(r);
            float dx = x - p.x, dy = y - p.y, u = dx * c + dy * sn, v = -dx * sn + dy * c;
            if (IsRound(p.name)) { float cx = (b[0] + b[1]) / 2, cy = (b[2] + b[3]) / 2, rad = (b[1] - b[0]) / 2; return (u - cx) * (u - cx) + (v - cy) * (v - cy) < rad * rad; }
            return u > b[0] * p.sx && u < b[1] * p.sx && v > b[2] && v < b[3];
        }

        // The ring closes: a hall, the palace, the gatehouse or a wall's end stub whose end stops short of the part beside
        // it (a round tower curves away, a square tower is narrower than its cells) runs on into it, so its walls meet
        // that part's walls with no slit between them
        void Join()
        {
            for (int k = 0; k < plan.pieces.Count; k++)
            {
                string n = plan.pieces[k].name;
                if (IsRound(n) || n.StartsWith("square_tower") || !Solid(n) || n.StartsWith("curtain_wall_L")) continue;
                foreach (int e in new[] { 1, -1 })
                {
                    Piece p = plan.pieces[k]; float[] b = box(n);
                    double r = p.rot * Math.PI / 180; float c = (float)Math.Cos(r), sn = (float)Math.Sin(r);
                    float v = (b[2] + b[3]) / 2, u = (e > 0 ? b[1] : b[0]) * p.sx;
                    (float, float) At(float t) => (p.x + (u + e * t) * c - v * sn, p.y + (u + e * t) * sn + v * c);
                    bool Hit(float t) { var (qx, qy) = At(t); for (int o = 0; o < plan.pieces.Count; o++) if (o != k && Solid(plan.pieces[o].name) && Covers(plan.pieces[o], qx, qy)) return true; return false; }
                    if (Hit(0.3f)) continue;                                   // touching already
                    float hit = -1f;
                    for (float t = 0.5f; t <= 4.5f; t += 0.25f) if (Hit(t)) { hit = t; break; }
                    if (hit < 0) continue;                                     // an open end: the court, the gate's way in
                    float ext = hit + 0.6f, L = (b[1] - b[0]) * p.sx, sx2 = p.sx * (L + ext) / L, d = (e > 0 ? b[0] : b[1]) * (p.sx - sx2);
                    p.sx = sx2; p.x += d * c; p.y += d * sn; plan.pieces[k] = p;
                }
            }
        }

        // Each wall runs on into the tower or gatehouse at its ends: a wall stops at its tile's edge, and a round or square
        // tower stands back from that edge, so without this the wall walk would end in the air beside the tower
        void WallEnds()
        {
            if (!Has("curtain_wall_end")) return;
            foreach (var (id, i, j, w, h) in walls)
            {
                Piece p = plan.pieces[id];
                bool alongX = w > 1 || h == 1 && (p.rot == 0f || p.rot == 180f);
                int len = alongX ? w : h;
                foreach (int e in new[] { -1, 1 })
                {
                    int ni = alongX ? (e < 0 ? i - 1 : i + w) : i, nj = alongX ? j : (e < 0 ? j - 1 : j + h);
                    if (ni < 0 || nj < 0 || ni >= W || nj >= D || occ[ni, nj] < 0) continue;
                    string n = plan.pieces[occ[ni, nj]].name;
                    if (!(n.Contains("tower") || n.StartsWith("keep") || n.StartsWith("gatehouse"))) continue;
                    float dd = e * (len * s / 2 + 2.25f);
                    plan.pieces.Add(new Piece { name = "curtain_wall_end", x = p.x + (alongX ? dd : 0f), y = p.y + (alongX ? 0f : dd), rot = p.rot, sx = 1f });
                }
            }
        }

        bool Free(int a, int b) => a >= 0 && b >= 0 && a < W && b < D && occ[a, b] < 0;

        static float Rot((int di, int dj) d) => d.dj == -1 ? 0f : d.di == 1 ? 90f : d.dj == 1 ? 180f : -90f;

        // a part with its footprint centred on castle cells [a0, a0+w) x [b0, b0+h), its -y side towards `front`; its
        // length (the kit's x) squeezed, never stretched, to the cells it stands on
        void Put(string name, int a0, int b0, int w, int h, (int di, int dj) front, bool squeeze, bool anchorBack = false)
        {
            if (!Has(name)) return;
            float[] bx = box(name);
            float len = (front.dj != 0 ? w : h) * s, sx = squeeze ? Math.Min(1f, len / (bx[1] - bx[0])) : 1f;
            float cx = (bx[0] + bx[1]) / 2 * sx, cy = (bx[2] + bx[3]) / 2, rot = Rot(front);
            double ang = rot * Math.PI / 180; float c = (float)Math.Cos(ang), sn = (float)Math.Sin(ang);
            float mx = x0 + (ci0 + a0 + (w - 1) / 2f) * s, my = y0 + (cj0 + b0 + (h - 1) / 2f) * s;
            if (anchorBack) cy = bx[3] - h * s / 2;                 // a terrace's back on its cells' back edge, its stair out in front
            float px = mx - (cx * c - cy * sn), py = my - (cx * sn + cy * c);
            // nothing reaches past the lot's edge: a part wider than its cells moves in
            float hx = Math.Abs(c) > 0.5f ? (bx[1] - bx[0]) * sx / 2 : (bx[3] - bx[2]) / 2, hy = Math.Abs(c) > 0.5f ? (bx[3] - bx[2]) / 2 : (bx[1] - bx[0]) * sx / 2;
            float lx0 = x0 - s / 2, lx1 = x0 + (nx - 0.5f) * s, ly0 = y0 - s / 2, ly1 = y0 + (ny - 0.5f) * s;
            float fx = mx - (cx * c - cy * sn) + (cx * c - cy * sn), fy = my - (cx * sn + cy * c) + (cx * sn + cy * c);   // the footprint's centre
            fx = mx + ((bx[0] + bx[1]) / 2 * sx - cx) * c - ((bx[2] + bx[3]) / 2 - cy) * sn; fy = my + ((bx[0] + bx[1]) / 2 * sx - cx) * sn + ((bx[2] + bx[3]) / 2 - cy) * c;
            float dx = Math.Max(0, lx0 - (fx - hx)) - Math.Max(0, fx + hx - lx1), dy = Math.Max(0, ly0 - (fy - hy)) - Math.Max(0, fy + hy - ly1);
            int id = plan.pieces.Count;
            plan.pieces.Add(new Piece { name = name, x = px + dx, y = py + dy, rot = rot, sx = sx });
            for (int a = a0; a < a0 + w; a++) for (int b = b0; b < b0 + h; b++) if (a >= 0 && b >= 0 && a < W && b < D && occ[a, b] < 0) occ[a, b] = id;
        }

        // the lot's paint to match: building under the castle, walkway on the court and through the gate out to the
        // street; visitors on the court's paving, looking at the castle
        void Ground()
        {
            var pass = new HashSet<int>(gatePass);
            for (int a = 0; a < W; a++) for (int b = 0; b < D; b++)
                {
                    bool walk = occ[a, b] < 0 || b == 0 && pass.Contains(a) || plan.pieces[occ[a, b]].name == "fountain";
                    Set(ci0 + a, cj0 + b, !walk); plan.castle.Add(gidx[ci0 + a, cj0 + b]);
                }
            for (int j = cj0 - 1; j >= 0; j--)                                 // the approach: from the gate straight out to the street
                foreach (int a in pass) if (kind[ci0 + a, j] != 0) { Set(ci0 + a, j, false); plan.approach.Add(gidx[ci0 + a, j]); }
            for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++)          // building tiles outside the walls: paved
                    if (kind[i, j] == 1 && (i < ci0 || i >= ci0 + W || j < cj0 || j >= cj0 + D)) Set(i, j, false);

            var cells = new List<(int a, int b)>();
            for (int a = 0; a < W; a++) for (int b = 1; b < D; b++) if (occ[a, b] < 0) cells.Add((a, b));
            foreach (var (a, b) in cells.OrderBy(_ => R()))
            {
                var near = new[] { Front, Right, Back, Left }.FirstOrDefault(d => a + d.di >= 0 && a + d.di < W && b + d.dj >= 0 && b + d.dj < D && occ[a + d.di, b + d.dj] >= 0);
                if (near.di == 0 && near.dj == 0) continue;
                float cx = x0 + (ci0 + a) * s, cy = y0 + (cj0 + b) * s;
                plan.seats.Add(new Seat { x = cx - near.di * 1.5f, y = cy - near.dj * 1.5f, z = 0f, face = (float)(Math.Atan2(near.dj, near.di) * 180 / Math.PI) });
                if (plan.seats.Count >= 14) break;
            }
        }

        readonly HashSet<(int, int)> painted = new();
        // one tile's paint, when it differs (once)
        void Set(int i, int j, bool building)
        {
            if (kind[i, j] == 0 || building && kind[i, j] == 1 || !building && kind[i, j] == 2 || !painted.Add((i, j))) return;
            plan.paint.Add(new Paint { gi = gidx[i, j].gi, gj = gidx[i, j].gj, building = building });
        }
    }
}
