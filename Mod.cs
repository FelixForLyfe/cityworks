using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Cityworks: a library and tools mod for Citystate Metropolis. The zoning style picker (here) and real house numbers
// (HouseNumbers.cs).
// The game picks a lot's style at random (LotBuilding.PickStyles: set[0] indexes the family's style list), again every
// time the lot is rebuilt (more floors, or a richer class moving in). A "Style" dropdown in the zoning panel (a clone
// of the panel's own palette row) picks all styles, vanilla only, one mod's styles or one kind of them; lots zoned with a
// choice remember it (saved with the city, keyed by lot index) and PickStyles is corrected on every rebuild.
// UI rule: only clones of the game's own controls, no colours, fonts or sprites of ours (vanilla look, reskins apply).
namespace Cityworks
{
    public class CityworksMod : SGCodeMod
    {
        public static CityworksMod Instance;

        [Serializable] public class Settings { public string streetNames = ""; public bool showStreetNames = true, showHouseNumbers = true, squareOnCurves = true; public string mapTheme = ""; }
        public static Settings settings = new Settings();

        public override void OnLoad()
        {
            Instance = this;
            settings = SGModSettings.Load<Settings>(this);
            Streets.Choice = settings.streetNames ?? "";
            RoadLabels.Visible = settings.showStreetNames;
            HouseNumbers.Visible = settings.showHouseNumbers;
            Harmony.PatchAll(typeof(CityworksMod).Assembly);
            Cw.Start();
            try { CwEvents.Install(); } catch (Exception e) { LogError("Library events: " + e); }
            MapTheme.RegisterPasses();
            Cw.Frame += ToolPicker.Step;
            for (int i = 1; i <= 3; i++)
            {   // game speed on 1, 2, 3 (the game's own are F1-F3); the zoning tool keeps 1-4 for lot depth and width
                int s = i;
                Hotkeys.Register(this, "speed" + s, "Game speed " + s, KeyCode.Alpha0 + s,
                    when: () => DataUI._ != null && DataUI._.cityApproved && (ToolManager._ == null || ToolManager._.lotTool == null || !ToolManager._.lotTool.isActiveAndEnabled))
                    .Pressed += () => { MainInterface._.SetGameSpeed(s); SFX._.PlayUI("speed" + s); };
            }
            SGModAPI.LotRemoved += lot =>
            {
                if (lot != null && lot.data != null) { ZoneStyles.Forget(lot.data.lotIndex); Mixed.Forget(lot.data.lotIndex); LotFootprints.saved.Remove(lot.data.lotIndex); }
                HouseNumbers.LotChanged(lot, removed: true);
                Garages.Remove(lot);
                Signage.Remove(lot);
            };
            SGModAPI.PassCompleted += () => { try { Mixed.AddRetail(); } catch (Exception e) { LogError("Mixed retail: " + e); } };
            SGModAPI.LotBuilt += lot => { HouseNumbers.LotChanged(lot, removed: false); Garages.Refresh(lot); Signage.Refresh(lot); };
            SGModAPI.RoadNetworkChanged += () =>
            {
                if (CwFeatures.On(CwFeatures.StreetNames)) try { Streets.Build(Folder); RoadLabels.Rebuild(); } catch (Exception e) { LogError("Street names: " + e); }
                if (CwFeatures.On(CwFeatures.HouseNumbers)) HouseNumbers.NumberAll();
            };
        }

        public override void OnSceneReady() { CwFeatures.Refresh(); CityData.Reset(); Cw.SceneReady(); CwEvents.OnSceneReady(); ZoneStyles.Reset(); Mixed.Reset(); Landmarks.Reset(); ZoneMemory.Reset(); LotFootprints.Reset(); HouseNumbers.Reset(); Streets.Reset(); Streets.ClearRenames(); RoadLabels.Reset(); Garages.Reset(); Signage.Reset(); UpperRows.Reset(); MapTheme.Reset(); if (!DataManager.loadRequested) try { MapTheme.AddPicker(); } catch (Exception e) { LogError("Theme picker: " + e); }
        }

        // Streets renamed (a new list, the player's own name): labels and house signs follow at once
        internal static void RefreshStreets()
        {
            try { Streets.Build(Instance.Folder); RoadLabels.Rebuild(); HouseNumbers.NumberAll(); }
            catch (Exception e) { Instance.LogError("Street names: " + e); }
        }

