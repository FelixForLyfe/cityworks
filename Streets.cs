using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dreamteck.Splines;
using UnityEngine;

// Streets: the game only has road segments (RoadManager.allRoads, one spline from junction to junction) and no names.
// Segments that carry on straight through a junction (ends within 30 m, turning less than 40 degrees) are chained into
// one street, and each street gets a name from the chosen list (Settings). Names are picked from the street's position,
// so they stay the same across saves and only change for a street the player rebuilds.
namespace Cityworks
{
    internal static class Streets
    {
        public class Street
        {
            public string name;
            public float length;
            public readonly List<Part> parts = new();      // In order along the street
        }

        public struct Part { public int road; public bool reversed; public float start, length; }

        static readonly Dictionary<int, (Street street, Part part)> byRoad = new();
        public static readonly List<Street> all = new();

        public static void Reset() { byRoad.Clear(); all.Clear(); }

        // ------------------------------------------------------------------ names the player gave
        // Kept by the midpoint of each of the street's road segments (2 m grid), so a street keeps its name when it is
        // extended or a junction is added on it; saved with the city (streets.json).
        static readonly Dictionary<(int, int), string> renames = new();
        [Serializable] class Saved { public List<int> xs = new(), zs = new(); public List<string> names = new(); }

        public static void ClearRenames() => renames.Clear();

        static (int, int) Key(int road)
        {
            Vector3 m = RoadManager.allRoads[road].EvaluatePosition(0.5);
            return (Mathf.RoundToInt(m.x / 2f), Mathf.RoundToInt(m.z / 2f));
        }

        // Rename a street; an empty name brings back the automatic one. Call Build afterwards (Cityworks.Refresh does).
        public static void Rename(Street st, string name)
        {
            name = (name ?? "").Trim();
            foreach (Part p in st.parts) { if (name.Length == 0) renames.Remove(Key(p.road)); else renames[Key(p.road)] = name; }
        }

        public static void Save(string folder)
        {
            if (renames.Count == 0) return;
            var saved = new Saved();
            foreach (var kv in renames) { saved.xs.Add(kv.Key.Item1); saved.zs.Add(kv.Key.Item2); saved.names.Add(kv.Value); }
            File.WriteAllText(Path.Combine(folder, "streets.json"), JsonUtility.ToJson(saved));
        }

        public static void Load(string folder)
        {
            string path = Path.Combine(folder, "streets.json");
            if (!File.Exists(path)) return;
            Saved saved = JsonUtility.FromJson<Saved>(File.ReadAllText(path));
            for (int i = 0; i < saved.names.Count && i < saved.xs.Count && i < saved.zs.Count; i++) renames[(saved.xs[i], saved.zs[i])] = saved.names[i];
        }

        public static Street Of(int road) => byRoad.TryGetValue(road, out var v) ? v.street : null;

        // How far along its street a point near road r lies, and the street's direction there
        public static bool Along(int road, Vector3 point, out Street street, out float distance, out Vector3 forward, out Vector3 position)
        {
            street = null; distance = 0; forward = Vector3.forward; position = point;
            if (!byRoad.TryGetValue(road, out var v)) return false;
            SplineComputer s = RoadManager.allRoads[road];
            SplineSample sample = s.Project(point);
            float d = s.CalculateLength(0, sample.percent);
            street = v.street; position = sample.position;
            distance = v.part.start + (v.part.reversed ? v.part.length - d : d);
            forward = v.part.reversed ? -sample.forward : sample.forward;
            return true;
        }

        // A point at a distance along a street: position and direction
        public static (Vector3 pos, Vector3 fwd) At(Street st, float distance)
        {
            foreach (Part p in st.parts)
            {
                if (distance > p.start + p.length && p.road != st.parts[st.parts.Count - 1].road) continue;
                SplineComputer s = RoadManager.allRoads[p.road];
                float local = Mathf.Clamp(distance - p.start, 0, p.length);
                double percent = s.Travel(0, p.reversed ? p.length - local : local);
                SplineSample sample = s.Evaluate(percent);
                return (sample.position, p.reversed ? -sample.forward : sample.forward);
            }
            return (Vector3.zero, Vector3.forward);
        }

