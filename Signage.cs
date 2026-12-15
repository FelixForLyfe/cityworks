using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

// Shop and street signage drawn by Cityworks where a building style marks room for it: a shop's name board, a poster
// low in a shop window, an opening-hours card on a shop door, brass plates beside an office's street door. The style's
// mod lists them in signage.txt (<item>=<family>) and signage/<family>.txt (one spot per line: slot kind x y z rotZ w h,
// in Blender block space, the centre of the sign facing out like a prop anchor). The art is Cityworks' own signage.png
// (tools/make_signage.py; cells in signage.txt). Game axes are the anchors': Blender (x, y, z) -> (-x, z, -y), rotationY
// = -rotZ; "cal" spots sit on an SG_BrandSign_0 anchor and are checked against the game's own reading of it.
namespace Cityworks
{
    internal static class Signage
    {
        struct Spot { public string kind; public Vector3 pos; public float rotY, w, h; }
        static readonly Dictionary<Set, Dictionary<int, List<Spot>>> bySet = new();
        static readonly Dictionary<string, Dictionary<string, string>> lists = new();
        static readonly Dictionary<string, List<Rect>> cells = new();
        static readonly Dictionary<LotUnit, GameObject> shown = new();
        static Material material;
        static GameObject root;
        public static int Lots, Signs;
        public static float CalError = -1f;
        public static readonly Dictionary<LotUnit, (Vector3 at, int signs)> Where = new();   // signs per lot, for checks

        public static void Reset() { shown.Clear(); bySet.Clear(); Where.Clear(); root = null; Lots = Signs = 0; }

        public static void Init(string folder)
        {
            if (material == null)
            {
                Texture2D tex = SGModAPI.LoadTexture(Path.Combine(folder, "signage.png"));
                string table = Path.Combine(folder, "signage.txt");
                if (tex == null || !File.Exists(table)) { CityworksMod.Instance.LogWarning("signage.png/.txt missing: no shop signs."); return; }
                foreach (string line in File.ReadAllLines(table))
                {
                    string[] p = line.Split(' ');
                    if (line.StartsWith("#") || p.Length != 5) continue;
                    float x = float.Parse(p[1], CultureInfo.InvariantCulture), y = float.Parse(p[2], CultureInfo.InvariantCulture);
                    float w = float.Parse(p[3], CultureInfo.InvariantCulture), h = float.Parse(p[4], CultureInfo.InvariantCulture);
                    if (!cells.TryGetValue(p[0], out var list)) cells[p[0]] = list = new List<Rect>();
                    list.Add(new Rect(x / tex.width, 1f - (y + h) / tex.height, w / tex.width, h / tex.height));
                }
                material = Garages.PropMaterial("Cityworks signage", tex);
            }
            root = new GameObject("Cityworks signage");
            foreach (LotUnit lu in LotManager.lots) Refresh(lu);
            // which styles the town's lots use, and whether they carry sign spots (a quick read of a town without signs)
            var seen = new Dictionary<string, int>();
            foreach (LotUnit lu in LotManager.lots)
            {
                Set[] ss = lu?.data?.set != null ? Assets._.GetBuildingSets(lu)?.lod0Sets : null;
                Set st = ss != null && lu.data.set[0] < ss.Length ? ss[lu.data.set[0]] : null;
                if (st == null || string.IsNullOrEmpty(st.contentID)) continue;
                string key = lu.rci + " " + st.name + (bySet.TryGetValue(st, out var sp) && sp != null ? " (signs)" : "");
                seen[key] = seen.TryGetValue(key, out int c) ? c + 1 : 1;
            }
            foreach (var kv in seen) CityworksMod.Instance.Log("Signage style: " + kv.Key + " x" + kv.Value);
            CityworksMod.Instance.Log($"Signage: {Lots} lots, {Signs} signs" + (CalError >= 0 ? $", axes checked against anchors: {CalError * 1000f:0.0} mm" : ""));
        }

        public static void Remove(LotUnit lu)
        {
            if (lu != null && shown.TryGetValue(lu, out GameObject go) && go != null) UnityEngine.Object.Destroy(go);
            if (lu != null) { shown.Remove(lu); Where.Remove(lu); }
        }