        internal static void Rename(Streets.Street st, string name) { Streets.Rename(st, name); RefreshStreets(); }

        public override void OnCityReady(bool loadedFromSave)
        {
            LandmarkLoadChoicesPatch.loading = false;
            CwEvents.OnCityReady(loadedFromSave);
            MapTheme.ApplyLook();
            bool modStyles = Assets._.allBuildingSets.Any(f => f?.lod0Sets != null && f.lod0Sets.Any(st => st != null && !string.IsNullOrEmpty(st.contentID)));
            if (modStyles || CwFeatures.On(CwFeatures.Styles)) try { ZoneStyles.AddDropdown(); } catch (Exception e) { LogError("Style dropdown: " + e); }   // One failing must not stop the other
            if (CwFeatures.On(CwFeatures.Mixed)) try { Mixed.AddButton(); if (Census._ != null && Census._.transform.root.GetComponent<Mixed.Ticker>() == null) Census._.transform.root.gameObject.AddComponent<Mixed.Ticker>(); }
            catch (Exception e) { LogError("Mixed zoning: " + e); }
            if (CwFeatures.On(CwFeatures.StreetNames)) try { Streets.Build(Folder); RoadLabels.Rebuild(); } catch (Exception e) { LogError("Street names: " + e); }
            if (CwFeatures.On(CwFeatures.HouseNumbers)) try { HouseNumbers.Init(Folder); } catch (Exception e) { LogError("House numbers: " + e); }
            try { BusStops.Init(); } catch (Exception e) { LogError("Bus stops: " + e); }
            if (CwFeatures.On(CwFeatures.Garages)) try { Garages.Init(Folder); } catch (Exception e) { LogError("Garages: " + e); }
            if (CwFeatures.On(CwFeatures.Signage)) try { Signage.Init(Folder); } catch (Exception e) { LogError("Signage: " + e); }
            if (CwFeatures.On(CwFeatures.Landmarks)) try { LandmarkPanel.Build(); LandmarkLots.ShowAll(); } catch (Exception e) { LogError("Landmarks: " + e); }
        }

        public override void OnSettingsUI(SGModSettingsUI ui)
        {
            ui.AddHeader("Cityworks");
            ui.AddToggle("Square buildings on the outside of bends", settings.squareOnCurves, on =>
            { settings.squareOnCurves = on; SGModSettings.Save(this, settings); });
            bool names = CwFeatures.On(CwFeatures.StreetNames), numbers = CwFeatures.On(CwFeatures.HouseNumbers);
            if (!names && !numbers) { ui.AddHeader("Street names and house numbers come on with a mod that uses them."); return; }
            if (names) {
                List<Streets.NameList> lists = Streets.Lists();
                var labels = new List<string> { "Automatic (a mod's list, else Cityworks')" };
                labels.AddRange(lists.Select(l => l.name == "Cityworks" ? "Cityworks: natural names" : l.name));
                int at = settings.streetNames.Length == 0 ? 0 : 1 + Math.Max(0, lists.FindIndex(l => l.name == settings.streetNames));
                ui.AddDropdown("Street names", labels.ToArray(), at, i =>
                {
                    settings.streetNames = i <= 0 || i > lists.Count ? "" : lists[i - 1].name;
                    Streets.Choice = settings.streetNames; SGModSettings.Save(this, settings);
                    if (Streets.all.Count > 0) RefreshStreets();    // A city is open: rename now
                });
                ui.AddToggle("Show street names", settings.showStreetNames, on =>
                { settings.showStreetNames = on; RoadLabels.Visible = on; SGModSettings.Save(this, settings); });
            }
            if (numbers) ui.AddToggle("Show house numbers", settings.showHouseNumbers, on =>
            { settings.showHouseNumbers = on; HouseNumbers.Visible = on; SGModSettings.Save(this, settings); });
        }

        public override void OnSceneUnloading() => CwEvents.OnClosing();

        public override void OnLoadData(string folder) { CityData.Load(folder); ZoneStyles.Load(folder); Mixed.Load(folder); LotFootprints.Load(folder); Streets.Load(folder); MapTheme.Load(folder); }

