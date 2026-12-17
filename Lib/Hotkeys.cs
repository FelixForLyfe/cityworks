using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Cityworks
{
    /// <summary>Which modifier keys a hotkey needs.</summary>
    [Flags] public enum KeyMods { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

    /// <summary>
    /// Hotkeys with Ctrl/Shift/Alt and a "when" condition, raised as an event (no Update of your own). The base key gets a
    /// row in the game's Settings &gt; Input &gt; Mods, so the player can rebind it; the game's shortcut rules apply (nothing
    /// fires while typing or with the mod window open). Main thread.
    /// <code>
    /// Hotkeys.Register(this, "labels", "Toggle street labels", KeyCode.L, KeyMods.Ctrl).Pressed += () => Labels.Toggle();
    /// </code>
    /// </summary>
    public static class Hotkeys
    {
        /// <summary>One registered hotkey.</summary>
        public sealed class Hotkey
        {
            internal SGModKey key; internal KeyMods mods; internal Func<bool> when;
            /// <summary>Raised when the key combination is pressed.</summary>
            public event Action Pressed;
            /// <summary>False stops it firing.</summary>
            public bool Enabled = true;
            /// <summary>The combination as text, e.g. "Ctrl+L".</summary>
            public string Display => (mods.HasFlag(KeyMods.Ctrl) ? "Ctrl+" : "") + (mods.HasFlag(KeyMods.Shift) ? "Shift+" : "") + (mods.HasFlag(KeyMods.Alt) ? "Alt+" : "") + key.key;
            /// <summary>True while the combination is held.</summary>
            public bool Held => Enabled && key.Held && ModsHeld(mods);
            internal void Fire() { var p = Pressed; if (p != null) foreach (Action a in p.GetInvocationList()) Cw.Guard("Hotkey " + key.id, a); }
        }

        static readonly List<Hotkey> keys = new();

        /// <summary>Registers a hotkey for your mod. Call it from your [CwEntry] method: in your own OnLoad, Cityworks may not be loaded yet.</summary>
        public static Hotkey Register(SGCodeMod mod, string id, string label, KeyCode key, KeyMods mods = KeyMods.None, Func<bool> when = null)
        {
            var h = new Hotkey { key = SGModAPI.RegisterKey(mod, id, label, key), mods = mods, when = when };
            keys.Add(h); return h;
        }

        /// <summary>Pairs of hotkeys (from any mod using Cityworks) that share a combination.</summary>
        public static List<(Hotkey a, Hotkey b)> Conflicts()
        {
            var r = new List<(Hotkey, Hotkey)>();
            for (int i = 0; i < keys.Count; i++) for (int j = i + 1; j < keys.Count; j++)
                    if (keys[i].key.key == keys[j].key.key && keys[i].mods == keys[j].mods) r.Add((keys[i], keys[j]));
            return r;
        }

        static bool ModsHeld(KeyMods m)
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            return ctrl == m.HasFlag(KeyMods.Ctrl) && shift == m.HasFlag(KeyMods.Shift) && alt == m.HasFlag(KeyMods.Alt);
        }

        internal static void Tick()
        {
            if (keys.Count == 0 || UnityEngine.EventSystems.EventSystem.current == null) return;     // the game's key check reads it: none while loading
            for (int i = 0; i < keys.Count; i++)
            {
                var h = keys[i];
                if (!h.Enabled || !h.key.Down || !ModsHeld(h.mods)) continue;
                bool ok = true; if (h.when != null) try { ok = h.when(); } catch (Exception e) { CwLog.Error("Hotkey condition " + h.key.id, e); ok = false; }
                if (ok) h.Fire();
            }
        }
    }

    /// <summary>Keeping the game smooth: spread big jobs over frames and time your code. Main thread.</summary>
    public static class Perf
    {
        /// <summary>Runs <paramref name="work"/> on every item, a few milliseconds per frame, so 10,000 lots never stall a frame.
        /// <paramref name="done"/> runs after the last one. Returns the coroutine (stop it with <see cref="Cw.Stop"/>).</summary>
        public static Coroutine Spread<T>(IEnumerable<T> items, Action<T> work, float msPerFrame = 2f, Action done = null) => Cw.Run(SpreadRun(items, work, msPerFrame, done));

        static IEnumerator SpreadRun<T>(IEnumerable<T> items, Action<T> work, float ms, Action done)
        {
            var w = Stopwatch.StartNew();
            foreach (T it in items)
            {
                try { work(it); } catch (Exception e) { CwLog.Error("Perf.Spread (" + Cw.Owner(work) + ")", e); }
                if (w.Elapsed.TotalMilliseconds > ms) { yield return null; w.Restart(); }
            }
            if (done != null) Cw.Guard("Perf.Spread done", done);
        }

        static readonly Dictionary<string, (long ticks, int count)> times = new();

        /// <summary>Times a block: <c>using (Perf.Time("labels")) { ... }</c>. Totals are in <see cref="Report"/>.</summary>
        public static IDisposable Time(string name) => new Timer(name);

        /// <summary>Total and average time per named block this session, slowest first.</summary>
        public static string Report()
        {
            var l = new List<KeyValuePair<string, (long ticks, int count)>>(times); l.Sort((a, b) => b.Value.ticks.CompareTo(a.Value.ticks));
            var sb = new System.Text.StringBuilder();
            foreach (var kv in l) sb.AppendLine($"{kv.Key}: {kv.Value.ticks / 10000.0:F1} ms in {kv.Value.count} runs, {kv.Value.ticks / 10000.0 / Math.Max(1, kv.Value.count):F3} ms each");
            return sb.ToString();
        }

        sealed class Timer : IDisposable
        {
            readonly string n; readonly Stopwatch w = Stopwatch.StartNew();
            public Timer(string name) { n = name; }
            public void Dispose() { w.Stop(); lock (times) { times.TryGetValue(n, out var t); times[n] = (t.ticks + w.Elapsed.Ticks, t.count + 1); } }
        }
    }
}
