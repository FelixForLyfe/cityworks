using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Dreamteck.Splines;

namespace Cityworks
{
    // The zoning panel's settings as one value: what a zone button, the sliders, the switches and the palette are set to
    internal class ZoneSettings
    {
        public RCI rci, mixed = Mixed.Off;
        public LotDesigner.Density density;
        public float width, depth, footprint, parking, minFloors, maxFloors;
        public LotDesigner.FloorMode mode;
        public bool[] switches = new bool[6];
        public int palette;
        public string style;

        static readonly System.Reflection.MethodInfo RangeSprite = AccessTools.Method(typeof(LotDesigner), "UpdateRangeSprite");

        public static ZoneSettings Read()
        {
            LotDesigner d = LotDesigner._;
            if (d == null || d.selectedRCI == RCI.S) return null;
            var z = new ZoneSettings
            {
                rci = d.selectedRCI, mixed = Mixed.brush, density = d.selectedDensity,
                width = d.lotWidth.value, depth = d.lotDepth.value, footprint = d.buildingFootprint.value, parking = d.parkingFootprint.value,
                minFloors = d.minFloorsX2.value, maxFloors = d.maxFloorsX2.value, mode = d.floorMode,
                palette = d.colorDropdown.value, style = ZoneStyles.brush
            };
            Array.Copy(LotDesigner.booleans, z.switches, 6);
            return z;
        }

        // A lot's own zoning: its zone (Mixed too), floors, parking, switches and palette as the game's Redesign reads them,
        // The footprint slider the lot was zoned with. The game keeps it only in memory (LotUnit.footprint, 0 after a load),
        // so lay the lot out with the game's own code at every slider value and take the one most likely to give the
        // building that stands there (its shape is random: compare tile count and width x depth over many tries)
        public static float Footprint(LotUnit lot)
        {
            if (LotFootprints.saved.TryGetValue(lot.data.lotIndex, out byte f)) lot.footprint = f;
            if (lot.footprint != 0 || LotFootprints.saved.ContainsKey(lot.data.lotIndex)) return lot.footprint;
            var have = Shape(lot);
            if (have.n == 0) return lot.footprint;
            List<(int n, int w, int d)>[] tries;
            try { tries = Layouts(lot); } catch (Exception e) { CityworksMod.Instance.LogWarning("Picker footprint: " + e.Message); return lot.footprint; }
            if (tries == null) return lot.footprint;
            // The game's layouts don't grow steadily with the slider, and several values often build the same size. Of the
            // values that rebuild about this size, show the one whose coverage reads closest to what the building covers.
            float[] mean = tries.Select(l => (float)l.Average(t => t.n)).ToArray();
            float tol = Mathf.Max(1.5f, 0.2f * have.n), cov = have.n / (float)Mathf.Max(1, lot.data.grid.Cast<LotTile>().Count(t => t.exists));
            var near = Enumerable.Range(0, mean.Length).Where(v => Mathf.Abs(mean[v] - have.n) <= tol).ToList();
            if (near.Count == 0) near.Add(Enumerable.Range(0, mean.Length).OrderBy(v => Mathf.Abs(mean[v] - have.n)).First());
            float lo = LotDesigner._.buildingFootprint.minValue;
            return lo + near.OrderBy(v => Mathf.Abs(LotBuilding.FootprintCoverage(lo + v) - cov)).First();
        }

        // the building's tile count and the width and depth of its bounding box
        public static (int n, int w, int d) Shape(LotUnit lot)
        {
            int n = 0, x0 = int.MaxValue, x1 = -1, z0 = int.MaxValue, z1 = -1; LotTile[,] g = lot.data.grid;
            for (int i = 0; i < g.GetLength(0); i++) for (int j = 0; j < g.GetLength(1); j++)
                if (g[i, j].exists && g[i, j].type == (byte)TileType.Building) { n++; x0 = Math.Min(x0, i); x1 = Math.Max(x1, i); z0 = Math.Min(z0, j); z1 = Math.Max(z1, j); }
            return n == 0 ? (0, 0, 0) : (n, x1 - x0 + 1, z1 - z0 + 1);
        }

