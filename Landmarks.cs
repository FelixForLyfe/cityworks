using System;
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
    /// A landmark a mod gives: a signature building the player zones from the Landmarks panel. The lot grows and works like
    /// any lot of its zone (jobs, workers, visitors); when its building is done, Cityworks draws the landmark there instead,
    /// the one of the mod's generated sizes that fits the lot best. One JSON file per landmark in
    /// <c>&lt;mod&gt;/Cityworks/landmarks/</c>.
    /// <code>
    /// { "name": "Neuschwanstein Castle", "group": "Castles", "card": "castle.png", "zone": "C", "meshes": "castle", "textures": "burg" }
    /// </code>
    /// <c>meshes</c> names a folder in the landmarks folder holding one mesh per size, <c>&lt;width&gt;x&lt;depth&gt;.bin</c>
    /// (metres; written by the mod's own generator, format below). <c>textures</c> names a folder in
    /// <c>Cityworks/landmarks/textures/</c> holding <c>albedo.png</c>, and optionally <c>normal.png</c> and <c>mask.png</c>
    /// (mask: R metallic, G occlusion, B detail, A smoothness). <c>zone</c>: C (commercial, the default), R, O or I.
    /// <c>card</c> is the panel picture, square. Groups become the panel's tabs.
    /// Mesh file: "LMK1", int vertex count, then per vertex 8 floats (position xyz, normal xyz, uv) in Blender space
    /// (metres, Z up, the front at -Y, the origin at the middle of the ground), three vertices per triangle.
    /// </summary>
    [Serializable]
    public class LandmarkFile
    {
        public string id, name, group, card, zone = "C", meshes, textures;
    }

    internal static class Landmarks
    {
        internal sealed class Size { public float w, d; public string file; public Mesh mesh; }
        internal sealed class Entry
        {
            public LandmarkFile file; public SGMod mod; public string dir;
            public Sprite card; public Material material;
            public readonly List<Size> sizes = new();
            public string Name => string.IsNullOrEmpty(file.name) ? file.id : file.name;
            public string Group => string.IsNullOrEmpty(file.group) ? "Landmarks" : file.group;
            public string Token => "landmark:" + mod.manifest?.id + "/" + file.id;        // the zoning brush and a lot's choice
            public RCI Zone => Enum.TryParse(file.zone, true, out RCI z) && z != RCI.S ? z : RCI.C;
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
                        if (e.sizes.Count == 0) { CityworksMod.Instance.LogWarning($"{mod.Title}: {Path.GetFileName(f)} has no meshes ({lf.meshes}/<w>x<d>.bin)"); continue; }
                        if (!string.IsNullOrEmpty(lf.card) && File.Exists(Path.Combine(dir, lf.card))) e.card = SGModAPI.LoadSprite(Path.Combine(dir, lf.card));
                        list.Add(e);
                    }
                    catch (Exception e) { CityworksMod.Instance.LogWarning($"{mod.Title}: {Path.GetFileName(f)} unreadable: {e.Message}"); }
            }
            CityworksMod.Instance.Log("Landmarks: " + (list.Count == 0 ? "none" : string.Join(", ", list.Select(e => $"{e.file.id} ({e.mod.Title}, {e.sizes.Count} sizes)"))));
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

        // A texture sheet compressed the way the game's mod builder does it, kept in Cityworks' settings folder so the next
        // launch only decodes it.
        static Texture2D Load(Entry e, string folder, string map, SGPackage.TextureKind kind)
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
                try { Directory.CreateDirectory(cacheDir); File.WriteAllBytes(cache, chunk); } catch (Exception x) { CityworksMod.Instance.LogWarning("Landmark cache: " + x.Message); }
            }
            if (!SGPackage.TryDecodeTexture(chunk, 0, chunk.Length, map, out Texture2D tex, out error))
            { CityworksMod.Instance.LogWarning($"Landmark {e.file.id} {map}: {error}"); try { File.Delete(cache); } catch { } return null; }
            tex.name = $"{e.file.textures}_{map}";
            return tex;
        }
    }

    // Lots zoned from a landmark card: when the game has registered the lot's finished building, its blocks and lot props
    // leave the renderer and the landmark stands on the lot instead, the front (the gate) to the street side of the lot
    internal static class LandmarkLots
    {
        static readonly Dictionary<LotUnit, GameObject> shown = new();
        static readonly MethodInfo removeLot = AccessTools.Method(typeof(VPIGBuildingManager), "RemoveLot");
        internal static IReadOnlyDictionary<LotUnit, GameObject> Shown => shown;

        internal static void Reset() { foreach (var go in shown.Values) if (go != null) UnityEngine.Object.Destroy(go); shown.Clear(); }

        internal static void ShowAll()
        {
            if (LotManager.lots == null) return;
            foreach (LotUnit lu in LotManager.lots) if (lu?.data != null && lu.data.state == LotState.Built) Show(lu);
        }

        internal static void Hide(LotUnit lu)
        {
            if (lu == null || !shown.TryGetValue(lu, out GameObject go)) return;
            if (go != null) UnityEngine.Object.Destroy(go);
            shown.Remove(lu);
            foreach (GameObject p in new[] { lu.propParent, lu.signsParent }) if (p != null) p.SetActive(true);
        }

        internal static void Show(LotUnit lu)
        {
            Hide(lu);
            Landmarks.Entry e = Landmarks.ByToken(ZoneStyles.Choice(lu.data.lotIndex));
            if (e == null || lu.rci != e.Zone) return;
            Material mat = Landmarks.Material(e); if (mat == null) return;
            // the lot's own rectangle: its tiles' extent along the lot's two axes
            LotTile[,] g = lu.data.grid; int i0 = int.MaxValue, i1 = -1, j0 = int.MaxValue, j1 = -1, ai = -1, aj = -1;
            for (int i = 0; i < g.GetLength(0); i++) for (int j = 0; j < g.GetLength(1); j++)
                if (g[i, j].exists) { i0 = Math.Min(i0, i); i1 = Math.Max(i1, i); j0 = Math.Min(j0, j); j1 = Math.Max(j1, j); ai = i; aj = j; }
            if (ai < 0) return;
            Vector3 mx = lu.data.moveX, mz = lu.data.moveZ;
            Vector3 centre = g[ai, aj].position + ((i0 + i1) / 2f - ai) * mx + ((j0 + j1) / 2f - aj) * mz;
            centre.y = lu.data.height;
            float w = (i1 - i0 + 1) * mx.magnitude, d = (j1 - j0 + 1) * mz.magnitude;
            var (size, scale) = Landmarks.Fit(e, w, d);
            Mesh mesh = Landmarks.MeshOf(size);
            removeLot.Invoke(VPIGBuildingManager._, new object[] { lu });
            VPIGPropManager.Unregister(lu); SGBuildingExtras.Unregister(lu);
            foreach (GameObject p in new[] { lu.propParent, lu.signsParent }) if (p != null) p.SetActive(false);     // shop signs, fountains, roof units
            var go = new GameObject("Cityworks landmark " + e.file.id + " " + lu.data.lotIndex, typeof(MeshFilter), typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.On;
            go.transform.SetPositionAndRotation(centre, Quaternion.LookRotation(-mz.normalized, Vector3.up));     // local +Z (Blender -Y, the gate) to row 0
            go.transform.localScale = Vector3.one * scale;
            shown[lu] = go;
            CityworksMod.Instance.Log($"Landmark {e.file.id} on lot {lu.data.lotIndex}: lot {w:F0}x{d:F0} m, size {size.w}x{size.d} at {scale:F2}");
        }
    }

    [HarmonyPatch(typeof(VPIGBuildingManager), nameof(VPIGBuildingManager.RegisterLot))]
    static class LandmarkRegisterPatch
    {
        static void Postfix(LotUnit lu) { try { if (Landmarks.All.Count > 0) LandmarkLots.Show(lu); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark lot: " + e); } }
    }

    [HarmonyPatch(typeof(VPIGBuildingManager), nameof(VPIGBuildingManager.UnregisterLot))]
    static class LandmarkUnregisterPatch
    {
        static void Postfix(LotUnit lu) { try { LandmarkLots.Hide(lu); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark lot: " + e); } }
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

        // The zoning tool on the landmark's zone, the landmark as the style
        internal static void Zone(Landmarks.Entry e)
        {
            ToolManager tm = ToolManager._;
            if (tm.openMainTool != "Lot") tm.SwitchTool("Lot");
            if (tm.zoningButtons != null && (int)e.Zone < tm.zoningButtons.Length) tm.zoningButtons[(int)e.Zone].onClick.Invoke();
            ZoneStyles.SetBrush(e.Token);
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
}
