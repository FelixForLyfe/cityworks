using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Cityworks
{
    /// <summary>
    /// Your mod's data saved inside the city's save, with no file code. Values are kept per namespace (use your mod id), are
    /// cleared when another city or a new map starts, and are written when the game saves. Any JSON-able type works,
    /// nested classes too (Newtonsoft; the game's JsonUtility drops them). Objects you get are live: change them and they
    /// are saved. A disabled mod's data stays in the save untouched. Main thread.
    /// <code>
    /// var visits = CityData.Get("my.mod", "visits", () => new List&lt;string&gt;());
    /// visits.Add("museum");                                            // saved with the city
    /// var notes = CityData.Lots&lt;string&gt;("my.mod");
    /// notes[lot] = "first house";                                     // stays with that lot, gone when the lot is
    /// </code>
    /// </summary>
    public static class CityData
    {
        static readonly Dictionary<string, JObject> raw = new();                     // as loaded
        static readonly Dictionary<string, Dictionary<string, object>> live = new(); // as handed out
        static readonly Dictionary<string, ILotStore> lotStores = new();
        static readonly JsonSerializer json = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Include, ObjectCreationHandling = ObjectCreationHandling.Replace });

        /// <summary>Raised with the namespace after a city's data loaded (only for namespaces the save has).</summary>
        public static event Action<string> Loaded;

        /// <summary>The value under <paramref name="key"/>, made with <paramref name="create"/> (and kept) when there is none.</summary>
        public static T Get<T>(string ns, string key, Func<T> create = null)
        {
            var d = Live(ns);
            if (d.TryGetValue(key, out object o) && o is T t) return t;
            if (raw.TryGetValue(ns, out JObject r) && r.TryGetValue(key, out JToken tok))
                try { t = tok.ToObject<T>(json); d[key] = t; return t; }
                catch (Exception e) { CwLog.Error($"CityData {ns}/{key} as {typeof(T).Name}", e); }
            if (create == null) return default;
            t = create(); d[key] = t; return t;
        }

        /// <summary>Stores a value under <paramref name="key"/>.</summary>
        public static void Set<T>(string ns, string key, T value) => Live(ns)[key] = value;

        /// <summary>Whether there is a value under <paramref name="key"/>.</summary>
        public static bool Has(string ns, string key) => Live(ns).ContainsKey(key) || (raw.TryGetValue(ns, out JObject r) && r.ContainsKey(key));

        /// <summary>Removes the value under <paramref name="key"/>.</summary>
        public static void Remove(string ns, string key) { Live(ns).Remove(key); if (raw.TryGetValue(ns, out JObject r)) r.Remove(key); }

        /// <summary>A value per lot. Lots are matched by index and position, so a value never moves to a new lot that got a
        /// removed lot's index (the game reuses them). Values of lots that are gone are dropped when the city saves.</summary>
        public static LotStore<T> Lots<T>(string ns)
        {
            if (lotStores.TryGetValue(ns, out ILotStore s)) return (LotStore<T>)s;
            var st = new LotStore<T>(Get(ns, "__lots", () => new Dictionary<string, T>()));
            lotStores[ns] = st; return st;
        }

        static Dictionary<string, object> Live(string ns)
        {
            if (string.IsNullOrEmpty(ns)) throw new ArgumentException("CityData needs a namespace: use your mod id");
            if (!live.TryGetValue(ns, out var d)) live[ns] = d = new Dictionary<string, object>();
            return d;
        }

        // ------------------------------------------------------------------ Cityworks' own save hooks

        internal static void Reset() { raw.Clear(); live.Clear(); lotStores.Clear(); }

        internal static void Load(string folder)
        {
            Reset();
            string dir = Path.Combine(folder, "data");
            if (!Directory.Exists(dir)) return;
            foreach (string f in Directory.GetFiles(dir, "*.json"))
                try { raw[Path.GetFileNameWithoutExtension(f)] = JObject.Parse(File.ReadAllText(f)); }
                catch (Exception e) { CwLog.Error("CityData load " + f, e); }
            foreach (string ns in raw.Keys) { var h = Loaded; if (h != null) foreach (Action<string> a in h.GetInvocationList()) Cw.Guard("CityData.Loaded", () => a(ns)); }
        }

        internal static void Save(string folder)
        {
            foreach (var s in lotStores.Values) s.Prune();
            string dir = Path.Combine(folder, "data");
            var names = new HashSet<string>(raw.Keys); names.UnionWith(live.Keys);
            if (names.Count == 0) return;
            Directory.CreateDirectory(dir);
            foreach (string ns in names)
                try
                {
                    JObject o = raw.TryGetValue(ns, out JObject r) ? (JObject)r.DeepClone() : new JObject();
                    if (live.TryGetValue(ns, out var d)) foreach (var kv in d) o[kv.Key] = kv.Value == null ? JValue.CreateNull() : JToken.FromObject(kv.Value, json);
                    File.WriteAllText(Path.Combine(dir, ns + ".json"), o.ToString(Formatting.Indented));
                }
                catch (Exception e) { CwLog.Error("CityData save " + ns, e); }
        }

        internal interface ILotStore { void Prune(); }

        /// <summary>A value per lot; see <see cref="Lots{T}"/>.</summary>
        public sealed class LotStore<T> : ILotStore
        {
            readonly Dictionary<string, T> map;
            internal LotStore(Dictionary<string, T> m) { map = m; }

            /// <summary>The lot's value, or default when it has none.</summary>
            public T this[LotUnit lot]
            {
                get => lot != null && map.TryGetValue(LotKey.Of(lot), out T v) ? v : default;
                set { if (lot != null) map[LotKey.Of(lot)] = value; }
            }
            /// <summary>Whether the lot has a value.</summary>
            public bool Has(LotUnit lot) => lot != null && map.ContainsKey(LotKey.Of(lot));
            /// <summary>Removes the lot's value.</summary>
            public bool Remove(LotUnit lot) => lot != null && map.Remove(LotKey.Of(lot));
            /// <summary>Every lot with a value that still exists, and its value.</summary>
            public IEnumerable<(LotUnit lot, T value)> All()
            {
                foreach (var kv in map) { LotUnit l = LotKey.Resolve(kv.Key); if (l != null) yield return (l, kv.Value); }
            }
            /// <summary>How many values are stored.</summary>
            public int Count => map.Count;

            void ILotStore.Prune()
            {
                var gone = new List<string>();
                foreach (string k in map.Keys) if (LotKey.Resolve(k) == null) gone.Add(k);
                foreach (string k in gone) map.Remove(k);
            }
        }
    }

    /// <summary>A lot's lasting key: its index plus its centre to the metre, so a reused index is told apart.</summary>
    public static class LotKey
    {
        /// <summary>The key of a lot.</summary>
        public static string Of(LotUnit lot) { var c = lot.data.center; return $"{lot.data.lotIndex}@{Mathf.RoundToInt(c.x)},{Mathf.RoundToInt(c.z)}"; }

        /// <summary>The lot a key belongs to, or null when that lot is gone.</summary>
        public static LotUnit Resolve(string key)
        {
            int at = key.IndexOf('@'); if (at <= 0 || !int.TryParse(key.Substring(0, at), out int i)) return null;
            LotUnit l = Cityworks.Lots.ByIndex(i);
            return l != null && Of(l) == key ? l : null;
        }
    }
}
