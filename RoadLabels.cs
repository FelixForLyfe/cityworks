using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Street names over the roads, in the game's own UI font: labels on the game's UI canvas (behind its panels), pinned
// to points along each street and turned to run along the road on screen. One every 350 m, at least one per street.
// They show only while the camera looks down on the city (a map view), never in a street-level shot. With no tool open,
// a click on a road opens a box to rename its street (empty: the automatic name again).
namespace Cityworks
{
    internal class RoadLabels : MonoBehaviour
    {
        const float Spacing = 350f, Near = 40f, Far = 2600f, FadeFrom = 1900f, TopDown = 30f, TopDownFade = 40f;   // Degrees from straight down

        class Label { public RectTransform rt; public TextMeshProUGUI text, shadow; public Vector3 pos, fwd; }

        static RoadLabels instance;
        static bool hidden;
        readonly List<Label> labels = new();
        RectTransform area;
        Canvas canvas;

        public static bool Visible
        {
            get => !hidden;
            set { hidden = !value; if (instance != null) instance.area.gameObject.SetActive(value); }
        }

        public static void Rebuild()
        {
            if (instance == null && !Create()) return;
            instance.Fill();
        }

        public static void Reset() { if (instance != null) Destroy(instance.gameObject); instance = null; }

        static bool Create()
        {
            LotDesigner designer = LotDesigner._;
            Canvas c = designer != null ? designer.GetComponentInParent<Canvas>() : null;
            if (c == null) { CityworksMod.Instance.LogWarning("No game canvas found: no street names."); return false; }
            c = c.rootCanvas;
            var go = new GameObject("Cityworks street names", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(c.transform, false);
            rt.SetAsFirstSibling();                                  // Under every panel of the game
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            instance = go.AddComponent<RoadLabels>();
            instance.area = rt; instance.canvas = c;
            go.SetActive(!hidden);
            return true;
        }

        void Fill()
        {
            foreach (Label l in labels) if (l.rt != null) Destroy(l.rt.gameObject);
            labels.Clear();
            TextMeshProUGUI font = LotDesigner._.GetComponentInChildren<TextMeshProUGUI>(true);
            if (font == null) return;
            foreach (Streets.Street st in Streets.all)
            {
                if (st.length < 30f) continue;
                int n = Mathf.Max(1, Mathf.FloorToInt(st.length / Spacing));
                for (int i = 0; i < n; i++)
                {
                    var (pos, fwd) = Streets.At(st, st.length * (i + 0.5f) / n);
                    fwd.y = 0; if (fwd.sqrMagnitude < 1e-6f) continue;
                    labels.Add(Make(st.name, pos + Vector3.up * 0.5f, fwd.normalized, font));
                }
            }
        }

        Label Make(string name, Vector3 pos, Vector3 fwd, TextMeshProUGUI font)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform; rt.SetParent(area, false);
            rt.sizeDelta = new Vector2(600, 60);
            TextMeshProUGUI Text(Transform parent, Color colour, Vector2 offset)
            {
                var t = new GameObject("Text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
                t.rectTransform.SetParent(parent, false);
                t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one;
                t.rectTransform.offsetMin = offset; t.rectTransform.offsetMax = offset;
                t.font = font.font; t.fontSharedMaterial = font.fontSharedMaterial;
                t.fontSize = 30; t.color = colour; t.alignment = TextAlignmentOptions.Center;
                t.enableWordWrapping = false; t.raycastTarget = false; t.text = name;
                return t;
            }
            var label = new Label { rt = rt, pos = pos, fwd = fwd };
            label.shadow = Text(rt, new Color(0, 0, 0, 0.6f), new Vector2(2, -2));     // A soft drop shadow, for light roads
            label.text = Text(rt, Color.white, Vector2.zero);
            go.SetActive(false);
            return label;
        }

        void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Camera uiCam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector3 eye = cam.transform.position;
            float tilt = Vector3.Angle(cam.transform.forward, Vector3.down);
            float view = Mathf.Clamp01((TopDownFade - tilt) / (TopDownFade - TopDown));
            foreach (Label l in labels)
            {
                float dist = Vector3.Distance(eye, l.pos);
                Vector3 s0 = cam.WorldToScreenPoint(l.pos);
                bool show = view > 0 && dist > Near && dist < Far && s0.z > 0;
                if (show)
                {
                    Vector3 s1 = cam.WorldToScreenPoint(l.pos + l.fwd * 10f);
                    float angle = Mathf.Atan2(s1.y - s0.y, s1.x - s0.x) * Mathf.Rad2Deg;
                    if (angle > 90f) angle -= 180f; else if (angle < -90f) angle += 180f;    // Never upside down
                    show = RectTransformUtility.ScreenPointToLocalPointInRectangle(area, s0, uiCam, out Vector2 local);
                    if (show)
                    {
                        l.rt.localPosition = local;
                        l.rt.localRotation = Quaternion.Euler(0, 0, angle);
                        float k = Mathf.Clamp(700f / dist, 0.5f, 1.1f);
                        l.rt.localScale = new Vector3(k, k, 1);
                        float a = view * (dist > FadeFrom ? 1f - (dist - FadeFrom) / (Far - FadeFrom) : 1f);
                        l.text.alpha = a; l.shadow.alpha = 0.6f * a;
                    }
                }
                if (l.rt.gameObject.activeSelf != show) l.rt.gameObject.SetActive(show);
            }
        }