        // The spots of a style, per (sub-set, shape); null for styles without any (vanilla, other mods)
        static Dictionary<int, List<Spot>> SpotsOf(Set set)
        {
            if (set == null || string.IsNullOrEmpty(set.contentID)) return null;
            if (bySet.TryGetValue(set, out var have)) return have;
            Dictionary<int, List<Spot>> spots = null;
            try
            {
                string item = set.name; int cut = item.LastIndexOf(" / ", StringComparison.Ordinal);
                if (cut >= 0) item = item.Substring(cut + 3);
                if (RoofCorners.itemFolder.TryGetValue(item, out string folder))
                {
                    if (!lists.TryGetValue(folder, out var map))
                    {
                        lists[folder] = map = new Dictionary<string, string>();
                        string path = Path.Combine(folder, "signage.txt");
                        if (File.Exists(path))
                            foreach (string line in File.ReadAllLines(path))
                            {
                                int eq = line.IndexOf('=');
                                if (eq > 0 && !line.StartsWith("#")) map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                            }
                    }
                    string file = map.TryGetValue(item, out string fam) ? Path.Combine(folder, "signage", fam + ".txt") : null;
                    if (file != null && File.Exists(file)) spots = Load(file, set);
                }
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Signage " + set.name + ": " + e.Message); }
            bySet[set] = spots;
            return spots;
        }

        static readonly Dictionary<char, int> Shapes = new() { { 'U', 0 }, { 'L', 1 }, { 'H', 2 }, { 'I', 3 }, { 'O', 4 } };
        static Dictionary<int, List<Spot>> Load(string file, Set set)
        {
            var spots = new Dictionary<int, List<Spot>>();
            var cal = new List<(int sub, int shape, Vector3 pos)>();
            foreach (string line in File.ReadAllLines(file))
            {
                string[] p = line.Split(' ');
                if (p.Length != 8 || p[0].Length < 4 || !Shapes.TryGetValue(p[0][3], out int shape)) continue;
                int sub = p[0][1] - '0';
                float F(int i) => float.Parse(p[i], CultureInfo.InvariantCulture);
                var s = new Spot { kind = p[1], pos = new Vector3(-F(2), F(4), -F(3)), rotY = -F(5), w = F(6), h = F(7) };
                if (s.kind == "cal") { cal.Add((sub, shape, s.pos)); continue; }
                int key = sub * 8 + shape;
                if (!spots.TryGetValue(key, out var list)) spots[key] = list = new List<Spot>();
                list.Add(s);
            }
            // Our axes against the game's reading of the same anchors (house-number plates)
            VPIGCatalog catalog = VPIGBuildingManager.Catalog();
            foreach (var (sub, shape, pos) in cal)
            {
                GameObject block = set.GetSubSet(sub, shape);
                if (block == null) continue;
                float best = float.MaxValue;
                foreach (PropUnit pu in catalog.PropMetadata(block))
                    if (pu.propType == PropType.BrandSign && pu.space == 0) best = Mathf.Min(best, (pu.position - pos).magnitude);
                if (best < float.MaxValue) CalError = Mathf.Max(CalError, best);
            }
            return spots;
        }

        public static void Refresh(LotUnit lu)
        {
            if (root == null || material == null || lu == null || lu.data == null || lu.data.blockData == null || lu.data.set == null) return;
            Remove(lu);
            Set[] sets = Assets._.GetBuildingSets(lu)?.lod0Sets;
            if (sets == null || lu.data.set[0] >= sets.Length) return;
            Set set = sets[lu.data.set[0]];
            var spots = SpotsOf(set);
            if (spots == null) return;
            LotBuilding building = LotManager.building;
            float blockHeight = Assets.GetBlockHeight(lu.estate, lu.data.floorsReal, lu.rci);
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var tri = new List<int>();
            int b = 0;
            foreach (BlockData bd in lu.data.blockData)
            {
                b++;
                if (bd.shape == 5 || (bd.shape == 4 && bd.roof == 0)) continue;
                int sub = building.GetSubSet(lu, bd.floorBLOCK, bd);
                if (!spots.TryGetValue(sub * 8 + bd.shape, out var list)) continue;
                Quaternion rot = lu.data.lotRotation * Quaternion.Euler(0f, DataConverter.ByteToRotation(bd.rotationY), 0f);
                Vector3 at = building.TileToBlockPosition(lu, bd, blockHeight);
                // One shop per block: its boards share a name; posters, cards and plates vary spot by spot
                var shop = new System.Random(lu.data.lotIndex * 7919 + b * 104729);
                int name = shop.Next(1 << 20);
                for (int i = 0; i < list.Count; i++)
                {
                    Spot s = list[i];
                    if (!cells.TryGetValue(s.kind, out var pics) || pics.Count == 0) continue;
                    var rnd = new System.Random(lu.data.lotIndex * 31 + b * 977 + i * 7);
                    double keep = s.kind switch { "poster" => 0.5, "sticker" => 0.65, "plate" => s.pos.y < 1.45f ? 0.85 : 0.45, _ => 1.0 };
                    if (rnd.NextDouble() >= keep) continue;
                    Rect u = pics[(s.kind.StartsWith("fascia") ? name : rnd.Next(1 << 20)) % pics.Count];
                    Vector3 f = Quaternion.Euler(0f, s.rotY + rot.eulerAngles.y, 0f) * Vector3.forward;   // out of the wall
                    Vector3 r = Vector3.Cross(Vector3.up, -f);                                           // right, seen from the street
                    Vector3 c = at + rot * s.pos;
                    int k = v.Count;
                    v.Add(c - r * s.w / 2 - Vector3.up * s.h / 2); v.Add(c - r * s.w / 2 + Vector3.up * s.h / 2);
                    v.Add(c + r * s.w / 2 + Vector3.up * s.h / 2); v.Add(c + r * s.w / 2 - Vector3.up * s.h / 2);
                    uv.Add(new Vector2(u.xMin, u.yMin)); uv.Add(new Vector2(u.xMin, u.yMax)); uv.Add(new Vector2(u.xMax, u.yMax)); uv.Add(new Vector2(u.xMax, u.yMin));
                    for (int j = 0; j < 4; j++) n.Add(f);
                    tri.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                }
            }
            if (v.Count == 0) return;
            var mesh = new Mesh { name = "Signage L" + lu.data.lotIndex };
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetNormals(n); mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            var go = new GameObject(mesh.name);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = material; mr.shadowCastingMode = ShadowCastingMode.Off;
            var lod = go.AddComponent<LODGroup>();                                           // gone once smaller than ~1% of the screen
            lod.SetLODs(new[] { new LOD(0.01f, new Renderer[] { mr }) });
            lod.RecalculateBounds();
            shown[lu] = go; Lots++; Signs += v.Count / 4;
            Where[lu] = (mesh.bounds.center, v.Count / 4);
        }
    }
}
