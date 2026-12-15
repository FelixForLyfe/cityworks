using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dreamteck.Splines;
using UnityEngine;
using UnityEngine.Rendering;

// Real house numbers. A building style marks its number plates with SG_BrandSign_0 empties (homes never get signs,
// so the game ignores them there): the empty sits at the plate's bottom centre, facing out, and the plate's inner
// 0.216 x 0.156 m is covered with the lot's number in white on enamel blue (housenumbers.png: digits 0-9, then blank).
// Numbers count along the lot's access road from its start, odd on the left, even on the right.
// Street name plates are marked with SG_BrandSign_1 (bottom centre, facing out); their inner 0.616 x 0.116 m gets the
// street's name in white on enamel blue from streetsign.png (Latin-1 letters, advances in streetsign.txt).
namespace Cityworks
{
    internal static class HouseNumbers
    {
        const float W = 0.216f, H = 0.156f, DigitW = 0.062f, DigitH = 0.104f;
        static readonly Dictionary<LotUnit, GameObject> shown = new();
        static readonly Dictionary<LotUnit, int> numbers = new();
        static readonly Dictionary<LotUnit, string> streetNames = new();
        static Material material, letters;
        static int[] advance;
        const int Cell = 96, Cols = 16, Pad = 8, First = 0x20, Last = 0xFF;
        const float SignW = 0.616f, SignH = 0.116f, SignText = 0.58f;
        static GameObject root;

        public static int Number(LotUnit lu) => lu != null && numbers.TryGetValue(lu, out int n) ? n : 0;
        static bool hidden;
        public static bool Visible { get => !hidden; set { hidden = !value; if (root != null) root.SetActive(value); } }

        public static void Reset() { shown.Clear(); numbers.Clear(); streetNames.Clear(); root = null; }

        public static void Init(string folder)
        {
            if (material == null)
            {
                Texture2D digits = SGModAPI.LoadTexture(Path.Combine(folder, "housenumbers.png"));
                if (digits == null) { CityworksMod.Instance.LogWarning("housenumbers.png missing: no house numbers."); return; }
                material = Garages.PropMaterial("Cityworks house numbers", digits);
            }
            if (letters == null)
            {
                Texture2D sheet = SGModAPI.LoadTexture(Path.Combine(folder, "streetsign.png"));
                string adv = Path.Combine(folder, "streetsign.txt");
                if (sheet == null || !File.Exists(adv)) CityworksMod.Instance.LogWarning("streetsign.png/.txt missing: street signs keep their painted name.");
                else { letters = Garages.PropMaterial("Cityworks street signs", sheet); advance = File.ReadAllLines(adv).Select(int.Parse).ToArray(); }
            }
            root = new GameObject("Cityworks house numbers");
            root.SetActive(!hidden);
            NumberAll();
        }

        // The plates of a lot, in the world: as LotProping.GatherPropsFromCatalog places a block's anchors
        static List<(Vector3 pos, float rotY)> Plates(LotUnit lu, int size = 0)
        {
            var list = new List<(Vector3, float)>();
            if (lu == null || lu.data == null || lu.rci != RCI.R || lu.data.blockData == null || lu.data.set == null) return list;
            Set[] sets = Assets._.GetBuildingSets(lu).lod0Sets;
            if (lu.data.set[0] >= sets.Length || string.IsNullOrEmpty(sets[lu.data.set[0]].contentID)) return list;  // vanilla: none
            Set set = sets[lu.data.set[0]];
            LotBuilding building = LotManager.building;
            VPIGCatalog catalog = VPIGBuildingManager.Catalog();
            float blockHeight = Assets.GetBlockHeight(lu.estate, lu.data.floorsReal, lu.rci);
            foreach (BlockData bd in lu.data.blockData)
            {
                if (bd.shape == 5 || (bd.shape == 4 && bd.roof == 0)) continue;
                GameObject block = set.GetSubSet(building.GetSubSet(lu, bd.floorBLOCK, bd), bd.shape);
                Quaternion rot = lu.data.lotRotation * Quaternion.Euler(0f, DataConverter.ByteToRotation(bd.rotationY), 0f);
                Vector3 pos = building.TileToBlockPosition(lu, bd, blockHeight);
                foreach (PropUnit pu in catalog.PropMetadata(block))
                    if (pu.propType == PropType.BrandSign && pu.space == size) list.Add((pos + rot * pu.position, pu.rotationY + rot.eulerAngles.y));
            }
            return list;
        }