        public override void OnSave(string folder) { CwEvents.OnSave(folder); CityData.Save(folder); ZoneStyles.Save(folder); Mixed.Save(folder); LotFootprints.Save(folder); Streets.Save(folder); MapTheme.Save(folder); }
    }

    internal static class ZoneStyles
    {
        // A choice is a token: "" all styles (no change), "vanilla", "pack:<mod title>", "kind:<mod title>/<kind>", or
        // several of those joined by "|" (any of them)
        public static string brush = "";
        public static string landmark;                 // "landmark:..." while a Landmarks card is the brush (the dropdown keeps its ticks)
        public static string Current => landmark ?? brush;
        public static List<string> names = new();
        static readonly Dictionary<int, string> lotChoice = new();
        static List<string> tokens = new();

        internal static readonly AccessTools.FieldRef<LotTool, LotUnit> PreviewLot = AccessTools.FieldRefAccess<LotTool, LotUnit>("lotUnitPreview");
        public static readonly AccessTools.FieldRef<LotTool, List<LotUnit>> ProvisionalLots = AccessTools.FieldRefAccess<LotTool, List<LotUnit>>("provisionalLotOrder");

        [Serializable] class Saved { public List<int> lots = new(); public List<string> choices = new(); }

        public static void Reset() { brush = ""; landmark = null; lotChoice.Clear(); tokens = new List<string>(); names = new List<string>(); selected.Clear(); CloseMenu(); box = null; }
        public static IReadOnlyList<string> Tokens => tokens;
        public static string Choice(int lotIndex) => lotChoice.TryGetValue(lotIndex, out string t) ? t : "";
        public static void SetChoice(int lotIndex, string token) { if (string.IsNullOrEmpty(token)) lotChoice.Remove(lotIndex); else lotChoice[lotIndex] = token; }
        public static void SetBrush(string token)
        {
            if (token != null && token.StartsWith("landmark:"))
            {
                landmark = token;
                if (caption != null) caption.text = Landmarks.ByToken(token)?.Name ?? "Landmark";
                return;
            }
            selected.Clear();
            foreach (string t in (token ?? "").Split('|'))
                if (t.StartsWith("pack:") && packs.TryGetValue(t.Substring(5), out var kinds)) foreach (string k in kinds) selected.Add("kind:" + t.Substring(5) + "/" + k);
                else if (t.Length > 0) selected.Add(t);
            Sync();
            if (packs.Count == 0) brush = token ?? "";      // Before the panel exists: keep it as given
        }

        // A mod style's Set.name is "<mod title> / <item name>"; its kind is the item name without the last word when
        // other items share that start (palette variants: "Fachwerk Slate" -> "Fachwerk"), else the whole name.
        public static (string pack, string kind) Describe(Set s, HashSet<string> sharedStarts)
        {
            if (string.IsNullOrEmpty(s.contentID)) return (null, null);
            string name = s.name; int cut = name.IndexOf(" / ", StringComparison.Ordinal);
            string pack = cut > 0 ? name.Substring(0, cut) : "Other mods", item = cut > 0 ? name.Substring(cut + 3) : name;
            int sp = item.LastIndexOf(' ');
            string start = sp > 0 ? pack + "/" + item.Substring(0, sp) : null;
            return (pack, start != null && sharedStarts.Contains(start) ? item.Substring(0, sp) : item);
        }

        public static HashSet<string> SharedStarts()
        {
            var count = new Dictionary<string, int>();
            foreach (BuildingSets f in Assets._.allBuildingSets)
            {
                if (f?.lod0Sets == null || f.service != ServiceType.None) continue;
                foreach (Set s in f.lod0Sets)
                {
                    if (s == null || string.IsNullOrEmpty(s.contentID)) continue;
                    int cut = s.name.IndexOf(" / ", StringComparison.Ordinal); if (cut <= 0) continue;
                    string item = s.name.Substring(cut + 3); int sp = item.LastIndexOf(' '); if (sp <= 0) continue;
                    string k = s.name.Substring(0, cut) + "/" + item.Substring(0, sp);
                    count[k] = count.TryGetValue(k, out int n) ? n + 1 : 1;
                }
            }
            return new HashSet<string>(count.Where(kv => kv.Value > 1).Select(kv => kv.Key));
        }