        // The game's layout at each footprint value, a few times over. The lot's tiles, the slider and the game's random
        // state are put back afterwards.
        public static List<(int n, int w, int d)>[] Layouts(LotUnit lot, int tries = 12)
        {
            Slider fs = LotDesigner._?.buildingFootprint;
            if (fs == null || LotManager.building == null) return null;
            LotTile[,] g = lot.data.grid; var keep = (LotTile[,])g.Clone();
            for (int i = 0; i < g.GetLength(0); i++) for (int j = 0; j < g.GetLength(1); j++)
            { keep[i, j].shape = (byte[])g[i, j].shape?.Clone(); keep[i, j].rotation = (byte[])g[i, j].rotation?.Clone(); }
            float was = fs.value; var rng = UnityEngine.Random.state;
            int lo = (int)fs.minValue, hi = (int)fs.maxValue; var res = new List<(int n, int w, int d)>[hi - lo + 1];
            try
            {
                for (int v = lo; v <= hi; v++)
                {
                    fs.SetValueWithoutNotify(v); res[v - lo] = new List<(int n, int w, int d)>();
                    for (int k = 0; k < tries; k++)
                    {
                        UnityEngine.Random.InitState(1000 * v + k);
                        LotManager.building.GenerateBuildingBase(lot);
                        res[v - lo].Add(Shape(lot));
                    }
                }
            }
            finally
            {
                for (int i = 0; i < g.GetLength(0); i++) for (int j = 0; j < g.GetLength(1); j++) g[i, j] = keep[i, j];
                fs.SetValueWithoutNotify(was); UnityEngine.Random.state = rng;
            }
            return res;
        }

        // plus its size, footprint and building style
        public static ZoneSettings Of(LotUnit lot)
        {
            LotDesigner d = LotDesigner._; LotData ld = lot.data;
            var z = new ZoneSettings
            {
                rci = lot.rci, mixed = Mixed.IsMixed(lot) ? lot.rci : Mixed.Off, density = d.selectedDensity,
                width = ld.xSize, depth = ld.zSize, footprint = Footprint(lot), parking = ld.parkingFootprint, palette = ld.colors[0].Item1
            };
            Array.Copy(ld.booleans, z.switches, 6);
            z.style = ZoneStyles.Choice(ld.lotIndex);
            if (string.IsNullOrEmpty(z.style))        // zoned with every style allowed: take the one it got
            {
                Set s = Assets._.GetBuildingSets(lot)?.lod0Sets is Set[] sets && ld.set[0] < sets.Length ? sets[ld.set[0]] : null;
                if (s != null) { var k = ZoneStyles.Describe(s, ZoneStyles.SharedStarts()); z.style = k.pack == null ? "vanilla" : "kind:" + k.pack + "/" + k.kind; }
            }
            return z;
        }

        public void Apply(LotData floorsFrom = null)
        {
            LotDesigner d = LotDesigner._; ToolManager tm = ToolManager._;
            if (d == null || tm == null) return;
            d.selectedDensity = density;
            if (mixed != Mixed.Off && Mixed.Of(mixed) != null) Mixed.Click(mixed);
            else if (tm.zoningButtons != null && (int)rci < tm.zoningButtons.Length) tm.zoningButtons[(int)rci].onClick.Invoke();
            d.lotWidth.value = width; d.lotDepth.value = depth;
            d.buildingFootprint.value = footprint; d.parkingFootprint.value = parking;
            if (floorsFrom != null) d.ShowLotRegulations(floorsFrom);       // the game's own reading of a lot's floors, parking, switches, palette
            else
            {
                d.floorMode = mode; RangeSprite?.Invoke(d, null);
                d.maxFloorsX2.SetValueWithoutNotify(maxFloors); d.minFloorsX2.SetValueWithoutNotify(minFloors);
                for (int i = 0; i < 6; i++) { LotDesigner.booleans[i] = switches[i]; d.booleanSelectors[i].sprite = switches[i] ? d.sprite_ON : d.sprite_OFF; }
                d.colorDropdown.value = palette;
                d.SliderValueChanged();
            }
            if (style != null) ZoneStyles.SetBrush(style);
        }
    }

    // Leaving the zoning tool and coming back keeps its settings (the game resets the sliders after any other tool's preset)
    internal static class ZoneMemory
    {
        static ZoneSettings saved;
        public static void Reset() => saved = null;
        public static void Save() { try { if (ToolManager._?.zoningParent != null && ToolManager._.zoningParent.activeSelf && Read() is ZoneSettings z) saved = z; } catch (Exception e) { CityworksMod.Instance.LogError("Zoning memory: " + e); } }
        static ZoneSettings Read() => ZonePicker.Picking ? null : ZoneSettings.Read();
        // only when the game reopened the saved zone (Redesign opens it on a lot's own zone)
        public static void Restore() { try { if (saved != null && ToolManager._.zoningParent.activeSelf && LotDesigner._.selectedRCI == saved.rci && Mixed.brush == saved.mixed) saved.Apply(); } catch (Exception e) { CityworksMod.Instance.LogError("Zoning memory: " + e); } }
    }

