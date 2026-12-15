using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;

namespace Cityworks
{
    // Storey variety for tall styles. The game gives every middle floor of a lot the same template row (set[3]; set[5]
    // only on some lots), so a five-level block repeats one facade four times. A pack lists in upper-rows.txt the items
    // whose rows 2-5 are interchangeable upper floors ("<item>=2,3,4,5"); their middle floors then step through those
    // rows from the game's own pick, so neighbouring floors always differ (a balcony row now and then, a hooded row),
    // while the ground row, the top floor (set[2]) and the roof stay the game's.
    static class UpperRows
    {
        static readonly Dictionary<Set, byte[]> bySet = new();
        static readonly Dictionary<string, Dictionary<string, byte[]>> lists = new();

        public static void Reset() { bySet.Clear(); }

        static byte[] RowsOf(Set set)
        {
            if (set == null || string.IsNullOrEmpty(set.contentID)) return null;
            if (bySet.TryGetValue(set, out var have)) return have;
            byte[] rows = null;
            try
            {
                string item = set.name; int cut = item.LastIndexOf(" / ", StringComparison.Ordinal);
                if (cut >= 0) item = item.Substring(cut + 3);
                if (RoofCorners.itemFolder.TryGetValue(item, out string folder))
                {
                    if (!lists.TryGetValue(folder, out var map))
                    {
                        lists[folder] = map = new Dictionary<string, byte[]>();
                        string path = Path.Combine(folder, "upper-rows.txt");
                        if (File.Exists(path))
                            foreach (string line in File.ReadAllLines(path))
                            {
                                int eq = line.IndexOf('=');
                                if (eq <= 0 || line.StartsWith("#")) continue;
                                var r = new List<byte>();
                                foreach (string s in line.Substring(eq + 1).Split(','))
                                    if (byte.TryParse(s.Trim(), out byte b)) r.Add(b);
                                if (r.Count >= 2) map[line.Substring(0, eq).Trim()] = r.ToArray();
                            }
                    }
                    map.TryGetValue(item, out rows);
                }
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Upper rows: " + e.Message); }
            bySet[set] = rows;
            return rows;
        }

        // The row for a middle floor: the game's pick, stepped one row per floor; the floor under the top skips the
        // top floor's row so the two never match either.
        public static byte Pick(byte[] rows, byte game, int floor, int top, byte topRow)
        {
            int i = Array.IndexOf(rows, game);
            if (i < 0) return game;
            byte r = rows[(i + floor - 1) % rows.Length];
            if (floor == top - 1 && r == topRow) r = rows[(i + floor) % rows.Length];
            return r;
        }

        [HarmonyPatch(typeof(LotBuilding), nameof(LotBuilding.GetSubSet))]
        static class UpperRowsSubSetPatch
        {
            static void Postfix(LotBuilding __instance, LotUnit lu, int floorBLOCK, BlockData bd, ref byte __result)
            {
                if (lu?.data?.set == null || lu.rci != RCI.R || lu.isHouse || floorBLOCK <= 0 || bd.roof > 0) return;
                try
                {
                    if (Mixed.IsMixed(lu)) return;                        // Mixed lots keep their flats rows (Mixed.cs)
                    int top = __instance.GetRoofFloorBLOCK(lu, false) - 1;
                    if (floorBLOCK >= top) return;                        // the top floor keeps set[2]
                    Set[] sets = Assets._.GetBuildingSets(lu)?.lod0Sets;
                    byte[] rows = sets != null && lu.data.set[0] < sets.Length ? RowsOf(sets[lu.data.set[0]]) : null;
                    if (rows != null) __result = Pick(rows, __result, floorBLOCK, top, lu.data.set[2]);
                }
                catch (Exception e) { CityworksMod.Instance.LogError("Upper rows: " + e.Message); }
            }
        }
    }
}
