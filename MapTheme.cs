using System;
using System.Collections.Generic;
using System.IO;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Cityworks
{
    // Nature themes for a map, read from other mods' Cityworks/mapthemes/*.json (see API.md). The game picks a species
    // for every 4 m cell of wild land, then the theme swaps it; the swapped grid is saved with the city. The ground and
    // sea looks are set again at every load from the theme id saved with the city.
    internal static class MapTheme
    {
        [Serializable] public class ThemeFile { public string id = "", name = ""; public FloraSwap[] flora = new FloraSwap[0]; public Ground[] ground = new Ground[0]; public SeaValue[] sea = new SeaValue[0]; public DuneField dunes; public TerraceField terraces; public Landforms.Def[] landforms; public Atmosphere light; public int wetFrom = 110; public PlantLook[] plants = new PlantLook[0]; public ThemeSpecies.Def[] species = new ThemeSpecies.Def[0]; public GrassTint grassTint; public MapColors mapColors; [Newtonsoft.Json.JsonIgnore] public string mod, dir; [Newtonsoft.Json.JsonIgnore] public Dictionary<byte, byte[]> swaps, wetSwaps; }
        [Serializable] public class FloraSwap { public string from = ""; public string[] to = new string[0], wet; }
        [Serializable] public class Ground { public string layer = "", lookOf = ""; public float[] tint = new float[0]; public string texture = "", normal = ""; public float tile; }
        [Serializable] public class PlantLook { public string species = ""; public float[] color = new float[0], leaves = new float[0], bark = new float[0]; }
        [Serializable] public class GrassTint { public float[] dry = new float[0], moist = new float[0], wet = new float[0]; }
        [Serializable] public class MapColors { public float[] low, hills, high, rock, peak, sand, forest; public float trees = 1f; }
        [Serializable] public class TerraceField { public float step = 14f, cliff = 0.3f; }
        [Serializable] public class Atmosphere { public float? temperature, tint, saturation, contrast, exposure, fog, fogHeight; public float[] filter, fogColor; }
        [Serializable] public class DuneField { public float height = 10f, length = 160f, wind = 60f, flatten; }
        [Serializable] public class SeaValue { public string name = ""; public float[] color = new float[0]; public float value; }

        static List<ThemeFile> themes;
        public static List<ThemeFile> Themes => themes ??= Discover();

        static List<ThemeFile> Discover()
        {
            var list = new List<ThemeFile>();
            foreach (SGMod mod in SGModManager.Mods)
            {
                if (mod == null || !mod.Active || string.IsNullOrEmpty(mod.folder)) continue;
                string dir = Path.Combine(mod.folder, "Cityworks", "mapthemes");
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    try
                    {
                        ThemeFile t = Newtonsoft.Json.JsonConvert.DeserializeObject<ThemeFile>(File.ReadAllText(f));   // JsonUtility drops nested classes from a mod assembly
                        if (string.IsNullOrEmpty(t.id)) t.id = Path.GetFileNameWithoutExtension(f);
                        if (string.IsNullOrEmpty(t.name)) t.name = t.id;
                        t.mod = mod.Title; t.dir = dir;
                        if (list.Any(o => o.id == t.id)) CityworksMod.Instance.LogWarning($"{mod.Title}: map theme '{t.id}' is already given by another mod");
                        else list.Add(t);
                    }
                    catch (Exception e) { CityworksMod.Instance.LogWarning($"{mod.Title}: {Path.GetFileName(f)} unreadable: {e.Message}"); }
            }
            CityworksMod.Instance.Log("Map themes: " + (list.Count == 0 ? "none" : string.Join(", ", list.Select(t => $"{t.id} ({t.mod}: {t.flora?.Length} flora, {t.ground?.Length} ground, {t.sea?.Length} sea)"))));
            return list;
        }

        internal static ThemeFile Theme => current.Length == 0 ? null : Themes.FirstOrDefault(t => t.id == current);

        static string current = "";
        public static string Current { get => current; set { current = value ?? ""; ApplyLook(); } }

        public static void ApplyLook()
        {
            try { ThemeSpecies.Apply(Theme?.species, Theme?.dir); } catch (Exception e) { CityworksMod.Instance.LogWarning("Theme species: " + e); }
            try { ApplyGround(); } catch (Exception e) { CityworksMod.Instance.LogWarning("Theme ground: " + e.Message); }
            try { ApplyWater(); } catch (Exception e) { CityworksMod.Instance.LogWarning("Theme water: " + e.Message); }
            try { ApplyPlants(); } catch (Exception e) { CityworksMod.Instance.LogWarning("Theme plants: " + e.Message); }
            try { ApplyGrassTint(); } catch (Exception e) { CityworksMod.Instance.LogWarning("Theme grass tint: " + e.Message); }
            try { ApplyAtmosphere(); } catch (Exception e) { CityworksMod.Instance.LogWarning("Theme light: " + e.Message); }
            MapPreview.UpdateColours();
        }

        static Vector4 Tint(float[] t) => t != null && t.Length >= 3 ? new Vector4(t[0], t[1], t[2], 1f) : Vector4.one;

        // Ground: the game's layers by name (WildGrass, Lawn, DirtLayer, Sand, Gravel, Cliffs). A theme gives a layer another's look and/or scales its colour
        class Look { public Texture2D diffuse, normal, mask; public Vector2 tile; public Vector4 min, max; }
        static readonly Dictionary<TerrainLayer, Look> original = new();
        internal static bool OriginalLook(TerrainLayer l, out Texture diffuse, out Vector4 max)
        {
            bool ok = original.TryGetValue(l, out Look o); diffuse = o?.diffuse; max = o?.max ?? Vector4.one; return ok;
        }

        public static void ApplyGround()
        {
            Terrain[] ts = TerrainManager._?.terrainArray;
            TerrainLayer[] layers = ts != null && ts.Length > 0 && ts[0] != null ? ts[0].terrainData.terrainLayers : null;
            if (layers == null) return;
            foreach (TerrainLayer l in layers)
                if (l != null && !original.ContainsKey(l))
                    original[l] = new Look { diffuse = l.diffuseTexture, normal = l.normalMapTexture, mask = l.maskMapTexture, tile = l.tileSize, min = l.diffuseRemapMin, max = l.diffuseRemapMax };
            // the terrain shader multiplies by remapMax clamped to 1, so tint only darkens; brighter ground (snow) needs its own texture
            void Set(TerrainLayer l, Look o, Vector4 tint) { l.diffuseTexture = o.diffuse; l.normalMapTexture = o.normal; l.maskMapTexture = o.mask; l.tileSize = o.tile; l.diffuseRemapMin = o.min; l.diffuseRemapMax = Vector4.Scale(o.max, tint); }
            foreach (TerrainLayer l in layers) if (l != null) Set(l, original[l], Vector4.one);
            foreach (Ground g in Theme?.ground ?? new Ground[0])
            {
                TerrainLayer l = layers.FirstOrDefault(x => x != null && x.name == g.layer);
                TerrainLayer from = string.IsNullOrEmpty(g.lookOf) ? l : layers.FirstOrDefault(x => x != null && x.name == g.lookOf);
                if (l == null || from == null) { CityworksMod.Instance.LogWarning($"Map theme {current}: no ground layer '{g.layer}' or '{g.lookOf}'"); continue; }
                Look o = original[from];
                if (!string.IsNullOrEmpty(g.texture))
                    o = new Look { diffuse = Png(Theme.dir, g.texture, false) ?? o.diffuse, normal = string.IsNullOrEmpty(g.normal) ? o.normal : Png(Theme.dir, g.normal, true) ?? o.normal, mask = o.mask, tile = g.tile > 0f ? new Vector2(g.tile, g.tile) : o.tile, min = Vector4.zero, max = new Vector4(1f, 1f, 1f, o.max.w) };   // w is the layer's own InTerra setting, not colour
                Set(l, o, Tint(g.tint));
            }
            foreach (Terrain t in ts) if (t != null) t.terrainData.terrainLayers = t.terrainData.terrainLayers;   // the shader reads the layers when they are set
            TerrainManager._.SetFarLayers();   // distant ground draws from its own copy of the layers: without this it stays the game's grass
        }

        // A theme's own ground texture (PNG next to its json), loaded once; normal maps are linear
        static readonly Dictionary<string, Texture2D> pngs = new();
        internal static Texture2D Png(string dir, string file, bool linear, bool compress = false)
        {
            string path = Path.GetFullPath(Path.Combine(dir ?? "", file));
            if (pngs.TryGetValue(path, out Texture2D done) && done != null) return done;
            if (!File.Exists(path)) { CityworksMod.Instance.LogWarning($"Map theme {current}: no texture {path}"); return null; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileNameWithoutExtension(path), wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            tex.LoadImage(File.ReadAllBytes(path), !compress);
            if (compress)
            {   // tree pictures as DXT5, as the game keeps its own: a 2048 px one takes 5 MB of video memory instead of 21
                if (tex.width % 4 == 0 && tex.height % 4 == 0) tex.Compress(false);
                tex.Apply(false, true);
            }
            return pngs[path] = tex;
        }

        // Sea: properties of the FLOW water material (FLOW/Surface_Transparent); every property a theme ever set goes back to the game's value first
        static readonly Dictionary<string, object> seaOriginal = new();

        public static void ApplyWater()
        {
            Material m = Underwater._?.grid?.Material;
            if (m == null) return;
            foreach (SeaValue v in Themes.SelectMany(t => t.sea ?? new SeaValue[0]))
                if (m.HasProperty(v.name) && !seaOriginal.ContainsKey(v.name)) seaOriginal[v.name] = v.color != null && v.color.Length >= 3 ? (object)m.GetColor(v.name) : m.GetFloat(v.name);
            foreach (var kv in seaOriginal) if (kv.Value is Color c) m.SetColor(kv.Key, c); else m.SetFloat(kv.Key, (float)kv.Value);
            foreach (SeaValue v in Theme?.sea ?? new SeaValue[0])
                if (!m.HasProperty(v.name)) CityworksMod.Instance.LogWarning($"Map theme {current}: the water has no property {v.name}");
                else if (v.color != null && v.color.Length >= 3) m.SetColor(v.name, new Color(v.color[0], v.color[1], v.color[2], v.color.Length > 3 ? v.color[3] : 1f));
                else m.SetFloat(v.name, v.value);
        }

        // Plants: each species has its own runtime flora material per part (VPIGFloraManager.CreateRuntimeMaterials), so _BaseColor
        // recolours one species; parts whose material is named bark are bark, the rest leaves
        static readonly Dictionary<Material, Color> plantOriginal = new();
        static bool HasColor(float[] c) => c != null && c.Length >= 3;

        public static void ApplyPlants()
        {
            var types = VPIGFloraManager._?.types;
            if (types == null) return;
            var parts = types.SelectMany(t => t.lodLevels.SelectMany(l => l.runtimeMaterials.Select(m => (t, m, leaf: m != null && m.name.IndexOf("bark", StringComparison.OrdinalIgnoreCase) < 0)))).Where(p => p.m != null).ToList();   // pine needles have no leaf rustle, so bark goes by name
            foreach (var p in parts) { if (!plantOriginal.ContainsKey(p.m)) plantOriginal[p.m] = p.m.GetColor("_BaseColor"); p.m.SetColor("_BaseColor", plantOriginal[p.m]); }
            foreach (PlantLook look in Theme?.plants ?? new PlantLook[0])
            {
                byte? id = SpeciesId(look.species);
                if (id == null || id == byte.MaxValue) { CityworksMod.Instance.LogWarning($"Map theme {current}: unknown species '{look.species}' in plants"); continue; }
                foreach (var p in parts.Where(p => p.t.typeIndex == id))
                {
                    float[] c = p.leaf && HasColor(look.leaves) ? look.leaves : !p.leaf && HasColor(look.bark) ? look.bark : look.color;
                    if (HasColor(c)) p.m.SetColor("_BaseColor", plantOriginal[p.m] * new Color(c[0], c[1], c[2], 1f));
                }
            }
        }

        // The wild grass wetness tint (TerrainMaskMap pushes these every frame): dry, moist and wet ground
        static Color[] grassOriginal;
        public static void ApplyGrassTint()
        {
            TerrainMaskMap mm = TerrainMaskMap._;
            if (mm == null) return;
            grassOriginal ??= new[] { mm.grassTintDry, mm.grassTintMoist, mm.grassTintWet };
            GrassTint g = Theme?.grassTint;
            Color Pick(float[] c, Color o) => HasColor(c) ? new Color(c[0], c[1], c[2], 1f) : o;
            mm.grassTintDry = Pick(g?.dry, grassOriginal[0]); mm.grassTintMoist = Pick(g?.moist, grassOriginal[1]); mm.grassTintWet = Pick(g?.wet, grassOriginal[2]);
        }

        // Light and air: an own global volume above the game's, overriding only what the theme sets; off without a theme
        static UnityEngine.Rendering.Volume atmo;
        public static void ApplyAtmosphere()
        {
            Atmosphere a = Theme?.light;
            if (a == null) { if (atmo != null) atmo.enabled = false; return; }
            if (atmo == null)
            {
                var go = new GameObject("Cityworks theme atmosphere"); UnityEngine.Object.DontDestroyOnLoad(go);
                atmo = go.AddComponent<UnityEngine.Rendering.Volume>(); atmo.isGlobal = true;
                atmo.priority = (PlayerSettings._?.m_Volume?.priority ?? 0f) + 10f;
                atmo.profile = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
            }
            var p = atmo.profile;
            foreach (var c in p.components) UnityEngine.Object.Destroy(c);
            p.components.Clear(); p.isDirty = true;
            if (a.temperature != null || a.tint != null)
            {
                var wb = p.Add<UnityEngine.Rendering.HighDefinition.WhiteBalance>();
                if (a.temperature != null) wb.temperature.Override(a.temperature.Value);
                if (a.tint != null) wb.tint.Override(a.tint.Value);
            }
            if (a.saturation != null || a.contrast != null || a.exposure != null || HasColor(a.filter))
            {
                var ca = p.Add<UnityEngine.Rendering.HighDefinition.ColorAdjustments>();
                if (a.saturation != null) ca.saturation.Override(a.saturation.Value);
                if (a.contrast != null) ca.contrast.Override(a.contrast.Value);
                if (a.exposure != null) ca.postExposure.Override(a.exposure.Value);
                if (HasColor(a.filter)) ca.colorFilter.Override(new Color(a.filter[0], a.filter[1], a.filter[2]));
            }
            if (a.fog != null || a.fogHeight != null || HasColor(a.fogColor))
            {
                var f = p.Add<UnityEngine.Rendering.HighDefinition.Fog>();
                if (a.fog != null) f.meanFreePath.Override(a.fog.Value);
                if (a.fogHeight != null) f.maximumHeight.Override(a.fogHeight.Value);
                if (HasColor(a.fogColor)) f.albedo.Override(new Color(a.fogColor[0], a.fogColor[1], a.fogColor[2]));
            }
            atmo.enabled = true;
        }

        static byte? SpeciesId(string n)
        {
            var protos = VPIGFloraManager._?.prototypes;
            if (protos == null) return null;
            if (n == "none") return byte.MaxValue;                                          // an empty cell: thinner woods, bare snow or sand
            int slot = ThemeSpecies.Slot(Theme?.species, n); if (slot >= 0) return (byte)slot;  // the theme's own new species
            for (int i = 0; i < protos.Count; i++) if (protos[i]?.prototypeName == n) return (byte)i;
            return byte.TryParse(n, out byte b) && b < protos.Count ? b : (byte?)null;
        }

        // Species by the game's prototype name ("Manila") or number; several "to" entries are picked per cell (repeats weigh one)
        static Dictionary<byte, byte[]> Swaps(ThemeFile t, bool wet = false)
        {
            if (t.swaps != null) return wet ? t.wetSwaps : t.swaps;
            if (VPIGFloraManager._?.prototypes == null) return null;
            byte? Id(string n) => SpeciesId(n);
            var map = new Dictionary<byte, byte[]>(); var wetMap = new Dictionary<byte, byte[]>();
            foreach (FloraSwap s in t.flora ?? new FloraSwap[0])
            {
                byte? from = Id(s.from); var to = (s.to ?? new string[0]).Select(Id).ToList(); var wt = s.wet?.Select(Id).ToList();
                if (from == null || to.Count == 0 || to.Any(x => x == null) || wt != null && (wt.Count == 0 || wt.Any(x => x == null))) { CityworksMod.Instance.LogWarning($"Map theme {t.id}: unknown species in '{s.from}' -> {string.Join(", ", s.to ?? new string[0])} / {string.Join(", ", s.wet ?? new string[0])}"); continue; }
                map[from.Value] = to.Select(x => x.Value).ToArray();
                if (wt != null) wetMap[from.Value] = wt.Select(x => x.Value).ToArray();
            }
            t.wetSwaps = wetMap;
            return wet ? wetMap : (t.swaps = map);
        }

        [Serializable] class Saved { public string theme = ""; }

        public static void Reset() { themes = null; Current = DataManager.loadRequested ? "" : CityworksMod.settings.mapTheme ?? ""; }

        public static void Load(string folder)
        {
            string path = Path.Combine(folder, "map-theme.json");
            Current = File.Exists(path) ? JsonUtility.FromJson<Saved>(File.ReadAllText(path)).theme ?? "" : "";
        }

        public static void Save(string folder)
        {
            string path = Path.Combine(folder, "map-theme.json");
            if (Current.Length > 0) File.WriteAllText(path, JsonUtility.ToJson(new Saved { theme = Current }));
            else if (File.Exists(path)) File.Delete(path);
        }

        // Picked on the new-map panel: remember it for the next map and regrow this one's flora as the game's own reset does
        public static void Choose(string theme)
        {
            ThemeFile before = Theme;
            Current = theme; CityworksMod.settings.mapTheme = theme; SGModSettings.Save(CityworksMod.Instance, CityworksMod.settings);
            TerrainGenerator g = TerrainGenerator._;
            if (g != null && g.terrainGenMain != null && g.terrainGenMain.activeInHierarchy && !DataManager.loadRequested && (LotManager.lots ?? new LotUnit[0]).All(l => l == null) && !g.isGenerating && !FloraMatrix._.floraIsGenerating)   // the new-map screen only, never a running city
            {
                if (Shapes(before) || Shapes(Theme)) g.ButtonCallGenerateTerrain();   // dunes, terraces and landforms are part of the ground's shape: make the map again (same seed)
                else { FloraMatrix._.Initialize(); TerrainManager._.InitializeDataAndPopulate(); MapPreview.Repaint(); }
            }
        }

        static bool Shapes(ThemeFile t) => t != null && (t.dunes != null || t.terraces != null || t.landforms?.Length > 0);

        public static byte Swap(byte id, uint hash, bool wet = false)
        {
            ThemeFile t = Theme;
            if (id == byte.MaxValue || t == null || Swaps(t) is not { } map) return id;
            if (wet && Swaps(t, true) is { } wm && wm.TryGetValue(id, out byte[] w)) return w[hash % (uint)w.Length];   // ground by water: oases, river banks
            return map.TryGetValue(id, out byte[] to) ? to[hash % (uint)to.Length] : id;
        }

        // the game's flora wetness (FloraMatrix.wetnessMap, 2048 x 2048 cells of 4 m over the world), read once per map
        static readonly FieldInfo WetnessField = AccessTools.Field(typeof(FloraMatrix), "wetnessMap");
        static byte[] wetCache; static uint wetVersion; static Texture2D wetTex;
        static byte[] Wetness()
        {
            try
            {
                var tex = WetnessField?.GetValue(FloraMatrix._) as Texture2D;
                if (tex == null) return null;
                if (tex != wetTex || tex.updateCount != wetVersion || wetCache == null) { wetCache = tex.GetRawTextureData<byte>().ToArray(); wetTex = tex; wetVersion = tex.updateCount; var hist = new int[8]; foreach (byte b in wetCache) hist[b >> 5]++; CityworksMod.Instance.Log("Theme wetness by 32s: " + string.Join(" ", hist)); }   // once per map, not per terrain
                return wetCache;
            }
            catch (Exception e) { CityworksMod.Instance.LogWarning("Theme wetness: " + e.Message); return null; }
        }

        static uint Hash(int a, int b) { uint h = (uint)a * 0x9E3779B1u ^ (uint)b * 0x85EBCA77u ^ TerrainGenerator.seed * 0xC2B2AE3Du; h ^= h >> 15; h *= 0x2C1B3C6Du; return h ^ (h >> 13); }

        public static void SwapTerrain(TerrainID t)
        {
            if (Theme == null || t?.cellPrototype == null) return;
            byte[] cells = t.cellPrototype;
            byte[] wet = Swaps(Theme, true)?.Count > 0 ? Wetness() : null;
            int wx = Mathf.RoundToInt(t.posPositive.x / 4f), wz = Mathf.RoundToInt(t.posPositive.y / 4f), from = Theme.wetFrom;
            for (int i = 0; i < cells.Length; i++)
            {
                int gx = wx + i % 128, gz = wz + i / 128;
                bool isWet = wet != null && gx < 2048 && gz < 2048 && wet[gz * 2048 + gx] >= from;
                cells[i] = Swap(cells[i], Hash(t.x * 128 + i % 128, t.y * 128 + i / 128), isWet);
            }
        }

        // The new-map panel: a dropdown in its extras drawer
        public static void AddPicker() { themes = null; if (Themes.Count > 0) new GameObject("Cityworks theme picker").AddComponent<PickerBuilder>(); }

        class PickerBuilder : MonoBehaviour
        {
            IEnumerator Start()
            {
                for (int k = 0; k < 600 && (TerrainGenerator._ == null || TerrainGenerator._.customHeightmaps == null); k++) yield return null;
                try { Build(TerrainGenerator._); } catch (Exception e) { CityworksMod.Instance.LogError("Theme picker: " + e); }
                Destroy(gameObject);
            }

            static void Build(TerrainGenerator g)
            {
                if (g == null || g.customHeightmaps == null || g.extrasTransform == null) return;
                // the extras drawer: label + slider rows 70 apart; seven rows fit at 58 without touching the panel art
                Transform panel = g.extrasTransform;
                if (panel.Find("Cityworks nature theme") != null) return;
                var rows = panel.Cast<Transform>().Select(t => (RectTransform)t).ToList();
                var ys = rows.Select(r => r.anchoredPosition.y).Distinct().OrderByDescending(y => y).ToList();
                if (ys.Count < 2) return;
                float top = ys[0], step = (ys[0] - ys[ys.Count - 1]) / ys.Count;
                foreach (RectTransform r in rows) r.anchoredPosition = new Vector2(r.anchoredPosition.x, top - ys.IndexOf(r.anchoredPosition.y) * step);
                float y = top - ys.Count * step;
                RectTransform labelSrc = rows.FirstOrDefault(r => r.GetComponent<TextMeshProUGUI>() != null), sliderSrc = rows.FirstOrDefault(r => r.GetComponent<Slider>() != null);

                var label = Instantiate(labelSrc.gameObject, panel, false).GetComponent<RectTransform>();
                label.name = "Cityworks nature label";
                foreach (var c in label.GetComponents<Component>().Where(c => c.GetType().Name.StartsWith("Loc"))) DestroyImmediate(c);
                label.GetComponent<TextMeshProUGUI>().text = "Nature";
                label.anchoredPosition = new Vector2(label.anchoredPosition.x, y);

                var box = Instantiate(g.customHeightmaps.gameObject, panel, false).GetComponent<RectTransform>();
                box.name = "Cityworks nature theme";
                foreach (var c in box.GetComponentsInChildren<Component>(true).Where(c => c != null && c.GetType().Name.StartsWith("Loc"))) DestroyImmediate(c);
                box.anchorMin = box.anchorMax = sliderSrc.anchorMin; box.pivot = new Vector2(0f, 0.5f);
                box.sizeDelta = new Vector2(280f, 44f);
                box.anchoredPosition = new Vector2(sliderSrc.anchoredPosition.x - sliderSrc.rect.width * sliderSrc.pivot.x, y);
                box.gameObject.SetActive(true);
                foreach (var t in box.GetComponentsInChildren<TextMeshProUGUI>(true)) { t.enableAutoSizing = true; t.fontSizeMin = 12; t.fontSizeMax = labelSrc.GetComponent<TextMeshProUGUI>().fontSize; }
                TMP_Dropdown d = box.GetComponent<TMP_Dropdown>();
                d.onValueChanged = new TMP_Dropdown.DropdownEvent();
                var ids = new[] { "" }.Concat(Themes.Select(t => t.id)).ToList();
                d.ClearOptions(); d.AddOptions(new[] { "Default" }.Concat(Themes.Select(t => t.name)).ToList());
                d.SetValueWithoutNotify(Math.Max(0, ids.IndexOf(Current))); d.RefreshShownValue();
                d.interactable = true;
                d.onValueChanged.AddListener(i => Choose(ids[i]));
                CityworksMod.Instance.Log($"Theme picker: row {ys.Count + 1} of the extras drawer at y {y}, step {step}");
            }
        }

        // The wild flora grid of one terrain, between the game's pick and its planting
        [HarmonyPatch(typeof(FloraMatrix), "CopyBackPickedFlora")]
        static class PickedHook
        {
            static readonly FieldInfo Picked = AccessTools.Field(AccessTools.Inner(typeof(FloraMatrix), "TerrainFloraBuffers"), "pickedTerrain");
            static void Prefix(object __0, out TerrainID __state) => __state = Picked.GetValue(__0) as TerrainID;
            static void Postfix(TerrainID __state) { SwapTerrain(__state); if (__state != null && __state.terrainArrayIndex == 0) ApplyLook(); }
        }

        // The generator's height pixels (8193 x 8193, 1 m, 0..65535 = 0..1500 m), changed in place just before rivers are guided
        // over them: every mod's HeightPass, this theme's terraces, dunes and landforms among them
        [HarmonyPatch(typeof(SztarkGen), nameof(SztarkGen.GuideRivers))]
        static class HeightHook
        {
            static void Prefix(ushort[] pixels) => HeightPass.Run(pixels, FloraMatrix.oceanLevel, TerrainGenerator.seed, current);
        }

        internal static void RegisterPasses()
        {
            HeightPass.Add("cityworks.terraces", 100, f =>
            {
                TerraceField tf = Theme?.terraces; if (tf == null) return;
                Terraces.Cut(f.Pixels, Mathf.Max(3f, tf.step), Mathf.Clamp(tf.cliff, 0.05f, 0.9f), f.SeaLevel, f.Seed);
            });
            HeightPass.Add("cityworks.dunes", 200, f =>
            {
                DuneField d = Theme?.dunes; if (d == null) return;
                float share = Dunes.Raise(f.Pixels, d.height, d.length, d.wind, Mathf.Clamp01(d.flatten), f.SeaLevel, f.Seed);
                CwLog.Info($"Theme {f.Theme}: dunes on {share:P0} of the land");
            });
            HeightPass.Add("cityworks.landforms", 300, f =>
            {
                lock (Landforms.Spots) Landforms.Spots.Clear();
                Landforms.Def[] lf = Theme?.landforms; if (lf == null || lf.Length == 0) return;
                CwLog.Info($"Theme {f.Theme}: landforms {Landforms.Shape(f.Pixels, lf, f.SeaLevel, f.Seed, f.Theme)}");
            });
        }

        // Lot gardens and parking trees
        [HarmonyPatch(typeof(FloraMatrix), nameof(FloraMatrix.GetUrbanFlora))]
        static class UrbanHook
        {
            static void Postfix(ref byte __result, Vector3 tilePosition) { byte b = Swap(__result, Hash((int)tilePosition.x, (int)tilePosition.z)); if (b != byte.MaxValue) __result = b; }   // a lot always gets its plant
        }
    }
}