        // Lots are numbered per street (Streets.cs: road segments chained through junctions), counted from its start
        static object StreetKey(int road) => (object)Streets.Of(road) ?? road;

        public static void NumberAll()
        {
            if (root == null) return;
            var groups = new Dictionary<object, List<LotUnit>>();
            foreach (LotUnit lu in LotManager.lots)
            {
                if (lu == null || lu.data == null || lu.rci != RCI.R) continue;
                object key = StreetKey(lu.data.accessAllRoadsIndex);
                if (!groups.TryGetValue(key, out var lots)) groups[key] = lots = new List<LotUnit>();
                lots.Add(lu);
            }
            foreach (var kv in groups) NumberStreet(kv.Key, kv.Value, null);
        }

        public static void LotChanged(LotUnit lot, bool removed)
        {
            if (root == null || lot == null || lot.data == null) return;
            Hide(lot);        // Rebuilt (a richer class, another style): its plates moved, even when its number stays
            NumberStreet(StreetKey(lot.data.accessAllRoadsIndex), null, removed ? lot : null);
        }

        static void NumberStreet(object key, List<LotUnit> lots, LotUnit leaving)
        {
            var left = new List<(float t, LotUnit lu, List<(Vector3, float)> plates)>();
            var right = new List<(float t, LotUnit lu, List<(Vector3, float)> plates)>();
            foreach (LotUnit lu in (IEnumerable<LotUnit>)lots ?? LotManager.lots)
            {
                if (lu == null || lu == leaving || lu.data == null || lu.rci != RCI.R) continue;
                int road = lu.data.accessAllRoadsIndex;
                if (lots == null && !StreetKey(road).Equals(key)) continue;
                var plates = Plates(lu);
                SplineComputer spline = road >= 0 && road < RoadManager.allRoads.Length ? RoadManager.allRoads[road] : null;
                if (plates.Count == 0 || spline == null) { Hide(lu); continue; }
                float t; Vector3 fwd, at;
                if (!Streets.Along(road, plates[0].Item1, out _, out t, out fwd, out at))
                {
                    SplineSample s = spline.Project(plates[0].Item1);
                    t = spline.CalculateLength(0, s.percent); fwd = s.forward; at = s.position;
                }
                (Vector3.Cross(fwd, plates[0].Item1 - at).y > 0 ? right : left).Add((t, lu, plates));   // Unity: +y = right of forward
            }
            left.Sort((a, b) => a.t.CompareTo(b.t)); right.Sort((a, b) => a.t.CompareTo(b.t));
            string name = key is Streets.Street st ? st.name : null;
            for (int i = 0; i < left.Count; i++) Show(left[i].lu, 1 + 2 * i, left[i].plates, name);
            for (int i = 0; i < right.Count; i++) Show(right[i].lu, 2 + 2 * i, right[i].plates, name);
        }

        static void Hide(LotUnit lu)
        {
            if (shown.TryGetValue(lu, out GameObject go) && go != null) UnityEngine.Object.Destroy(go);
            shown.Remove(lu); numbers.Remove(lu); streetNames.Remove(lu);
        }

