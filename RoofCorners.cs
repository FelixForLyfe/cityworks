using System;
using System.Collections.Generic;
using System.IO;
using Dreamteck.Splines;
using HarmonyLib;
using UnityEngine;

// Inner-corner roofs. A block only knows its own walls, so where a building turns an inside corner the corner cell's
// roof stays high while both neighbours slope down to it, and a tiled step shows. A content pack lists in
// <mod folder>/roof-corners.txt which items have <mod folder>/roofcorners/<family>.bin: the same roof blocks with a
// valley at each possible inner corner (format in the pack's build_corners.py). Their meshes join the game's GPU
// catalog when it is built; when it draws a lot, a roof block whose diagonal neighbour cell is open while both cells
// beside it are built gets the matching valley block instead (near and far LOD), and roof props that would float
// over the valley are left out.
namespace Cityworks
{
    internal static class RoofCorners
    {
        internal sealed class Variant { public int id0 = -1, id1 = -1; public Vector3[] drops = Array.Empty<Vector3>(); }
        internal sealed class Family
        {
            public readonly Dictionary<int, Variant> variants = new Dictionary<int, Variant>();      // key (sub, shape, mask)
            public Matrix4x4 conv = Matrix4x4.identity;                                               // Blender frame -> block mesh
            public bool rounds;                                                                        // has rounded street corners (mask 16)
            public static int Key(int sub, int shape, int mask) => (sub * 8 + shape) * 32 + mask;
        }

        internal static readonly Dictionary<string, string> itemFolder = new Dictionary<string, string>();      // item name -> mod folder (Signage reads it too)
        static readonly Dictionary<(BuildingSets, int), Family> bySet = new Dictionary<(BuildingSets, int), Family>();
        static readonly Dictionary<string, Family> byFile = new Dictionary<string, Family>();
        public static int Swapped, Blocks, WallMismatch, Rounded;
        internal static LotUnit RoundLot;          // the last lot that took a rounded street corner
        static bool quiet;
        public static readonly Dictionary<LotUnit, int> Lots = new Dictionary<LotUnit, int>();       // lots drawn with valley blocks

        public static void Installed(SGModPackage package)
        {
            if (package?.mod?.folder != null && package.name != null) itemFolder[package.name] = package.mod.folder;
        }

        // ---------------------------------------------------------------- loading, when the game builds its catalog
        public static void CatalogBuilt(VPIGCatalog catalog, Assets assets)
        {
            int sets = 0, meshes = 0;
            byFile.Clear(); bySet.Clear(); ForgetCorners();      // a new catalog (next city load) has none of the last one's geometry ids
            foreach (BuildingSets fam in assets.allBuildingSets)
            {
                if (fam?.lod0Sets == null) continue;
                for (int i = 0; i < fam.lod0Sets.Length; i++)
                {
                    Set set = fam.lod0Sets[i];
                    if (set == null || string.IsNullOrEmpty(set.contentID)) continue;
                    string item = set.name; int cut = item.LastIndexOf(" / ", StringComparison.Ordinal);
                    if (cut >= 0) item = item.Substring(cut + 3);
                    if (!itemFolder.TryGetValue(item, out string folder)) continue;
                    string file = FileFor(folder, item);
                    if (file == null) continue;
                    if (!byFile.TryGetValue(file, out Family f))
                    {
                        try { f = Load(file, set, catalog, ref meshes); }
                        catch (Exception e) { CityworksMod.Instance.LogError("Roof corners " + Path.GetFileName(file) + ": " + e.Message); f = null; }
                        byFile[file] = f;
                    }
                    if (f != null) { bySet[(fam, i)] = f; sets++; }
                }
            }
            CityworksMod.Instance.Log("Roof corners: " + byFile.Count + " families, " + meshes + " meshes, " + sets + " styles");
        }

        static readonly Dictionary<string, Dictionary<string, string>> lists = new Dictionary<string, Dictionary<string, string>>();
        static string FileFor(string folder, string item)
        {
            if (!lists.TryGetValue(folder, out var map))
            {
                map = new Dictionary<string, string>();
                string path = Path.Combine(folder, "roof-corners.txt");
                if (File.Exists(path))
                    foreach (string line in File.ReadAllLines(path))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0 && !line.StartsWith("#")) map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                lists[folder] = map;
            }
            if (!map.TryGetValue(item, out string fam)) return null;
            string file = Path.Combine(folder, "roofcorners", fam + ".bin");
            return File.Exists(file) ? file : null;
        }

        sealed class Entry { public int sub, shape, mask, lod; public Vector3[] drops; public float[] data; }

