using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

// Block variants: more than the 8 rows a style gives. A content pack lists in <mod folder>/block-variants.txt which items have
// <mod folder>/variants/<family>.bin: extra versions of the style's wall blocks with other window frames, surrounds,
// sills, shutters and doors (format in the pack's build_variants.py). Every version keeps the block's outline and its
// window openings where they were, so the game's props, signs and glass still fit. Each building picks one look for
// its stonework (its "dress"), each storey of it how its windows were kept or renewed (its "fit"), both from the lot,
// so a building keeps its look through saves and growth while two neighbours of one style differ. The meshes join the
// game's GPU catalog when it is built and share the weathering of the block they vary (the same walls, so the same
// dirt), so they cost the weathering bake nothing.
namespace Cityworks
{
    internal static class BlockVariants
    {
        sealed class Look { public int id, dress, fit; }
        sealed class Family { public readonly Dictionary<int, List<Look>> slots = new Dictionary<int, List<Look>>(); public int dresses; }
        static int Key(int sub, int shape) => sub * 8 + shape;

        static readonly Dictionary<(BuildingSets, int), Family> bySet = new Dictionary<(BuildingSets, int), Family>();
        static readonly Dictionary<string, Family> byFile = new Dictionary<string, Family>();
        static readonly Dictionary<string, Dictionary<string, string>> lists = new Dictionary<string, Dictionary<string, string>>();
        public static int Swapped, Blocks;

        // ---------------------------------------------------------------- loading, when the game builds its catalog
        public static void CatalogBuilt(VPIGCatalog catalog, Assets assets)
        {
            byFile.Clear(); bySet.Clear();
            int meshes = 0, sets = 0, bricksBefore = catalog.weatherBrickGeometries.Count;
            var shareBrick = new List<(int variant, int original)>();
            foreach (BuildingSets fam in assets.allBuildingSets)
            {
                if (fam?.lod0Sets == null) continue;
                for (int i = 0; i < fam.lod0Sets.Length; i++)
                {
                    Set set = fam.lod0Sets[i];
                    if (set == null || string.IsNullOrEmpty(set.contentID)) continue;
                    string item = set.name; int cut = item.LastIndexOf(" / ", StringComparison.Ordinal);
                    if (cut >= 0) item = item.Substring(cut + 3);
                    if (!RoofCorners.itemFolder.TryGetValue(item, out string folder)) continue;
                    string file = FileFor(folder, item);
                    if (file == null) continue;
                    if (!byFile.TryGetValue(file, out Family f))
                    {
                        try { f = Load(file, set, fam, i, catalog, shareBrick, ref meshes); }
                        catch (Exception e) { CityworksMod.Instance.LogError("Block variants " + Path.GetFileName(file) + ": " + e.Message); f = null; }
                        byFile[file] = f;
                    }
                    if (f != null) { bySet[(fam, i)] = f; sets++; }
                }
            }
            // the variants' own weathering slots go again: each reads the slot of the block it varies
            var geo = Traverse.Create(catalog).Field("geometries").GetValue<List<VPIGGeometryGPU>>();
            foreach (var (v, o) in shareBrick) { VPIGGeometryGPU g = geo[v]; g.weatherBrick = geo[o].weatherBrick; geo[v] = g; }
            if (catalog.weatherBrickGeometries.Count > bricksBefore && shareBrick.Count > 0)
                catalog.weatherBrickGeometries.RemoveRange(bricksBefore, catalog.weatherBrickGeometries.Count - bricksBefore);
            if (byFile.Count > 0) CityworksMod.Instance.Log("Block variants: " + byFile.Count + " families, " + meshes + " meshes, " + sets + " styles");
        }

        static string FileFor(string folder, string item)
        {
            if (!lists.TryGetValue(folder, out var map))
            {
                map = new Dictionary<string, string>();
                string path = Path.Combine(folder, "block-variants.txt");
                if (File.Exists(path))
                    foreach (string line in File.ReadAllLines(path))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0 && !line.StartsWith("#")) map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                lists[folder] = map;
            }
            if (!map.TryGetValue(item, out string fam)) return null;
            string file = Path.Combine(folder, "variants", fam + ".bin");
            return File.Exists(file) ? file : null;
        }