        // ------------------------------------------------------------------ click a road to rename its street
        Vector3 pressedAt; bool pressed;
        static RectTransform renameBox;

        void Update()
        {
            try
            {
                SGInput input = SGInput._;
                if (renameBox != null || input.Typing()) { pressed = false; return; }
                if (input.GetActionDown(PlayerInputAction.PrimaryAction)) { pressed = !Raycaster.overUI; pressedAt = Input.mousePosition; }
                if (!pressed || !input.GetActionUp(PlayerInputAction.PrimaryAction)) return;
                pressed = false;
                if ((Input.mousePosition - pressedAt).sqrMagnitude > 64f) return;                 // A drag turned the camera
                if (ToolManager._ == null || !ToolManager._.AllToolsDisabled() || Raycaster.overUI) return;
                if (!(Raycaster.targetObject is SplineComputer road)) return;
                Streets.Street st = Streets.Of(Array.IndexOf(RoadManager.allRoads, road));
                if (st != null) OpenRename(st);
            }
            catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); }
        }

        void OpenRename(Streets.Street st)
        {
            var ui = SGModUIResources._;
            CloseRename();
            renameBox = SGModUIResources.CreateContainer(canvas.transform, "Cityworks rename street", 0, 0, 0, 0);
            SGModUIResources.Stretch(renameBox);
            renameBox.gameObject.AddComponent<Image>().color = Color.clear;                // A click beside the box closes it
            renameBox.gameObject.AddComponent<Button>().onClick.AddListener(CloseRename);
            renameBox.SetAsLastSibling();
            const float W = 640f, R = SGModUIResources.RowHeight;
            RectTransform panel = ui.CreatePanel(renameBox, 0, 0, W, 2 * R + 24);
            ui.CreateLabel(panel, "Street name (empty: automatic)", 16, 8, W - 32, R);
            TMP_InputField field = ui.CreateInput(panel, st.name, 16, R + 8, W - 32, R - 8, TMP_InputField.ContentType.Standard, null);
            field.characterLimit = 40;
            field.onSubmit.AddListener(text => { CityworksMod.Rename(st, text); CloseRename(); });
            // At the cursor, kept on screen
            Vector3 at = Input.mousePosition; float k = canvas.scaleFactor;
            at.x = Mathf.Min(at.x, Screen.width - W * k); at.y = Mathf.Max(at.y, (2 * R + 24) * k);
            panel.position = at;
            field.Select(); field.ActivateInputField();
        }

        static void CloseRename()
        {
            if (renameBox != null) Destroy(renameBox.gameObject);
            renameBox = null;
        }
    }
}