        static Family Load(string file, Set set, VPIGCatalog catalog, ref int meshes)
        {
            var entries = new List<Entry>();
            using (var r = new BinaryReader(File.OpenRead(file)))
            {
                if (new string(r.ReadChars(4)) != "RCV1") throw new Exception("not a roof corner file");
                int n = r.ReadInt32();
                for (int k = 0; k < n; k++)
                {
                    var e = new Entry { sub = r.ReadInt32(), shape = r.ReadInt32(), mask = r.ReadInt32(), lod = r.ReadInt32() };
                    e.drops = new Vector3[r.ReadInt32()];
                    for (int d = 0; d < e.drops.Length; d++) e.drops[d] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    int tris = r.ReadInt32();
                    e.data = new float[tris * 24];
                    for (int d = 0; d < e.data.Length; d++) e.data[d] = r.ReadSingle();
                    entries.Add(e);
                }
            }
            Entry calib = entries.Find(e => e.mask == 0);
            if (calib == null) throw new Exception("no plain block to match");
            var f = new Family();
            bool flipV = Calibrate(calib.sub, calib.shape, calib.data, set, out f.conv, "Roof corners " + Path.GetFileNameWithoutExtension(file));
            string name = Path.GetFileNameWithoutExtension(file);
            foreach (Entry e in entries)
            {
                if (e.mask == 0) continue;
                int key = Family.Key(e.sub, e.shape, e.mask);
                if (!f.variants.TryGetValue(key, out Variant v)) f.variants[key] = v = new Variant();
                if ((e.mask & Round) != 0) f.rounds = true;
                Mesh mesh = Build(e.data, f.conv, flipV, $"{name} s{e.sub} shape{e.shape} corners{e.mask} LOD{e.lod}");
                int id = catalog.GetOrAddGeometry(mesh, mesh.name); meshes++;
                if (e.lod == 0) { v.id0 = id; v.drops = Array.ConvertAll(e.drops, p => (Vector3)f.conv.MultiplyPoint3x4(p)); }
                else v.id1 = id;
            }
            foreach (var kv in new List<KeyValuePair<int, Variant>>(f.variants))
                if (kv.Value.id0 < 0) f.variants.Remove(kv.Key);
                else if (kv.Value.id1 < 0) kv.Value.id1 = kv.Value.id0;
            return f;
        }