        public static bool Matches(string token, (string pack, string kind) d)
        {
            if (token.IndexOf('|') >= 0) return token.Split('|').Any(t => Matches(t, d));
            if (token == "vanilla") return d.pack == null;
            if (token.StartsWith("pack:")) return d.pack == token.Substring(5);
            if (token.StartsWith("kind:")) return d.pack != null && token.Substring(5) == d.pack + "/" + d.kind;
            return true;
        }

        public static void Tag(LotUnit lot)
        {
            if (Current.Length == 0 || lot == null || lot.data == null) return;
            lotChoice[lot.data.lotIndex] = Current;
        }

        public static void Forget(int lotIndex) => lotChoice.Remove(lotIndex);

        // After PickStyles: move the lot's style into its choice (a kind the family lacks falls back to its mod's styles)
        public static void Apply(LotUnit lot)
        {
            if (lot == null || lot.data == null || lot.data.set == null) return;
            string token = null;
            if (LotTool._ != null && lot == PreviewLot(LotTool._)) token = Current;     // The zoning preview shows the choice
            else lotChoice.TryGetValue(lot.data.lotIndex, out token);
            BuildingSets family = Assets._.GetBuildingSets(lot);
            Set[] sets = family?.lod0Sets; if (sets == null) return;
            bool[] ok = Mixed.Allowed(lot, sets);                  // Mixed lots: the "Mixed " styles only; other homes: never those
            // a landmark lot grows any building of its zone: the landmark replaces it when it is done (LandmarkLots)
            if (token != null && token.StartsWith("landmark:")) token = "";
            int floors = lot.isHouse ? 0 : lot.data.floorsReal;
            bool Fits(int i) => StyleHeights.Of(sets[i]) >= floors;
            if (string.IsNullOrEmpty(token) && ok == null && lot.data.set[0] < sets.Length && Fits(lot.data.set[0])) return;
            var shared = SharedStarts();
            var desc = sets.Select(s => s == null ? ((string, string)?)null : Describe(s, shared)).ToArray();
            List<int> Pick(string t) => Enumerable.Range(0, sets.Length).Where(i => desc[i] != null && (ok == null || ok[i]) && (string.IsNullOrEmpty(t) ? sets[i] != null : Matches(t, desc[i].Value))).ToList();
            string packsOf = string.IsNullOrEmpty(token) ? "" : string.Join("|", token.Split('|').Select(t => t.StartsWith("kind:") ? "pack:" + t.Substring(5, t.IndexOf('/') - 5) : t));
            List<int> candidates = Pick(token);
            if (candidates.Count == 0 && !string.IsNullOrEmpty(token)) candidates = Pick(packsOf);   // Kinds this family lacks: their mods' other styles
            if (candidates.Count == 0 && ok != null) candidates = Pick("");   // No style of the choice fits the Mixed rule
            // Grown taller than its styles reach: the fitting styles of the same mods, from the earliest era not older
            // than the choice (Fachwerk -> Altbau -> Plattenbau), else any fitting style of the family
            if (candidates.Count > 0 && !candidates.Any(Fits))
            {
                int Era(int i) { var d = desc[i].Value; if (d.Item1 == null || !eras.TryGetValue(d.Item1, out var g)) return 99; int e = g.FindIndex(x => x.kinds.Contains(d.Item2)); return e < 0 ? 99 : e; }
                int from = candidates.Min(Era);
                var taller = Pick(packsOf).Where(Fits).ToList();
                if (taller.Count == 0) taller = Pick("").Where(Fits).ToList();
                var later = taller.Where(i => Era(i) >= from).ToList(); if (later.Count > 0) taller = later;
                if (taller.Count > 0) { int e1 = taller.Min(Era); candidates = taller.Where(i => Era(i) == e1).ToList(); }
            }
            else candidates = candidates.Where(Fits).ToList();
            if (candidates.Count == 0 || candidates.Contains(lot.data.set[0])) return;
            int pick = candidates[lot.data.set[0] % candidates.Count];                       // set[0] is already a stable random
            lot.data.set[0] = (byte)pick;
            lot.data.buildingSetID = SGModBuilding.GetID(family, pick);
        }

