using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Cityworks
{
    // New tree species for map themes, made from the game's own trees: a theme borrows a species slot it does not use
    // ("slot") and fills it with a reshaped copy of another species ("from"). The flora renderer is rebuilt around the
    // placed trees (its instance data stays), so the swap is live in a loaded city too.
    public static class ThemeSpecies
    {
        [Serializable]
        public class Def
        {
            public string name = "", slot = "", from = "";
            public float height = 1f, width = 1f;    // scale up and across
            public float taper;                      // 0..1: crown narrows toward the top (spruce, cypress)
            public float flat;                       // 0..1: crown pressed flat from the top down (umbrella acacia, stone pine)
            public float droop;                      // 0..1: branch tips hang down (willow)
            public float trunk = 1f;                 // trunk girth at the base (baobab)
            public float lean;                       // degrees the whole tree leans
            public float lift;                       // share of the height the crown is raised on a longer bare trunk (the trunk's lower 40 % stretches)
            public string mesh = "";                 // "boulder": a rock in the terrain's own cliff stone instead of a tree
            public int tiers = 1;                    // conifers: the crown repeated this many times down the trunk, each copy turned
            public float tierDrop = 0.14f;           // and lowered by this share of the tree's height
            public float tierGrow = 0.25f;           // and this much wider than the one above (spruce cone; ~0 for a cypress column)
            public float jitter = 25f;               // degrees each leaf cluster is turned about its twig, at random (no two crowns alike the source)
            public float sizes = 0.35f;              // and how much the clusters' sizes differ (0.35: 0.82x to 1.18x)
            public int stems = 1;                    // trunks from one foot (forked palms, birch clumps), each leaning out
            public float stemLean = 18f;             // by about this many degrees
            public string leaves = "", bark = "";    // the species' own leaf / bark texture (PNG next to the theme), painted on the source's atlas;
                                                     // "<name>_n.png" beside it, if there, is its normal map
            public override string ToString() => $"{name}|{slot}|{from}|{height}|{width}|{taper}|{flat}|{droop}|{trunk}|{lean}|{mesh}|{leaves}|{bark}|{tiers}|{tierDrop}|{tierGrow}|{jitter}|{sizes}|{lift}|{stems}|{stemLean}";
        }

        static readonly BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static readonly Dictionary<int, VPIGFloraPrototype> original = new();
        static readonly Dictionary<string, VPIGFloraPrototype> made = new();
        static readonly Dictionary<int, Def> bySlot = new();
        static string applied = "";

        public static int Slot(Def[] defs, string name)
        {
            var protos = VPIGFloraManager._?.prototypes; var d = defs?.FirstOrDefault(x => x.name == name);
            if (d == null || protos == null) return -1;
            for (int i = 0; i < protos.Count; i++) if ((original.TryGetValue(i, out var o) ? o : protos[i])?.prototypeName == d.slot) return i;
            return -1;
        }

        static string dir = "";
        public static void Apply(Def[] defs, string themeDir)
        {
            dir = themeDir ?? "";
            var mgr = VPIGFloraManager._; if (mgr?.prototypes == null) return;
            defs ??= new Def[0];
            string key = string.Join(";", defs.Select(d => d.ToString()));
            if (key == applied) return;
            var protos = mgr.prototypes;
            foreach (var kv in original) protos[kv.Key] = kv.Value;                       // back to the game's own first
            original.Clear(); bySlot.Clear();
            int Find(string n) { for (int i = 0; i < protos.Count; i++) if (protos[i]?.prototypeName == n) return i; return -1; }
            foreach (Def d in defs)
            {
                int s = Find(d.slot), f = Find(d.from);
                if (s < 0 || f < 0 || protos[s].category != FloraType.Category.Tree || protos[f].category != FloraType.Category.Tree)
                { CityworksMod.Instance.LogWarning($"Theme species {d.name}: slot '{d.slot}' or source '{d.from}' is not a tree species"); continue; }
                if (original.ContainsKey(s)) { CityworksMod.Instance.LogWarning($"Theme species {d.name}: slot '{d.slot}' is used twice"); continue; }
                if (!made.TryGetValue(d.ToString(), out var p)) made[d.ToString()] = p = d.mesh == "boulder" ? Boulder(mgr, protos[f], protos[s], d) : Make(protos[f], protos[s], d);
                original[s] = protos[s]; protos[s] = p; bySlot[protos[s].gameplayId] = d;
            }
            Reach.Clear(); Shrink.Clear();
            foreach (var kv in original)        // how much wider than the game's tree in that slot
            {
                float was = Radius(kv.Value), now = Radius(protos[kv.Key]);
                if (now > was * 1.05f) { Reach[kv.Key] = (now - was) * 1.8f; Shrink[kv.Key] = was / now; }   // 1.8: the largest planted scale
            }
            applied = key;
            if ((bool)typeof(VPIGFloraManager).GetField("finalized", Any).GetValue(mgr)) Rebuild(mgr);
            RefreshMenu();
            CityworksMod.Instance.Log($"Theme species: {(defs.Length == 0 ? "the game's own" : string.Join(", ", defs.Select(d => $"{d.name} ({d.from} in {d.slot})")))}");
        }

        // The tree tool's menu has a button per species ("flora_<id>" under MainInterface.floraUIRectTransform, made by
        // UIPreviewGenerator from the prototypes): a theme species shows its own name and a picture of its own tree there
        static readonly Dictionary<GameObject, (Sprite sprite, Func<string> detail)> menuOriginal = new();
        static readonly Dictionary<string, Sprite> icons = new();
        public static void RefreshMenu()
        {
            Transform box = MainInterface._?.floraUIRectTransform; if (box == null) return;
            var protos = VPIGFloraManager._?.prototypes;
            foreach (Transform b in box)
            {
                if (!b.name.StartsWith("flora_") || !int.TryParse(b.name.Substring(6), out int id)) continue;
                var img = b.GetComponent<UnityEngine.UI.Image>(); var tip = b.GetComponent<ToolTipTrigger>(); if (img == null || tip == null) continue;
                if (!menuOriginal.ContainsKey(b.gameObject)) menuOriginal[b.gameObject] = (img.sprite, tip.detail);
                if (extra.TryGetValue(id, out Def x))
                {   // a species of its own: hidden while the map's theme already shows it in a borrowed slot
                    b.gameObject.SetActive(!bySlot.Values.Any(v => v.name == x.name));
                    string xn = x.name; tip.detail = () => xn;
                    if (icons.TryGetValue(x.ToString(), out Sprite xs) && xs != null) img.sprite = xs; else iconQueue.Add((id, x, img));
                    continue;
                }
                if (!bySlot.TryGetValue(id, out Def d)) { (img.sprite, tip.detail) = menuOriginal[b.gameObject]; continue; }
                string name = d.name; tip.detail = () => name;
                var proto = protos?.FirstOrDefault(p => p != null && p.gameplayId == id);
                if (icons.TryGetValue(d.ToString(), out Sprite sp) && sp != null) img.sprite = sp;
                else iconQueue.Add((id, d, img));
            }
            if (iconQueue.Count > 0 && !photographing && UIPreviewGenerator._ != null) UIPreviewGenerator._.StartCoroutine(Photograph());
        }

        // one picture at a time (the icon stage is shared), kept on disk by the species' description
        static readonly List<(int id, Def d, UnityEngine.UI.Image img)> iconQueue = new();
        static bool photographing;
        static IEnumerator Photograph()
        {
            photographing = true;
            try
            {
                string folder = System.IO.Path.Combine(Application.persistentDataPath, "Cityworks", "flora-icons"); System.IO.Directory.CreateDirectory(folder);
                while (iconQueue.Count > 0)
                {
                    var (id, d, img) = iconQueue[0]; iconQueue.RemoveAt(0);
                    string key = d.ToString(), file = System.IO.Path.Combine(folder, Hash(key) + ".png");
                    if (!icons.ContainsKey(key) && System.IO.File.Exists(file))
                    {
                        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (tex.LoadImage(System.IO.File.ReadAllBytes(file))) icons[key] = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                    }
                    if (!icons.ContainsKey(key))
                    {
                        var proto = VPIGFloraManager._?.prototypes?.FirstOrDefault(p => p != null && p.gameplayId == id); if (proto == null) continue;
                        yield return Icon(proto, d, null);
                        if (icons.TryGetValue(key, out Sprite got) && got != null) try { System.IO.File.WriteAllBytes(file, got.texture.EncodeToPNG()); } catch (Exception e) { CityworksMod.Instance.LogWarning("Flora icon: " + e.Message); }
                    }
                    if (img != null && icons.TryGetValue(key, out Sprite sp) && sp != null && ((bySlot.TryGetValue(id, out Def now) || extra.TryGetValue(id, out now)) && now.ToString() == key)) img.sprite = sp;
                }
            }
            finally { photographing = false; }
        }

        static string Hash(string s) { using var md5 = System.Security.Cryptography.MD5.Create(); return BitConverter.ToString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s))).Replace("-", ""); }

        // ------------------------------------------------------------------ every theme's trees in the tree tool, on any map
        // Each theme's tree species is also added as a species of its own after the game's (before the game counts its
        // species at the first city load), so the tree tool lists them all whatever the map's theme. The save keeps a species
        // number per tree, so numbers stay put: flora-ids.txt lists the names in number order and new species go at the end.
        // A name no theme has any more keeps its number with the game's MiddleMan as a stand-in.
        const string Prefix = "Cityworks ";
        static readonly Dictionary<int, Def> extra = new();
        public static IReadOnlyDictionary<int, Def> Added => extra;
        public static void AddAll()
        {
            var mgr = VPIGFloraManager._; var fm = FloraMatrix._;
            if (mgr?.prototypes == null || mgr.prototypes.Count == 0 || fm == null) return;
            var protos = mgr.prototypes;
            if (protos.Any(p => p != null && p.prototypeName != null && p.prototypeName.StartsWith(Prefix))) return;
            if (Traverse.Create(fm).Field("vpigTypesRegistered").GetValue<bool>()) { CityworksMod.Instance.LogWarning("Theme trees: the game counted its species already, none added"); return; }
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            extra.Clear();
            var all = new List<(Def d, string dir)>();
            foreach (var t in MapTheme.Themes)
                foreach (Def d in t.species ?? new Def[0])
                    if (d.mesh != "boulder" && !all.Any(a => a.d.name == d.name)) all.Add((d, t.dir));
            string idFile = System.IO.Path.Combine(Application.persistentDataPath, "Cityworks", "flora-ids.txt");
            var names = System.IO.File.Exists(idFile) ? System.IO.File.ReadAllLines(idFile).Where(l => l.Trim() != "").ToList() : new List<string>();
            foreach (var a in all) if (!names.Contains(a.d.name)) names.Add(a.d.name);
            int first = protos.Count;
            if (first + names.Count > 250) { CityworksMod.Instance.LogWarning($"Theme trees: {names.Count} would pass the game's 255 species"); return; }
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(idFile)); System.IO.File.WriteAllLines(idFile, names);
            int Find(string n) { for (int i = 0; i < first; i++) if (protos[i]?.prototypeName == n) return i; return -1; }
            string keep = dir;
            try
            {
                for (int k = 0; k < names.Count; k++)
                {
                    var (d, tdir) = all.FirstOrDefault(a => a.d.name == names[k]);
                    int f = d == null ? -1 : Find(d.from);
                    VPIGFloraPrototype p;
                    if (d == null || f < 0 || protos[f].category != FloraType.Category.Tree)
                    {
                        if (d != null) CityworksMod.Instance.LogWarning($"Theme tree {d.name}: source '{d.from}' is not a tree species");
                        p = (VPIGFloraPrototype)typeof(object).GetMethod("MemberwiseClone", Any).Invoke(protos[Math.Max(0, Find("MiddleMan"))], null);
                        d = null;
                    }
                    else { dir = tdir ?? ""; p = Make(protos[f], protos[f], d); }
                    p.gameplayId = first + k; p.prototypeName = Prefix + names[k];
                    protos.Add(p);
                    if (d != null) extra[p.gameplayId] = d;
                }
            }
            finally { dir = keep; }
            CityworksMod.Instance.Log($"Theme trees: {extra.Count} species of their own (ids {first}-{protos.Count - 1}) in {t0.ElapsedMilliseconds} ms");
        }

        // the game's species count is taken here (Awake and the first city load): the theme trees go in before it
        [HarmonyPatch(typeof(FloraMatrix), nameof(FloraMatrix.Initialize))]
        static class AddAllInit { static void Prefix() { try { AddAll(); } catch (Exception e) { CityworksMod.Instance.LogError("Theme trees: " + e); } } }
        [HarmonyPatch(typeof(FloraMatrix), nameof(FloraMatrix.PopulateWorld))]
        static class AddAllPopulate { static void Prefix() { try { AddAll(); } catch (Exception e) { CityworksMod.Instance.LogError("Theme trees: " + e); } } }

        // the menu: the game would photograph every added species on the load screen; Cityworks gives each a copy of its
        // source's button at once and photographs it after the load (RefreshMenu)
        [HarmonyPatch(typeof(UIPreviewGenerator), nameof(UIPreviewGenerator.GenerateFloraPreviewsCoroutine))]
        static class MenuSkipAdded { static void Prefix(ref List<VPIGFloraPrototype> prototypes) { if (extra.Count > 0 && prototypes != null) prototypes = prototypes.Where(p => p == null || !extra.ContainsKey(p.gameplayId)).ToList(); } }

        static void AddButtons()
        {
            Transform box = MainInterface._?.floraUIRectTransform; if (box == null || extra.Count == 0) return;
            var protos = VPIGFloraManager._?.prototypes; if (protos == null) return;
            foreach (var kv in extra)
            {
                if (box.Find("flora_" + kv.Key) != null) continue;
                int src = -1; for (int i = 0; i < protos.Count; i++) if (protos[i]?.prototypeName == kv.Value.from) { src = i; break; }
                Transform from = box.Find("flora_" + src) ?? box.Cast<Transform>().FirstOrDefault(c => c.name.StartsWith("flora_"));
                if (from == null) return;
                GameObject b = UnityEngine.Object.Instantiate(from.gameObject, box);
                b.name = "flora_" + kv.Key;
            }
        }

        // the species' LOD0 on a plain stand-in object, photographed by the game's own icon stage (as for the game's trees)
        static System.Collections.IEnumerator Icon(VPIGFloraPrototype proto, Def d, UnityEngine.UI.Image img)
        {
            var go = new GameObject("Theme icon " + d.name); go.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(go);
            var holder = new GameObject("tree").transform; holder.SetParent(go.transform, false);
            Bounds b = new Bounds(); bool any = false;
            foreach (var part in proto.lods[0].parts)
            {
                if (part.mesh == null || part.material == null) continue;
                var one = UnityEngine.Object.Instantiate(part.mesh); one.subMeshCount = 1;
                one.SetTriangles(part.mesh.GetTriangles(Mathf.Clamp(part.submeshIndex, 0, part.mesh.subMeshCount - 1)), 0); one.RecalculateBounds();
                var c = new GameObject(part.mesh.name); c.transform.SetParent(holder, false);
                c.AddComponent<MeshFilter>().sharedMesh = one; c.AddComponent<MeshRenderer>().sharedMaterial = part.material;
                if (!any) { b = one.bounds; any = true; } else b.Encapsulate(one.bounds);
            }
            // the stage camera looks down at 45 degrees on a point 2 m up from 12 m away: every tree fills about the same share of the picture
            float wide = Mathf.Max(b.size.x, b.size.z), fit = b.size.y > wide * 1.5f ? 9.5f / Mathf.Max(1f, b.size.y) : 6.5f / Mathf.Max(1f, Mathf.Max(b.size.y, wide));   // tall thin trees run along the picture's diagonal
            holder.localScale = Vector3.one * fit;
            holder.localPosition = new Vector3(-b.center.x * fit, UIPreviewGenerator._.floraCameraTarget.y - b.center.y * fit, -b.center.z * fit);
            Sprite got = null;
            yield return UIPreviewGenerator._.CapturePreviewCoroutine(null, null, 128, 0f, s => got = s, 0f, 0f, go);
            UnityEngine.Object.Destroy(go);
            if (got == null) yield break;
            icons[d.ToString()] = got;
            if (img != null && bySlot.TryGetValue(proto.gameplayId, out Def now) && now.ToString() == d.ToString()) img.sprite = got;
        }

        // every theme species' menu picture, saved as PNG (for checks)
        public static System.Collections.IEnumerator IconsTo(string folder)
        {
            var protos = VPIGFloraManager._?.prototypes; if (protos == null || UIPreviewGenerator._ == null) yield break;
            foreach (var kv in bySlot.ToList())
            {
                var proto = protos.FirstOrDefault(p => p != null && p.gameplayId == kv.Key); if (proto == null) continue;
                if (!icons.ContainsKey(kv.Value.ToString())) yield return Icon(proto, kv.Value, null);
                if (icons.TryGetValue(kv.Value.ToString(), out Sprite sp) && sp != null)
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "icon_" + kv.Value.name.Replace(' ', '-') + ".png"), sp.texture.EncodeToPNG());
            }
        }

        // when the game builds the menu (city start), dress it once it is done
        [HarmonyLib.HarmonyPatch(typeof(UIPreviewGenerator), nameof(UIPreviewGenerator.GenerateFloraPreviewsCoroutine))]
        static class MenuHook
        {
            static void Postfix(ref System.Collections.IEnumerator __result) => __result = Then(__result);
            static System.Collections.IEnumerator Then(System.Collections.IEnumerator e) { while (e.MoveNext()) yield return e.Current; try { AddButtons(); } catch (Exception x) { CityworksMod.Instance.LogError("Theme trees menu: " + x); } RefreshMenu(); }
        }

        // The game's own load steps again (VPIGFloraManager.FinalizeRenderer), minus AllocateStorage, which would drop the placed trees
        static void Rebuild(VPIGFloraManager mgr)
        {
            var old = mgr.types.SelectMany(t => t.lodLevels.SelectMany(l => l.meshes)).Where(m => m != null).ToList();
            void Call(string n) => typeof(VPIGFloraManager).GetMethod(n, Any).Invoke(mgr, null);
            Call("DisposeBRG");
            Call("BuildPrototypeRenderData");
            Call("CreateRuntimeMaterials");
            foreach (var t in mgr.types)                                                     // cached materials keep the bend of an earlier shape
                foreach (var l in t.lodLevels)
                    foreach (var m in l.runtimeMaterials)
                        if (t.category == FloraType.Category.Tree && m != null && m.HasProperty("_WindBendParameters"))
                            m.SetVector("_WindBendParameters", m.name.Contains("Theme boulder") ? Vector4.zero : new Vector4(t.bounds.min.y + t.bounds.size.y * 0.25f, 1f / (t.bounds.size.y * 0.75f), 1f, 1f));
            Call("BakeAO");
            Call("BuildTypeData");
            Call("RebuildGpuResources");
            foreach (var m in old) UnityEngine.Object.Destroy(m);
        }

        // A copy of the source species' prototype under the slot's id, every LOD's meshes reshaped
        static VPIGFloraPrototype Make(VPIGFloraPrototype src, VPIGFloraPrototype slot, Def d)
        {
            var p = (VPIGFloraPrototype)typeof(object).GetMethod("MemberwiseClone", Any).Invoke(src, null);
            p.gameplayId = slot.gameplayId; p.prototypeName = slot.prototypeName;
            p.shadowLodMap = (int[])src.shadowLodMap.Clone();
            // the tree's size from LOD0, in its root space
            Bounds b = new Bounds(); bool any = false;
            foreach (var part in src.lods[0].parts)
                foreach (var v in part.mesh.vertices) { var w = part.localToRoot.MultiplyPoint3x4(v); if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w); }
            float H = Mathf.Max(0.5f, b.max.y), R = Mathf.Max(0.5f, new Vector2(b.extents.x, b.extents.z).magnitude);
            var mats = new Dictionary<Material, Material>();
            Material Skin(Material m, bool bark)
            {
                string file = bark ? d.bark : d.leaves;
                if (m == null || string.IsNullOrEmpty(file)) return m;
                if (!mats.TryGetValue(m, out var n)) mats[m] = n = Painted(m, file, d.name);
                return n;
            }
            p.lods = src.lods.Select(l => new VPIGFloraLod
            {
                switchDistance = l.switchDistance * Mathf.Max(1f, Mathf.Sqrt(d.height * Mathf.Max(d.width, 1f))),
                parts = l.parts.Select(part =>
                {
                    bool bark = part.material != null && part.material.name.IndexOf("bark", StringComparison.OrdinalIgnoreCase) >= 0;
                    return new VPIGFloraPart
                    {
                        mesh = Reshape(part, d, H, R, bark),
                        submeshIndex = part.submeshIndex, material = Skin(part.material, bark), excludeFromShadows = part.excludeFromShadows, leafRustle = part.leafRustle,
                        localToRoot = Matrix4x4.identity
                    };
                }).ToList()
            }).ToList();
            return p;
        }

        // the source's material with the species' own texture (and normal map) in every slot the flora renderer reads them from
        static readonly string[] AlbedoProps = { "_AlbedoMap", "_BaseColorMap", "_MainTex", "_BaseMap", "_Albedo", "_vegetation", "_Texture" };
        static readonly string[] NormalProps = { "_NormalMap", "_BumpMap", "_Normal" };
        static Material Painted(Material src, string file, string species)
        {
            // the far LOD's own small atlas has another layout: "<name>_lod.png", if there, is the species' version of it
            string lod = System.IO.Path.ChangeExtension(file, null) + "_lod.png";
            if (System.IO.File.Exists(System.IO.Path.Combine(dir, lod)) && AlbedoProps.Any(p => src != null && src.HasProperty(p) && src.GetTexture(p) is Texture t && t.width <= 1024))
                file = lod;
            Texture2D tex = MapTheme.Png(dir, file, false, true);
            if (tex == null) return src;
            string nfile = System.IO.Path.ChangeExtension(file, null) + "_n.png";
            Texture2D nrm = System.IO.File.Exists(System.IO.Path.Combine(dir, nfile)) ? MapTheme.Png(dir, nfile, true, true) : null;
            tex.wrapMode = TextureWrapMode.Clamp; if (nrm != null) nrm.wrapMode = TextureWrapMode.Clamp;
            var m = new Material(src) { name = src.name + " (" + species + ")" };
            string was = "";
            // only an atlas of the painting's own size: far LODs have their own smaller atlas with another layout
            foreach (var p in AlbedoProps) if (m.HasProperty(p) && m.GetTexture(p) is Texture t && t.width == tex.width && t.height == tex.height) { was = t.name; m.SetTexture(p, tex); }
            if (was == "") return src;
            if (nrm != null) foreach (var p in NormalProps) if (m.HasProperty(p) && m.GetTexture(p) != null) m.SetTexture(p, nrm);
            CityworksMod.Instance.Log($"Theme species {species}: {file} over {was} {tex.width}x{tex.height}{(nrm != null ? " with normals" : "")}");
            return m;
        }

        // A boulder: a lumpy, half-buried stone in the Cliffs layer's texture, one LOD, no wind
        static VPIGFloraPrototype Boulder(VPIGFloraManager mgr, VPIGFloraPrototype src, VPIGFloraPrototype slot, Def d)
        {
            var p = (VPIGFloraPrototype)typeof(object).GetMethod("MemberwiseClone", Any).Invoke(src, null);
            p.gameplayId = slot.gameplayId; p.prototypeName = slot.prototypeName; p.shadowLodMap = new[] { 0, 0, 0, 0 };
            p.maxDistance = Mathf.Min(src.maxDistance, 700f); p.shadowDistance = Mathf.Min(src.shadowDistance, 250f); p.vegetationInfluence = 0f;
            TerrainLayer cliffs = TerrainManager._?.terrainArray?[0]?.terrainData.terrainLayers.FirstOrDefault(l => l != null && l.name.Contains("Cliffs"));
            var mat = new Material((Shader)typeof(VPIGFloraManager).GetField("floraShader", Any).GetValue(mgr)) { name = "Theme boulder " + d.name };
            if (cliffs != null) { mat.SetTexture("_AlbedoMap", cliffs.diffuseTexture); if (cliffs.normalMapTexture != null) mat.SetTexture("_NormalMap", cliffs.normalMapTexture); }
            mat.SetFloat("_AlphaCutoff", 0f); mat.SetFloat("_Transmission", 0f); mat.SetColor("_BaseColor", new Color(0.78f, 0.76f, 0.72f, 1f));
            p.lods = new List<VPIGFloraLod> { new VPIGFloraLod { switchDistance = 0f, parts = new List<VPIGFloraPart> { new VPIGFloraPart { mesh = Stone(d), material = mat, localToRoot = Matrix4x4.identity } } } };
            return p;
        }

        // an icosphere, twice subdivided, pushed in and out by noise, flattened and sunk a third into the ground
        static Mesh Stone(Def d)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new List<Vector3> { new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0), new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t), new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1) };
            var f = new List<int> { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8, 3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };
            for (int it = 0; it < 2; it++)
            {
                var mid = new Dictionary<long, int>(); var nf = new List<int>();
                int Mid(int a, int b) { long k = Math.Min(a, b) * 100000L + Math.Max(a, b); if (!mid.TryGetValue(k, out int i)) { i = v.Count; v.Add((v[a] + v[b]) * 0.5f); mid[k] = i; } return i; }
                for (int i = 0; i < f.Count; i += 3) { int a = f[i], b = f[i + 1], c = f[i + 2], ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a); nf.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca }); }
                f = nf;
            }
            float r = 1.3f * d.width, hgt = 0.75f * d.height;
            var pos = new Vector3[v.Count]; var uv = new Vector2[v.Count];
            for (int i = 0; i < v.Count; i++)
            {
                Vector3 n = v[i].normalized;
                float k = 1f + 0.22f * Mathf.Sin(n.x * 3.1f + 1.3f) * Mathf.Sin(n.z * 2.7f + 0.4f) + 0.12f * Mathf.Sin(n.y * 5.3f + n.x * 4.1f) + 0.06f * Mathf.Sin(n.z * 9.7f - n.y * 7.3f);
                Vector3 q = new Vector3(n.x * r, n.y * r * hgt, n.z * r * 0.85f) * k;
                q.y -= r * hgt * 0.35f;                                                                // sunk into the ground
                pos[i] = q; uv[i] = new Vector2((q.x + q.z) / 6f, q.y / 6f);
            }
            var m = new Mesh { name = "Theme boulder " + d.name };
            m.vertices = pos; m.uv = uv; m.SetTriangles(f, 0); m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            return m;
        }

        // The part's mesh in root space, bent into the new shape; normals follow the local stretch
        static Mesh Reshape(VPIGFloraPart part, Def d, float H, float R, bool bark)
        {
            Mesh src = part.mesh, m = UnityEngine.Object.Instantiate(src);
            m.name = src.name + " (" + d.name + ")";
            Vector3[] v = src.vertices, n = src.normals; Vector4[] tg = src.tangents;
            bool hasN = n != null && n.Length == v.Length, hasT = tg != null && tg.Length == v.Length;
            Matrix4x4 M = part.localToRoot, N = M.inverse.transpose; float sign = M.determinant < 0 ? -1f : 1f;
            Quaternion lean = Quaternion.Euler(0f, 0f, d.lean);
            var jit = bark ? null : Clusters(src, v, M, d);
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 p = M.MultiplyPoint3x4(v[i]);
                Quaternion jq = Quaternion.identity;
                if (jit != null && jit[i].s != 0f) { jq = jit[i].q; p = jit[i].pivot + jq * (p - jit[i].pivot) * jit[i].s; }
                float y = Mathf.Clamp01(p.y / H), r = new Vector2(p.x, p.z).magnitude / R;
                float sxz = d.width * (1f - d.taper * y);                                       // cone toward the top
                if (bark && d.trunk != 1f) sxz *= 1f + (d.trunk - 1f) * (1f - y) * (1f - y);      // swollen base
                float py = p.y;
                if (d.flat > 0f && !bark) { float c = H * (1f - 0.55f * d.flat); if (py > c * 0.6f) py = c * 0.6f + (py - c * 0.6f) * (1f - 0.6f * d.flat); }
                if (d.droop > 0f && !bark) py -= d.droop * H * 0.45f * r * r * y;
                if (d.lift > 0f) py += d.lift * H * Mathf.Min(1f, p.y / (0.4f * H));
                var q = new Vector3(p.x * sxz, py * d.height, p.z * sxz);
                if (d.lean != 0f) q = lean * q;
                v[i] = q;
                Vector3 inv = new Vector3(1f / Mathf.Max(0.05f, sxz), 1f / Mathf.Max(0.05f, d.height), 1f / Mathf.Max(0.05f, sxz));
                if (hasN) n[i] = lean * Vector3.Scale(jq * N.MultiplyVector(n[i]), inv).normalized;
                if (hasT) { Vector3 t = lean * Vector3.Scale(jq * M.MultiplyVector(tg[i]), new Vector3(sxz, d.height, sxz)).normalized; tg[i] = new Vector4(t.x, t.y, t.z, tg[i].w * sign); }
            }
            m.vertices = v; if (hasN) m.normals = n; if (hasT) m.tangents = tg;
            if (sign < 0f)                                                                         // the mirror is baked in now, so turn the triangles back
                for (int s = 0; s < m.subMeshCount; s++) { int[] ix = m.GetIndices(s); for (int i = 0; i < ix.Length; i += 3) (ix[i + 1], ix[i + 2]) = (ix[i + 2], ix[i + 1]); m.SetIndices(ix, m.GetTopology(s), s); }
            if (d.tiers > 1) Tier(m, d, H * d.height);
            if (d.stems > 1) Stems(m, d);
            m.RecalculateBounds();
            return m;
        }

        // Leaf clusters (cards sharing vertices) each turned about the end nearest the trunk and resized a little, the same way
        // for every tree of the species: its crown is its own, not the source's. A part that is one big piece is left as it is.
        static (Vector3 pivot, Quaternion q, float s)[] Clusters(Mesh src, Vector3[] v, Matrix4x4 M, Def d)
        {
            if (d.jitter <= 0f && d.sizes <= 0f) return null;
            int n = v.Length; var up = new int[n];
            for (int i = 0; i < n; i++) up[i] = i;
            int Root(int i) { while (up[i] != i) { up[i] = up[up[i]]; i = up[i]; } return i; }
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                int[] t = src.GetTriangles(sm);
                for (int i = 0; i < t.Length; i += 3) { int a = Root(t[i]), b = Root(t[i + 1]), c = Root(t[i + 2]); up[b] = a; up[Root(c)] = a; }
            }
            var size = new Dictionary<int, int>(); var pivot = new Dictionary<int, Vector3>(); var best = new Dictionary<int, float>();
            for (int i = 0; i < n; i++)
            {
                int r = Root(i); Vector3 p = M.MultiplyPoint3x4(v[i]); float rad = new Vector2(p.x, p.z).sqrMagnitude;
                size[r] = size.TryGetValue(r, out int c) ? c + 1 : 1;
                if (!best.TryGetValue(r, out float b) || rad < b) { best[r] = rad; pivot[r] = p; }
            }
            if (size.Count < 8) return null;
            uint seed = 2166136261u; foreach (char ch in d.name) seed = (seed ^ ch) * 16777619u;
            var res = new (Vector3, Quaternion, float)[n];
            var per = new Dictionary<int, (Vector3, Quaternion, float)>();
            int k = 0;
            foreach (int r in size.Keys.OrderBy(x => x))
            {
                k++;
                if (size[r] > n / 5) { per[r] = (Vector3.zero, Quaternion.identity, 0f); continue; }
                float h1 = Rnd(seed, k * 3), h2 = Rnd(seed, k * 3 + 1), h3 = Rnd(seed, k * 3 + 2);
                per[r] = (pivot[r], Quaternion.Euler((h3 - 0.5f) * d.jitter * 0.5f, (h1 - 0.5f) * 2f * d.jitter, 0f), 1f + (h2 - 0.5f) * d.sizes);
            }
            for (int i = 0; i < n; i++) res[i] = per[Root(i)];
            return res;
        }
        static float Rnd(uint seed, int i) { uint h = seed ^ (uint)i * 0x9E3779B1u; h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 13; return (h & 0xFFFFFF) / 16777215f; }

        // The whole tree again below itself, turned by the golden angle and a little wider each time: the copies' crowns
        // fill the bare trunk with branches, and their trunks overlap (wider ones lower down, below ground at the foot)
        static void Tier(Mesh m, Def d, float H) =>
            Copies(m, Enumerable.Range(0, d.tiers).Select(t => (Quaternion.Euler(0f, 137.5f * t, 0f), new Vector3(1f + d.tierGrow * t, 1f, 1f + d.tierGrow * t), new Vector3(0f, -d.tierDrop * H * t, 0f))).ToArray());

        // Several trunks from one foot (doum palm forks, birch and desert willow clumps): the whole tree again per stem,
        // leaning out by about stemLean degrees in evenly spread directions, each a little smaller than the one before
        static void Stems(Mesh m, Def d)
        {
            uint seed = 2166136261u; foreach (char ch in d.name) seed = (seed ^ ch) * 16777619u;
            Copies(m, Enumerable.Range(0, d.stems).Select(k =>
            {
                float yaw = 360f * k / d.stems + Rnd(seed, 90 + k) * 40f, tilt = d.stemLean * (0.7f + 0.6f * Rnd(seed, 120 + k)), sc = 1f - 0.16f * k;
                Quaternion q = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, tilt) * Quaternion.Euler(0f, Rnd(seed, 150 + k) * 360f, 0f);
                return (q, new Vector3(sc, sc, sc), Quaternion.Euler(0f, yaw, 0f) * new Vector3(-0.25f, 0f, 0f));
            }).ToArray());
        }

        // the mesh repeated once per transform (rotation, scale, offset), all in one mesh
        static void Copies(Mesh m, (Quaternion q, Vector3 s, Vector3 off)[] xf)
        {
            Vector3[] v = m.vertices, n = m.normals; Vector4[] tg = m.tangents; Vector2[] uv = m.uv; Color[] col = m.colors;
            var uvs = new List<List<Vector4>>(); for (int c = 1; c < 4; c++) { var l = new List<Vector4>(); m.GetUVs(c, l); uvs.Add(l); }
            int N = v.Length, T = xf.Length;
            var V = new Vector3[N * T]; var Nn = n.Length == N ? new Vector3[N * T] : null; var Tg = tg.Length == N ? new Vector4[N * T] : null;
            var Uv = uv.Length == N ? new Vector2[N * T] : null; var Col = col.Length == N ? new Color[N * T] : null;
            var Uvs = uvs.Select(l => l.Count == N ? new List<Vector4>(N * T) : null).ToList();
            for (int t = 0; t < T; t++)
            {
                var (q, sc, off) = xf[t];
                for (int i = 0; i < N; i++)
                {
                    int k = t * N + i;
                    V[k] = q * Vector3.Scale(v[i], sc) + off;
                    if (Nn != null) Nn[k] = q * n[i];
                    if (Tg != null) { Vector3 a = q * (Vector3)tg[i]; Tg[k] = new Vector4(a.x, a.y, a.z, tg[i].w); }
                    if (Uv != null) Uv[k] = uv[i];
                    if (Col != null) Col[k] = col[i];
                }
                for (int c = 0; c < 3; c++) if (Uvs[c] != null) Uvs[c].AddRange(uvs[c]);
            }
            var subs = Enumerable.Range(0, m.subMeshCount).Select(s => m.GetIndices(s)).ToArray();
            var tops = Enumerable.Range(0, m.subMeshCount).Select(s => m.GetTopology(s)).ToArray();
            m.Clear();
            m.indexFormat = N * T > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.vertices = V; if (Nn != null) m.normals = Nn; if (Tg != null) m.tangents = Tg; if (Uv != null) m.uv = Uv; if (Col != null) m.colors = Col;
            for (int c = 0; c < 3; c++) if (Uvs[c] != null) m.SetUVs(c + 1, Uvs[c]);
            m.subMeshCount = subs.Length;
            for (int s = 0; s < subs.Length; s++)
            {
                var ix = new int[subs[s].Length * T];
                for (int t = 0; t < T; t++) for (int i = 0; i < subs[s].Length; i++) ix[t * subs[s].Length + i] = subs[s][i] + t * N;
                m.SetIndices(ix, tops[s], s);
            }
        }
            // ------------------------------------------------------------------ wide species and buildings
        // The game clears the trees standing on a lot and sizes lot trees for its own species. A theme tree wider than the
        // one in its slot would reach into buildings, so: neighbours whose crown reaches the lot go with it, and the lot's
        // own trees are scaled to the game tree's width.
        public static readonly Dictionary<int, float> Reach = new();     // prototype index -> metres past the game tree's crown
        public static readonly Dictionary<int, float> Shrink = new();    // prototype index -> scale that gives the game tree's width
        public static bool InLot;
        public static int LotTrees, Shrunk;               // trees placed on lots, and how many of them were scaled

        static float Radius(VPIGFloraPrototype p)
        {
            float r = 0f;
            foreach (var part in p?.lods?[0]?.parts ?? new List<VPIGFloraPart>())
            {
                if (part.mesh == null) continue;
                if (part.mesh.isReadable)        // the crown itself (a box's corners overstate a round crown by up to 40 %)
                    foreach (var v in part.mesh.vertices) { var c = part.localToRoot.MultiplyPoint3x4(v); r = Mathf.Max(r, new Vector2(c.x, c.z).magnitude); }
                else
                {
                    Bounds b = part.mesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var c = part.localToRoot.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z));
                        r = Mathf.Max(r, new Vector2(c.x, c.z).magnitude);
                    }
                }
            }
            return r;
        }

        public static void ClearReach(LotUnit lu)
        {
            if (Reach.Count == 0 || lu?.lotSpline == null) return;
            var pts = lu.lotSpline.GetPoints(); if (pts == null || pts.Length < 3) return;
            float max = Reach.Values.Max(), half = SG.HALFWORLD;
            float x0 = pts.Min(q => q.position.x) - max, x1 = pts.Max(q => q.position.x) + max, z0 = pts.Min(q => q.position.z) - max, z1 = pts.Max(q => q.position.z) + max;
            var fm = FloraMatrix._; var tm = TerrainManager._; if (fm == null || tm == null) return;
            for (int j = Mathf.FloorToInt((x0 + half) / 4f); j <= Mathf.CeilToInt((x1 + half) / 4f); j++)
                for (int k = Mathf.FloorToInt((z0 + half) / 4f); k <= Mathf.CeilToInt((z1 + half) / 4f); k++)
                {
                    var probe = new Vector3(j * 4f - half + 2f, lu.data.height, k * 4f - half + 2f);
                    TerrainID t = tm.GetTerrainIdFromWorldPosition(probe); if (t?.cellPrototype == null) continue;
                    float ox = t.posPositive.x - half, oz = t.posPositive.y - half;
                    int cx = Mathf.Clamp((int)((probe.x - ox) * 0.25f), 0, 127), cz = Mathf.Clamp((int)((probe.z - oz) * 0.25f), 0, 127), i = cz * 128 + cx;
                    byte b = t.cellPrototype[i]; if (b == byte.MaxValue || b >= fm.floraTypes.Count) continue;
                    if (!Reach.TryGetValue(fm.floraTypes[b].prototypeIndex, out float r)) continue;
                    FloraMatrix.UnpackCellOffset(t.cellOffset[i], out float lx, out float lz);
                    var tree = new Vector2(ox + cx * 4f + lx, oz + cz * 4f + lz);
                    if (Distance(tree, pts) <= r) fm.DisableTree(b, t.cellMatrixIndex[i], i, t);      // by cell: a tree on the cell's far edge would map to the next cell
                }
        }

        static float Distance(Vector2 p, SplinePoint[] poly)       // 0 inside
        {
            bool inside = false; float d = float.MaxValue;
            for (int a = 0, b = poly.Length - 1; a < poly.Length; b = a++)
            {
                Vector2 u = new Vector2(poly[a].position.x, poly[a].position.z), v = new Vector2(poly[b].position.x, poly[b].position.z);
                if (u.y > p.y != v.y > p.y && p.x < (v.x - u.x) * (p.y - u.y) / (v.y - u.y) + u.x) inside = !inside;
                Vector2 e = v - u; float s = e.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - u, e) / e.sqrMagnitude);
                d = Mathf.Min(d, (u + e * s - p).magnitude);
            }
            return inside ? 0f : d;
        }
    }

    [HarmonyPatch(typeof(FloraMatrix), nameof(FloraMatrix.ClearTrees))]
    static class ThemeTreeReachPatch
    {
        static void Postfix(LotUnit lu, bool clearGround) { if (!clearGround) return; try { ThemeSpecies.ClearReach(lu); } catch (Exception e) { CityworksMod.Instance.LogError("Theme tree reach: " + e); } }
    }

    // The lot's trees are placed inside InstantiateProps (a coroutine): mark each of its steps, and scale wide species there
    [HarmonyPatch(typeof(LotProping), nameof(LotProping.InstantiateProps))]
    static class ThemeLotTreesPatch
    {
        public static LotUnit Current;      // the lot whose props are being placed (Mixed.cs: C+O lots take home props)
        static IEnumerator Postfix(IEnumerator __result, LotUnit lu)
        {
            while (true)
            {
                bool more;
                ThemeSpecies.InLot = true; Current = lu;
                try { more = __result.MoveNext(); } finally { ThemeSpecies.InLot = false; Current = null; }
                if (!more) yield break;
                yield return __result.Current;
            }
        }
    }

    [HarmonyPatch(typeof(FloraType), nameof(FloraType.SetMatrixItem))]
    static class ThemeLotTreeScalePatch
    {
        static void Prefix(FloraType __instance, ref Matrix4x4 matrixItem)
        {
            if (!ThemeSpecies.InLot || matrixItem.isIdentity || matrixItem == Matrix4x4.zero) return;
            ThemeSpecies.LotTrees++;
            if (ThemeSpecies.Shrink.TryGetValue(__instance.prototypeIndex, out float f)) { matrixItem *= Matrix4x4.Scale(new Vector3(f, f, f)); ThemeSpecies.Shrunk++; }
        }
    }
}
