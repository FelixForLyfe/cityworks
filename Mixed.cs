using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Cityworks: Mixed zoning (shops below, homes above). A Mixed lot is a residential lot to the game (residents, taxes,
// demand); Cityworks remembers which lots are Mixed (saved with the city), gives them the styles whose item name starts
// with "Mixed " (and keeps those off plain residential lots), draws their outline green to blue, counts their ground-floor
// shops as local retail for the "retail nearby" score of homes around them, and shows a panel beside the lot's census
// panel with both parts. The shops' staff count as retail jobs in the city totals (commercial demand, unemployment).
namespace Cityworks
{
    internal static class Mixed
    {
        public const int StaffPerShop = 3;                // a 6 m shop unit: owner and two staff
        // The zoning choice: RCI.R for R+C (homes above the shops), RCI.O for C+O (offices above), Off for neither
        public const RCI Off = RCI.S;
        public static RCI brush = Off;
        static bool Kind(LotUnit lot) => lot?.data != null && (lot.rci == RCI.R || lot.rci == RCI.O);
        static readonly HashSet<int> lots = new();
        static readonly AccessTools.FieldRef<LotTool, LotUnit> PreviewLot = AccessTools.FieldRefAccess<LotTool, LotUnit>("lotUnitPreview");
        [Serializable] class Saved { public List<int> lots = new(); }

        public static void Reset() { brush = Off; lots.Clear(); buttons.Clear(); selector = null; panel = null; }
        public static void Forget(int lotIndex) => lots.Remove(lotIndex);
        public static void Tag(LotUnit lot, bool force = false) { if (Kind(lot) && (force || brush == lot.rci)) lots.Add(lot.data.lotIndex); }
        public static int Count => lots.Count;

        public static bool IsPreview(LotUnit lot) => LotTool._ != null && lot != null && lot == PreviewLot(LotTool._);
        public static bool IsMixed(LotUnit lot)
        {
            if (!Kind(lot)) return false;
            return IsPreview(lot) ? brush == lot.rci : lots.Contains(lot.data.lotIndex);
        }

        public static bool IsMixedStyle(Set s) => s != null && !string.IsNullOrEmpty(s.contentID) && s.name.IndexOf("/ Mixed ", StringComparison.Ordinal) > 0;

        // the lot is drawn in a Mixed style, however it got it (a style picker too): its shop rows belong on the ground floor
        public static bool HasMixedStyle(LotUnit lot)
        {
            Set[] sets = lot?.data?.set == null ? null : Assets._.GetBuildingSets(lot)?.lod0Sets;
            return sets != null && lot.data.set[0] < sets.Length && IsMixedStyle(sets[lot.data.set[0]]);
        }

        // Which styles of the family a lot may use, or null when no rule applies (no Mixed styles here, not a home or office)
        public static bool[] Allowed(LotUnit lot, Set[] sets)
        {
            if (!Kind(lot) || sets == null) return null;
            bool mixed = IsMixed(lot);
            bool[] ok = sets.Select(s => s != null && IsMixedStyle(s) == mixed).ToArray();
            return ok.Any(b => b) && !ok.All(b => b) ? ok : null;
        }

        // Ground-floor shop units: the lot's building tiles (each 6 m cell has a shop front on the ground row)
        public static int ShopUnits(LotUnit lot)
        {
            if (lot?.data?.grid == null) return 0;
            int n = 0;
            for (int i = 0; i < lot.data.xSize; i++)
                for (int j = 0; j < lot.data.zSize; j++)
                    if (lot.data.grid[i, j].exists && lot.data.grid[i, j].type == 0) n++;
            return n;
        }

        public static bool Open(LotUnit lot) => lot.data.state == LotState.Built;
        public static int Staff(LotUnit lot) => Open(lot) ? ShopUnits(lot) * StaffPerShop : 0;

        public static int Added, Passes;                  // staff added to the city totals in the last pass, and passes seen
        public static int Hired;                          // unemployed residents the Mixed shops took on in the last pass

        // After each simulation pass the game has fresh totals: add the Mixed shops to them. Their staff are retail jobs
        // (basic retail for low and middle class lots, advanced for upper), so they take from commercial demand, and they
        // hire from the city's unemployed. A job can't be filed on the lot itself (an R lot's household array holds its
        // residents), so the jobs count in the city totals only. Also the per-cell shop workers for "retail nearby".
        public static void AddRetail()
        {
            if (lots.Count == 0) { Hired = 0; return; }
            float[] cells = LotManager.retailWorkerCells;
            int basic = 0, advanced = 0;
            foreach (int i in lots)
            {
                LotUnit lot = i >= 0 && i < LotManager.lots.Length ? LotManager.lots[i] : null;
                if (!Kind(lot)) continue;
                int staff = Staff(lot); if (staff == 0) continue;
                if (lot.estate == EstateType.UC || lot.estate == EstateType.AO) advanced += staff; else basic += staff;
                if (cells != null) cells[LotManager.RetailCellCoord(lot.data.center.x) + LotManager.RetailCellCoord(lot.data.center.z) * 128] += staff;
            }
            World w = World._;
            if (w?.estateManager == null) return;
            w.estateManager.Get(EstateType.BR).population += basic;
            w.estateManager.Get(EstateType.AR).population += advanced;
            w.businessJobs += basic + advanced; Added = basic + advanced; Passes++;
            Hired = Math.Min(Math.Max(0, w.unemployedWorkforce), basic + advanced);
            w.unemployedWorkforce -= Hired;
            w.businessWorkers += Hired;
        }

        public static void Save(string folder)
        {
            string path = Path.Combine(folder, "mixed-lots.json");
            if (lots.Count == 0) { if (File.Exists(path)) File.Delete(path); return; }
            File.WriteAllText(path, JsonUtility.ToJson(new Saved { lots = lots.ToList() }));
        }

        public static void Load(string folder)
        {
            string path = Path.Combine(folder, "mixed-lots.json");
            if (!File.Exists(path)) return;
            foreach (int i in JsonUtility.FromJson<Saved>(File.ReadAllText(path)).lots) lots.Add(i);
        }

        // R+C: green to blue; C+O: blue to purple (the game's colours for the two zones each mixes)
        public static void Outline(LineRenderer line, RCI kind)
        {
            if (line == null) return;
            line.startColor = kind == RCI.O ? ColorManager._.lightBlueSG : ColorManager._.lightGreenSG;
            line.endColor = kind == RCI.O ? ColorManager._.lightPurpleSG : ColorManager._.lightBlueSG;
        }

        // ------------------------------------------------------------------ the Mixed buttons beside R C O I
        static readonly Dictionary<RCI, Button> buttons = new();          // R: R+C (homes above), O: C+O (offices above)
        static readonly Dictionary<RCI, Button> zoneButtons = new();      // the game's own R C O I buttons
        static ButtonUtils selector;                      // the yellow frame: each zone button slides it over itself (TweenSelectorTo)
        static RCI clicking = Off;
        public static Button Of(RCI kind) => buttons.TryGetValue(kind, out Button b) ? b : null;

        static int RciArgument(Button b)
        {
            for (int k = 0; k < b.onClick.GetPersistentEventCount(); k++)
            {
                if (b.onClick.GetPersistentMethodName(k) != nameof(LotDesigner.ApplyRCIPreset)) continue;
                var calls = Traverse.Create(b.onClick).Field("m_PersistentCalls").Field("m_Calls").GetValue<IList>();
                if (calls == null || k >= calls.Count) return -1;
                return Traverse.Create(calls[k]).Field("m_Arguments").Field("m_IntArgument").GetValue<int>();
            }
            return -1;
        }

        // A copy of a zone button, n steps past the last one (its own listener only: the game's persistent calls stay behind)
        public static Button CloneZoneButton(Button src, string name, int n, UnityAction onClick, string tooltip, string label, Button half = null)
        {
            Transform old = src.transform.parent.Find(name);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            Button last = zoneButtons.Values.OrderBy(b => b.transform.GetSiblingIndex()).Last();
            GameObject go = UnityEngine.Object.Instantiate(src.gameObject, src.transform.parent, false);
            go.name = name;
            Button button = go.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(onClick);
            go.transform.SetSiblingIndex(last.transform.GetSiblingIndex() + n);
            if (go.transform.parent.GetComponent<LayoutGroup>() == null && zoneButtons.TryGetValue(RCI.R, out Button r) && zoneButtons.TryGetValue(RCI.C, out Button c))
            {   // no layout: n steps of R-to-C past the last button
                Vector2 step = ((RectTransform)c.transform).anchoredPosition - ((RectTransform)r.transform).anchoredPosition;
                ((RectTransform)go.transform).anchoredPosition = ((RectTransform)last.transform).anchoredPosition + step * n;
            }
            var text = go.GetComponentInChildren<TextMeshProUGUI>(true);
            if (text != null) text.text = label;
            // a Mixed zone's icon: the right half is the other zone's tile (R+C: R then C), cut by the game's own fill
            if (half != null && half.GetComponent<Image>() is Image hi && go.GetComponent<Image>() is Image own)
            {
                var h = new GameObject("Cityworks half", typeof(RectTransform), typeof(Image));
                var rt = (RectTransform)h.transform; rt.SetParent(go.transform, false);
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
                var img = h.GetComponent<Image>();
                img.sprite = hi.sprite; img.preserveAspect = own.preserveAspect; img.raycastTarget = false;
                img.type = Image.Type.Filled; img.fillMethod = Image.FillMethod.Horizontal; img.fillOrigin = (int)Image.OriginHorizontal.Right; img.fillAmount = 0.5f;
            }
            SGModUIResources.SetTooltip(button, tooltip);
            return button;
        }

        public static void AddButton()
        {
            LotDesigner designer = LotDesigner._;
            if (designer == null) { CityworksMod.Instance.LogWarning("Zoning panel not found: no Mixed buttons."); return; }
            zoneButtons.Clear(); buttons.Clear();
            foreach (Button b in Resources.FindObjectsOfTypeAll<Button>())      // the zone buttons sit outside the designer's own hierarchy
            {
                if (!b.gameObject.scene.IsValid() || b.name.StartsWith("Cityworks")) continue;
                int a = RciArgument(b);
                if (a >= 0 && !zoneButtons.ContainsKey((RCI)a)) zoneButtons[(RCI)a] = b;
            }
            if (!zoneButtons.TryGetValue(RCI.R, out Button rButton)) { CityworksMod.Instance.LogWarning("Residential zone button not found: no Mixed buttons."); return; }
            // the scene wires each zone button to ButtonUtils.TweenSelectorTo(itself), which moves the yellow frame; a clone loses that
            selector = null;
            for (int k = 0; k < rButton.onClick.GetPersistentEventCount(); k++)
                if (rButton.onClick.GetPersistentMethodName(k) == nameof(ButtonUtils.TweenSelectorTo)) selector = rButton.onClick.GetPersistentTarget(k) as ButtonUtils;
            if (selector == null) CityworksMod.Instance.LogWarning("Zone selection frame not found: the Mixed buttons show no yellow frame.");
            zoneButtons.TryGetValue(RCI.C, out Button cButton);
            buttons[RCI.R] = CloneZoneButton(rButton, "Cityworks Mixed", 1, () => Click(RCI.R), "Mixed: shops on the ground floor, homes above (Cityworks)", "R+C", cButton);
            if (cButton != null && zoneButtons.TryGetValue(RCI.O, out Button oButton))
                buttons[RCI.O] = CloneZoneButton(cButton, "Cityworks Mixed Offices", 2, () => Click(RCI.O), "Mixed: shops on the ground floor, offices above (Cityworks)", "C+O", oButton);
            ZonePicker.AddButton(rButton, buttons.Count + 1);
            try { ToolPicker.AddButtons(); } catch (Exception e) { CityworksMod.Instance.LogError("Road and utility pickers: " + e); }
            CityworksMod.Instance.Log("Mixed buttons beside " + string.Join(", ", zoneButtons.OrderBy(kv => kv.Key).Select(kv => kv.Key + "@" + ((RectTransform)kv.Value.transform).anchoredPosition)) + "; parent " + rButton.transform.parent.name);
            Tint();
        }

        public static void Click(RCI kind)
        {
            clicking = kind;
            try { LotDesigner._.ApplyRCIPreset((int)kind); }
            finally { clicking = Off; }
            Button b = Of(kind); if (b == null) return;
            if (selector != null) selector.TweenSelectorTo(b.gameObject);
            ToolManager._?.SaveLastZoningButton(b);     // reopening the zoning tool comes back to this Mixed
        }

        // ApplyRCIPreset ran: from a Mixed button it is that Mixed, from any other zone button it is not
        public static void AfterPreset() { brush = clicking; Tint(); }

        // the yellow frame marks the choice, as on the game's own zone buttons: icons keep their colours
        public static void Tint()
        {
            foreach (var b in buttons.Values) if (b != null && b.GetComponent<Image>() is Image img) img.color = Color.white;
        }

        // ------------------------------------------------------------------ the Mixed panel beside the census panel
        static RectTransform panel;
        static TextMeshProUGUI homesText, shopsText, upperTitle;
        const float W = 520f, R = 48f;

        public static void UpdatePanel()
        {
            Census census = Census._;
            if (census == null) return;
            LotUnit lot = census.gameObject.activeInHierarchy ? census.GetCurrentCensusLot() : null;
            bool show = lot != null && IsMixed(lot);
            if (panel == null)
            {
                if (!show) return;
                Build(census);
            }
            if (panel.gameObject.activeSelf != show) panel.gameObject.SetActive(show);
            if (!show) return;
            int units = ShopUnits(lot), staff = Staff(lot);
            bool offices = lot.rci == RCI.O;
            upperTitle.text = offices ? "<color=#" + ColorUtility.ToHtmlStringRGB(ColorManager._.lightPurpleSG) + ">Offices above</color>" : SGModUIResources.Green + "Homes above</color>";
            if (offices) homesText.text = $"Office jobs{Col}{lot.data.jobs:N0}\nWorkers{Col}{lot.data.workers:N0}\nUpper floors{Col}{Math.Max(0, lot.data.floorsReal - 1)}";
            else
            {
                int households = lot.data.households?.Count(h => h.members > 0) ?? 0;
                homesText.text = $"Residents{Col}{lot.data.residents:N0}\nHouseholds{Col}{households:N0}\nUpper floors{Col}{Math.Max(0, lot.data.floorsReal - 1)}";
            }
            shopsText.text = $"Shop units{Col}{units:N0}\nShop staff{Col}{staff:N0}" +
                             (Open(lot) ? "" : $"\n{SGModUIResources.Grey}Opens when the building is finished</color>");
        }

        const string Col = "<pos=58%>";                   // the value column (tabs stop at font-dependent places)

        static void Build(Census census)
        {
            var ui = SGModUIResources._;
            var host = (RectTransform)census.transform;
            // the census draws past its own rect (the round gauges): start right of everything it shows
            float right = host.rect.xMax; var c = new Vector3[4];
            foreach (var g in host.GetComponentsInChildren<UnityEngine.UI.Graphic>())
            {
                if (g.color.a < 0.05f || g.rectTransform.rect.width > 1400f) continue;
                g.rectTransform.GetWorldCorners(c);
                foreach (Vector3 p in c) right = Mathf.Max(right, host.InverseTransformPoint(p).x);
            }
            panel = ui.CreatePanel(host, right - host.rect.xMin + 12f, 0f, W, 10 * R + 48f, main: true);
            panel.name = "Cityworks Mixed panel";
            float y = 24f;
            ui.CreateLabel(panel, "Mixed use", 24f, y, W - 48f, 56f, SGModUIResources.TitleSize); y += 64f;
            upperTitle = ui.CreateLabel(panel, SGModUIResources.Green + "Homes above</color>", 24f, y, W - 48f, R); y += R;
            homesText = ui.CreateLabel(panel, "", 48f, y, W - 72f, 3 * R, 26f, TextAlignmentOptions.TopLeft, wrap: true); y += 3 * R + 8f;
            ui.CreateLabel(panel, "<color=#" + ColorUtility.ToHtmlStringRGB(ColorManager._.lightBlueSG) + ">Shops below</color>", 24f, y, W - 48f, R); y += R;
            shopsText = ui.CreateLabel(panel, "", 48f, y, W - 72f, 3 * R, 26f, TextAlignmentOptions.TopLeft, wrap: true); y += 2 * R + 8f;
            ui.CreateLabel(panel, SGModUIResources.Grey + "The shops are retail jobs: they meet commercial demand and hire the city's unemployed. They add to \"retail nearby\" for homes within 600 m.</color>",
                           24f, y, W - 48f, 2 * R, 22f, TextAlignmentOptions.TopLeft, wrap: true);
        }

        public class Ticker : MonoBehaviour
        {
            int frame;
            void Update()
            {
                if (++frame % 15 != 0) return;
                try { UpdatePanel(); } catch (Exception e) { CityworksMod.Instance.LogError("Mixed panel: " + e); enabled = false; }
            }
        }
    }

    // Shop fronts only on the street. A block's street wall is its canonical -X at rotation 2, -Y at 3, +X at 0 and +Y
    // at 1 (the street is the lot's grid z-1). The pack's Mixed rows carry the shop front on one wall each: row 0 on -X,
    // row 2 on -Y (an H's +X), row 3 on a U's +Y, row 1 on none; rows 4-5 are the flats above. So a Mixed lot's
    // street-level block takes the row of its street wall, and no upper floor takes rows 0-3. A house's entrance tile
    // keeps the game's 4/5 (its door and shop front face the street).
    [HarmonyPatch(typeof(LotBuilding), nameof(LotBuilding.GetSubSet))]
    static class MixedStreetSidePatch
    {
        static readonly string[] StreetSide = { "+X", "+Y", "-X", "-Y" };      // by rotationY
        static bool Has(Shape shape, string side)
        {
            switch (shape)
            {
                case Shape.I: return side == "-X";
                case Shape.H: return side == "-X" || side == "+X";
                case Shape.U: return side != "+X";
                case Shape.L: return side == "-X" || side == "-Y";
                default: return false;
            }
        }
        static void Postfix(LotUnit lu, int floorBLOCK, BlockData bd, ref byte __result)
        {
            if (!Mixed.IsMixed(lu) && !Mixed.HasMixedStyle(lu)) return;
            if (lu.isHouse) { if (__result >= 4) return; }
            else if (floorBLOCK != 0) { if (__result < 4) __result = (byte)(4 + __result % 2); return; }   // roof blocks too: theirs carry the row's walls
            string side = StreetSide[bd.rotationY & 3];
            if (!Has((Shape)bd.shape, side)) __result = 1;
            else __result = (byte)(side == "-X" ? 0 : side == "+Y" && (Shape)bd.shape == Shape.U ? 3 : 2);
        }
    }

    [HarmonyPatch(typeof(LotDesigner), nameof(LotDesigner.ApplyRCIPreset))]
    static class ApplyRciPresetPatch
    {
        static void Postfix() { try { Mixed.AfterPreset(); } catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); } }
    }

    [HarmonyPatch(typeof(LotDesigner), nameof(LotDesigner.ApplyServicePreset))]
    static class ApplyServicePresetPatch
    {
        static void Postfix() { Mixed.brush = Mixed.Off; try { Mixed.Tint(); } catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); } }
    }

    [HarmonyPatch(typeof(LotUnit), nameof(LotUnit.DrawBorderLine))]
    static class DrawBorderLinePatch
    {
        static void Postfix(LotUnit __instance) { try { if (Mixed.IsMixed(__instance)) Mixed.Outline(__instance.lineRenderer, __instance.rci); } catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); } }
    }

    // The zoning tool's preview outline
    [HarmonyPatch(typeof(LotTool), nameof(LotTool.BuildLot))]
    static class BuildLotPatch
    {
        static readonly AccessTools.FieldRef<LotTool, LineRenderer> Line = AccessTools.FieldRefAccess<LotTool, LineRenderer>("lineRenderer");
        static void Postfix(LotTool __instance)
        {
            try { if (Mixed.brush != Mixed.Off && LotDesigner._ != null && LotDesigner._.selectedRCI == Mixed.brush) Mixed.Outline(Line(__instance), Mixed.brush); }
            catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); }
        }
    }
}