        public static void Save(string folder)
        {
            if (lotChoice.Count == 0) return;
            var saved = new Saved();
            foreach (var kv in lotChoice) { saved.lots.Add(kv.Key); saved.choices.Add(kv.Value); }
            File.WriteAllText(Path.Combine(folder, "zone-styles.json"), JsonUtility.ToJson(saved));
        }

        public static void Load(string folder)
        {
            string path = Path.Combine(folder, "zone-styles.json");
            if (!File.Exists(path)) return;
            Saved saved = JsonUtility.FromJson<Saved>(File.ReadAllText(path));
            for (int i = 0; i < saved.lots.Count && i < saved.choices.Count; i++) lotChoice[saved.lots[i]] = saved.choices[i];
        }

        // ------------------------------------------------------------------ the Style box in the zoning panel
        // A box like the palette's dropdown; a click opens a checklist of the game's own toggles under it: All styles,
        // Vanilla, then each mod (+/- folds it open) with its kinds. Ticking a mod ticks all its kinds.
        static readonly SortedDictionary<string, List<string>> packs = new();
        // A mod may list its styles' eras (eras.txt beside mod.json: "<style>=<era>", oldest era first): its kinds then
        // sort by era under a heading per era, and ticking a heading ticks every style of that era.
        static readonly Dictionary<string, List<(string era, List<string> kinds)>> eras = new();
        static readonly HashSet<string> selected = new(), open = new();     // open: unfolded mods (by name) and eras (by token)
        static float keepScroll;
        static readonly List<(Toggle toggle, string pack, string token)> rows = new();
        static Button box;
        static TMP_Text caption;
        internal static void Caption(string text) { if (caption != null) caption.text = text; }
        static string captionText = "All styles";
        static Color captionColor;
        static RectTransform blocker;

        public static void AddDropdown()
        {
            LotDesigner designer = LotDesigner._;
            if (designer == null || designer.colorDropdown == null) { CityworksMod.Instance.LogWarning("Zoning panel not found: no Style box."); return; }
            Transform palette = designer.colorDropdown.transform;
            Transform old = palette.parent.Find("Cityworks Style");          // A second city in the same session: the panel is kept
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            // The game's own dropdown control for the look (frame, caption, arrow), turned into a button that opens the list
            TMP_Dropdown look = SGModUIResources._.CreateDropdown(palette.parent, new List<string> { "All styles" }, 0, 0, 0, 300, null);
            look.name = "Cityworks Style";
            look.transform.SetSiblingIndex(palette.GetSiblingIndex() + 1);
            var prt = (RectTransform)palette; var rt = (RectTransform)look.transform;
            rt.anchorMin = prt.anchorMin; rt.anchorMax = prt.anchorMax; rt.pivot = prt.pivot; rt.sizeDelta = prt.sizeDelta;
            if (palette.parent.GetComponent<LayoutGroup>() == null)   // Lift the palette by half a row, clear of the sliders below
            {
                float h = prt.rect.height; Vector2 p = prt.anchoredPosition;
                if (old != null) p -= new Vector2(0, h / 2);
                prt.anchoredPosition = p + new Vector2(0, h / 2);
                rt.anchoredPosition = p - new Vector2(0, h / 2 + 4);
            }
            caption = look.captionText;
            caption.fontSize = Mathf.Min(30f, prt.rect.height * 0.6f);
            captionColor = caption.color;
            Graphic frame = look.targetGraphic; ColorBlock colors = look.colors; GameObject go = look.gameObject;
            UnityEngine.Object.DestroyImmediate(look);
            box = go.AddComponent<Button>(); box.targetGraphic = frame; box.colors = colors;
            box.onClick.AddListener(ToggleMenu);
            go.AddComponent<FloorWatch>();
            SGModUIResources.SetTooltip(box, "Cityworks: new zones only use the ticked styles, also when they grow richer. A lot that outgrows its style's height rebuilds in a taller style");
            // The styles on offer: each mod and its kinds (plus the flat list the API hands out)
            packs.Clear(); folders.Clear();
            var shared = SharedStarts();
            foreach (BuildingSets f in Assets._.allBuildingSets)
            {
                if (f?.lod0Sets == null || f.service != ServiceType.None) continue;
                foreach (Set s in f.lod0Sets)
                {
                    if (s == null) continue;
                    var (pack, kind) = Describe(s, shared); if (pack == null) continue;
                    if (!packs.TryGetValue(pack, out var kinds)) packs[pack] = kinds = new List<string>();
                    if (!kinds.Contains(kind)) kinds.Add(kind);
                    int cut = s.name.IndexOf(" / ", StringComparison.Ordinal);
                    if (!folders.ContainsKey(pack) && cut > 0 && RoofCorners.itemFolder.TryGetValue(s.name.Substring(cut + 3), out string folder)) folders[pack] = folder;
                }
            }
            foreach (var kinds in packs.Values) kinds.Sort(StringComparer.CurrentCulture);
            eras.Clear();
            foreach (var p in packs)
                try { if (folders.TryGetValue(p.Key, out string folder)) SortByEra(p.Key, p.Value, Path.Combine(folder, "eras.txt")); }
                catch (Exception e) { CityworksMod.Instance.LogError("Style eras: " + e.Message); }
            names = new List<string> { "All styles", "Vanilla" }; tokens = new List<string> { "", "vanilla" };
            foreach (var p in packs)
            {
                names.Add(p.Key); tokens.Add("pack:" + p.Key);
                foreach (string k in p.Value) { names.Add("    " + k); tokens.Add("kind:" + p.Key + "/" + k); }
            }
            SetBrush(brush);
        }