    [HarmonyPatch(typeof(ToolManager), nameof(ToolManager.SwitchTool))]
    static class ZoneMemorySwitchPatch
    {
        static void Prefix() { ZonePicker.Stop(); ToolPicker.Stop(); ZoneMemory.Save(); ZoneStyles.ClearLandmark(); }
        static void Postfix(string buttonClicked) { if (buttonClicked == "Lot") ZoneMemory.Restore(); }
    }

    [HarmonyPatch(typeof(ToolManager), nameof(ToolManager.CloseTools))]
    static class ZoneMemoryClosePatch
    {
        static void Prefix() { ZonePicker.Stop(); ToolPicker.Stop(); ZoneMemory.Save(); ZoneStyles.ClearLandmark(); }
    }

    // The picker beside the zone buttons: click it, then a building, and the zoning panel takes that lot's settings
    internal static class ZonePicker
    {
        public static bool Picking { get; private set; }
        public static Button Button => button;
        static Button button;

        static Image icon, ring;

        // A small round button in the free slot left of the zone buttons: a copy of the zoning bar's green round approve button
        public static void AddButton(Button template, int n)
        {
            Button round = null;
            foreach (Button b in Resources.FindObjectsOfTypeAll<Button>())
            {
                if (!b.gameObject.scene.IsValid() || b.name.StartsWith("Cityworks")) continue;
                for (int k = 0; k < b.onClick.GetPersistentEventCount(); k++)
                    if (b.onClick.GetPersistentMethodName(k) == nameof(LotTool.ApproveLotsButtonClicked)) round = b;
            }
            Transform row = template.transform.parent;
            Transform old = row.Find("Cityworks Picker");
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            if (round == null)
            {   // fallback: a zone tile after the Mixed ones
                CityworksMod.Instance.LogWarning("Round approve button not found: the picker is a zone tile.");
                button = Mixed.CloneZoneButton(template, "Cityworks Picker", n, Toggle, "Picker: click a building to zone like it (Cityworks)", "Pick");
            }
            else
            {
                for (Transform t = round.transform; t != null && t != round.transform.parent?.parent; t = t.parent)        // what the round button is made of, for the log
                    foreach (Image im in t == round.transform ? t.GetComponentsInChildren<Image>(true) : t.GetComponents<Image>())
                        CityworksMod.Instance.Log($"Picker source {t.name}/{im.name}: sprite {im.sprite?.name}, size {im.rectTransform.rect.size}, color {im.color}, type {im.type}");
                // copy it inactive and drop its own scripts before they wake: they belong to the real approve button
                var holder = new GameObject("Cityworks holder"); holder.SetActive(false);
                GameObject go = UnityEngine.Object.Instantiate(round.gameObject, holder.transform, false);
                go.name = "Cityworks Picker";
                foreach (MonoBehaviour m in go.GetComponentsInChildren<MonoBehaviour>(true))
                    if (!(m is Graphic || m is Selectable || m is Mask || m is LayoutElement)) UnityEngine.Object.DestroyImmediate(m);
                go.transform.SetParent(row, false); go.SetActive(true); UnityEngine.Object.Destroy(holder);
                if (go.GetComponent<Image>() is Image face && face.sprite != null)
                    try
                    {
                        var (plain, outer) = Plain(face.sprite); face.sprite = plain;
                        // the ring lights up in the game's gold while picking
                        var r = new GameObject("Cityworks ring", typeof(RectTransform), typeof(Image));
                        var rrt = (RectTransform)r.transform; rrt.SetParent(go.transform, false);
                        rrt.anchorMin = Vector2.zero; rrt.anchorMax = Vector2.one; rrt.offsetMin = rrt.offsetMax = Vector2.zero;
                        ring = r.GetComponent<Image>(); ring.sprite = outer; ring.raycastTarget = false; ring.color = ColorManager._.lightGoldSG; ring.enabled = false;
                    }
                    catch (Exception e) { CityworksMod.Instance.LogWarning("Picker: the tick stays, " + e.Message); }
                button = go.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent(); button.onClick.AddListener(Toggle); button.interactable = true;
                var zones = ToolManager._.zoningButtons.Where(z => z != null && z.transform.parent == row).Select(z => (RectTransform)z.transform).OrderBy(z => z.anchoredPosition.x).ToList();
                RectTransform rt = (RectTransform)go.transform, first = zones.Count > 0 ? zones[0] : (RectTransform)template.transform;
                float step = zones.Count > 1 ? zones[1].anchoredPosition.x - zones[0].anchoredPosition.x : first.rect.width;
                rt.anchorMin = first.anchorMin; rt.anchorMax = first.anchorMax; rt.pivot = new Vector2(0.5f, 0.5f);
                // the centre of the slot one step left of the first zone tile
                Vector2 centre = first.anchoredPosition + new Vector2((0.5f - first.pivot.x) * first.rect.width - 0.7f * step, (0.5f - first.pivot.y) * first.rect.height);
                rt.anchoredPosition = centre + new Vector2(-4f, 0f);
                float d = Mathf.Max(rt.rect.width, rt.rect.height), want = step * 0.62f;
                if (d > 0f) rt.localScale = Vector3.one * (want / d);
                SGModUIResources.SetTooltip(button, "Picker: click a building to zone like it (Cityworks)");
            }
            string path = Path.Combine(CityworksMod.Instance.Folder, "picker.png");
            Texture2D tex = File.Exists(path) ? SGModAPI.LoadTexture(path) : null;
            if (tex == null) { CityworksMod.Instance.LogWarning("picker.png missing: the picker shows no icon."); return; }
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            icon = null;
            foreach (Image img in button.GetComponentsInChildren<Image>(true)) if (img.transform != button.transform && img != ring) icon = img;     // the approve tick (a child), if it has one
            if (round != null && icon == null)
            {   // the tick is part of the button's own image: add the glyph on top
                var g = new GameObject("Cityworks glyph", typeof(RectTransform), typeof(Image));
                var grt = (RectTransform)g.transform; grt.SetParent(button.transform, false);
                grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f); grt.sizeDelta = ((RectTransform)button.transform).rect.size * 0.6f;
                icon = g.GetComponent<Image>(); icon.raycastTarget = false;
            }
            if (icon == null) icon = button.GetComponent<Image>();
            icon.sprite = sprite; icon.preserveAspect = true; icon.color = Color.white;
            CityworksMod.Instance.Log($"Picker on {(round == null ? "a zone tile" : "a copy of " + round.name)}, icon {(icon == null ? "nothing" : icon.name)}, at {((RectTransform)button.transform).anchoredPosition}, scale {button.transform.localScale.x:0.00}");
        }