        internal static bool IsRoad(SplineComputer s)
        {
            if (s == null || s.roadData == null) return false;
            try { return s.roadData.RoadMesh().laneType != LaneType.Walkway; } catch { return true; }
        }

        public static void Build(string folder)
        {
            Reset();
            SplineComputer[] roads = RoadManager.allRoads;
            if (roads == null) return;
            // Ends: position, outward direction (out of the segment, into the junction)
            var ends = new List<(int road, int end, Vector3 pos, Vector3 dir)>();
            var length = new Dictionary<int, float>();
            for (int i = 0; i < roads.Length; i++)
            {
                if (!IsRoad(roads[i])) continue;
                float len = roads[i].CalculateLength();
                if (len < 1f) continue;
                length[i] = len;
                SplineSample a = roads[i].Evaluate(0.0), b = roads[i].Evaluate(1.0);
                ends.Add((i, 0, a.position, Flat(-a.forward))); ends.Add((i, 1, b.position, Flat(b.forward)));
            }
            // Pair the ends that carry on straight, best first
            var pairs = new List<(float score, int a, int b)>();
            for (int x = 0; x < ends.Count; x++)
                for (int y = x + 1; y < ends.Count; y++)
                {
                    var e1 = ends[x]; var e2 = ends[y];
                    if (e1.road == e2.road) continue;
                    Vector3 gap = e2.pos - e1.pos; gap.y = 0; float dist = gap.magnitude;
                    if (dist > 30f) continue;
                    float straight = -Vector3.Dot(e1.dir, e2.dir);                 // e2 leads on where e1 heads
                    if (straight < 0.77f) continue;
                    if (dist > 1f && (Vector3.Dot(e1.dir, gap / dist) < 0.6f || Vector3.Dot(-e2.dir, gap / dist) < 0.6f)) continue;
                    pairs.Add((straight - dist / 100f, x, y));
                }
            var link = new Dictionary<(int, int), (int, int)>();
            foreach (var p in pairs.OrderByDescending(p => p.score))
            {
                var k1 = (ends[p.a].road, ends[p.a].end); var k2 = (ends[p.b].road, ends[p.b].end);
                if (link.ContainsKey(k1) || link.ContainsKey(k2)) continue;
                link[k1] = k2; link[k2] = k1;
            }
            // Walk the chains from their free ends (then the closed loops)
            var done = new HashSet<int>();
            var chains = new List<List<(int road, bool rev)>>();
            void Walk(int road, int enterEnd)
            {
                var chain = new List<(int, bool)>();
                while (road >= 0 && done.Add(road))
                {
                    chain.Add((road, enterEnd == 1));
                    int exitEnd = 1 - enterEnd;
                    if (!link.TryGetValue((road, exitEnd), out var next)) break;
                    road = next.Item1; enterEnd = next.Item2;
                }
                chains.Add(chain);
            }
            foreach (int r in length.Keys.OrderBy(r => r))
                for (int e = 0; e < 2; e++)
                    if (!done.Contains(r) && !link.ContainsKey((r, e))) Walk(r, e);
            foreach (int r in length.Keys.OrderBy(r => r)) if (!done.Contains(r)) Walk(r, 0);
            // Streets and names: each from a stable spot (the chain's westmost end), no name twice in a city
            LoadNames();
            var used = new HashSet<string>(renames.Values);
            var keyed = chains.Select(c =>
            {
                Vector3 a = roads[c[0].road].EvaluatePosition(c[0].rev ? 1.0 : 0.0), b = roads[c[c.Count - 1].road].EvaluatePosition(c[c.Count - 1].rev ? 0.0 : 1.0);
                Vector3 k = a.x < b.x || (a.x == b.x && a.z < b.z) ? a : b;
                return (chain: c, key: Mathf.RoundToInt(k.x) * 73856093 ^ Mathf.RoundToInt(k.z) * 19349663);
            }).OrderBy(t => t.key);
            foreach (var (chain, key) in keyed)
            {
                var st = new Street();
                foreach (var (road, rev) in chain)
                {
                    var part = new Part { road = road, reversed = rev, start = st.length, length = length[road] };
                    st.parts.Add(part); st.length += part.length; byRoad[road] = (st, part);
                }
                int width = roads[chain[0].road].roadData != null ? (int)roads[chain[0].road].roadData.halfSize : 4;
                st.name = null;
                foreach (Part p in st.parts) if (renames.TryGetValue(Key(p.road), out string given)) { st.name = given; break; }
                st.name ??= PickName(key, width, st.length, used);
                all.Add(st);
            }
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }

