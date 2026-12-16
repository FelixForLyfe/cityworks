using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Cityworks
{
    /// <summary>
    /// A landmark a mod gives: a signature building with a tool of its own in the Landmarks panel. The player draws its lot
    /// and paints its tiles as for any lot; the lot is built at once (it needs no demand) and people come to visit it.
    /// One JSON file per landmark in <c>&lt;mod&gt;/Cityworks/landmarks/</c>:
    /// <code>
    /// { "name": "Neuschwanstein Castle", "group": "Castles", "card": "castle.png", "planner": "castle", "kit": "castle-kit",
    ///   "textures": "burg", "width": 48, "depth": 60, "minWidth": 24, "minDepth": 30, "minFloors": 5, "maxFloors": 7, "minFootprint": 40 }
    /// </code>
    /// <c>planner</c> "castle" plans the building from the painted tiles with the parts in the <c>kit</c> folder (one mesh
    /// per part, format LMK2 below); without a planner, <c>meshes</c> names a folder of whole buildings, one per lot size,
    /// <c>&lt;width&gt;x&lt;depth&gt;.bin</c> (format LMK1), and the size that fits the lot best stands there.
    /// <c>width</c>/<c>depth</c> are the lot the tool starts with, <c>minWidth</c>/<c>minDepth</c> (metres), <c>minFloors</c> and
    /// <c>minFootprint</c> (percent of the lot built) the least the landmark needs to look right; the tool holds the lot
    /// designer to them. <c>textures</c> names a folder in <c>Cityworks/landmarks/textures/</c> holding <c>albedo.png</c>, and
    /// optionally <c>normal.png</c> and <c>mask.png</c> (R metallic, G occlusion, B detail, A smoothness). <c>card</c> is the
    /// panel picture, square. Groups become the panel's tabs.
    /// Meshes are in Blender space (metres, Z up, the front at -Y). LMK1: "LMK1", int vertex count, then per vertex 8 floats
    /// (position xyz, normal xyz, uv), three vertices per triangle. LMK2: "LMK2", int vertex count, int index count, the
    /// vertices as in LMK1, then the triangles' int indices.
    /// </summary>
    [Serializable]
    public class LandmarkFile
    {
        public string id, name, group, card, zone = "C", meshes, textures, planner, kit;
        public float width = 48, depth = 60, minWidth = 24, minDepth = 30, minFootprint = 40;
        public int minFloors = 5, maxFloors = 7;
        public float[] sway;        // a picture's UV rectangle (u0, v0, u1, v1) that waves in the wind, more the further along u: banners (kit parts fly them along +x from the pole)
    }

    internal static class Landmarks
    {
        internal sealed class Size { public float w, d; public string file; public Mesh mesh; }
        internal sealed class Part { public float[] v; public int[] i; public List<Vector3[]> foot; }
        internal sealed class Entry
        {
            public LandmarkFile file; public SGMod mod; public string dir;
            public Sprite card; public Material material;
            public readonly List<Size> sizes = new();
            public readonly Dictionary<string, Part> parts = new();
            public string Name => string.IsNullOrEmpty(file.name) ? file.id : file.name;
            public string Group => string.IsNullOrEmpty(file.group) ? "Landmarks" : file.group;
            public string Token => "landmark:" + mod.manifest?.id + "/" + file.id;        // the tool's brush and a lot's choice
            public bool Planned => file.planner == "castle" && KitDir != null;
            HashSet<string> kitParts;
            readonly Dictionary<string, float[]> boxes = new();
            public float[] Box(string part)
            {
                if (!Has(part)) return null;
                if (boxes.TryGetValue(part, out float[] b)) return b;
                Part p = PartOf(this, part); if (p == null) return boxes[part] = null;
                b = new[] { float.MaxValue, float.MinValue, float.MaxValue, float.MinValue };
                // the walls where they meet the ground (under 2.5 m): roofs, eaves and banners may reach past the cells
                for (int k = 0; k < p.v.Length; k += 8) if (p.v[k + 2] <= 2.5f) { b[0] = Math.Min(b[0], p.v[k]); b[1] = Math.Max(b[1], p.v[k]); b[2] = Math.Min(b[2], p.v[k + 1]); b[3] = Math.Max(b[3], p.v[k + 1]); }
                return boxes[part] = b;
            }
            public bool Has(string part) => (kitParts ??= KitDir == null ? new HashSet<string>() : new HashSet<string>(Directory.GetFiles(KitDir, "*.lmk2").Select(Path.GetFileNameWithoutExtension))).Contains(part);
            public string KitDir => string.IsNullOrEmpty(file.kit) || !Directory.Exists(Path.Combine(dir, file.kit)) ? null : Path.Combine(dir, file.kit);
            // a planned landmark is a lot of its own (the park service: built when approved, upkeep under parks); a sized one grows in its zone
            public RCI Zone => Planned ? RCI.S : Enum.TryParse(file.zone, true, out RCI z) && z != RCI.S ? z : RCI.C;
        }

        static List<Entry> files;                                                // every landmark file, read once per launch
        internal static List<Entry> All => files ??= Discover();
        static readonly Dictionary<string, Material> materials = new();       // texture folder -> material, kept across cities

        public static void Reset() => LandmarkLots.Reset();

        static List<Entry> Discover()
        {
            var list = new List<Entry>();
            foreach (SGMod mod in SGModManager.Mods)
            {
                if (mod == null || !mod.Active || string.IsNullOrEmpty(mod.folder)) continue;
                string dir = Path.Combine(mod.folder, "Cityworks", "landmarks");
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    try
                    {
                        var lf = JsonUtility.FromJson<LandmarkFile>(File.ReadAllText(f));
                        if (string.IsNullOrEmpty(lf.id)) lf.id = Path.GetFileNameWithoutExtension(f);
                        var e = new Entry { file = lf, mod = mod, dir = dir };
                        string md = string.IsNullOrEmpty(lf.meshes) ? null : Path.Combine(dir, lf.meshes);
                        if (md != null && Directory.Exists(md))
                            foreach (string m in Directory.GetFiles(md, "*.bin"))
                            {
                                string[] wd = Path.GetFileNameWithoutExtension(m).Split('x');
                                if (wd.Length == 2 && float.TryParse(wd[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float w) && float.TryParse(wd[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float d))
                                    e.sizes.Add(new Size { w = w, d = d, file = m });
                            }
                        if (e.sizes.Count == 0 && !e.Planned) { CityworksMod.Instance.LogWarning($"{mod.Title}: {Path.GetFileName(f)} has neither a kit for its planner nor meshes ({lf.meshes}/<w>x<d>.bin)"); continue; }
                        if (!string.IsNullOrEmpty(lf.card) && File.Exists(Path.Combine(dir, lf.card))) e.card = SGModAPI.LoadSprite(Path.Combine(dir, lf.card));
                        list.Add(e);
                    }
                    catch (Exception e) { CityworksMod.Instance.LogWarning($"{mod.Title}: {Path.GetFileName(f)} unreadable: {e.Message}"); }
            }
            CityworksMod.Instance.Log("Landmarks: " + (list.Count == 0 ? "none" : string.Join(", ", list.Select(e => $"{e.file.id} ({e.mod.Title}, {(e.Planned ? "planned from " + e.file.kit : e.sizes.Count + " sizes")})"))));
            return list;
        }

        internal static Entry ByToken(string token) => string.IsNullOrEmpty(token) ? null : All.FirstOrDefault(e => e.Token == token);

        // the size that fits a w x d lot best (closest in both directions), and the scale that keeps it inside the lot
        internal static (Size size, float scale) Fit(Entry e, float w, float d)
        {
            Size best = e.sizes.OrderBy(s => Mathf.Abs(Mathf.Log(w / s.w)) + Mathf.Abs(Mathf.Log(d / s.d))).First();
            return (best, Mathf.Clamp(Mathf.Min(w / best.w, d / best.d), 0.5f, 1.25f));
        }

        internal static Mesh MeshOf(Size s)
        {
            if (s.mesh != null) return s.mesh;
            using var r = new BinaryReader(File.OpenRead(s.file));
            if (new string(r.ReadChars(4)) != "LMK1") throw new InvalidDataException(s.file + ": not a landmark mesh");
            int nv = r.ReadInt32();
            var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv]; var idx = new int[nv];
            for (int k = 0; k < nv; k++)
            {   // Blender (x, y, z) is the game's (-x, z, -y): a mirror, so each triangle turns the other way
                float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(), nx = r.ReadSingle(), ny = r.ReadSingle(), nz = r.ReadSingle();
                pos[k] = new Vector3(-x, z, -y); nrm[k] = new Vector3(-nx, nz, -ny); uv[k] = new Vector2(r.ReadSingle(), r.ReadSingle());
            }
            for (int t = 0; t + 2 < nv; t += 3) { idx[t] = t; idx[t + 1] = t + 2; idx[t + 2] = t + 1; }
            s.mesh = new Mesh { name = Path.GetFileNameWithoutExtension(s.file), indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            s.mesh.vertices = pos; s.mesh.normals = nrm; s.mesh.uv = uv; s.mesh.triangles = idx;
            s.mesh.RecalculateBounds(); s.mesh.RecalculateTangents(); s.mesh.UploadMeshData(true);
            return s.mesh;
        }

        static Part PartOf(Entry e, string name)
        {
            if (e.parts.TryGetValue(name, out Part p)) return p;
            string f = Path.Combine(e.KitDir, name + ".lmk2");
            if (!File.Exists(f)) { CityworksMod.Instance.LogWarning($"Landmark {e.file.id}: no kit part {name}"); return e.parts[name] = null; }
            using var r = new BinaryReader(File.OpenRead(f));
            if (new string(r.ReadChars(4)) != "LMK2") throw new InvalidDataException(f + ": not a kit part");
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            p = new Part { v = new float[nv * 8], i = new int[ni] };
            for (int k = 0; k < p.v.Length; k++) p.v[k] = r.ReadSingle();
            for (int k = 0; k < ni; k++) p.i[k] = r.ReadInt32();
            return e.parts[name] = p;
        }

        // A plan's parts in one mesh, in the landmark's own frame (the game's axes: the front at +Z)
        internal static Mesh Build(Entry e, CastlePlanner.Plan plan, float depth = 0f, float clip = 0f)
        {
            var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var idx = new List<int>();
            foreach (CastlePlanner.Piece pc0 in plan.pieces)
            {
                Part p0 = PartOf(e, pc0.name); if (p0 == null) continue;
                Part p = depth > 0f && Founded(pc0.name) ? Footed(p0, depth) : p0; CastlePlanner.Piece pc = pc0;
                float c = Mathf.Cos(pc.rot * Mathf.Deg2Rad), s = Mathf.Sin(pc.rot * Mathf.Deg2Rad), m = pc.mirror ? -1f : 1f;
                int b0 = pos.Count; var poles = Poles(e, p);
                for (int k = 0; k < p.v.Length; k += 8)
                {
                    float x = p.v[k] * pc.sx * m, y = p.v[k + 1], nx = p.v[k + 3] * m / pc.sx, ny = p.v[k + 4];
                    float X = x * c - y * s + pc.x, Y = x * s + y * c + pc.y, NX = nx * c - ny * s, NY = nx * s + ny * c;
                    if (poles.Count > 0 && Sway(e, p.v[k + 6], p.v[k + 7]) >= 0f)
                    {   // a banner flies along the castle's +x whatever way its part turns: kept at its pole, not turned with the part
                        var (px, py) = poles.OrderBy(q => Math.Abs(p.v[k + 1] - q.y) + Math.Max(0f, p.v[k] - q.x - 3.2f) + Math.Max(0f, q.x - p.v[k])).First();
                        float PX = px * pc.sx * m, PY = py;
                        X = PX * c - PY * s + pc.x + (p.v[k] - px); Y = PX * s + PY * c + pc.y + (p.v[k + 1] - py); NX = p.v[k + 3]; NY = p.v[k + 4];
                    }
                    pos.Add(new Vector3(-X, p.v[k + 2], -Y)); nrm.Add(new Vector3(-NX, p.v[k + 5], -NY).normalized); uv.Add(new Vector2(p.v[k + 6], p.v[k + 7]));
                }
                for (int t = 0; t + 2 < p.i.Length; t += 3)
                    if (pc.mirror) { idx.Add(b0 + p.i[t]); idx.Add(b0 + p.i[t + 1]); idx.Add(b0 + p.i[t + 2]); }      // two mirrors: as drawn
                    else { idx.Add(b0 + p.i[t]); idx.Add(b0 + p.i[t + 2]); idx.Add(b0 + p.i[t + 1]); }
            }
            if (clip > 0f) idx = Clip(pos, nrm, uv, idx, clip);
            var mesh = new Mesh { name = "Landmark " + e.file.id, indexFormat = pos.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(pos); mesh.SetNormals(nrm); mesh.SetUVs(0, uv); mesh.SetTriangles(idx, 0);
            var col = new Color32[pos.Count];      // black: Better Lit sways a vertex in the wind by its colour, and no colour reads as white
            for (int k = 0; k < col.Length; k++) { float w = Sway(e, uv[k].x, uv[k].y); if (w > 0f) { byte b = (byte)(w * 255f); col[k] = new Color32(b, b, b, b); } }
            mesh.colors32 = col;
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            return mesh;
        }

        // how far along the sway picture a UV is (0 at its pole edge, 1 at its fly), or -1 outside it
        internal static float Sway(Entry e, float u, float v)
        {
            float[] r = e.file.sway;
            if (r == null || r.Length < 4 || u < r[0] - 1e-4f || u > r[2] + 1e-4f || v < r[1] - 1e-4f || v > r[3] + 1e-4f) return -1f;
            return Mathf.Clamp01((u - r[0]) / (r[2] - r[0]));
        }

        // a part's banner poles (kit x, y): where its sway picture starts
        static List<(float x, float y)> Poles(Entry e, Part p)
        {
            var l = new List<(float x, float y)>();
            if (e.file.sway == null) return l;
            for (int k = 0; k < p.v.Length; k += 8)
                if (Sway(e, p.v[k + 6], p.v[k + 7]) is float w && w >= 0f && w < 0.01f && !l.Any(q => Math.Abs(q.x - p.v[k]) < 0.5f && Math.Abs(q.y - p.v[k + 1]) < 0.5f)) l.Add((p.v[k], p.v[k + 1]));
            return l;
        }

        // The triangles cut off at height h (the foundation view while painting): those above go, those across it are cut
        static List<int> Clip(List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<int> idx, float h)
        {
            var o = new List<int>(idx.Count); var poly = new List<int>(4);
            int Cut(int a, int b)
            {
                float t = (h - pos[a].y) / (pos[b].y - pos[a].y);
                pos.Add(Vector3.Lerp(pos[a], pos[b], t)); nrm.Add(Vector3.Lerp(nrm[a], nrm[b], t).normalized); uv.Add(Vector2.Lerp(uv[a], uv[b], t));
                return pos.Count - 1;
            }
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                int a = idx[t], b = idx[t + 1], c = idx[t + 2];
                bool ia = pos[a].y <= h, ib = pos[b].y <= h, ic = pos[c].y <= h;
                if (ia && ib && ic) { o.Add(a); o.Add(b); o.Add(c); continue; }
                if (!ia && !ib && !ic) continue;
                poly.Clear();
                int[] v = { a, b, c }; bool[] inside = { ia, ib, ic };
                for (int k = 0; k < 3; k++)
                {   // Sutherland-Hodgman against y <= h, the winding kept
                    int p = v[k], q = v[(k + 1) % 3];
                    if (inside[k]) poly.Add(p);
                    if (inside[k] != inside[(k + 1) % 3]) poly.Add(Cut(p, q));
                }
                for (int k = 1; k + 1 < poly.Count; k++) { o.Add(poly[0]); o.Add(poly[k]); o.Add(poly[k + 1]); }
            }
            return o;
        }

        // Parts that stand on the ground get a foundation: their open bottom edges run on down as granite plinth, so on a
        // slope nothing floats (the castle stands at its gate's height)
        static readonly string[] founded = { "palas", "stair_tower", "square_tower", "gatehouse", "knights_house", "bower", "curtain_wall",
                                             "corner_tower", "keep", "round_tower", "chapel", "inner_gate", "court" };
        static bool Founded(string name) => founded.Any(f => name.StartsWith(f));
        const float Pad = 24f / 4096f, PU0 = 0.5f + Pad, PU1 = 0.75f - Pad, PV0 = 0.125f + Pad, PV1 = 0.25f - Pad;   // the plinth cell: 6 x 3 m

        // The part's bottom outline: edges at z = 0 that only one (not flat) triangle uses, in that triangle's winding
        static List<Vector3[]> Foot(Part p)
        {
            if (p.foot != null) return p.foot;
            Vector3Int W(int k) => new Vector3Int(Mathf.RoundToInt(p.v[k * 8] * 200f), Mathf.RoundToInt(p.v[k * 8 + 1] * 200f), Mathf.RoundToInt(p.v[k * 8 + 2] * 200f));
            var count = new Dictionary<(Vector3Int, Vector3Int), int>(); var dir = new List<(Vector3Int a, Vector3Int b)>();
            for (int t = 0; t + 2 < p.i.Length; t += 3)
            {
                Vector3Int a = W(p.i[t]), b = W(p.i[t + 1]), c = W(p.i[t + 2]);
                if (a.z <= 2 && b.z <= 2 && c.z <= 2) continue;                    // a floor on the ground
                foreach (var (u, w) in new[] { (a, b), (b, c), (c, a) })
                {
                    var k = Less(u, w) ? (u, w) : (w, u);
                    count[k] = count.TryGetValue(k, out int n) ? n + 1 : 1;
                    if (u.z <= 2 && w.z <= 2) dir.Add((u, w));
                }
            }
            p.foot = dir.Where(d => count[Less(d.a, d.b) ? (d.a, d.b) : (d.b, d.a)] == 1)
                        .Select(d => new[] { new Vector3(d.a.x, d.a.y, 0) / 200f, new Vector3(d.b.x, d.b.y, 0) / 200f }).ToList();
            return p.foot;
        }
        static bool Less(Vector3Int a, Vector3Int b) => a.x != b.x ? a.x < b.x : a.y != b.y ? a.y < b.y : a.z < b.z;

        // The part with its foundation hung under its outline, depth metres deep, in 6 x 3 m plinth tiles
        static Part Footed(Part p, float depth)
        {
            var v = new List<float>(p.v); var ix = new List<int>(p.i);
            int rows = Mathf.CeilToInt(depth / 3f - 1e-3f); float rh = depth / rows;
            foreach (Vector3[] ed in Foot(p))
            {
                Vector3 a = ed[0], b = ed[1], ab = b - a; float len = ab.magnitude; if (len < 0.01f) continue;
                Vector3 n = Vector3.Cross(a - b, Vector3.down).normalized;     // (b, a, a-low): the face continues the wall's
                int cols = Mathf.CeilToInt(len / 6f - 1e-3f); float cw = len / cols;
                for (int ci = 0; ci < cols; ci++)
                    for (int ri = 0; ri < rows; ri++)
                    {
                        Vector3 pa = a + ab * (ci / (float)cols), pb = a + ab * ((ci + 1) / (float)cols);
                        float z0 = -ri * rh, z1 = -(ri + 1) * rh, u1 = PU0 + cw / 6f * (PU1 - PU0), v1 = PV1 - rh / 3f * (PV1 - PV0);
                        int b0 = v.Count / 8;
                        void V(Vector3 q, float z, float u, float vv) { v.AddRange(new[] { q.x, q.y, z, n.x, n.y, 0f, u, vv }); }
                        V(pb, z0, u1, PV1); V(pa, z0, PU0, PV1); V(pa, z1, PU0, v1); V(pb, z1, u1, v1);
                        ix.AddRange(new[] { b0, b0 + 1, b0 + 2, b0, b0 + 2, b0 + 3 });
                    }
            }
            return new Part { v = v.ToArray(), i = ix.ToArray() };
        }

        internal static Material Material(Entry e)
        {
            if (e.material != null || string.IsNullOrEmpty(e.file.textures)) return e.material;
            string folder = Path.Combine(e.dir, "textures", e.file.textures);
            if (materials.TryGetValue(folder, out Material m)) return e.material = m;
            Texture2D albedo = Load(e, folder, "albedo", SGPackage.TextureKind.Albedo);
            if (albedo == null) { CityworksMod.Instance.LogWarning($"Landmark {e.file.id}: no {folder}/albedo.png"); return null; }
            m = new Material(Assets._.Props0) { name = "Landmark " + e.mod.Title + " " + e.file.textures };
            m.SetTexture("_AlbedoMap", albedo);
            if (m.HasProperty("_BaseColorMap")) m.SetTexture("_BaseColorMap", albedo);
            Texture2D normal = Load(e, folder, "normal", SGPackage.TextureKind.Normal), mask = Load(e, folder, "mask", SGPackage.TextureKind.Data);
            if (normal != null) m.SetTexture("_NormalMap", normal);
            if (mask != null) m.SetTexture("_MaskMap", mask);
            foreach (string t in new[] { "_AlbedoMap", "_BaseColorMap", "_NormalMap", "_MaskMap" })
                if (m.HasProperty(t)) { m.SetTextureScale(t, Vector2.one); m.SetTextureOffset(t, Vector2.zero); }
            return e.material = materials[folder] = m;
        }

        // The castle's maps on the game's building material, the way SGModBuildingCategory.MakeMaterial dresses a mod building
        internal static Material AsBuilding(Material castle)
        {
            Material tpl = Assets._.allBuildingSets.FirstOrDefault(f => f?.lod0Sets != null && f.lod0Sets.Length > 0 && f.lod0Sets[0]?.material != null)?.lod0Sets[0].material;
            if (tpl == null || castle == null) return castle;
            var m = new Material(tpl) { name = castle.name + " (building)" };
            m.SetTexture("_BaseColorMap", castle.GetTexture("_AlbedoMap"));
            m.SetTexture("_NormalMap", castle.GetTexture("_NormalMap") ?? Texture2D.normalTexture);
            m.SetTexture("_MaskMap", castle.GetTexture("_MaskMap"));
            if (m.HasProperty("_TintMask")) m.SetTexture("_TintMask", Texture2D.blackTexture);
            foreach (var (n, v) in new[] { ("_NormalScale", 1f), ("_MetallicRemapMin", 0f), ("_MetallicRemapMax", 1f), ("_AORemapMin", 0f), ("_AORemapMax", 1f), ("_SmoothnessRemapMin", 0f), ("_SmoothnessRemapMax", 1f) })
                if (m.HasProperty(n)) m.SetFloat(n, v);
            foreach (string t in new[] { "_BaseColorMap", "_NormalMap", "_MaskMap" }) if (m.HasProperty(t)) { m.SetTextureScale(t, Vector2.one); m.SetTextureOffset(t, Vector2.zero); }
            return m;
        }

        // A texture sheet compressed the way the game's mod builder does it, kept in Cityworks' settings folder so the next
        // launch only decodes it.
        internal static Texture2D Load(Entry e, string folder, string map, SGPackage.TextureKind kind, int albedoMips = 6)
        {
            string png = Path.Combine(folder, map + ".png");
            if (!File.Exists(png)) return null;
            var info = new FileInfo(png);
            string cacheDir = Path.Combine(CityworksMod.Instance.SettingsFolder, "landmark-cache");
            string cache = Path.Combine(cacheDir, $"{e.mod.manifest?.id}_{e.file.textures}_{map}_{info.Length}_{info.LastWriteTimeUtc.Ticks}.bin");
            byte[] chunk = null; string error;
            if (File.Exists(cache)) chunk = File.ReadAllBytes(cache);
            else
            {
                var notes = new System.Text.StringBuilder();
                if (!SGPackage.TryEncodeTexture(File.ReadAllBytes(png), kind, 8192, map, notes, out chunk, out error))
                { CityworksMod.Instance.LogWarning($"Landmark {e.file.id} {map}: {error}"); return null; }
                try
                {   // one copy per sheet: an older one (the sheet was changed since) goes
                    Directory.CreateDirectory(cacheDir);
                    foreach (string old in Directory.GetFiles(cacheDir, $"{e.mod.manifest?.id}_{e.file.textures}_{map}_*.bin")) File.Delete(old);
                    File.WriteAllBytes(cache, chunk);
                }
                catch (Exception x) { CityworksMod.Instance.LogWarning("Landmark cache: " + x.Message); }
            }
            byte[] use = kind == SGPackage.TextureKind.Albedo ? FewMips(chunk, albedoMips) : chunk;     // capped normal/mask mips shimmer (TAA jitter); only colour bleeds visibly
            if (!SGPackage.TryDecodeTexture(use, 0, use.Length, map, out Texture2D tex, out error))
            { CityworksMod.Instance.LogWarning($"Landmark {e.file.id} {map}: {error}"); try { File.Delete(cache); } catch { } return null; }
            tex.name = $"{e.file.textures}_{map}";
            return tex;
        }

        // Only the mips whose 6 m cells still keep to themselves: below them the atlas's cells run into each other (white
        // walls went grey and speckled in the distance). Cut from the encoded sheet, so the game decodes it like any mod
        // texture: a copy made on the GPU alone had no pixels to upload again when the Textures setting changed (it went yellow)
        static byte[] FewMips(byte[] chunk, int n)
        {
            int w = BitConverter.ToInt32(chunk, 4), h = BitConverter.ToInt32(chunk, 8), count = BitConverter.ToInt32(chunk, 12);
            var fmt = (TextureFormat)BitConverter.ToInt32(chunk, 16);
            if (n <= 0 || count <= n) return chunk;
            int len = 0;
            for (int m = 0; m < n; m++)
            {
                int mw = Math.Max(1, w >> m), mh = Math.Max(1, h >> m);
                len += fmt == TextureFormat.RGBA32 ? mw * mh * 4 : ((mw + 3) / 4) * ((mh + 3) / 4) * (fmt == TextureFormat.DXT1 ? 8 : 16);
            }
            var o = new byte[25 + len];
            Buffer.BlockCopy(chunk, 0, o, 0, 25 + len);
            BitConverter.GetBytes(n).CopyTo(o, 12); BitConverter.GetBytes(len).CopyTo(o, 21);
            return o;
        }
    }

    // Landmark lots: when the
    // game has registered the lot's finished building, its blocks and lot props leave the renderer and the landmark stands
    // there, the front (the gate) to the street side of the lot. A planned landmark also seats its visitors.
    internal static class LandmarkLots
    {
        sealed class Shown { public GameObject go; public string key; }
        static readonly Dictionary<LotUnit, Shown> shown = new();
        static readonly MethodInfo removeLot = AccessTools.Method(typeof(VPIGBuildingManager), "RemoveLot");
        internal static IEnumerable<LotUnit> Lots => shown.Keys;
        internal static string Summary(LotUnit lu) => shown.TryGetValue(lu, out Shown s) ? s.key : null;
        internal static bool Any => shown.Count > 0;      // cheap: asked for every lot's area update
        internal static int Count => shown.Count(kv => kv.Key != null && kv.Key.data != null && kv.Key.data.state != LotState.Provisional);

        internal static void Reset() { foreach (var s in shown.Values) Destroy(s); shown.Clear(); }
        static void Destroy(Shown s)
        {
            if (s.go == null) return;
            foreach (MeshFilter f in s.go.GetComponentsInChildren<MeshFilter>(true))     // the castle, its banners, its distance versions
                if (f.sharedMesh is Mesh m && m.name.StartsWith("Landmark ")) UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(s.go);
        }

        internal static void ShowAll()
        {
            if (LotManager.lots == null) return;
            foreach (LotUnit lu in LotManager.lots) if (lu?.data != null && lu.data.state == LotState.Built) Show(lu, true);
            // castles saved before the staff cap keep their old job count, and the game keeps hiring for it
            foreach (LotUnit lu in LotManager.lots) if (lu?.data != null && lu.data.service == (byte)ServiceType.Park && lu.data.jobs > LandmarkStaffPatch.Staff) lu.data.jobs = LandmarkStaffPatch.Staff;
        }

        internal static void Hide(LotUnit lu)
        {
            if (ReferenceEquals(lu, null) || !shown.TryGetValue(lu, out Shown s)) return;
            Destroy(s); shown.Remove(lu);
            if (lu != null) { foreach (GameObject p in new[] { lu.propParent, lu.signsParent }) if (p != null) p.SetActive(true); Ground(lu, true); }
        }

        // The lot's frame: the middle of its tiles' rectangle, turned so the landmark's front faces row 0 (the street), its
        // size, and its tiles in the landmark's own frame (Blender axes: x across, y from the front to the back)
        internal static bool Frame(LotUnit lu, out Vector3 centre, out Quaternion rot, out float w, out float d, out List<CastlePlanner.Tile> tiles)
        {
            centre = default; rot = Quaternion.identity; w = d = 0; tiles = new List<CastlePlanner.Tile>();
            LotTile[,] g = lu?.data?.grid; if (g == null) return false;
            int i0 = int.MaxValue, i1 = -1, j0 = int.MaxValue, j1 = -1, ai = -1, aj = -1; float ys = 0; int n = 0;
            for (int i = 0; i < g.GetLength(0); i++) for (int j = 0; j < g.GetLength(1); j++)
                if (g[i, j].exists) { i0 = Math.Min(i0, i); i1 = Math.Max(i1, i); j0 = Math.Min(j0, j); j1 = Math.Max(j1, j); ai = i; aj = j; ys += g[i, j].position.y; n++; }
            if (ai < 0) return false;
            Vector3 mx = lu.data.moveX, mz = lu.data.moveZ;
            if (mz.sqrMagnitude < 1e-4f || mx.sqrMagnitude < 1e-4f) return false;
            centre = g[ai, aj].position + ((i0 + i1) / 2f - ai) * mx + ((j0 + j1) / 2f - aj) * mz;
            centre.y = lu.data.state == LotState.Provisional || lu.data.height == 0f ? ys / n : lu.data.height;
            rot = Quaternion.LookRotation(-mz.normalized, Vector3.up);          // local +Z (Blender -Y, the gate) to row 0
            w = (i1 - i0 + 1) * mx.magnitude; d = (j1 - j0 + 1) * mz.magnitude;
            Vector3 bx = -(rot * Vector3.right), by = -(rot * Vector3.forward);
            for (int i = 0; i < g.GetLength(0); i++) for (int j = 0; j < g.GetLength(1); j++)
                if (g[i, j].exists)
                {
                    Vector3 r = g[i, j].position - centre;
                    tiles.Add(new CastlePlanner.Tile { x = Vector3.Dot(r, bx), y = Vector3.Dot(r, by), building = g[i, j].type == (byte)TileType.Building, walk = g[i, j].type == (byte)TileType.WalkingAccess, gi = i, gj = j });
                }
            return true;
        }

        // the lot's ground mesh (paving, parking); the game re-enables the renderer when it rebuilds it, not this switch
        static void Ground(LotUnit lu, bool on) { var r = lu.parkingParent != null ? lu.parkingParent.GetComponent<MeshRenderer>() : null; if (r != null) r.forceRenderingOff = !on; }

        // the lowest ground under the lot
        static float LowGround(LotUnit lu)
        {
            float low = float.MaxValue;
            foreach (LotTile t in lu.data.grid) if (t.exists) low = Mathf.Min(low, t.position.y, SGModEdit.GroundHeight(t.position));
            return low == float.MaxValue ? 0f : low;
        }

        internal static int Floors(Landmarks.Entry e, LotUnit lu) => Mathf.Clamp(lu.data.floorsReal, e.file.minFloors, Math.Max(e.file.minFloors, e.file.maxFloors));
        static int Seed(LotUnit lu) => lu.data.lotIndex * 7919 + 26;

        // The landmark a lot will get: the one it is tagged with, or for the zoning preview the tool's brush
        internal static Landmarks.Entry EntryOf(LotUnit lu, bool preview)
        {
            Landmarks.Entry e = Landmarks.ByToken(preview ? ZoneStyles.Current : ZoneStyles.Choice(lu.data.lotIndex));
            return e != null && lu.rci == e.Zone ? e : null;
        }

        /// <summary>Puts the lot's landmark on it, again only when its plan changed (or force). Lots under the landmark's
        /// minimum get none. Returns whether one stands there.</summary>
        internal static bool Show(LotUnit lu, bool force, bool preview = false, bool low = false)
        {
            Landmarks.Entry e = EntryOf(lu, preview);
            if (e == null) { Hide(lu); return false; }
            Material mat = Landmarks.Material(e); if (mat == null) return false;
            if (!Frame(lu, out Vector3 centre, out Quaternion rot, out float w, out float d, out var tiles)) return false;
            bool real = lu.data.state != LotState.Provisional && !preview;
            Mesh mesh; float scale = 1f; string key; CastlePlanner.Plan plan = null;
            if (e.Planned)
            {
                int floors = Floors(e, lu);
                key = $"{e.Token} {w:F0}x{d:F0} f{floors} {string.Concat(tiles.Select(t => t.building ? '1' : '0'))} {centre.x:F1},{centre.z:F1} {real}{(low ? " low" : "")}";
                if (!force && shown.TryGetValue(lu, out Shown had) && had.key.StartsWith(key + " | ")) return true;
                plan = w >= e.file.minWidth - 0.1f && d >= e.file.minDepth - 0.1f ? CastlePlanner.Make(w, d, tiles, floors, Seed(lu), e.Box) : null;
                if (plan == null) { Hide(lu); return false; }
                if (real && lu.data.state == LotState.Built && plan.paint.Count > 0) Fit(lu, e, plan, "built");
                if (real) ClearTrees(lu, plan);
                mesh = Landmarks.Build(e, plan, Mathf.Ceil(Mathf.Max(1.5f, centre.y - LowGround(lu) + 1f)), low ? 3f : 0f);
            }
            else
            {
                var (size, sc) = Landmarks.Fit(e, w, d); scale = sc;
                key = $"{e.Token} {size.file} {centre.x:F1},{centre.z:F1} {real}";
                if (!force && shown.TryGetValue(lu, out Shown had) && had.key == key) return true;
                mesh = Landmarks.MeshOf(size);
            }
            Hide(lu);
            if (real)
            {   // the castle stands in for the lot's building; its paving, trees and lot props stay the game's
                LandmarkRise.End(lu);
                try { removeLot.Invoke(VPIGBuildingManager._, new object[] { lu }); } catch (Exception x) { CityworksMod.Instance.LogWarning("Landmark lot: " + (x.InnerException ?? x).Message); }
                SGBuildingExtras.Unregister(lu);
                if (lu.signsParent != null) lu.signsParent.SetActive(false);
            }
            var go = new GameObject("Cityworks landmark " + e.file.id + " " + lu.data.lotIndex, typeof(MeshFilter), typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.On;
            go.transform.SetPositionAndRotation(centre, rot);
            go.transform.localScale = Vector3.one * scale;
            if (plan != null) BannerWave.Split(go, mesh, mat, e);
            if (real && plan != null) LandmarkLod.Add(go, mesh, mat);
            shown[lu] = new Shown { go = go, key = plan != null ? key + " | " + plan.summary : key };
            if (real && plan != null && Activities._ != null && !Activities._.places.Any(pl => pl != null && pl.lot == lu.data.lotIndex))
            {   // visitors stand on the walkway by the castle, unless the game's own benches are there for them
                var seats = plan.seats.Select(s => new Seat
                {
                    position = new Vector3(-s.x, s.z, -s.y),
                    yaw = Mathf.Atan2(-Mathf.Cos(s.face * Mathf.Deg2Rad), -Mathf.Sin(s.face * Mathf.Deg2Rad)) * Mathf.Rad2Deg
                }).ToArray();
                if (seats.Length > 0) { Activities._.AddLotPlace(lu, Matrix4x4.TRS(centre, rot, Vector3.one), seats); LandmarkSights.NetworkChanged(); }
            }
            if (real || force) CityworksMod.Instance.Log($"Landmark {e.file.id} on lot {lu.data.lotIndex} ({lu.data.state}): lot {w:F0}x{d:F0} m, " + (plan != null ? plan.summary + $", {plan.seats.Count} seats" : $"scale {scale:F2}"));
            return true;
        }

        // The finished castle's mesh for a built lot, in its frame (centre, rot); null when it has no plan
        internal static Mesh RealMesh(LotUnit lu, Landmarks.Entry e, out Vector3 centre, out Quaternion rot)
        {
            if (!Frame(lu, out centre, out rot, out float w, out float d, out var tiles)) return null;
            var plan = CastlePlanner.Make(w, d, tiles, Floors(e, lu), Seed(lu), e.Box);
            return plan == null ? null : Landmarks.Build(e, plan, Mathf.Ceil(Mathf.Max(1.5f, centre.y - LowGround(lu) + 1f)));
        }

        // While the lot tool is open: no castle stands on a lot being drawn (it rises once building starts, like any
        // building); a lot under the landmark's minimum says so in the caption
        static float nextLook;
        internal static void Preview(LotTool tool)
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 0.15f;
            Landmarks.Entry be = Landmarks.ByToken(ZoneStyles.landmark); bool brush = be != null && be.Planned;
            string missing = null;
            foreach (LotUnit lu in ZoneStyles.ProvisionalLots(tool)) if (lu?.data != null && TooSmall(lu)) missing = Short(EntryOf(lu, false));
            LotUnit pv = ZoneStyles.PreviewLot(tool);
            if (brush && pv?.data?.grid != null && pv.rci == RCI.S && TooSmall(pv, be)) missing ??= Short(be);
            foreach (LotUnit lu in shown.Keys.ToList())
                if (lu == null || lu.data == null || lu.data.state == LotState.Provisional) Hide(lu);
            if (brush) ZoneStyles.Caption(missing ?? be.Name);
        }

        // "Neuschwanstein Castle: 24 x 30 m at least", for a lot under the minimum
        internal static string Short(Landmarks.Entry e) => e == null ? null : $"<color=#E8705A>{e.Name}: {e.file.minWidth:0} x {e.file.minDepth:0} m at least</color>";

        internal static bool TooSmall(LotUnit lu, Landmarks.Entry e = null)
        {
            e ??= EntryOf(lu, false);
            if (e == null || !e.Planned) return false;
            return !Frame(lu, out _, out _, out float w, out float d, out var tiles) || w < e.file.minWidth - 0.1f || d < e.file.minDepth - 0.1f
                || CastlePlanner.Make(w, d, tiles, Floors(e, lu), Seed(lu), e.Box) == null;
        }

        /// <summary>Paints the lot the way its castle stands: building under the castle, walkway on its court and through its
        /// gate out to the street. The game's own ground, trees, props and car park then keep out of the walls. The plan
        /// comes out the same from the new paint.</summary>
        internal static void Conform(LotUnit lu)
        {
            Landmarks.Entry e = EntryOf(lu, false);
            if (e == null || !e.Planned || !Frame(lu, out _, out _, out float w, out float d, out var tiles)) return;
            var plan = CastlePlanner.Make(w, d, tiles, Floors(e, lu), Seed(lu), e.Box);
            if (plan != null) Fit(lu, e, plan, "approved");
        }

        // The lot takes the castle's shape: building under it, walkway on its court and the path out of its gate. The rest of
        // the lot goes back to the game, which lays the visitors' car park and the planting there.
        static void Fit(LotUnit lu, Landmarks.Entry e, CastlePlanner.Plan plan, string when)
        {
            LotTile[,] g = lu.data.grid;
            foreach (var p in plan.paint) lu.UserSetTileType(g[p.gi, p.gj], p.building ? TileType.Building : TileType.WalkingAccess);
            var keep = new HashSet<(int, int)>(plan.castle.Concat(plan.approach)); int freed = 0;
            for (int i = 0; i < g.GetLength(0); i++) for (int j = 0; j < g.GetLength(1); j++)
                    if (g[i, j].exists && g[i, j].userSet && !keep.Contains((i, j))) { lu.UserSetTileType(g[i, j], TileType.Free); freed++; }
            LotManager.building.UpdateAllTileShapes(lu);
            if (lu.data.state != LotState.Built) lu.data.SetOccupants(LotBuilding.CountInhabitedBlocks(lu, lu.estate, lu.data.floorsReal));
            lu.DesignParking();
            cells.Remove(lu.data.lotIndex);
            ClearTrees(lu, plan);
            CityworksMod.Instance.Log($"Landmark {e.file.id} on lot {lu.data.lotIndex} ({when}): {plan.paint.Count} tiles painted to match the castle, {freed} left to the game, {lu.parkingSlots.Count} parking places");
        }

        // no tree grows through the walls or in the court: the castle's tiles and 5 m round them (a crown is that wide)
        static void ClearTrees(LotUnit lu, CastlePlanner.Plan plan)
        {
            Vector3 mx = lu.data.moveX.normalized, mz = lu.data.moveZ.normalized;
            foreach (var (gi, gj) in plan.castle)
            {
                Vector3 c = lu.data.grid[gi, gj].position;
                for (int a = -8; a <= 8; a += 2) for (int b = -8; b <= 8; b += 2) FloraMatrix._.ClearFloraAtWorldPosition(c + mx * a + mz * b);
            }
        }

        // the lot tiles inside the castle's walls, by lot; planned again when the lot's tiles change
        static readonly Dictionary<int, (string key, HashSet<(int, int)> set)> cells = new();
        internal static HashSet<(int, int)> Cells(LotUnit lu)
        {
            Landmarks.Entry e = EntryOf(lu, false);
            if (e == null || !e.Planned || lu.data?.grid == null) return null;
            var sb = new System.Text.StringBuilder(); foreach (LotTile t in lu.data.grid) sb.Append(t.exists ? (char)('a' + t.type) : '-');
            string key = sb.ToString();
            if (cells.TryGetValue(lu.data.lotIndex, out var c) && c.key == key) return c.set;
            if (!Frame(lu, out _, out _, out float w, out float d, out var tiles)) return null;
            var plan = CastlePlanner.Make(w, d, tiles, Floors(e, lu), Seed(lu), e.Box);
            var set = plan == null ? new HashSet<(int, int)>() : new HashSet<(int, int)>(plan.castle);
            cells[lu.data.lotIndex] = (key, set);
            return set;
        }
    }

    // The game rebuilds a saved city's lots (and their props) before it hands mods their saved data, so a castle lot would
    // pass for the school it borrows: its roof props and flags would float where that roof was. The choices load here first.
    [HarmonyPatch(typeof(DataManager), nameof(DataManager.RebuildLots))]
    static class LandmarkLoadChoicesPatch
    {
        internal static bool loading;
        static void Prefix()
        {
            try
            {
                loading = true;     // castles go up at city ready (ShowAll), as before
                string id = CityworksMod.Instance?.Mod?.manifest?.id, folder = DataManager._?.saveFolder;
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(folder)) ZoneStyles.Load(System.IO.Path.Combine(folder, "core", "mods", id));
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Landmark choices: " + e); }
        }
    }

    [HarmonyPatch(typeof(VPIGBuildingManager), nameof(VPIGBuildingManager.RegisterLot))]
    static class LandmarkRegisterPatch
    {
        static void Postfix(LotUnit lu) { try { if (!LandmarkLoadChoicesPatch.loading && Landmarks.All.Count > 0 && lu?.data != null && lu.data.state != LotState.Provisional) LandmarkLots.Show(lu, true); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark lot: " + e); } }
    }

    [HarmonyPatch(typeof(VPIGBuildingManager), nameof(VPIGBuildingManager.UnregisterLot))]
    static class LandmarkUnregisterPatch
    {
        // the game unregisters a lot to build it again: a landmark lot keeps its landmark meanwhile (DestroyLot takes it away)
        static void Postfix(LotUnit lu) { try { if (lu?.data == null || LandmarkLots.EntryOf(lu, false) == null) LandmarkLots.Hide(lu); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark lot: " + e); } }
    }

    [HarmonyPatch(typeof(LotManager), nameof(LotManager.DestroyLot))]
    static class LandmarkDestroyPatch
    {
        static void Prefix(LotUnit lu) { try { LandmarkLots.Hide(lu); LandmarkRise.End(lu); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark lot: " + e); } }
    }

    [HarmonyPatch(typeof(LotTool), "Update")]
    static class LandmarkPreviewPatch
    {
        static void Postfix(LotTool __instance) { try { if (Landmarks.All.Count > 0) LandmarkLots.Preview(__instance); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark preview: " + e); } }
    }

    // The game has no buildings for park lots (its parks are props): a landmark lot lays out with a school's building
    // family, which never shows, since the landmark stands there instead
    // A landmark is a park lot, and the game staffs those like a school: one worker per building block at 100 each,
    // so a castle took 244 workers and cost 24,000 in upkeep. Its staff is capped (saved castles too, through the bill).
    [HarmonyPatch(typeof(LotData), nameof(LotData.SetOccupants))]
    static class LandmarkStaffPatch
    {
        internal const int Staff = 20;
        static void Postfix(LotData __instance) { if (__instance.service == (byte)ServiceType.Park && __instance.jobs > Staff) __instance.jobs = Staff; }
    }

    [HarmonyPatch(typeof(LotData), nameof(LotData.GetServiceCost))]
    static class LandmarkUpkeepPatch
    {
        static void Prefix(LotData __instance, ref int staff) { if (__instance.service == (byte)ServiceType.Park && staff > LandmarkStaffPatch.Staff) staff = LandmarkStaffPatch.Staff; }
    }

    [HarmonyPatch(typeof(Assets), nameof(Assets.GetBuildingSets))]
    static class LandmarkFamilyPatch
    {
        static BuildingSets stand;
        static bool Prefix(Assets __instance, LotUnit lu, ref BuildingSets __result)
        {
            if (lu == null || lu.rci != RCI.S || lu.serviceType != ServiceType.Park) return true;
            if (stand == null || !__instance.allBuildingSets.Contains(stand))
                stand = __instance.allBuildingSets.FirstOrDefault(f => f != null && f.service == ServiceType.Elementary)
                     ?? __instance.allBuildingSets.FirstOrDefault(f => f != null && f.service != ServiceType.None);
            if (stand == null) return true;
            __result = stand; return false;
        }
    }

    // A landmark's car park is for its visitors, not for the park lot's 50 jobs: a dozen places, which the game lays out
    // on the ground left free in front of the castle (the castle's own tiles are painted, so its parking keeps off them)
    [HarmonyPatch(typeof(EstateUtils), nameof(EstateUtils.ParkingSlotsRequired))]
    static class LandmarkParkingPatch
    {
        static bool Prefix(LotUnit lu, ref float __result)
        {
            if (lu == null || lu.rci != RCI.S || lu.serviceType != ServiceType.Park) return true;
            __result = 12f; return false;
        }
    }

    // A castle's grounds get the props that belong there: inside its walls only garden and square furniture (benches,
    // planters, roses, shrubs, lamps), and nowhere on its lot the playgrounds, pools or solar panels the game lends a
    // park lot from its home and shop lots
    [HarmonyPatch(typeof(LotProping), "PlaceProp")]
    static class LandmarkLotPropsPatch
    {
        static readonly string[] never = { "playground", "solar", "pool", "swing", "slide", "trampoline", "satellite", "antenna", "sandbox", "carousel", "basket", "goal" };
        static readonly string[] garden = { "bench", "bush", "shrub", "rosier", "rose", "hedge", "pot_", "planter", "flower", "plants", "lamp", "fountain", "statue", "tropical", "cypress" };
        static readonly HashSet<string> seen = new();
        static bool Prefix(LotUnit lu, GameObject prop, Matrix4x4 matrix)
        {
            try
            {
                if (prop == null || lu?.data == null || lu.rci != RCI.S || lu.serviceType != ServiceType.Park) return true;
                var inside = LandmarkLots.Cells(lu); if (inside == null) return true;
                string n = prop.name.ToLowerInvariant();
                LotParking.TileAt(lu, matrix.GetColumn(3), out int x, out int z);
                bool ok = !never.Any(n.Contains) && (!inside.Contains((x, z)) || garden.Any(n.Contains));
                if (seen.Add(n + ok)) CityworksMod.Instance.Log($"Landmark lot prop {prop.name}: {(ok ? "kept" : "left out")}{(inside.Contains((x, z)) ? " (inside the walls)" : "")}");
                return ok;
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Landmark lot props: " + e); return true; }
        }
    }

    // Nor shop signs for park lots: the game's sign picker has no brand for them, and the landmark shows none
    [HarmonyPatch(typeof(LotProping), nameof(LotProping.GatherAndCreateSigns))]
    static class LandmarkSignsPatch
    {
        static bool Prefix(LotUnit lu, ref IEnumerator __result)
        {
            if (lu == null || lu.rci != RCI.S || lu.serviceType != ServiceType.Park) return true;
            Holder(lu); __result = Enumerable.Empty<object>().GetEnumerator(); return false;
        }

        // the empty sign holder the game would have made: ConstructBuilding combines the lot's signs into it
        internal static void Holder(LotUnit lu)
        {
            lu.signsParent = new GameObject("Signs");
            lu.signsParent.transform.parent = lu.transform;
            lu.signsParent.layer = 11;
        }
    }

    [HarmonyPatch(typeof(LotProping), nameof(LotProping.GatherAndCreateSignsFromCatalog))]
    static class LandmarkSignsLoadPatch
    {
        static bool Prefix(LotUnit lu)
        {
            if (lu == null || lu.rci != RCI.S || lu.serviceType != ServiceType.Park) return true;
            LandmarkSignsPatch.Holder(lu); return false;
        }
    }

    // A landmark draws visitors from farther than a bench does: someone going out to sit somewhere, with a landmark in
    // three times the reach, goes there half the time while it has room (the game's own pick is the nearest bench)
    [HarmonyPatch(typeof(Activities), "Destination")]
    static class LandmarkVisitorsPatch
    {
        static void Postfix(Activities __instance, LotUnit home, Activity activity, bool drives, ref int __result)
        {
            try
            {
                if (activity != Activity.Bench || home?.data == null || UnityEngine.Random.value > 0.5f) return;
                ActivityRule rule = __instance.rules[(int)activity];
                float reach = 3f * (drives ? rule.driveRadius : rule.walkRadius), best = reach * reach;
                foreach (LotUnit lu in LandmarkLots.Lots)
                {
                    if (lu?.data == null || lu.data.state != LotState.Built || lu.data.accessAllRoadsIndex < 0) continue;
                    foreach (int k in lu.places)
                    {
                        var pl = k < __instance.places.Count ? __instance.places[k] : null;
                        if (pl == null || pl.visitors >= pl.capacity) continue;
                        float d = Utils.FastDistance2D(pl.position, home.data.center);
                        if (d < best) { best = d; __result = k; }
                    }
                }
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Landmark visitors: " + e); }
        }
    }

    // A landmark lot under its minimum is not approved: it goes back with the game's refusal sound
    [HarmonyPatch(typeof(LotTool), nameof(LotTool.ApproveLotsButtonClicked))]
    static class LandmarkApprovePatch
    {
        static void Prefix(LotTool __instance)
        {
            try
            {
                foreach (LotUnit lu in ZoneStyles.ProvisionalLots(__instance).ToList())
                    if (lu?.data != null && LandmarkLots.TooSmall(lu)) { __instance.CancelProvisionalLot(lu, true); SFX._.PlayUI("wrong"); }
                    else if (lu?.data != null) LandmarkLots.Conform(lu);
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Landmark approve: " + e); }
        }
    }

    // The lot designer as the landmark's own panel: the lot starts at the landmark's size, and the size, floors and
    // footprint sliders stop at its minimum. Other lots get the sliders back as they were.
    [HarmonyPatch(typeof(LotDesigner), "ApplyPreset")]
    static class LandmarkDesignerPatch
    {
        static (float w, float d, float f, float fl, float flMax)? saved;
        static void Postfix(LotDesigner __instance)
        {
            try
            {
                LotDesigner ld = __instance;
                Landmarks.Entry e = Landmarks.ByToken(ZoneStyles.landmark);
                if (e == null || !e.Planned || ld.selectedRCI != RCI.S)
                {
                    if (saved.HasValue) { var v = saved.Value; ld.lotWidth.minValue = v.w; ld.lotDepth.minValue = v.d; ld.buildingFootprint.minValue = v.f; ld.maxFloorsX2.minValue = v.fl; }
                    saved = null; return;
                }
                saved ??= (ld.lotWidth.minValue, ld.lotDepth.minValue, ld.buildingFootprint.minValue, ld.maxFloorsX2.minValue, ld.maxFloorsX2.maxValue);
                float cell = LotManager._.cellSize;
                ld.lotWidth.maxValue = Mathf.Max(ld.lotWidth.maxValue, Mathf.Ceil(e.file.width / cell));
                ld.lotDepth.maxValue = Mathf.Max(ld.lotDepth.maxValue, Mathf.Ceil(e.file.depth / cell));
                ld.lotWidth.minValue = Mathf.Ceil(e.file.minWidth / cell); ld.lotDepth.minValue = Mathf.Ceil(e.file.minDepth / cell);
                ld.lotWidth.value = Mathf.Round(e.file.width / cell); ld.lotDepth.value = Mathf.Round(e.file.depth / cell);
                ld.buildingFootprint.minValue = e.file.minFootprint;
                if (ld.buildingFootprint.value < e.file.minFootprint) ld.buildingFootprint.value = Mathf.Max(e.file.minFootprint, 60f);
                EstateType est = EstateUtils.GetEstatTypeFromServiceType(ld.selectedService);
                int lo = EstateUtils.FloorsToStep(est, e.file.minFloors), hi = EstateUtils.FloorsToStep(est, e.file.maxFloors);
                ld.maxFloorsX2.maxValue = Mathf.Max(hi, lo); ld.maxFloorsX2.minValue = lo;
                ld.maxFloorsX2.value = Mathf.Clamp(EstateUtils.FloorsToStep(est, 6), lo, Mathf.Max(hi, lo));
                ld.SliderValueChanged();
                CityworksMod.Instance.Log($"Landmark tool {e.file.id}: lot {ld.lotWidth.value}x{ld.lotDepth.value} cells (min {ld.lotWidth.minValue}x{ld.lotDepth.minValue}), footprint {ld.buildingFootprint.value} (min {e.file.minFootprint}), floor steps {lo}-{hi} ({est})");
            }
            catch (Exception x) { CityworksMod.Instance.LogError("Landmark tool: " + x); }
        }
    }

    /// <summary>The Landmarks tool: a toolbar button in the bar's empty slot, a tab per landmark group in the sub-bar (as
    /// Props, Fences and Paths) and the landmarks' cards in the game's decorations box. A card opens the zoning tool on the
    /// landmark's zone with the landmark as the brush: the player draws the lot, and the landmark stands there once it is built.</summary>
    internal static class LandmarkPanel
    {
        internal const string Id = "Landmarks";
        internal static Button button;
        static GameObject bar, grid, selector;
        static readonly List<(string group, Button tab)> tabs = new();
        static List<Landmarks.Entry> list = new();

        internal static void Build()
        {
            tabs.Clear(); button = null; bar = grid = selector = null;
            list = Landmarks.All.ToList();
            if (list.Count == 0) return;
            ToolManager tm = ToolManager._; MainInterface mi = MainInterface._;
            if (tm == null || mi == null || tm.toolsSpriteGroup == null) { CityworksMod.Instance.LogWarning("Toolbar not found: no Landmarks button."); return; }
            Transform tools = tm.toolsSpriteGroup.transform;
            var rec = tm.toolsSpriteGroup.buttons.FirstOrDefault(b => b.buttonID == "Recreation");
            if (rec?.button == null) { CityworksMod.Instance.LogWarning("Recreation button not found: no Landmarks button."); return; }

            // the button, in the bar's empty slot (Gov) or else after the last tool
            Transform old = tools.Find("Cityworks Landmarks"); if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            GameObject go = UnityEngine.Object.Instantiate(rec.button.gameObject, tools, false);
            go.name = "Cityworks Landmarks";
            button = go.GetComponent<Button>(); button.onClick = new Button.ButtonClickedEvent(); button.onClick.AddListener(Toggle);
            Transform slot = tools.Find("Gov");
            var rt = (RectTransform)go.transform;
            if (slot != null) { rt.anchoredPosition = ((RectTransform)slot).anchoredPosition; go.transform.SetSiblingIndex(slot.GetSiblingIndex()); slot.gameObject.SetActive(false); }
            else rt.anchoredPosition += new Vector2(-104f, 0f);
            Sprite on = Icon("landmarks_active.png") ?? rec.activeSprite, off = Icon("landmarks_inactive.png") ?? rec.inactiveSprite;
            go.GetComponent<Image>().sprite = off;
            SGModUIResources.SetTooltip(button, Id);
            if (go.GetComponent<ToolTipTrigger>() is ToolTipTrigger tip) tip.locKey = null;
            var group = tm.toolsSpriteGroup.buttons.Where(b => b.buttonID != Id).ToList();
            group.Add(new ButtonSpriteGroup.GroupButton { buttonID = Id, button = button, activeSprite = on, inactiveSprite = off });
            tm.toolsSpriteGroup.buttons = group.ToArray();

            // the sub-bar: a tab per group, cloned from the Paths tab (the Props tab carries the prop tool itself)
            Transform leisure = tm.leisureParent.transform;
            Transform oldBar = leisure.parent.Find("Cityworks Landmarks"); if (oldBar != null) UnityEngine.Object.DestroyImmediate(oldBar.gameObject);
            bar = new GameObject("Cityworks Landmarks", typeof(RectTransform));
            var brt = (RectTransform)bar.transform; var lrt = (RectTransform)leisure;
            brt.SetParent(leisure.parent, false); brt.anchorMin = lrt.anchorMin; brt.anchorMax = lrt.anchorMax; brt.pivot = lrt.pivot; brt.sizeDelta = lrt.sizeDelta; brt.anchoredPosition = lrt.anchoredPosition;
            Transform tabSrc = leisure.Find("Paths") ?? leisure.Find("Fences"), selSrc = leisure.Find("Selector");
            var groups = list.GroupBy(e => e.Group).ToList();
            for (int g = 0; g < groups.Count && tabSrc != null; g++)
            {
                GameObject t = UnityEngine.Object.Instantiate(tabSrc.gameObject, bar.transform, false);
                t.name = "Cityworks tab " + groups[g].Key;
                foreach (var c in t.GetComponents<MonoBehaviour>()) if (!(c is Image || c is Button || c is ToolTipTrigger)) UnityEngine.Object.Destroy(c);
                var trt = (RectTransform)t.transform; trt.anchoredPosition = ((RectTransform)tabSrc).anchoredPosition + new Vector2(129.5f * (g - tabSrc.GetSiblingIndex()), 0f);
                var tb = t.GetComponent<Button>(); tb.onClick = new Button.ButtonClickedEvent();
                string name = groups[g].Key; tb.onClick.AddListener(() => Open(name));
                SGModUIResources.SetTooltip(tb, name);
                if (t.GetComponent<ToolTipTrigger>() is ToolTipTrigger tt) tt.locKey = null;
                tabs.Add((name, tb));
            }
            if (selSrc != null) { selector = UnityEngine.Object.Instantiate(selSrc.gameObject, bar.transform, false); selector.name = "Selector"; }
            bar.SetActive(false);

            // the card grid, beside the game's own grids in the decorations box
            Transform props = mi.propsUIRectTransform;
            Transform oldGrid = props.parent.Find("Cityworks Landmarks"); if (oldGrid != null) UnityEngine.Object.DestroyImmediate(oldGrid.gameObject);
            grid = UnityEngine.Object.Instantiate(props.gameObject, props.parent, false);
            grid.name = "Cityworks Landmarks";
            foreach (Transform c in grid.transform.Cast<Transform>().ToList()) UnityEngine.Object.DestroyImmediate(c.gameObject);
            grid.SetActive(false);
            foreach (var (g, tb) in tabs)      // a tab shows its first landmark
                if (list.FirstOrDefault(e => e.Group == g)?.card is Sprite sp) tb.GetComponent<Image>().sprite = sp;
            CityworksMod.Instance.Log($"Landmarks panel: {list.Count} landmarks in {groups.Count} tabs");
        }

        static Sprite Icon(string file)
        {
            string p = Path.Combine(CityworksMod.Instance.Folder, file);
            return File.Exists(p) ? SGModAPI.LoadSprite(p) : null;
        }

        static string openGroup;
        static void Fill(string group)
        {
            foreach (Transform c in grid.transform.Cast<Transform>().ToList()) UnityEngine.Object.Destroy(c.gameObject);
            foreach (var e in list.Where(x => x.Group == group))
            {
                GameObject card = UnityEngine.Object.Instantiate(MainInterface._.buttonPrefabProp, grid.transform);
                card.name = "Cityworks landmark " + e.file.id;
                if (e.card != null) card.GetComponent<Image>().sprite = e.card;
                string label = e.Name; card.GetComponent<ToolTipTrigger>().detail = () => label;
                var b = card.GetComponent<Button>(); b.onClick = new Button.ButtonClickedEvent();      // not the game's prop click
                var entry = e; b.onClick.AddListener(() => Zone(entry));
                card.SetActive(true);
            }
        }

        static void Toggle()
        {
            ToolManager tm = ToolManager._;
            bool wasOpen = tm.openMainTool == Id;
            tm.CloseTools();
            if (wasOpen) return;
            tm.openMainTool = Id;
            tm.toolsSpriteGroup.SelectButton(Id);
            Traverse.Create(tm).Method("DisableAllButtonGroups").GetValue();
            bar.SetActive(true);
            tm.OpenBottomRight(true);
            Open(tabs.Count > 0 ? tabs[0].group : list[0].Group);
        }

        // A planned landmark: the lot tool as the landmark's own tool. The park service lot (built when approved, no demand),
        // the Landmarks bar in place of the service buttons, the lot designer held to the landmark's minimum. A sized
        // landmark: the zoning tool on its zone with the landmark as the style.
        internal static void Zone(Landmarks.Entry e)
        {
            ToolManager tm = ToolManager._;
            if (!e.Planned)
            {
                if (tm.openMainTool != "Lot") tm.SwitchTool("Lot");
                if (tm.zoningButtons != null && (int)e.Zone < tm.zoningButtons.Length) tm.zoningButtons[(int)e.Zone].onClick.Invoke();
                ZoneStyles.SetBrush(e.Token);
                return;
            }
            tm.SwitchTool("Service");
            tm.eduHealthParent.SetActive(false);
            tm.openMainTool = Id; tm.toolsSpriteGroup.SelectButton(Id);
            bar.SetActive(true); if (grid != null) grid.SetActive(false);
            ZoneStyles.SetBrush(e.Token);
            var park = new GameObject(nameof(ServiceType.Park));
            try { LotDesigner._.ApplyServicePreset(park); } finally { UnityEngine.Object.Destroy(park); }
            var tab = tabs.FirstOrDefault(t => t.group == e.Group).tab;
            if (selector != null && tab != null) selector.transform.position = tab.transform.position;
            CityworksMod.Instance.Log($"Landmark tool: {e.file.id}, tool {tm.openMainTool}, lot tool {(LotTool._ != null && LotTool._.enabled)}, {LotDesigner._.selectedRCI} {LotDesigner._.selectedService}");
        }

        static void Open(string group)
        {
            ToolManager tm = ToolManager._;
            openGroup = group;
            Traverse.Create(tm).Method("DisableAllToolScripts").GetValue();
            tm.propsBox.gameObject.SetActive(true);
            foreach (GameObject g in new[] { tm.floraParent, tm.propsParent, tm.fencesParent, tm.pathsParent }) g.SetActive(false);
            grid.SetActive(true);
            tm.placementModeImage.gameObject.SetActive(false); tm.distanceImage.gameObject.SetActive(false);
            tm.proceduralButtonSelector.SetActive(false);
            Fill(group);
            var tab = tabs.FirstOrDefault(t => t.group == group).tab;
            if (selector != null && tab != null) selector.transform.position = tab.transform.position;
        }

        // any other tool, Escape or a second click: the bar and the grid go
        internal static void Closed()
        {
            if (bar != null) bar.SetActive(false);
            if (grid != null) grid.SetActive(false);
        }
    }

    [HarmonyPatch(typeof(ToolManager), nameof(ToolManager.CloseTools))]
    static class LandmarkCloseToolsPatch
    {
        static void Postfix() { try { LandmarkPanel.Closed(); } catch (Exception e) { CityworksMod.Instance.LogError("Landmarks panel: " + e); } }
    }

    // The castle rises the way the game builds a lot: the lot's blocks (one per building tile and floor) run their
    // scaffold stages as usual; where a block would show its finished shell, the castle's slice over that tile and floor
    // shows instead, in the game's construction material; when the lot is done the textured castle takes over.
    internal static class LandmarkRise
    {
        sealed class Site { public Dictionary<(int, int, int), GameObject> slices = new(); public List<(int x, int z, Vector3 p, int top)> cols = new(); public float baseY, blockH; public Mesh mesh; }
        static readonly Dictionary<LotUnit, Site> sites = new();
        static readonly Dictionary<int, (LotUnit lu, GameObject block)> slots = new();
        internal static (LotUnit lu, GameObject block) current;
        static readonly FieldInfo slotF = AccessTools.Field(typeof(ConstructionBlock), "vpigSlot");
        static readonly FieldInfo recordsF = AccessTools.Field(typeof(VPIGConstructionManager), "records");

        internal static bool Wants(LotUnit lu)
        {
            if (lu?.data == null) return false;
            if (sites.ContainsKey(lu)) return true;
            Landmarks.Entry e = LandmarkLots.EntryOf(lu, false);
            if (e == null || !e.Planned || lu.data.state == LotState.Provisional) return false;
            Prepare(lu, e); return sites.ContainsKey(lu);
        }

        static (int x, int z, Vector3 p, int top) Column(Site s, Vector3 at)
        {
            var best = s.cols[0]; float bd = float.MaxValue;
            foreach (var c in s.cols) { float d = (c.p.x - at.x) * (c.p.x - at.x) + (c.p.z - at.z) * (c.p.z - at.z); if (d < bd) { bd = d; best = c; } }
            return best;
        }

        static void Prepare(LotUnit lu, Landmarks.Entry e)
        {
            LandmarkLots.Hide(lu);         // the planning ghost goes when building starts
            Material mat = Assets._.construction ?? Landmarks.Material(e);
            Mesh mesh = LandmarkLots.RealMesh(lu, e, out Vector3 centre, out Quaternion rot);
            if (mesh == null || mat == null || lu.data.blockData == null) return;
            var s = new Site { baseY = lu.data.height + lu.data.houseRise, blockH = Assets.GetBlockHeight(lu.estate, lu.data.floorsReal, lu.rci), mesh = mesh };
            var tops = new Dictionary<(int, int), int>();
            foreach (BlockData bd in lu.data.blockData)
            {
                if (bd.shape == 4 && bd.roof == 0) continue;           // the game builds no block there
                var k = ((int)bd.x, (int)bd.z); tops[k] = Math.Max(tops.TryGetValue(k, out int t) ? t : 0, bd.floorBLOCK);
            }
            foreach (var kv in tops) s.cols.Add((kv.Key.Item1, kv.Key.Item2, lu.data.grid[kv.Key.Item1, kv.Key.Item2].position, kv.Value));
            if (s.cols.Count == 0) return;
            // each triangle to the block under its middle: the nearest built tile, the floor its height is in
            Vector3[] v = mesh.vertices; int[] ix = mesh.triangles; Vector3[] n = mesh.normals; Vector2[] uv = mesh.uv;
            var groups = new Dictionary<(int, int, int), List<int>>();
            for (int t = 0; t < ix.Length; t += 3)
            {
                Vector3 mid = centre + rot * ((v[ix[t]] + v[ix[t + 1]] + v[ix[t + 2]]) / 3f);
                var c = Column(s, mid);
                int f = Mathf.Clamp(Mathf.FloorToInt((mid.y - s.baseY) / s.blockH), 0, c.top);
                var key = (c.x, c.z, f);
                if (!groups.TryGetValue(key, out var g)) groups[key] = g = new List<int>();
                g.Add(ix[t]); g.Add(ix[t + 1]); g.Add(ix[t + 2]);
            }
            foreach (var kv in groups)
            {
                var map = new Dictionary<int, int>(); var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pu = new List<Vector2>(); var pi = new List<int>(kv.Value.Count);
                foreach (int k in kv.Value)
                {
                    if (!map.TryGetValue(k, out int m)) { map[k] = m = pv.Count; pv.Add(v[k]); pn.Add(n[k]); pu.Add(uv[k]); }
                    pi.Add(m);
                }
                var sm = new Mesh { name = "Landmark slice", indexFormat = pv.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                sm.SetVertices(pv); sm.SetNormals(pn); sm.SetUVs(0, pu); sm.SetTriangles(pi, 0); sm.colors32 = new Color32[pv.Count]; sm.RecalculateBounds();
                var go = new GameObject("Cityworks landmark slice", typeof(MeshFilter), typeof(MeshRenderer));
                go.GetComponent<MeshFilter>().sharedMesh = sm;
                var mr = go.GetComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.On;
                go.transform.SetPositionAndRotation(centre, rot); go.SetActive(false);
                s.slices[kv.Key] = go;
            }
            sites[lu] = s;
            CityworksMod.Instance.Log($"Landmark {e.file.id} on lot {lu.data.lotIndex} rises: {s.cols.Count} tiles, {groups.Count} slices, material {mat.shader.name}");
        }

        internal static void Started(ConstructionBlock cb, LotUnit owner)
        {
            if (current.lu == owner && current.block != null) slots[(int)slotF.GetValue(cb)] = current;
            current = default;
        }

        // a block reached its finished stage: its slice of the castle shows, the school block it was lent stays unseen
        internal static void Finished(int slot)
        {
            (LotUnit lu, GameObject block) b = slots.TryGetValue(slot, out var hit) ? hit : current;
            if (b.lu == null || b.block == null || !sites.TryGetValue(b.lu, out Site s)) return;
            Vector3 p = b.block.transform.position; var c = Column(s, p);
            int f = Mathf.Clamp(Mathf.RoundToInt((p.y - s.baseY - 0.095f) / s.blockH), 0, c.top);
            foreach (var kv in s.slices) if (kv.Key.Item1 == c.x && kv.Key.Item2 == c.z && (kv.Key.Item3 == f || f == c.top && kv.Key.Item3 > f)) kv.Value.SetActive(true);
            var list = (System.Collections.IList)recordsF.GetValue(VPIGConstructionManager._);
            object rec = list[slot]; FieldInfo bf = rec.GetType().GetField("bounds");
            bf.SetValue(rec, new Bounds(new Vector3(0f, -100000f, 0f), Vector3.one * 0.01f));       // culled: nothing draws it
            list[slot] = rec;
        }

        internal static void End(LotUnit lu)
        {
            if (lu == null) return;
            foreach (int k in slots.Where(kv => kv.Value.lu == lu).Select(kv => kv.Key).ToList()) slots.Remove(k);
            if (!sites.TryGetValue(lu, out Site s)) return;
            foreach (GameObject go in s.slices.Values) if (go != null) { UnityEngine.Object.Destroy(go.GetComponent<MeshFilter>().sharedMesh); UnityEngine.Object.Destroy(go); }
            if (s.mesh != null) UnityEngine.Object.Destroy(s.mesh);
            sites.Remove(lu);
        }
    }

    [HarmonyPatch(typeof(ConstructionBlock), nameof(ConstructionBlock.StartBuild))]
    static class LandmarkRiseStartPatch
    {
        static void Prefix(ConstructionBlock __instance, LotUnit owner) { try { if (LandmarkRise.Wants(owner)) LandmarkRise.current = (owner, __instance.gameObject); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark rise: " + e); } }
        static void Postfix(ConstructionBlock __instance, LotUnit owner) { try { LandmarkRise.Started(__instance, owner); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark rise: " + e); } }
    }

    [HarmonyPatch(typeof(VPIGConstructionManager), nameof(VPIGConstructionManager.SetStage))]
    static class LandmarkRiseStagePatch
    {
        static void Postfix(int slot, int materialStage) { if (materialStage == 1) try { LandmarkRise.Finished(slot); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark rise: " + e); } }
    }

    // The lent school block's own props (roof units, flags) would float in the castle: a landmark lot gathers none
    [HarmonyPatch(typeof(LotProping), nameof(LotProping.GatherPropsOnBuildingBlocks))]
    static class LandmarkBlockPropsPatch
    {
        static bool Prefix(LotUnit lu, ref IEnumerator __result)
        {
            if (LandmarkLots.EntryOf(lu, false)?.Planned != true) return true;
            __result = Enumerable.Empty<object>().GetEnumerator(); return false;
        }
    }

    [HarmonyPatch(typeof(LotProping), nameof(LotProping.GatherPropsFromCatalog))]
    static class LandmarkBlockPropsLoadPatch
    {
        static bool Prefix(LotUnit lu) => LandmarkLots.EntryOf(lu, false)?.Planned != true;
    }

    // A park estate (LEI) has no props for a paved 6 m lot cell, which a landmark's walkway tiles ask for, and the game
    // answers with its big cardboard placeholder. Those cells take a church square's or a fine street's props instead.
    [HarmonyPatch(typeof(PropsLibrary), nameof(PropsLibrary.GetRandom))]
    static class LandmarkPlazaPropsPatch
    {
        static bool busy;
        static void Postfix(PropsLibrary __instance, ref GameObject __result, ref int propSize, EstateType estate, PropType propType, Unity.Mathematics.int2 _seed,
                            int availableSpace, int realFloor, ServiceType service, bool atFront)
        {
            if (busy || __result != __instance.PropMissing || estate != EstateType.LEI || propType != PropType.LotCell) return;
            busy = true;
            try
            {
                foreach (EstateType alt in new[] { EstateType.REL, EstateType.UC, EstateType.AR })
                {
                    GameObject g = __instance.GetRandom(alt, propType, _seed, out int ps, availableSpace, false, realFloor, ServiceType.None, atFront);
                    if (g != null && g != __instance.PropMissing) { __result = g; propSize = ps; return; }
                }
            }
            finally { busy = false; }
        }
    }

    /// <summary>A castle's distance version. Its balusters, rails, string courses and sills are a few centimetres across:
    /// from a little way off they are thinner than a pixel, and DLSS makes such detail glitter. The distance version leaves
    /// out the raised pieces (connected bits of the mesh) and the flat faces narrower than its limits, from where a
    /// baluster shrinks to two pixels; the walls behind stay, so nothing opens up.</summary>
    internal static class LandmarkLod
    {
        internal static readonly float[] limits = { 0.35f };      // thinnest raised piece the distance version keeps, m
        internal static readonly float[] strips = { 0.14f };      // and the narrowest flat face (a band's top, a sill), m
        const float Shrink = 10f;                                 // LOD heights stay under 1 (Unity clamps them): the group's size is a tenth of the castle's

        internal static void Add(GameObject go, Mesh full, Material mat)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float[] thick = Thickness(full, out float[] flat), wide = Widths(full); var tris = new List<int>();
            var lods = new List<LOD>();
            float size = Mathf.Max(full.bounds.size.x, full.bounds.size.y, full.bounds.size.z);
            float H(float t) => 2f * size / (t * 1080f);                   // screen share where a piece t m thick is two pixels of 1080
            float prev = H(0.025f) / Shrink;                              // measured: full detail glitters until balusters are 8 px
            Renderer[] banners = go.GetComponentsInChildren<Renderer>().Where(r => r.gameObject != go).ToArray();   // banners at every distance
            lods.Add(new LOD(prev, banners.Prepend(go.GetComponent<Renderer>()).ToArray()));
            for (int k = 0; k < limits.Length; k++)
            {
                Mesh m = Thin(full, thick, flat, wide, limits[k], strips[k], full.name + " far " + (k + 1));
                tris.Add(m.triangles.Length / 3);
                var child = new GameObject("Distance " + (k + 1) + " (Cityworks)", typeof(MeshFilter), typeof(MeshRenderer));
                child.transform.SetParent(go.transform, false);
                child.GetComponent<MeshFilter>().sharedMesh = m;
                var r = child.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On;
                float h = k + 1 < limits.Length ? Mathf.Min(prev * 0.8f, H(limits[k] * 2.3f) / Shrink) : 0.0002f;
                lods.Add(new LOD(h, banners.Prepend(r).ToArray()));
                prev = h;
            }
            var g = go.GetComponent<LODGroup>() ?? go.AddComponent<LODGroup>();
            foreach (var l in lods.Skip(1)) l.renderers[0].GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);   // nothing reads them back
            g.SetLODs(lods.ToArray()); g.localReferencePoint = full.bounds.center; g.size = size / Shrink;    // SetLODs sets the size itself
            CityworksMod.Instance.Log($"Landmark distance versions: {full.triangles.Length / 3} triangles, then " + string.Join(", ", tris)
                + $"; built in {sw.ElapsedMilliseconds} ms, switches at screen share {string.Join(", ", g.GetLODs().Select(l => (l.screenRelativeTransitionHeight * Shrink).ToString("0.###")))} of {g.size * Shrink:0} m");
        }

        // per triangle: the middle extent of the connected piece it belongs to (vertices welded to the millimetre), or
        // infinity for a flat piece (thinner than 3 cm all through: a picture on a wall)
        internal static float[] Thickness(Mesh m, out float[] flat)
        {
            Vector3[] v = m.vertices; int[] t = m.triangles;
            var weld = new Dictionary<(int, int, int), int>(); var id = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var key = (Mathf.RoundToInt(v[i].x * 1000f), Mathf.RoundToInt(v[i].y * 1000f), Mathf.RoundToInt(v[i].z * 1000f));
                if (!weld.TryGetValue(key, out int w)) weld[key] = w = weld.Count;
                id[i] = w;
            }
            var up = new int[weld.Count]; for (int i = 0; i < up.Length; i++) up[i] = i;
            int Root(int a) { while (up[a] != a) { up[a] = up[up[a]]; a = up[a]; } return a; }
            void Join(int a, int b) { a = Root(a); b = Root(b); if (a != b) up[a] = b; }
            for (int k = 0; k + 2 < t.Length; k += 3) { Join(id[t[k]], id[t[k + 1]]); Join(id[t[k]], id[t[k + 2]]); }
            var lo = new Dictionary<int, Vector3>(); var hi = new Dictionary<int, Vector3>();
            for (int i = 0; i < v.Length; i++)
            {
                int r = Root(id[i]);
                lo[r] = lo.TryGetValue(r, out Vector3 a) ? Vector3.Min(a, v[i]) : v[i];
                hi[r] = hi.TryGetValue(r, out Vector3 b) ? Vector3.Max(b, v[i]) : v[i];
            }
            var thick = new Dictionary<int, float>(); var low = new Dictionary<int, float>();
            foreach (var kv in lo)
            {
                Vector3 e = hi[kv.Key] - kv.Value; var d = new[] { e.x, e.y, e.z }; Array.Sort(d); low[kv.Key] = d[0];
                thick[kv.Key] = d[0] < 0.03f ? float.PositiveInfinity : d[0] < 0.15f ? d[1] * 0.75f : d[1];   // a bar (a rail) counts thinner
            }
            var o = new float[t.Length / 3]; flat = new float[o.Length];
            for (int k = 0; k < o.Length; k++) { int r = Root(id[t[k * 3]]); o[k] = thick[r]; flat[k] = low[r]; }
            return o;
        }

        // per triangle: the width of the flat face it lies in (its triangles in one plane, joined along shared edges),
        // twice the area over the outline: a strip's width, about half the narrow side of a squat face
        internal static float[] Widths(Mesh m)
        {
            Vector3[] v = m.vertices; int[] t = m.triangles; int nt = t.Length / 3;
            var weld = new Dictionary<(int, int, int), int>(); var id = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var key = (Mathf.RoundToInt(v[i].x * 1000f), Mathf.RoundToInt(v[i].y * 1000f), Mathf.RoundToInt(v[i].z * 1000f));
                if (!weld.TryGetValue(key, out int w)) weld[key] = w = weld.Count;
                id[i] = w;
            }
            var nrm = new Vector3[nt]; var area = new float[nt];
            for (int k = 0; k < nt; k++)
            {
                Vector3 c = Vector3.Cross(v[t[k * 3 + 1]] - v[t[k * 3]], v[t[k * 3 + 2]] - v[t[k * 3]]);
                area[k] = c.magnitude / 2f; nrm[k] = area[k] > 1e-9f ? c.normalized : Vector3.zero;
            }
            var up = new int[nt]; for (int i = 0; i < nt; i++) up[i] = i;
            int Root(int a) { while (up[a] != a) { up[a] = up[up[a]]; a = up[a]; } return a; }
            var edges = new Dictionary<(int, int), int>();      // welded edge -> first triangle on it
            (int, int) E(int a, int b) => a < b ? (a, b) : (b, a);
            for (int k = 0; k < nt; k++)
                for (int q = 0; q < 3; q++)
                {
                    var e = E(id[t[k * 3 + q]], id[t[k * 3 + (q + 1) % 3]]);
                    if (!edges.TryGetValue(e, out int o)) { edges[e] = k; continue; }
                    if (Vector3.Dot(nrm[o], nrm[k]) > 0.999f) { int a = Root(o), b = Root(k); if (a != b) up[a] = b; }
                }
            var count = new Dictionary<(int, (int, int)), int>();   // a face's edges: once on its outline, twice inside
            for (int k = 0; k < nt; k++)
                for (int q = 0; q < 3; q++)
                {
                    var key = (Root(k), E(id[t[k * 3 + q]], id[t[k * 3 + (q + 1) % 3]]));
                    count[key] = count.TryGetValue(key, out int c) ? c + 1 : 1;
                }
            var A = new Dictionary<int, float>(); var P = new Dictionary<int, float>();
            for (int k = 0; k < nt; k++) { int r = Root(k); A[r] = (A.TryGetValue(r, out float a) ? a : 0f) + area[k]; }
            var vp = new Vector3[weld.Count]; for (int i = 0; i < v.Length; i++) vp[id[i]] = v[i];
            foreach (var kv in count) if (kv.Value == 1) P[kv.Key.Item1] = (P.TryGetValue(kv.Key.Item1, out float p) ? p : 0f) + Vector3.Distance(vp[kv.Key.Item2.Item1], vp[kv.Key.Item2.Item2]);
            var o2 = new float[nt];
            for (int k = 0; k < nt; k++) { int r = Root(k); o2[k] = P.TryGetValue(r, out float p) && p > 0f ? 2f * A[r] / p : float.PositiveInfinity; }
            return o2;
        }

        internal static Mesh Thin(Mesh full, float[] thick, float[] flat, float[] wide, float limit, float strip, string name)
        {
            Vector3[] v = full.vertices, n = full.normals; Vector2[] uv = full.uv; Vector4[] tg = full.tangents; Color32[] c = full.colors32; int[] t = full.triangles;
            var map = new Dictionary<int, int>(); var idx = new List<int>();
            var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pu = new List<Vector2>(); var pt = new List<Vector4>(); var pc = new List<Color32>();
            for (int k = 0; k < thick.Length; k++)
            {
                if (thick[k] < limit || wide[k] < strip && (flat[k] < 0.35f || Mathf.Abs(n[t[k * 3]].y) > 0.9f)) continue;   // narrow faces: of low pieces (a sill), or flat ones (a band's top), not an arcade's front
                for (int q = 0; q < 3; q++)
                {
                    int a = t[k * 3 + q];
                    if (!map.TryGetValue(a, out int b))
                    {
                        map[a] = b = pv.Count; pv.Add(v[a]); pn.Add(n[a]); pu.Add(uv[a]);
                        if (tg.Length == v.Length) pt.Add(tg[a]);
                        if (c.Length == v.Length) pc.Add(c[a]);
                    }
                    idx.Add(b);
                }
            }
            var m = new Mesh { name = name, indexFormat = pv.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(pv); m.SetNormals(pn); m.SetUVs(0, pu); if (pt.Count == pv.Count) m.SetTangents(pt); if (pc.Count == pv.Count) m.SetColors(pc);
            m.SetTriangles(idx, 0); m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>A landmark's banners wave: their cloth (the landmark file's sway rectangle) leaves the castle's mesh for a small
    /// one of its own, whose vertices this moves each frame, more the further from the pole. The game's wind sway only
    /// shivers a vertex by a few millimetres, too little to see on cloth.</summary>
    sealed class BannerWave : MonoBehaviour
    {
        Mesh mesh; Vector3[] rest, now; float[] w, phase; Renderer rend;

        internal static void Split(GameObject go, Mesh m, Material mat, Landmarks.Entry e)
        {
            if (e.file.sway == null) return;
            Vector3[] v = m.vertices; Vector3[] n = m.normals; Vector2[] uv = m.uv; int[] t = m.triangles;
            var keep = new List<int>(t.Length); var flag = new List<int>(); var map = new Dictionary<int, int>();
            var bv = new List<Vector3>(); var bn = new List<Vector3>(); var bu = new List<Vector2>(); var bw = new List<float>();
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                bool cloth = Landmarks.Sway(e, uv[t[k]].x, uv[t[k]].y) >= 0f && Landmarks.Sway(e, uv[t[k + 1]].x, uv[t[k + 1]].y) >= 0f && Landmarks.Sway(e, uv[t[k + 2]].x, uv[t[k + 2]].y) >= 0f;
                for (int q = 0; q < 3; q++)
                {
                    int a = t[k + q];
                    if (!cloth) { keep.Add(a); continue; }
                    if (!map.TryGetValue(a, out int b)) { map[a] = b = bv.Count; bv.Add(v[a]); bn.Add(n[a]); bu.Add(uv[a]); bw.Add(Landmarks.Sway(e, uv[a].x, uv[a].y)); }
                    flag.Add(b);
                }
            }
            if (flag.Count == 0) return;
            m.SetTriangles(keep, 0); m.RecalculateBounds();
            var bm = new Mesh { name = "Landmark banners" };
            bm.SetVertices(bv); bm.SetNormals(bn); bm.SetUVs(0, bu); bm.SetTriangles(flag, 0); bm.colors32 = new Color32[bv.Count];
            bm.RecalculateBounds(); var bb = bm.bounds; bb.Expand(2f); bm.bounds = bb; bm.MarkDynamic();
            var child = new GameObject("Banners (Cityworks)", typeof(MeshFilter), typeof(MeshRenderer));
            child.transform.SetParent(go.transform, false);
            child.GetComponent<MeshFilter>().sharedMesh = bm;
            var r = child.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On;
            var bw2 = child.AddComponent<BannerWave>(); bw2.mesh = bm; bw2.rest = bv.ToArray(); bw2.now = bv.ToArray(); bw2.w = bw.ToArray(); bw2.rend = r;
            bw2.phase = bv.Select(p => (Mathf.Floor(p.x / 4f) * 1.7f + Mathf.Floor(p.z / 4f) * 2.3f + p.y * 0.05f) % 6.28f).ToArray();   // each banner its own rhythm
        }

        void Update()
        {
            if (mesh == null || !rend.isVisible) return;
            float t = Time.time;
            for (int k = 0; k < rest.Length; k++)
            {   // the cloth flies along the castle's +x (local -x): a travelling wave across it, the fly swinging most
                float a = w[k], ph = t * 3.1f - a * 4.2f + phase[k];
                float side = a * (0.32f * Mathf.Sin(ph) + 0.1f * Mathf.Sin(ph * 2.3f + 1.3f));
                now[k] = rest[k] + new Vector3(a * 0.12f * (1f - Mathf.Cos(ph)), -0.06f * a * Mathf.Sin(ph * 0.7f), side);
            }
            mesh.vertices = now; mesh.RecalculateNormals();
        }
    }
}