namespace Cityworks
{
    // Mixed lots show no game brand signs: their shop fronts carry Cityworks' own (Signage.cs), and C+O offices would
    // otherwise hang office signs on the shop sign spots
    // A lot type without a sign brand (waterworks, power, waste) on a building with sign spots (a content pack's): the game
    // asks for a sign of no brand and the build stops there, before the lot's trees are planted. No brand: no sign.
    [HarmonyPatch(typeof(PropsLibrary), nameof(PropsLibrary.GetSign))]
    static class NoBrandNoSignPatch
    {
        static bool Prefix(BrandSet set, ref GameObject __result) { if (set != null) return true; __result = null; return false; }
    }

    [HarmonyPatch(typeof(LotProping), "BlockShowsSigns")]
    static class MixedNoGameSignsPatch
    {
        static void Postfix(LotUnit lu, ref bool __result) { if (__result && Mixed.IsMixed(lu)) __result = false; }
    }

    // C+O lots are built from the Mixed homes' walls, whose facade and balcony spots are sized for home props (the game has
    // none of some sizes for offices, and would put a cardboard box there): on them those come from the homes of that class
    [HarmonyPatch(typeof(PropsLibrary), nameof(PropsLibrary.GetRandom))]
    static class MixedOfficePropsPatch
    {
        public static int Remapped;
        static void Prefix(ref EstateType estate, PropType propType)
        {
            if (propType != PropType.Facade && propType != PropType.Balcony) return;
            LotUnit lu = ThemeLotTreesPatch.Current;
            if (lu == null || lu.rci != RCI.O || !Mixed.IsMixed(lu)) return;
            estate = estate == EstateType.AO ? EstateType.UC : EstateType.MC; Remapped++;
        }
    }

    // The building panel's title names the estate ("Low Income Residential"): on a Mixed lot say so
    [HarmonyPatch(typeof(Census), "UpdateData")]
    static class MixedCensusTitlePatch
    {
        static void Postfix(Census __instance)
        {
            try
            {
                LotUnit lot = __instance.GetCurrentCensusLot();
                if (lot == null || !Mixed.IsMixed(lot) || __instance.estateLabel == null) return;
                string t = __instance.estateLabel.text ?? "";
                // the swap reads well in English only; other languages get the word appended
                __instance.estateLabel.text = t.Contains("Residential") ? t.Replace("Residential", "Mixed Use") : t + " (Mixed Use)";
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Mixed title: " + e); }
        }
    }
}
