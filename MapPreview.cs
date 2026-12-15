using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace Cityworks
{
    // The new-map panel's coloured map (bottom left). The game paints it from its own draft heights in fixed colours; with a
    // map theme it takes the theme's ground colours, and once the map is made it is painted again from the finished ground,
    // so dunes, mesas and fjords show on it.
    internal static class MapPreview
    {
        static readonly MethodInfo Paint = AccessTools.Method(typeof(TerrainGenerator), "PaintPreview");
        static readonly FieldInfo Colored = AccessTools.Field(typeof(TerrainGenerator), "coloredPreview");
        static readonly FieldInfo Heights = AccessTools.Field(typeof(TerrainGenerator), "previewHeights");
        static readonly FieldInfo Sea = AccessTools.Field(typeof(TerrainGenerator), "previewSea");
        static readonly FieldInfo Pixels = AccessTools.Field(typeof(TerrainGenerator), "heightmapPixels");
        static Vector3[] lastSources = Array.Empty<Vector3>();
        static Color? vanillaSand, vanillaForest; static float? vanillaTrees;

        // The game's land colours from the shore up (keys at sea, +20 %, +40 %, +60 %, top of the range) and the ground layer each stands for
        static readonly (Color c, string layer)[] Land =
        {
            (new Color(0.25f, 0.59f, 0.43f), "WildGrass"), (new Color(1f, 0.8f, 0.52f), "DirtLayer"), (new Color(0.59f, 0.43f, 0.25f), "Gravel"),
            (new Color(0.79f, 0.74f, 0.68f), "Cliffs"), (Color.white, "Cliffs"),
        };

        // A layer's colour on screen: its texture's average times its tint (the shader caps the tint at 1)
        static readonly Dictionary<Texture, Color> avg = new();
        static Color Average(Texture t)
        {
            if (t == null) return Color.gray;
            if (avg.TryGetValue(t, out Color c)) return c;
            var rt = RenderTexture.GetTemporary(32, 32, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(t, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(32, 32, TextureFormat.RGBA32, false); tex.ReadPixels(new Rect(0, 0, 32, 32), 0, 0); tex.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            Color s = Color.black; foreach (Color p in tex.GetPixels()) s += p; UnityEngine.Object.Destroy(tex);
            return avg[t] = s / 1024f;
        }
        static Color Shown(TerrainLayer l, Texture diffuse, Vector4 max) =>
            l == null ? Color.gray : Average(diffuse) * new Color(Mathf.Min(1f, max.x), Mathf.Min(1f, max.y), Mathf.Min(1f, max.z));

        // The theme's version of a key: the theme's hue and saturation (a little stronger, as a map), the game's brightness.
        // Layers the theme leaves alone keep the game's colour.
        static Color Themed(Color key, string layer, Dictionary<string, (Color now, Color was)> layers)
        {
            if (!layers.TryGetValue(layer, out var l)) return key;
            float change = Mathf.Abs(l.now.r - l.was.r) + Mathf.Abs(l.now.g - l.was.g) + Mathf.Abs(l.now.b - l.was.b);
            if (change < 0.04f) return key;
            Color.RGBToHSV(l.now, out float nh, out float ns, out float nv); Color.RGBToHSV(l.was, out float wh, out float ws, out float wv);
            Color.RGBToHSV(key, out float kh, out float ks, out float kv);
            // a small change (a tint) nudges the game's map colour the same way; a new ground (sand for grass) takes its own hue
            float w = Mathf.Clamp01((change - 0.04f) / 0.3f), dh = Mathf.DeltaAngle(wh * 360f, nh * 360f) / 360f;
            float h = Mathf.Repeat(Mathf.LerpAngle((kh + dh) * 360f, nh * 360f, w) / 360f, 1f);
            float s = Mathf.Lerp(Mathf.Clamp01(ks * ns / Mathf.Max(0.05f, ws)), Mathf.Clamp(ns, 0.22f, 0.5f), w);
            float v = Mathf.Clamp(kv * nv / Mathf.Max(0.05f, wv), 0.3f, 0.95f);
            return Color.HSVToRGB(h, s, v);
        }

        // Read on the main thread when a theme's look is applied (the averaging uses the GPU); the painter runs on a worker
        static Dictionary<string, (Color now, Color was)> layerColours = new();
        internal static void UpdateColours()
        {
            try
            {
                layerColours = LayerColours();
                if (layerColours.Count > 0) CwLog.Info("map preview ground: " + string.Join(", ", layerColours.Select(kv => $"{kv.Key} {Hex(kv.Value.was)}->{Hex(kv.Value.now)}")));
            }
            catch (Exception e) { CwLog.Error("map preview colours", e); }
        }
        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
        static Dictionary<string, (Color now, Color was)> LayerColours()
        {
            var r = new Dictionary<string, (Color, Color)>();
            if (MapTheme.Theme == null) return r;
            TerrainLayer[] layers = TerrainManager._?.terrainArray?.FirstOrDefault()?.terrainData.terrainLayers;
            foreach (TerrainLayer l in layers ?? new TerrainLayer[0])
                if (l != null && MapTheme.OriginalLook(l, out Texture d, out Vector4 m)) r[l.name] = (Shown(l, l.diffuseTexture, l.diffuseRemapMax), Shown(l, d, m));
            return r;
        }

        static Color C(float[] v, Color fallback) => v != null && v.Length >= 3 ? new Color(v[0], v[1], v[2]) : fallback;

        // The colour table PaintPreview reads, built as the game builds it, with the theme's keys: its own mapColors, else made from its ground
        static Color[] Table(float seaLevel, Dictionary<string, (Color now, Color was)> layers, MapTheme.MapColors mc = null)
        {
            float a = seaLevel / 1500f, b = (1000f - seaLevel) / 1500f;
            var land = new Gradient(); var deep = new Gradient();
            Color[] keys = Land.Select(k => Themed(k.c, k.layer, layers)).ToArray();
            if (mc != null) keys = new[] { C(mc.low, keys[0]), C(mc.hills, keys[1]), C(mc.high, keys[2]), C(mc.rock, keys[3]), C(mc.peak, keys[4]) };
            land.SetKeys(keys.Select((c, i) => new GradientColorKey(c, a + i * 0.2f * b)).ToArray(), new[] { new GradientAlphaKey(1f, 1f) });
            deep.SetKeys(new[] { new GradientColorKey(new Color(0.23f, 0.425f, 0.47f), a - 2f / 15f), new GradientColorKey(new Color(0.36f, 0.67f, 0.74f), a) }, new[] { new GradientAlphaKey(1f, 1f) });
            var t = new Color[4096];
            for (int i = 0; i < t.Length; i++) { float v = (i + 0.5f) / t.Length; t[i] = v <= a ? deep.Evaluate(v) : land.Evaluate(v); }
            return t;
        }

        static void Prepare(TerrainGenerator g, float seaLevel, ref Color[] table)
        {
            vanillaSand ??= g.sandColour; vanillaForest ??= g.forestColour; vanillaTrees ??= g.forestPixels;
            var layers = layerColours; MapTheme.MapColors mc = MapTheme.Theme?.mapColors;
            g.sandColour = C(mc?.sand, Themed(vanillaSand.Value, "Sand", layers));
            g.forestColour = C(mc?.forest, vanillaForest.Value);
            g.forestPixels = vanillaTrees.Value * Mathf.Clamp01(mc?.trees ?? 1f);
            if (layers.Count > 0 || mc != null) table = Table(seaLevel, layers, mc);
        }

        [HarmonyPatch(typeof(TerrainGenerator), "PaintPreview")]
        static class PaintHook
        {
            static void Prefix(TerrainGenerator __instance, float sea, ref Color[] table, Vector3[] sources)
            {
                lastSources = sources ?? Array.Empty<Vector3>();
                try { Prepare(__instance, sea, ref table); } catch (Exception e) { CwLog.Error("map preview colours", e); }
            }
        }

        // Once the finished heights go into the terrain: paint the map again from them
        [HarmonyPatch(typeof(TerrainGenerator), "ApplyHeightmapPixels")]
        static class FinishedHook
        {
            static void Prefix(TerrainGenerator __instance)
            {
                if (Pixels.GetValue(__instance) is not ushort[] px || px.Length != 8193 * 8193) return;
                var h = new float[512 * 512];
                Parallel.For(0, 512, k =>   // preview row k runs south to north; pixel rows run north to south
                {
                    for (int x = 0; x < 512; x++)
                    {
                        float s = 0f;
                        for (int dz = 0; dz < 16; dz += 4) for (int dx = 0; dx < 16; dx += 4) s += px[(8192 - k * 16 - dz) * 8193 + x * 16 + dx];
                        h[k * 512 + x] = s / 16f / 65535f * 1500f;
                    }
                });
                Heights.SetValue(__instance, h); Sea.SetValue(__instance, (float)FloraMatrix.oceanLevel);
                Repaint();
            }
        }

        // Paint the panel's map again from its current heights (after the theme changed, or the map was made)
        internal static void Repaint()
        {
            TerrainGenerator g = TerrainGenerator._;
            if (g == null || g.previewImage == null || Heights.GetValue(g) is not float[] h) return;
            g.StartCoroutine(Run(g, h, (float)Sea.GetValue(g)));
        }

        static IEnumerator Run(TerrainGenerator g, float[] h, float sea)
        {
            Color[] table = Table(sea, new Dictionary<string, (Color, Color)>());
            Vector3[] src = lastSources; uint seed = TerrainGenerator.seed;
            Task<Color32[]> t = Task.Run(() => (Color32[])Paint.Invoke(g, new object[] { h, sea, table, src, seed }));
            while (!t.IsCompleted) yield return null;
            if (t.IsFaulted) { CwLog.Error("map preview", t.Exception); yield break; }
            if (Colored.GetValue(g) is not Texture2D tex) yield break;
            tex.SetPixels32(t.Result); tex.Apply(); g.previewImage.texture = tex;
        }
    }
}