        // ------------------------------------------------------------------ names
        // A name list: first words, and patterns ({0} = the first word) for wide roads, ordinary ones and short narrow
        // ones. Cityworks has its own (neutral, English); any mod can ship Cityworks/streetnames.json in its folder.
        [Serializable]
        public class NameList
        {
            public string name;
            public string[] first = new string[0], wide = new string[0], normal = new string[0], small = new string[0];
        }

        static readonly NameList Natural = new NameList
        {
            name = "Cityworks",
            first = new[]
            {
                "Oak", "Maple", "Elm", "Cedar", "Pine", "Birch", "Willow", "Chestnut", "Walnut", "Cherry", "Ash", "Hazel",
                "Holly", "Laurel", "Linden", "Poplar", "Magnolia", "Juniper", "Park", "Lake", "River", "Hill", "Mill",
                "Church", "School", "Market", "Station", "Bridge", "Spring", "Meadow", "Orchard", "Garden", "Forest",
                "Highland", "Sunset", "Harbor", "Brook", "Valley", "Ridge", "Grove", "Field", "Stone", "Union",
                "Liberty", "Franklin", "Lincoln", "Madison", "Jefferson", "Jackson", "Hamilton", "Clinton", "Grant",
                "Washington", "Victoria", "Albert", "King", "Queen", "Prince", "Castle", "Abbey", "Chapel", "Rose",
                "Lily", "Ivy", "Heather", "Primrose", "Fox", "Deer", "Swan", "Robin", "Lark", "Falcon", "Eagle",
            },
            wide = new[] { "{0} Avenue", "{0} Boulevard", "{0} Parkway" },
            normal = new[] { "{0} Street", "{0} Street", "{0} Road", "{0} Drive" },
            small = new[] { "{0} Lane", "{0} Way", "{0} Court", "{0} Street" },
        };

        public static string Choice = "";        // Settings: "" automatic, "Cityworks", or a mod's title
        static NameList names;

        // Every list on offer: Cityworks' own, then each active mod's Cityworks/streetnames.json
        public static List<NameList> Lists()
        {
            var lists = new List<NameList> { Natural };
            foreach (SGMod mod in SGModManager.Mods)
            {
                if (mod == null || !mod.Active || string.IsNullOrEmpty(mod.folder)) continue;
                string path = Path.Combine(mod.folder, "Cityworks", "streetnames.json");
                if (!File.Exists(path)) continue;
                try
                {
                    NameList list = JsonUtility.FromJson<NameList>(File.ReadAllText(path));
                    if (list?.first == null || list.first.Length == 0) continue;
                    list.name = mod.Title;
                    if (list.normal == null || list.normal.Length == 0) list.normal = Natural.normal;
                    if (list.wide == null || list.wide.Length == 0) list.wide = list.normal;
                    if (list.small == null || list.small.Length == 0) list.small = list.normal;
                    lists.Add(list);
                }
                catch (Exception e) { CityworksMod.Instance.LogWarning(mod.Title + ": Cityworks/streetnames.json unreadable: " + e.Message); }
            }
            return lists;
        }

        // Automatic: the first mod's list, else Cityworks' own
        static void LoadNames()
        {
            List<NameList> lists = Lists();
            names = Choice.Length == 0 ? lists[lists.Count > 1 ? 1 : 0] : lists.Find(l => l.name == Choice) ?? lists[0];
            names.first = names.first.Distinct().ToArray();
        }

        static string PickName(int key, int halfWidth, float length, HashSet<string> used)
        {
            string[] ends = halfWidth >= 9 ? names.wide : length < 120 ? names.small : names.normal;
            string[] first = names.first;
            uint h = (uint)key * 2654435761u;
            for (int i = 0; i < first.Length * ends.Length; i++)
            {
                uint k = h + (uint)i * 40503u;
                string name = string.Format(ends[(k / (uint)first.Length) % (uint)ends.Length], first[k % (uint)first.Length]);
                if (used.Add(name)) return name;
            }
            return string.Format(names.normal[0], first[h % (uint)first.Length]);
        }
    }
}
