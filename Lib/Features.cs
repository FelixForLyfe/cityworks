using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Cityworks
{
    /// <summary>
    /// Which Cityworks features the installed mods use. On its own Cityworks adds only its zoning tools (the picker and the
    /// remembered zoning choice); every other feature stays off until an active mod asks for it. A mod asks in
    /// <c>&lt;mod&gt;/Cityworks/features.txt</c>, one feature id per line (<c>#</c> starts a comment), or by shipping the
    /// feature's own files: <c>Cityworks/streetnames.json</c> turns on street names, <c>Cityworks/mapthemes/</c> map themes,
    /// <c>Cityworks/landmarks/</c> landmarks, <c>signage.txt</c> shop signs, <c>roof-corners.txt</c> roof corners,
    /// <c>upper-rows.txt</c> storey variety and <c>shared-maps.txt</c> shared texture maps.
    /// </summary>
    public static class CwFeatures
    {
        /// <summary>Street names on the roads, and the names on street signs. Settings > Street names picks the list.</summary>
        public const string StreetNames = "streetnames";
        /// <summary>House numbers on homes (on the prop anchors where a house number plate sits).</summary>
        public const string HouseNumbers = "housenumbers";
        /// <summary>Garage doors instead of the game's underground parking ramps, on lots in a mod style.</summary>
        public const string Garages = "garages";
        /// <summary>Quieter chimney smoke: one home chimney in six smokes, as a thin wood fire.</summary>
        public const string Chimneys = "chimneys";
        /// <summary>The Mixed zones (shops below, homes above; offices above shops) in the zoning panel.</summary>
        public const string Mixed = "mixed";
        /// <summary>The Style row in the zoning panel. Also on whenever an active mod adds building styles.</summary>
        public const string Styles = "styles";
        /// <summary>Map themes (Cityworks/mapthemes/*.json).</summary>
        public const string MapThemes = "mapthemes";
        /// <summary>The Landmarks panel (Cityworks/landmarks/*.json).</summary>
        public const string Landmarks = "landmarks";
        /// <summary>Shop signs, posters and door plates (signage.txt).</summary>
        public const string Signage = "signage";

        static Dictionary<string, List<string>> used;     // feature -> titles of the mods that use it

        static readonly (string file, string feature)[] Implied =
        {
            ("Cityworks/streetnames.json", StreetNames), ("Cityworks/mapthemes", MapThemes), ("Cityworks/landmarks", Landmarks),
            ("signage.txt", Signage), ("roof-corners.txt", "roofcorners"), ("upper-rows.txt", "upperrows"), ("shared-maps.txt", "sharedmaps"),
        };

        /// <summary>True when an active mod uses the feature.</summary>
        public static bool On(string feature) => Used.ContainsKey(feature ?? "");

        /// <summary>Every feature in use, with the titles of the mods that use it.</summary>
        public static IReadOnlyDictionary<string, List<string>> Used => used ??= Read();

        /// <summary>Reads the mods again (after mods were turned on or off).</summary>
        public static void Refresh() => used = null;

        static Dictionary<string, List<string>> Read()
        {
            var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            void Add(string f, SGMod m) { if (!d.TryGetValue(f, out var l)) d[f] = l = new List<string>(); if (!l.Contains(m.Title)) l.Add(m.Title); }
            foreach (SGMod mod in SGModManager.Mods)
            {
                if (mod == null || !mod.Active || string.IsNullOrEmpty(mod.folder)) continue;
                try
                {
                    string list = Path.Combine(mod.folder, "Cityworks", "features.txt");
                    if (File.Exists(list))
                        foreach (string line in File.ReadAllLines(list))
                        {
                            string f = line.Split('#')[0].Trim().ToLowerInvariant();
                            if (f.Length > 0) Add(f, mod);
                        }
                    foreach (var (file, feature) in Implied)
                    {
                        string p = Path.Combine(mod.folder, file);
                        if (File.Exists(p) || Directory.Exists(p)) Add(feature, mod);
                    }
                }
                catch (Exception e) { CwLog.Warn($"{mod.Title}: Cityworks features unreadable: {e.Message}"); }
            }
            CwLog.Info("Features in use: " + (d.Count == 0 ? "none (zoning tools only)" : string.Join(", ", d.Select(kv => $"{kv.Key} ({string.Join(", ", kv.Value)})"))));
            return d;
        }
    }
}
