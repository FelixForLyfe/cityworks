using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

// Shared texture maps for building styles. The game gives every style item its own copy of its maps (about 52 MB in
// the package and in video memory). A content pack lists in <mod folder>/shared-maps.txt the items that pack only small
// copies, each with the item whose full maps it shares ("Altbau Brick=Altbau Classic"); here those items get the
// full maps as the game installs them, and their small copies are freed.
namespace Cityworks
{
    internal static class SharedMaps
    {
        static readonly string[] Fields = { "albedo", "normal", "mask", "tint" };
        static readonly string[] Props = { "_BaseColorMap", "_NormalMap", "_MaskMap", "_TintMask" };
        static readonly Dictionary<string, Dictionary<string, string>> lists = new Dictionary<string, Dictionary<string, string>>();
        static readonly Dictionary<string, Texture2D[]> full = new Dictionary<string, Texture2D[]>();     // "<folder>|<item>" -> maps
        static readonly Dictionary<string, List<object>> waiting = new Dictionary<string, List<object>>();

        static Dictionary<string, string> List(string folder)
        {
            if (lists.TryGetValue(folder, out var map)) return map;
            map = new Dictionary<string, string>();
            string path = Path.Combine(folder, "shared-maps.txt");
            if (File.Exists(path))
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && !line.StartsWith("#")) map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            return lists[folder] = map;
        }

        public static void Installed(object content, SGModPackage package)
        {
            var t = Traverse.Create(content);
            if (package?.mod == null || !t.Field("custom").GetValue<bool>() || t.Field("material").GetValue<Material>() == null) return;
            var map = List(package.mod.folder);
            if (map.Count == 0) return;
            string folder = package.mod.folder;
            if (map.TryGetValue(package.name, out string carrier))
            {
                string key = folder + "|" + carrier;
                if (full.TryGetValue(key, out var maps)) Give(content, maps);
                else { if (!waiting.TryGetValue(key, out var l)) waiting[key] = l = new List<object>(); l.Add(content); }
                return;
            }
            string own = folder + "|" + package.name;
            if (full.ContainsKey(own) || !map.ContainsValue(package.name)) return;
            var tex = new Texture2D[4];
            for (int i = 0; i < 4; i++) tex[i] = t.Field(Fields[i]).GetValue<Texture2D>();
            full[own] = tex;
            if (waiting.TryGetValue(own, out var pending)) { foreach (object c in pending) Give(c, tex); waiting.Remove(own); }
        }

        // The material is the item's own (Install made it): the full maps go into it, and into the content, so the
        // small copies are referenced nowhere and can go.
        public static int Given;
        static void Give(object content, Texture2D[] maps)
        {
            Given++;
            var t = Traverse.Create(content);
            Material mat = t.Field("material").GetValue<Material>();
            for (int i = 0; i < 4; i++)
            {
                if (maps[i] == null) continue;
                Texture2D small = t.Field(Fields[i]).GetValue<Texture2D>();
                if (mat != null && mat.HasProperty(Props[i])) mat.SetTexture(Props[i], maps[i]);
                t.Field(Fields[i]).SetValue(maps[i]);
                if (small != null && small != maps[i]) Object.Destroy(small);
            }
        }
    }

    [HarmonyPatch(typeof(SGModBuildingCategory), nameof(SGModBuildingCategory.Install))]
    static class SharedMapsInstallPatch
    {
        static void Postfix(SGModContent decoded, SGModPackage package, bool __result)
        {
            if (!__result) return;
            try { SharedMaps.Installed(decoded, package); }
            catch (System.Exception e) { CityworksMod.Instance.LogError("Shared maps: " + e); }
        }
    }
}