        // The game imports the pack's FBX with its own axes; the plain block in the file is matched against the
        // game's own mesh of that slot to find them (and whether V is flipped), so nothing here assumes them.
        internal static bool Calibrate(int sub, int shape, float[] data, Set set, out Matrix4x4 conv, string name)
        {
            GameObject go = set.GetSubSet(sub, shape);
            MeshFilter mf = go != null ? go.GetComponentInChildren<MeshFilter>(true) : null;
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) throw new Exception("slot s" + sub + " shape " + shape + " has no readable mesh");
            Matrix4x4 toRoot = go.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            Vector3[] gv = mf.sharedMesh.vertices; Vector3[] gn = mf.sharedMesh.normals; Vector2[] guv = mf.sharedMesh.uv;
            for (int k = 0; k < gv.Length; k++) { gv[k] = toRoot.MultiplyPoint3x4(gv[k]); gn[k] = toRoot.MultiplyVector(gn[k]).normalized; }
            Bounds gb = new Bounds(gv[0], Vector3.zero); foreach (Vector3 p in gv) gb.Encapsulate(p);
            int nv = data.Length / 8;
            float best = float.MaxValue; Matrix4x4 bestM = Matrix4x4.identity;
            var cands = new List<(float err, Matrix4x4 m)>();
            int[][] perms = { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };
            foreach (int[] pm in perms)
                for (int s = 0; s < 8; s++)
                {
                    var m = Matrix4x4.zero; m.m33 = 1;
                    for (int row = 0; row < 3; row++) m[row, pm[row]] = ((s >> row) & 1) == 0 ? 1 : -1;
                    Bounds b = new Bounds(m.MultiplyPoint3x4(P(data, 0)), Vector3.zero);
                    for (int k = 1; k < nv; k++) b.Encapsulate(m.MultiplyPoint3x4(P(data, k)));
                    float err = (b.min - gb.min).magnitude + (b.max - gb.max).magnitude;
                    cands.Add((err, m));
                    if (err < best) { best = err; bestM = m; }
                }
            // a block whose bounds look the same mirrored or turned (house blocks) ties on bounds: the turn whose corners land
            // on the game mesh's corners (same position and normal) wins
            int bestHits = -1;
            foreach (var (err, m) in cands)
            {
                if (err > best + 0.01f) continue;
                int hits = 0;
                for (int k = 0; k < nv; k += Math.Max(1, nv / 200))
                {
                    Vector3 p = m.MultiplyPoint3x4(P(data, k)), nrm = m.MultiplyVector(new Vector3(data[k * 8 + 3], data[k * 8 + 4], data[k * 8 + 5]));
                    for (int g = 0; g < gv.Length; g++)
                        if ((gv[g] - p).sqrMagnitude < 4e-6f && Vector3.Dot(gn[g], nrm) > 0.9f) { hits++; break; }
                }
                if (hits > bestHits) { bestHits = hits; bestM = m; }
            }
            conv = bestM;
            // UVs: compare at matching corners (same position and normal)
            float plain = 0, flipped = 0; int used = 0;
            for (int k = 0; k < nv && used < 300; k += Math.Max(1, nv / 300))
            {
                Vector3 p = bestM.MultiplyPoint3x4(P(data, k)), nrm = bestM.MultiplyVector(new Vector3(data[k * 8 + 3], data[k * 8 + 4], data[k * 8 + 5]));
                // corners at one point can belong to several faces in one plane: the best of them counts
                Vector2 uv = new Vector2(data[k * 8 + 6], data[k * 8 + 7]), uf = new Vector2(uv.x, 1 - uv.y);
                float bp = float.MaxValue, bf = float.MaxValue;
                for (int g = 0; g < gv.Length; g++)
                    if ((gv[g] - p).sqrMagnitude < 4e-6f && Vector3.Dot(gn[g], nrm) > 0.9f)
                    { bp = Mathf.Min(bp, (guv[g] - uv).magnitude); bf = Mathf.Min(bf, (guv[g] - uf).magnitude); }
                if (bp == float.MaxValue) continue;
                plain += bp; flipped += bf; used++;
            }
            bool flipV = flipped < plain;
            CityworksMod.Instance.Log($"{name}: axes matched within {best:0.000} m, {used} UV checks, off {(flipV ? flipped : plain) / Math.Max(1, used):0.0000}{(flipV ? " (V flipped)" : "")}");
            return flipV;
        }

        static Vector3 P(float[] d, int k) => new Vector3(d[k * 8], d[k * 8 + 1], d[k * 8 + 2]);

        internal static Mesh Build(float[] d, Matrix4x4 conv, bool flipV, string name)
        {
            int nv = d.Length / 8;
            var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv]; var idx = new int[nv];
            bool mirror = conv.determinant < 0;
            for (int k = 0; k < nv; k++)
            {
                pos[k] = conv.MultiplyPoint3x4(P(d, k));
                nrm[k] = conv.MultiplyVector(new Vector3(d[k * 8 + 3], d[k * 8 + 4], d[k * 8 + 5])).normalized;
                uv[k] = new Vector2(d[k * 8 + 6], flipV ? 1 - d[k * 8 + 7] : d[k * 8 + 7]);
            }
            for (int t = 0; t < nv; t += 3) { idx[t] = t; idx[t + 1] = mirror ? t + 2 : t + 1; idx[t + 2] = mirror ? t + 1 : t + 2; }
            var mesh = new Mesh { name = name, indexFormat = nv > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.vertices = pos; mesh.normals = nrm; mesh.uv = uv; mesh.triangles = idx;
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            return mesh;
        }

        // ---------------------------------------------------------------- which corners of a block are inner corners
        static readonly (int sx, int sy, int bit)[] Corners = { (1, 1, 1), (1, -1, 2), (-1, -1, 4), (-1, 1, 8) };

        // Rounded street corners (Eckhaus): an L block whose two walls both face a road gets the pack's bent block (mask
        // bit 16), on every floor and the roof. Lots in a row keep their square corners where they meet a neighbour.
        internal const int Round = 16;
        static readonly Dictionary<(LotUnit, int, int), bool> roundCache = new Dictionary<(LotUnit, int, int), bool>();
        static Bounds[] roadBounds;
        internal static void ForgetCorners() { roundCache.Clear(); roadBounds = null; }

        static bool StreetCorner(LotUnit lu, BlockData bd, Family f, Quaternion rot)
        {
            if (roundCache.TryGetValue((lu, bd.x, bd.z), out bool hit)) return hit;
            hit = false;
            var tile = lu.data.grid[bd.x, bd.z];
            if (tile.exists && RoadManager.allRoads != null)
            {
                Vector3 c = tile.position, a = Flat(rot * f.conv.MultiplyVector(Vector3.left)), b = Flat(rot * f.conv.MultiplyVector(Vector3.down));
                hit = FacesRoad(c + a * 3f, a) && FacesRoad(c + b * 3f, b);
            }
            roundCache[(lu, bd.x, bd.z)] = hit;
            return hit;
        }
        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.normalized; }

        // a road out in front of this wall (within 60 degrees of its outward normal) and no more than 14 m from it
        static bool FacesRoad(Vector3 wall, Vector3 normal)
        {
            SplineComputer[] roads = RoadManager.allRoads;
            if (roadBounds == null || roadBounds.Length != roads.Length)
            {
                roadBounds = new Bounds[roads.Length];      // a Bezier lies inside its control points: a cheap test before Project
                for (int i = 0; i < roads.Length; i++)
                {
                    if (roads[i] == null || !Streets.IsRoad(roads[i])) { roadBounds[i] = new Bounds(Vector3.one * 1e9f, Vector3.zero); continue; }
                    SplinePoint[] pts = roads[i].GetPoints();
                    var bb = new Bounds(pts[0].position, Vector3.zero);
                    foreach (SplinePoint q in pts) { bb.Encapsulate(q.position); bb.Encapsulate(q.tangent); bb.Encapsulate(q.tangent2); }
                    bb.Expand(new Vector3(30f, 1e6f, 30f));
                    roadBounds[i] = bb;
                }
            }
            for (int i = 0; i < roads.Length; i++)
            {
                SplineComputer road = roads[i];
                if (!roadBounds[i].Contains(wall)) continue;
                SplineSample s = road.Project(wall);
                Vector3 d = s.position - wall; d.y = 0f;
                float m = d.magnitude;
                if (m < 14f && Vector3.Dot(d, normal) > 0.5f * m) return true;
            }
            return false;
        }

        public static Variant VariantFor(LotUnit lu, BlockData bd, int setIndex, int subSet, BuildingSets fam)
        {
            if (bd.shape > 4 || !bySet.TryGetValue((fam, setIndex), out Family f)) return null;
            int valid = bd.roof <= 0 ? 0 : bd.shape == 3 ? 3 : bd.shape == 1 ? 1 : bd.shape == 4 ? 15 : 0;       // I: +X corners, L: +X+Y, O: all
            bool canRound = f.rounds && bd.shape == 1;
            if (valid == 0 && !canRound) return null;
            if (!quiet) Blocks++;
            int sec = Section(lu, bd), mask = 0;
            Quaternion rot = lu.data.lotRotation * Quaternion.Euler(0f, DataConverter.ByteToRotation(bd.rotationY), 0f);
            Vector3 mx = lu.data.moveX.normalized, mz = lu.data.moveZ.normalized;
            Vector2Int Step(Vector3 canon)
            {
                Vector3 w = rot * f.conv.MultiplyVector(canon);
                return new Vector2Int(Mathf.RoundToInt(Vector3.Dot(w, mx)), Mathf.RoundToInt(Vector3.Dot(w, mz)));
            }
            bool Has(Vector2Int d)
            {
                int x = bd.x + d.x, z = bd.z + d.y;
                if (x < 0 || z < 0 || x >= lu.data.xSize || z >= lu.data.zSize) return false;
                var t = lu.data.grid[x, z];
                return t.exists && t.type == 0 && t.level >= sec;
            }
            Vector2Int mX = Step(Vector3.left), mY = Step(Vector3.down);       // canonical -X / -Y (Blender frame)
            if (!quiet && bd.shape != 4 && (Has(mX) || (bd.shape == 1 && Has(mY)))) WallMismatch++;       // a wall with a building behind it: axes wrong
            foreach (var (sx, sy, bit) in Corners)
            {
                if ((valid & bit) == 0) continue;
                Vector2Int a = Step(new Vector3(sx, 0, 0)), b = Step(new Vector3(0, sy, 0));
                if (Has(a) && Has(b) && !Has(a + b)) mask |= bit;
            }
            if (canRound && StreetCorner(lu, bd, f, rot) && f.variants.ContainsKey(Family.Key(subSet, bd.shape, mask | Round))) mask |= Round;
            if (mask == 0 || !f.variants.TryGetValue(Family.Key(subSet, bd.shape, mask), out Variant v)) return null;
            if (!quiet) { Swapped++; Lots.TryGetValue(lu, out int c); Lots[lu] = c + 1; if ((mask & Round) != 0) { Rounded++; RoundLot = lu; } }
            return v;
        }

        static int Section(LotUnit lu, BlockData bd)
        {
            if (bd.roof == 1) return 0;
            if (bd.roof == 2) return 1;
            int b = EstateUtils.SectionsForThisBuilding(lu);
            int roofFloor = (LotManager.building ?? new LotBuilding()).GetRoofFloorBLOCK(lu, lu.isHouse);
            int top = b >= 2 ? roofFloor - EstateUtils.GetSetbackCountHeight(lu.rci) : int.MaxValue;
            return b >= 2 && bd.floorBLOCK >= top ? 2 : b >= 1 && bd.floorBLOCK >= 1 ? 1 : 0;
        }

        // ---------------------------------------------------------------- the block being drawn (GetSubSet comes just before GetPair)
        [ThreadStatic] public static LotUnit lastLu;
        [ThreadStatic] public static BlockData lastBd;
        [ThreadStatic] public static int lastSub;

        public static void DropFloatingProps(LotUnit lu)
        {
            if (lu?.data?.blockData == null || lu.pus == null || lu.pus.Count == 0) return;
            BuildingSets fam = Assets._.GetBuildingSets(lu);
            int setIndex = lu.data.set[0];
            if (!bySet.ContainsKey((fam, setIndex))) return;
            LotBuilding building = LotManager.building ?? new LotBuilding();
            float h = Assets.GetBlockHeight(lu.estate, lu.data.floorsReal, lu.rci);
            var drops = new List<Vector3>();
            quiet = true;
            try
            {
            foreach (BlockData bd in lu.data.blockData)
            {
                int sub = building.GetSubSet(lu, bd.floorBLOCK, bd);
                Variant v = VariantFor(lu, bd, setIndex, sub, fam);
                if (v == null || v.drops.Length == 0) continue;
                Vector3 pos = building.TileToBlockPosition(lu, bd, h);
                Quaternion rot = lu.data.lotRotation * Quaternion.Euler(0f, DataConverter.ByteToRotation(bd.rotationY), 0f);
                foreach (Vector3 p in v.drops) drops.Add(pos + rot * p);
            }
            }
            finally { quiet = false; }       // counted when drawn, not here
            if (drops.Count == 0) return;
            lu.pus.RemoveAll(pu => drops.Exists(d =>
                Mathf.Abs(d.y - pu.position.y) < 0.3f && new Vector2(d.x - pu.position.x, d.z - pu.position.z).sqrMagnitude < 0.01f));
        }
    }

    [HarmonyPatch(typeof(SGModBuildingCategory), nameof(SGModBuildingCategory.Install))]
    static class RoofCornersInstallPatch
    {
        static void Postfix(SGModPackage package, bool __result) { if (__result) RoofCorners.Installed(package); }
    }

    [HarmonyPatch(typeof(VPIGCatalog), nameof(VPIGCatalog.Build))]
    static class RoofCornersCatalogPatch
    {
        static void Postfix(Assets assets, VPIGCatalog __result)
        {
            try { RoofCorners.CatalogBuilt(__result, assets); }
            catch (Exception e) { CityworksMod.Instance.LogError("Roof corners: " + e); }
        }
    }

    [HarmonyPatch(typeof(LotBuilding), nameof(LotBuilding.GetSubSet))]
    static class RoofCornersSubSetPatch
    {
        [HarmonyPriority(Priority.Last)]
        static void Postfix(LotUnit lu, BlockData bd, byte __result) { RoofCorners.lastLu = lu; RoofCorners.lastBd = bd; RoofCorners.lastSub = __result; }
    }

    [HarmonyPatch(typeof(VPIGCatalog), nameof(VPIGCatalog.GetPair))]
    static class RoofCornersPairPatch
    {
        static void Postfix(BuildingSets family, int setIndex, int subSet, int shape, ref VPIGGeometryPair __result)
        {
            LotUnit lu = RoofCorners.lastLu;
            if (lu?.data == null) return;
            BlockData bd = RoofCorners.lastBd;
            if (bd.shape != shape || RoofCorners.lastSub != subSet) return;
            try
            {
                var v = RoofCorners.VariantFor(lu, bd, setIndex, subSet, family);
                if (v == null) return;
                __result = new VPIGGeometryPair { lod0GeometryId = v.id0, lod1GeometryId = v.id1, lod1FallbackToLod0 = __result.lod1FallbackToLod0, lod1ResolvedMaterial = __result.lod1ResolvedMaterial };
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Roof corners: " + e); }
            finally { RoofCorners.lastLu = null; }
        }
    }

    [HarmonyPatch(typeof(LotProping), nameof(LotProping.InstantiateProps))]
    static class RoofCornersPropsPatch
    {
        static void Prefix(LotUnit lu)
        {
            try { RoofCorners.DropFloatingProps(lu); }
            catch (Exception e) { CityworksMod.Instance.LogError("Roof corners props: " + e); }
        }
    }
}