        static void Show(LotUnit lu, int number, List<(Vector3 pos, float rotY)> plates, string street)
        {
            if (numbers.TryGetValue(lu, out int old) && old == number && streetNames.TryGetValue(lu, out string had) && had == street
                && shown.TryGetValue(lu, out GameObject was) && was != null) return;
            Hide(lu);
            string digits = number.ToString();
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>();
            var numberTris = new List<int>(); var signTris = new List<int>();
            void Quad(Vector3 centre, Vector3 r, Vector3 f, float w, float h, Rect u, List<int> tri)
            {
                int b = v.Count;
                v.Add(centre - r * w / 2 - Vector3.up * h / 2); v.Add(centre - r * w / 2 + Vector3.up * h / 2);
                v.Add(centre + r * w / 2 + Vector3.up * h / 2); v.Add(centre + r * w / 2 - Vector3.up * h / 2);
                uv.Add(new Vector2(u.xMin, u.yMin)); uv.Add(new Vector2(u.xMin, u.yMax)); uv.Add(new Vector2(u.xMax, u.yMax)); uv.Add(new Vector2(u.xMax, u.yMin));
                for (int k = 0; k < 4; k++) n.Add(f);
                tri.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });                   // Clockwise from the street
            }
            (Vector3 f, Vector3 r) Facing(float rotY)
            {
                Vector3 f = Quaternion.Euler(0f, rotY, 0f) * Vector3.forward;             // Out of the wall
                return (f, Vector3.Cross(Vector3.up, -f));                                 // Right, seen from the street
            }
            foreach (var (pos, rotY) in plates)
            {
                var (f, r) = Facing(rotY);
                Vector3 c = pos + Vector3.up * 0.1f + f * 0.002f;                         // The plate's centre, just in front
                Quad(c, r, f, W, H, new Rect(10 / 11f, 0, 1 / 11f, 1), numberTris);        // Blank enamel over the painted number
                float x0 = -DigitW * (digits.Length - 1) / 2f;
                for (int i = 0; i < digits.Length; i++)
                    Quad(c + r * (x0 + i * DigitW) + f * 0.0005f, r, f, DigitW, DigitH, new Rect((digits[i] - '0') / 11f, 0, 1 / 11f, 1), numberTris);
            }
            if (letters != null && !string.IsNullOrEmpty(street))
            {
                float tw = Texture(out float th);
                // The name's letters, squeezed sideways when it is longer than the plate
                var glyphs = street.Select(ch => ch < First || ch > Last || advance[ch - First] == 0 ? '?' : ch).ToArray();
                float px = glyphs.Sum(ch => (float)advance[ch - First]), m = SignH / Cell, sx = Mathf.Min(1f, SignText / (px * m));
                foreach (var (pos, rotY) in Plates(lu, 1))
                {
                    var (f, r) = Facing(rotY);
                    Vector3 c = pos + Vector3.up * 0.08f + f * 0.002f;
                    Quad(c, r, f, SignW, SignH, new Rect(0.2f * Cell / tw, 1 - 0.8f * Cell / th, 0.5f * Cell / tw, 0.5f * Cell / th), signTris);   // Blank enamel (the space)
                    float x = -px * m * sx / 2;
                    foreach (char ch in glyphs)
                    {
                        int i = ch - First, a = advance[i]; float w = a * m * sx;
                        var u = new Rect(((i % Cols) * Cell + Pad) / tw, 1 - (i / Cols + 1) * Cell / th, a / tw, Cell / th);
                        if (a > 0) Quad(c + r * (x + w / 2) + f * 0.0005f, r, f, w, SignH, u, signTris);
                        x += w;
                    }
                }
            }
            var mesh = new Mesh { name = "House number " + number };
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetNormals(n);
            mesh.subMeshCount = 2; mesh.SetTriangles(numberTris, 0); mesh.SetTriangles(signTris, 1);
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            var go = new GameObject("No. " + number + " L" + lu.data.lotIndex);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = new[] { material, letters ?? material }; mr.shadowCastingMode = ShadowCastingMode.Off;
            var lod = go.AddComponent<LODGroup>();                                       // Gone once smaller than ~1% of the screen
            lod.SetLODs(new[] { new LOD(0.01f, new Renderer[] { mr }) });
            lod.RecalculateBounds();
            shown[lu] = go; numbers[lu] = number; streetNames[lu] = street;
        }

        static float Texture(out float height)
        {
            Texture t = letters.GetTexture("_AlbedoMap");
            height = t.height; return t.width;
        }
    }
}