        static readonly Dictionary<string, string> folders = new();

        static void SortByEra(string pack, List<string> kinds, string path)
        {
            if (!File.Exists(path)) return;
            var eraOf = new Dictionary<string, string>(); var order = new List<string>();
            foreach (string line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.StartsWith("#")) continue;
                string era = line.Substring(eq + 1).Trim();
                eraOf[line.Substring(0, eq).Trim()] = era;
                if (!order.Contains(era)) order.Add(era);
            }
            string EraOf(string kind)      // a style with one palette shows as its full item name: try it without the last word too
            {
                if (eraOf.TryGetValue(kind, out string e)) return e;
                int sp = kind.LastIndexOf(' ');
                return sp > 0 && eraOf.TryGetValue(kind.Substring(0, sp), out e) ? e : null;
            }
            var groups = new List<(string era, List<string> kinds)>();
            foreach (string era in order) groups.Add((era, kinds.Where(k => EraOf(k) == era).ToList()));
            groups.Add(("Other", kinds.Where(k => EraOf(k) == null).ToList()));
            groups.RemoveAll(g => g.kinds.Count == 0);
            if (groups.Count == 0 || groups.Count == 1 && groups[0].era == "Other") return;
            kinds.Clear(); foreach (var g in groups) kinds.AddRange(g.kinds);      // already alphabetical within an era
            eras[pack] = groups;
        }

        static List<string> EraKinds(string pack, string era) =>
            eras.TryGetValue(pack, out var g) ? g.FirstOrDefault(x => x.era == era).kinds ?? new List<string>() : new List<string>();

        // The brush from the ticks: a mod with every kind ticked becomes "pack:", so styles it adds later count too
        // leaving zoning, or ticking a style: the landmark brush goes
        public static void ClearLandmark() { if (landmark == null) return; string b = brush; landmark = null; Sync(); if (packs.Count == 0) brush = b; }

        static void Sync()
        {
            landmark = null;
            var parts = new List<string>();
            if (selected.Contains("vanilla")) parts.Add("vanilla");
            int count = parts.Count; string only = parts.Count == 1 ? "Vanilla" : null;
            foreach (var p in packs)
            {
                var on = p.Value.Where(k => selected.Contains("kind:" + p.Key + "/" + k)).ToList();
                if (on.Count == p.Value.Count) { parts.Add("pack:" + p.Key); only = p.Key; }
                else { parts.AddRange(on.Select(k => "kind:" + p.Key + "/" + k)); if (on.Count == 1) only = on[0]; }
                count += on.Count;
            }
            brush = string.Join("|", parts);
            captionText = parts.Count == 0 ? "All styles" : parts.Count == 1 ? only : count + " styles";
            ShowCaption();
            foreach (var (toggle, pack, token) in rows)
            {
                if (toggle == null) continue;
                if (token.Length == 0) toggle.SetIsOnWithoutNotify(parts.Count == 0);
                else if (token.StartsWith("pack:"))
                {
                    int on = packs[pack].Count(k => selected.Contains("kind:" + pack + "/" + k));
                    toggle.SetIsOnWithoutNotify(on == packs[pack].Count);
                    var label = toggle.GetComponentInChildren<TextMeshProUGUI>(true);
                    if (label != null) label.text = on > 0 && on < packs[pack].Count ? pack + "  (" + on + " of " + packs[pack].Count + ")" : pack;
                }
                else if (token.StartsWith("era:"))
                {
                    var ks = EraKinds(pack, token.Substring(token.IndexOf('/') + 1));
                    toggle.SetIsOnWithoutNotify(ks.Count > 0 && ks.All(k => selected.Contains("kind:" + pack + "/" + k)));
                }
                else toggle.SetIsOnWithoutNotify(selected.Contains(token));
            }
        }