        // The approve sprite without its tick: every ring of pixels takes its typical colour (the tick is the bright minority)
        static (Sprite face, Sprite ring) Plain(Sprite s)
        {
            Rect r = s.textureRect; int w = (int)r.width, h = (int)r.height;
            var rt = RenderTexture.GetTemporary(s.texture.width, s.texture.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(s.texture, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(r.x, r.y, w, h), 0, 0); tex.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            Color[] px = tex.GetPixels(); float cx = (w - 1) / 2f, cy = (h - 1) / 2f;
            int rings = (int)Mathf.Ceil(Mathf.Sqrt(cx * cx + cy * cy)) + 1;
            var byRing = new List<Color>[rings]; for (int i = 0; i < rings; i++) byRing[i] = new List<Color>();
            int Ring(int x, int y) => (int)Mathf.Round(Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)));
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) byRing[Ring(x, y)].Add(px[y * w + x]);
            var plain = new Color[rings];
            for (int i = 0; i < rings; i++)
            {
                var l = byRing[i].OrderBy(c => c.grayscale * c.a).ToList();
                plain[i] = l.Count == 0 ? Color.clear : l[(int)(l.Count * 0.35f)];
            }
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = plain[Ring(x, y)];
            tex.SetPixels(px); tex.Apply(); tex.name = "Cityworks picker face";
            // the outer ring alone (its rings past 85% of the drawn radius), white, for tinting
            int edge = 0; for (int i = 0; i < rings; i++) if (plain[i].a > 0.05f) edge = i;
            var ringPx = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int i = Ring(x, y); ringPx[y * w + x] = i >= edge * 0.85f ? new Color(1f, 1f, 1f, Mathf.Min(1f, plain[i].a * 2f)) : Color.clear; }
            var rtex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Cityworks picker ring" }; rtex.SetPixels(ringPx); rtex.Apply();
            return (Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), s.pixelsPerUnit, 0, SpriteMeshType.FullRect, s.border),
                    Sprite.Create(rtex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), s.pixelsPerUnit, 0, SpriteMeshType.FullRect, s.border));
        }

        static void Toggle() { if (Picking) Stop(); else { Picking = true; Tint(); } }

        public static void Stop() { if (!Picking) return; Picking = false; Tint(); }

        static void Tint() { if (ring != null) ring.enabled = Picking; else if (icon != null) icon.color = Picking ? ColorManager._.lightBlueSG : Color.white; }

        // While picking, the zoning tool's own frame update is skipped (a click must not start a lot)
        public static void Step()
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) { Stop(); return; }
            if (!Input.GetMouseButtonDown(0) || Raycaster.overUI) return;
            LotUnit lot = Raycaster.targetLot;
            Stop();
            Pick(lot);
        }

        public static void Pick(LotUnit lot)
        {
            Stop();
            if (lot?.data == null || lot.rci == RCI.S) return;
            ZoneSettings.Of(lot).Apply(lot.data);
            CityworksMod.Instance.Log($"Picker: lot {lot.data.lotIndex} ({lot.rci}{(Mixed.IsMixed(lot) ? " Mixed" : "")}{(lot.isHouse ? " house" : "")}, {lot.data.xSize}x{lot.data.zSize}, footprint {LotDesigner._.buildingFootprint.value}{(lot.footprint != 0 ? " saved" : " estimated")}, style '{ZoneStyles.brush}')");
        }
    }

    [HarmonyPatch(typeof(LotTool), "Update")]
    static class ZonePickerUpdatePatch
    {
        static bool Prefix()
        {
            if (!ZonePicker.Picking) return true;
            try { ZonePicker.Step(); } catch (Exception e) { CityworksMod.Instance.LogError("Picker: " + e); ZonePicker.Stop(); }
            return false;
        }
    }

    // The same picker in the road and utilities menus: click it, then a road (the road tool takes its type and width), a bus
    // depot or a utility building (its button, with that lot's size and palette)
    internal static class ToolPicker
    {
        public static bool Picking { get; private set; }
        static int pickedFrame = -1;
        static readonly List<(Button b, Image ring)> buttons = new();

        // copies of the zoning picker, in the slot left of each menu's first button
        public static void AddButtons()
        {
            buttons.Clear();
            ToolManager tm = ToolManager._; Button zp = ZonePicker.Button;
            if (tm == null || zp == null) return;
            RectTransform zr = (RectTransform)zp.transform;
            RectTransform zFirst = tm.zoningButtons.Where(z => z != null && z.transform.parent == zp.transform.parent).Select(z => (RectTransform)z.transform).OrderBy(z => z.anchoredPosition.x).FirstOrDefault();
            if (zFirst == null) return;
            foreach (GameObject row in new[] { tm.transportParent, tm.utilityParent })
            {
                if (row == null) continue;
                Transform old = row.transform.Find("Cityworks Picker"); if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
                RectTransform first = row.GetComponentsInChildren<Button>(true).Where(b => b.transform.parent == row.transform && !b.name.StartsWith("Cityworks"))
                    .Select(b => (RectTransform)b.transform).OrderBy(b => b.anchoredPosition.x).FirstOrDefault();
                if (first == null) continue;
                GameObject go = UnityEngine.Object.Instantiate(zp.gameObject, row.transform, false); go.name = "Cityworks Picker";
                var rt = (RectTransform)go.transform; rt.anchoredPosition = zr.anchoredPosition + (first.anchoredPosition - zFirst.anchoredPosition);
                Button b = go.GetComponent<Button>(); b.onClick = new Button.ButtonClickedEvent(); b.onClick.AddListener(Toggle);
                Image ring = go.transform.Find("Cityworks ring")?.GetComponent<Image>(); if (ring != null) ring.enabled = false;
                SGModUIResources.SetTooltip(b, row == tm.transportParent ? "Picker: click a road or depot to build like it (Cityworks)" : "Picker: click a utility to build like it (Cityworks)");
                buttons.Add((b, ring));
            }
        }

        static void Toggle() { Picking = !Picking; Tint(); }
        public static void Stop() { if (!Picking) return; Picking = false; Tint(); }
        static void Tint() { foreach (var (b, ring) in buttons) if (ring != null) ring.enabled = Picking; else if (b != null) b.image.color = Picking ? ColorManager._.lightBlueSG : Color.white; }

        // the tools under the menu skip their frame while picking, and in the frame of the pick (their click is the pick)
        public static bool Blocks => Picking || Time.frameCount == pickedFrame;

        public static void Step()
        {
            if (!Picking) return;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) { Stop(); return; }
            if (!Input.GetMouseButtonDown(0) || Raycaster.overUI) return;
            pickedFrame = Time.frameCount; Stop();
            LotUnit lot = Raycaster.targetLot;
            if (lot?.data != null && lot.rci == RCI.S && Menu((ServiceType)lot.data.service) is (string main, Button b))
            {
                Open(main); b.onClick.Invoke();
                LotDesigner d = LotDesigner._; d.lotWidth.value = lot.data.xSize; d.lotDepth.value = lot.data.zSize; d.colorDropdown.value = lot.data.colors[0].Item1;
                CityworksMod.Instance.Log($"Picker: {(ServiceType)lot.data.service} lot {lot.data.lotIndex}, {lot.data.xSize}x{lot.data.zSize}");
            }
            else if (Raycaster.targetObject is SplineComputer sc && sc.roadData != null)
                PickRoad(sc.roadData);
        }

        // the menu and button that build a service: depots in the road menu, power, water and waste in utilities
        static (string, Button)? Menu(ServiceType s)
        {
            ToolManager tm = ToolManager._;
            foreach (var (main, row) in new[] { ("Road", tm.transportParent), ("Utility", tm.utilityParent) })
                if (row != null && row.transform.Find(s.ToString())?.GetComponent<Button>() is Button b) return (main, b);
            return null;
        }

        static void Open(string main) { if (ToolManager._.openMainTool != main) ToolManager._.SwitchTool(main); }

        public static void PickRoad(RoadData rd)
        {
            RoadMesh rm = rd.RoadMesh();
            Open("Road"); ToolManager._.transportParent.transform.Find("RoadTool")?.GetComponent<Button>()?.onClick.Invoke();
            RoadDesigner des = RoadTool._.roadDesigner;
            Traverse.Create(des).Field("wantedLane").SetValue(rm.laneType); Traverse.Create(des).Field("wantedSidewalk").SetValue(rm.sidewalkType);
            des.UpdateRoadWidth(rd.halfSize * 2);
            if (des.rd.roadMeshIndex != rd.roadMeshIndex)
            {   // two road types alike in lanes and sidewalks (a mod's): take the picked one itself
                des.rd = des.RoadMeshToRoadData(rd.roadMeshIndex, rd.halfSize);
                RoadTool._.roadTypes.LoadRoadType(des.rd, turnOnRoadTool: true);
            }
            CityworksMod.Instance.Log($"Picker: road {rd.halfSize * 2} m, {rm.laneType}/{rm.sidewalkType}, mesh {rd.roadMeshIndex} (got {des.rd.roadMeshIndex})");
        }
    }

    [HarmonyPatch] static class ToolPickerBlockPatch
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] { typeof(RoadTool), typeof(RoadEditor), typeof(TransitTool), typeof(TransitStats), typeof(LotTool) }.Select(t => (System.Reflection.MethodBase)AccessTools.Method(t, "Update")).Where(m => m != null);
        static bool Prefix() => !ToolPicker.Blocks;
    }

    // The game forgets each lot's footprint slider on load (LotUnit.footprint is not saved): Cityworks saves it beside the city
    internal static class LotFootprints
    {
        internal static readonly Dictionary<int, byte> saved = new();
        [Serializable] class Saved { public List<int> lots = new(); public List<byte> footprints = new(); }

        public static void Reset() => saved.Clear();

        public static void Save(string folder)
        {
            var all = new Dictionary<int, byte>();
            foreach (LotUnit lu in LotManager.lots)
            {
                if (lu == null || lu.data == null) continue;
                byte f = lu.footprint != 0 ? lu.footprint : saved.TryGetValue(lu.data.lotIndex, out byte s) ? s : (byte)0;
                if (f != 0) all[lu.data.lotIndex] = f;
            }
            string path = Path.Combine(folder, "lot-footprints.json");
            if (all.Count == 0) { if (File.Exists(path)) File.Delete(path); return; }
            File.WriteAllText(path, JsonUtility.ToJson(new Saved { lots = all.Keys.ToList(), footprints = all.Values.ToList() }));
        }

        public static void Load(string folder)
        {
            string path = Path.Combine(folder, "lot-footprints.json");
            if (!File.Exists(path)) return;
            var s = JsonUtility.FromJson<Saved>(File.ReadAllText(path));
            for (int i = 0; i < s.lots.Count && i < s.footprints.Count; i++) saved[s.lots[i]] = s.footprints[i];
        }
    }
}