        static Family Load(string file, Set set, BuildingSets fam, int setIndex, VPIGCatalog catalog, List<(int, int)> shareBrick, ref int meshes)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            var f = new Family();
            using (var r = new BinaryReader(File.OpenRead(file)))
            {
                if (new string(r.ReadChars(4)) != "BVR2") throw new Exception("not a block variant file of this version");
                int n = r.ReadInt32();
                Matrix4x4 conv = Matrix4x4.identity; bool flipV = false;
                var ids = new int[n];
                for (int k = 0; k < n; k++)
                {
                    int sub = r.ReadInt32(), shape = r.ReadInt32(), dress = r.ReadInt32(), fit = r.ReadInt32(), src = r.ReadInt32();
                    int id;
                    if (src >= 0) id = ids[src];      // an aliased slot: the same mesh as an earlier entry
                    else
                    {
                        float[] data = ReadMesh(r);
                        if (k == 0)       // the file opens with a plain block (dress 0, fit 0): the game's import axes come from it
                        {
                            flipV = RoofCorners.Calibrate(sub, shape, data, set, out conv, "Block variants " + name);
                            continue;
                        }
                        Mesh mesh = RoofCorners.Build(data, conv, flipV, $"{name} s{sub} shape{shape} dress{dress} fit{fit}");
                        id = catalog.GetOrAddGeometry(mesh, mesh.name); meshes++;
                    }
                    ids[k] = id;
                    shareBrick.Add((id, catalog.GetPair(fam, setIndex, sub, shape).lod0GeometryId));
                    if (!f.slots.TryGetValue(Key(sub, shape), out var looks)) f.slots[Key(sub, shape)] = looks = new List<Look>();
                    looks.Add(new Look { id = id, dress = dress, fit = fit });
                    f.dresses = Math.Max(f.dresses, dress);
                }
            }
            return f;
        }

        /// <summary>One mesh of the file as flat triangle corners (pos3 normal3 uv2), the form RoofCorners.Build takes.</summary>
        static float[] ReadMesh(BinaryReader r)
        {
            int nv = r.ReadInt32(), tris = r.ReadInt32();
            var v = new float[nv * 5];
            for (int i = 0; i < nv; i++)
            {
                v[i * 5] = r.ReadSingle(); v[i * 5 + 1] = r.ReadSingle(); v[i * 5 + 2] = r.ReadSingle();
                v[i * 5 + 3] = r.ReadUInt16() / 65535f; v[i * 5 + 4] = r.ReadUInt16() / 65535f;
            }
            var data = new float[tris * 24];
            for (int t = 0; t < tris; t++)
            {
                int a = r.ReadUInt16(), b = r.ReadUInt16(), c = r.ReadUInt16();
                float nx = r.ReadInt16() / 32767f, ny = r.ReadInt16() / 32767f, nz = r.ReadInt16() / 32767f;
                int o = t * 24;
                foreach (int i in new[] { a, b, c })
                {
                    data[o] = v[i * 5]; data[o + 1] = v[i * 5 + 1]; data[o + 2] = v[i * 5 + 2];
                    data[o + 3] = nx; data[o + 4] = ny; data[o + 5] = nz;
                    data[o + 6] = v[i * 5 + 3]; data[o + 7] = v[i * 5 + 4];
                    o += 8;
                }
            }
            return data;
        }

        // ---------------------------------------------------------------- which look a block gets
        static uint Hash(uint a, uint b)
        {
            uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return h;
        }

        public static int LookFor(LotUnit lu, BlockData bd, int setIndex, int subSet, int shape, BuildingSets fam)
        {
            if (bd.roof > 0 && !lu.isHouse) return -1;                                // mid-rise roofs keep their own variety
            if (!bySet.TryGetValue((fam, setIndex), out Family f) || !f.slots.TryGetValue(Key(subSet, shape), out var looks)) return -1;
            Blocks++;
            uint lot = (uint)lu.data.lotIndex;
            int dress = (int)(Hash(lot, 1) % (uint)(f.dresses + 1));                  // 0: the style as drawn
            // fits of this dress on this slot: storeys of one building pick among them (fit 0 of dress 0 is the plain block)
            var fits = new List<Look>();
            foreach (Look l in looks) if (l.dress == dress) fits.Add(l);
            int options = fits.Count + (dress == 0 ? 1 : 0);
            if (options == 0) return -1;
            int pick = (int)(Hash(lot, 1000u + (uint)bd.floorBLOCK) % (uint)options);
            if (dress == 0) { if (pick == 0) return -1; pick--; }
            Swapped++;
            return fits[pick].id;
        }

        [ThreadStatic] public static LotUnit lastLu;
        [ThreadStatic] public static BlockData lastBd;
        [ThreadStatic] public static int lastSub;
    }

    [HarmonyPatch(typeof(VPIGCatalog), nameof(VPIGCatalog.Build))]
    static class BlockVariantsCatalogPatch
    {
        static void Postfix(Assets assets, VPIGCatalog __result)
        {
            try { BlockVariants.CatalogBuilt(__result, assets); }
            catch (Exception e) { CityworksMod.Instance.LogError("Block variants: " + e); }
        }
    }

    [HarmonyPatch(typeof(LotBuilding), nameof(LotBuilding.GetSubSet))]
    static class BlockVariantsSubSetPatch
    {
        [HarmonyPriority(Priority.Last)]
        static void Postfix(LotUnit lu, BlockData bd, byte __result) { BlockVariants.lastLu = lu; BlockVariants.lastBd = bd; BlockVariants.lastSub = __result; }
    }

    [HarmonyPatch(typeof(VPIGCatalog), nameof(VPIGCatalog.GetPair))]
    static class BlockVariantsPairPatch
    {
        // before the roof corners: a valley block, where one fits, wins over a look
        [HarmonyPriority(Priority.High)]
        static void Postfix(BuildingSets family, int setIndex, int subSet, int shape, ref VPIGGeometryPair __result)
        {
            LotUnit lu = BlockVariants.lastLu;
            if (lu?.data == null) return;
            BlockData bd = BlockVariants.lastBd;
            if (bd.shape != shape || BlockVariants.lastSub != subSet) return;
            try
            {
                int id = BlockVariants.LookFor(lu, bd, setIndex, subSet, shape, family);
                if (id < 0) return;
                __result = new VPIGGeometryPair { lod0GeometryId = id, lod1GeometryId = __result.lod1GeometryId, lod1FallbackToLod0 = __result.lod1FallbackToLod0, lod1ResolvedMaterial = __result.lod1ResolvedMaterial };
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Block variants: " + e); }
            finally { BlockVariants.lastLu = null; }
        }
    }
}