        static void Tick(string pack, string token, bool on)
        {
            if (token.Length == 0) selected.Clear();                                         // All styles
            else if (token.StartsWith("pack:")) foreach (string k in packs[pack]) { if (on) selected.Add("kind:" + pack + "/" + k); else selected.Remove("kind:" + pack + "/" + k); }
            else if (token.StartsWith("era:")) foreach (string k in EraKinds(pack, token.Substring(token.IndexOf('/') + 1))) { if (on) selected.Add("kind:" + pack + "/" + k); else selected.Remove("kind:" + pack + "/" + k); }
            else if (on) selected.Add(token); else selected.Remove(token);
            Sync();
        }

        // The caption warns when the zoning's max floors is above what every ticked style reaches
        static void ShowCaption()
        {
            if (caption == null || landmark != null) return;
            int most = BrushHeight(), want = LotDesigner._ != null ? LotDesigner._.maxFloorReal : 0;
            caption.text = most < want ? captionText + " (max " + most + ")" : captionText;
            caption.color = most < want ? new Color(1f, 0.72f, 0.3f) : captionColor;
        }

        static int BrushHeight()
        {
            if (brush.Length == 0) return int.MaxValue;
            int most = 0;
            foreach (string t in brush.Split('|'))
            {
                if (!t.StartsWith("kind:")) return int.MaxValue;              // vanilla or a whole mod: no limit
                int sl = t.IndexOf('/');
                most = Math.Max(most, folders.TryGetValue(t.Substring(5, sl - 5), out string f) ? StyleHeights.Of(f, t.Substring(sl + 1)) : int.MaxValue);
            }
            return most;
        }

        class FloorWatch : MonoBehaviour
        {
            int last = -1;
            void Update() { int f = LotDesigner._ != null ? LotDesigner._.maxFloorReal : 0; if (f != last) { last = f; ShowCaption(); } }
        }

        static void ToggleMenu() { if (blocker != null) CloseMenu(); else OpenMenu(); }

        public static void CloseMenu()
        {
            if (blocker != null) UnityEngine.Object.Destroy(blocker.gameObject);
            blocker = null; rows.Clear();
        }

