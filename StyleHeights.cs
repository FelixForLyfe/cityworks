using System;
using System.Collections.Generic;
using System.IO;

namespace Cityworks
{
    // How tall a pack's styles really get. A pack lists in floors.txt (beside mod.json) "<style>=<most floors>"; a style
    // left out has no limit. ZoneStyles.Apply keeps a lot's style while the lot fits it, and a lot that grows past it
    // rebuilds in a taller style, the way vanilla buildings change as they grow.
    static class StyleHeights
    {
        static readonly Dictionary<string, Dictionary<string, int>> byFolder = new();

        // name: a style or item name; an item's last word (its palette) may be left off in the file
        public static int Of(string folder, string name)
        {
            if (folder == null || name == null) return int.MaxValue;
            if (!byFolder.TryGetValue(folder, out var map))
            {
                byFolder[folder] = map = new Dictionary<string, int>();
                try
                {
                    string path = Path.Combine(folder, "floors.txt");
                    if (File.Exists(path))
                        foreach (string line in File.ReadAllLines(path))
                        {
                            int eq = line.IndexOf('=');
                            if (eq > 0 && !line.StartsWith("#") && int.TryParse(line.Substring(eq + 1).Trim(), out int n)) map[line.Substring(0, eq).Trim()] = n;
                        }
                }
                catch (Exception e) { CityworksMod.Instance.LogError("Style heights: " + e.Message); }
            }
            if (map.TryGetValue(name, out int most)) return most;
            int sp = name.LastIndexOf(' ');
            return sp > 0 && map.TryGetValue(name.Substring(0, sp), out most) ? most : int.MaxValue;
        }

        public static int Of(Set s)
        {
            if (s == null || string.IsNullOrEmpty(s.contentID)) return int.MaxValue;
            int cut = s.name.LastIndexOf(" / ", StringComparison.Ordinal);
            string item = cut >= 0 ? s.name.Substring(cut + 3) : s.name;
            return RoofCorners.itemFolder.TryGetValue(item, out string folder) ? Of(folder, item) : int.MaxValue;
        }
    }
}