        static void OpenMenu()
        {
            if (box == null) return;
            CloseMenu();
            var ui = SGModUIResources._;
            Canvas root = box.GetComponentInParent<Canvas>().rootCanvas;
            // An invisible full-screen catcher: a click beside the list closes it, as the game's dropdowns do
            blocker = SGModUIResources.CreateContainer(root.transform, "Cityworks Style list", 0, 0, 0, 0);
            SGModUIResources.Stretch(blocker);
            blocker.gameObject.AddComponent<Image>().color = Color.clear;
            blocker.gameObject.AddComponent<Button>().onClick.AddListener(CloseMenu);
            blocker.gameObject.AddComponent<CloseWhenHidden>().owner = box.gameObject;
            blocker.SetAsLastSibling();
            // The rows: All styles, Vanilla, each mod (+/- to fold) and, when open, its eras (+/- to fold) and kinds
            const float R = SGModUIResources.RowHeight;
            var lines = new List<(string pack, string token, string text)> { (null, "", "All styles"), (null, "vanilla", "Vanilla") };
            foreach (var p in packs)
            {
                lines.Add((p.Key, "pack:" + p.Key, p.Key));
                if (!open.Contains(p.Key)) continue;
                if (eras.TryGetValue(p.Key, out var groups))
                    foreach (var g in groups)
                    {
                        string et = "era:" + p.Key + "/" + g.era;
                        lines.Add((p.Key, et, g.era));
                        if (open.Contains(et)) foreach (string k in g.kinds) lines.Add((p.Key, "kind:" + p.Key + "/" + k, k));
                    }
                else foreach (string k in p.Value) lines.Add((p.Key, "kind:" + p.Key + "/" + k, k));
            }
            float width = Mathf.Max(((RectTransform)box.transform).rect.width, 600f), height = Mathf.Min(lines.Count, 9) * R + 16;
            RectTransform panel = ui.CreatePanel(blocker, 0, 0, width, height);
            ScrollRect scroll = ui.CreateScrollList(panel, 0, 0, width, height, out RectTransform content, 0f);
            foreach (var (pack, token, text) in lines)
            {
                RectTransform row = SGModUIResources.AddRow(content, R);
                bool byEra = pack != null && eras.ContainsKey(pack);
                float x = token.StartsWith("era:") ? 2 * R : token.StartsWith("kind:") ? (byEra ? 3 * R : 2 * R) : R;
                if (token.StartsWith("pack:") || token.StartsWith("era:"))
                {
                    string key = token.StartsWith("pack:") ? pack : token;        // a mod folds by its name, an era by its token
                    ui.CreateButton(row, open.Contains(key) ? "-" : "+", x - R + 4, 4, R - 8, R - 8, () =>
                    { if (!open.Remove(key)) open.Add(key); keepScroll = content.anchoredPosition.y; OpenMenu(); });
                }
                string pp = pack, tt = token;
                Toggle toggle = ui.CreateToggle(row, text, false, x, 0, width - x - 24, on => Tick(pp, tt, on));
                rows.Add((toggle, pack, token));
            }
            Sync();
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, keepScroll); keepScroll = 0;   // folding keeps the list where it was
            // Under the box, or above it when the screen ends first
            var corners = new Vector3[4]; ((RectTransform)box.transform).GetWorldCorners(corners);
            bool below = corners[0].y - height * root.scaleFactor >= 0;
            panel.pivot = new Vector2(0, below ? 1 : 0);
            panel.position = below ? corners[0] : corners[1];
        }

        // Closes the list when the zoning panel goes away under it (another tool, Escape)
        class CloseWhenHidden : MonoBehaviour
        {
            public GameObject owner;
            void Update() { if (owner == null || !owner.activeInHierarchy) CloseMenu(); }
        }
    }

    [HarmonyPatch(typeof(LotBuilding), nameof(LotBuilding.PickStyles))]
    static class PickStylesPatch
    {
        static void Postfix(LotUnit lu)
        {
            try { ZoneStyles.Apply(lu); }
            catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); }
        }
    }

    // A zoned lot the player cancels before approving: SGModAPI.LotRemoved does not fire for it, and its index is reused
    [HarmonyPatch(typeof(LotManager), nameof(LotManager.RemoveProvisionalLot))]
    static class RemoveProvisionalPatch
    {
        static void Prefix(LotUnit lu)
        {
            try { if (lu != null && lu.data != null) { ZoneStyles.Forget(lu.data.lotIndex); Mixed.Forget(lu.data.lotIndex); LotFootprints.saved.Remove(lu.data.lotIndex); } }
            catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); }
        }
    }

    // The zoning tool's commit of one lot: tag the lot it added
    [HarmonyPatch(typeof(LotTool), nameof(LotTool.BuildDefinitive))]
    static class BuildDefinitivePatch
    {
        static void Prefix(LotTool __instance, out int __state)
        {
            __state = -1;
            try { __state = ZoneStyles.ProvisionalLots(__instance).Count; }
            catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); }
        }

        static void Postfix(LotTool __instance, int __state)
        {
            try
            {
                List<LotUnit> lots = ZoneStyles.ProvisionalLots(__instance);
                if (__state >= 0 && lots.Count > __state) { ZoneStyles.Tag(lots[lots.Count - 1]); Mixed.Tag(lots[lots.Count - 1]); CwEvents.OnZoned(lots[lots.Count - 1]); }
            }
            catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); }
        }
    }
}
