using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace Cityworks
{
    /// <summary>
    /// Marks a <c>public static void Name()</c> method that Cityworks calls once, on the main thread, when the first scene
    /// is ready (every mod is loaded by then). Use it instead of touching Cityworks in your own <c>OnLoad</c>: a mod whose
    /// folder sorts before Cityworks loads first and cannot see Cityworks.dll yet, so calls there fail.
    /// <code>
    /// public static class MyStart { [CwEntry] public static void Start() { CwEvents.YearStarted += y => Say.Toast("Year " + y); } }
    /// </code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class CwEntryAttribute : Attribute
    {
        /// <summary>Lower runs first, when several mods have entries. Default 0.</summary>
        public int Order { get; set; }
    }

    /// <summary>
    /// The heart of the Cityworks library: readiness, feature flags and main-thread work.
    /// Everything here may be called from any thread unless noted.
    /// </summary>
    public static class Cw
    {
        /// <summary>Raised by one for every breaking change of the public library. Check it if you need a newer Cityworks.</summary>
        public const int ApiVersion = 1;

        /// <summary>True once Cityworks has loaded and its patches are in.</summary>
        public static bool Available { get; private set; }

        static readonly List<Action> waiting = new();
        static readonly Dictionary<string, string> features = new();   // name -> null when on, else why it is off

        /// <summary>Runs <paramref name="a"/> once Cityworks is ready: now if it is, else as soon as it is. Main thread.</summary>
        public static void WhenReady(Action a)
        {
            if (a == null) return;
            lock (waiting) { if (!Available) { waiting.Add(a); return; } }
            Guard("WhenReady", a);
        }

        /// <summary>
        /// Whether a library feature works in this game version. A feature whose game method was not found or kept failing
        /// is switched off (and logged once) instead of throwing. Names: "events.speed", "events.tool", "events.props",
        /// "events.roads", "events.terrain", "events.select", "events.budget". For the features mods switch on (street names,
        /// house numbers, landmarks...), see <see cref="CwFeatures"/>.
        /// </summary>
        public static bool Has(string feature) { lock (features) return features.TryGetValue(feature, out string why) && why == null; }

        /// <summary>Every feature and why it is off (null when on), for a bug report.</summary>
        public static IReadOnlyDictionary<string, string> Features { get { lock (features) return new Dictionary<string, string>(features); } }

        internal static void Feature(string name, bool on, string why = null)
        {
            lock (features) features[name] = on ? null : (why ?? "off");
            if (!on) CityworksMod.Instance?.LogWarning($"Cityworks feature '{name}' is off: {why}");
        }

        // ------------------------------------------------------------------ main thread

        static int mainThread = -1;
        static readonly ConcurrentQueue<Action> posted = new();
        static Runner runner;

        /// <summary>True on Unity's main thread, where game objects may be touched.</summary>
        public static bool IsMainThread => Thread.CurrentThread.ManagedThreadId == mainThread;

        /// <summary>Runs <paramref name="a"/> on the main thread: from a worker (map generation runs on one) it runs at the next
        /// frame; on the main thread too (it never runs inside the caller).</summary>
        public static void Post(Action a) { if (a != null) posted.Enqueue(a); }

        /// <summary>Runs <paramref name="a"/> after <paramref name="seconds"/>; game time (paused and sped up with the game) unless
        /// <paramref name="realtime"/>. Main thread.</summary>
        public static void After(float seconds, Action a, bool realtime = false) => Run(Delay(seconds, a, realtime));

        /// <summary>Starts a coroutine on Cityworks' own runner, which lives for the whole session. Main thread.</summary>
        public static Coroutine Run(IEnumerator routine) => routine == null || runner == null ? null : runner.StartCoroutine(Safe(routine));

        /// <summary>Stops a coroutine started with <see cref="Run"/>.</summary>
        public static void Stop(Coroutine c) { if (c != null && runner != null) runner.StopCoroutine(c); }

        /// <summary>Raised every frame on the main thread, after the game's own Update. Keep it cheap; see <see cref="Perf"/>.</summary>
        public static event Action Frame;

        static IEnumerator Delay(float s, Action a, bool realtime)
        {
            if (realtime) yield return new WaitForSecondsRealtime(s); else yield return new WaitForSeconds(s);
            Guard("After", a);
        }

        // a coroutine that logs and ends instead of breaking the runner when the caller's code throws
        static IEnumerator Safe(IEnumerator r)
        {
            while (true)
            {
                object cur;
                try { if (!r.MoveNext()) yield break; cur = r.Current; }
                catch (Exception e) { CwLog.Error("coroutine", e); yield break; }
                yield return cur;
            }
        }

        internal static void Guard(string what, Action a)
        {
            try { a(); } catch (Exception e) { CwLog.Error(what + " (" + Owner(a) + ")", e); }
        }

        internal static string Owner(Delegate d) => d?.Method?.DeclaringType?.Assembly?.GetName().Name ?? "?";

        // ------------------------------------------------------------------ start-up (Cityworks' own OnLoad / OnSceneReady)

        internal static void Start()
        {
            mainThread = Thread.CurrentThread.ManagedThreadId;
            var go = new GameObject("Cityworks runner") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
            Application.quitting += CwEvents.OnQuit;
        }

        static bool entriesRun;

        internal static void SceneReady()
        {
            List<Action> now;
            lock (waiting) { Available = true; now = new List<Action>(waiting); waiting.Clear(); }
            foreach (Action a in now) Guard("WhenReady", a);
            if (entriesRun) return;
            entriesRun = true;
            var entries = new List<(int order, MethodInfo m)>();
            Assembly self = typeof(Cw).Assembly;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm == self || !asm.GetReferencedAssemblies().Any(n => n.Name == self.GetName().Name)) continue;
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                foreach (Type t in types)
                    foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        var at = m.GetCustomAttribute<CwEntryAttribute>();
                        if (at == null) continue;
                        if (m.GetParameters().Length != 0) { CwLog.Warn($"[CwEntry] {t.FullName}.{m.Name} must take no arguments"); continue; }
                        entries.Add((at.Order, m));
                    }
            }
            foreach (var (_, m) in entries.OrderBy(e => e.order))
                try { m.Invoke(null, null); CwLog.Info($"started {m.DeclaringType.Assembly.GetName().Name} ({m.DeclaringType.Name}.{m.Name})"); }
                catch (Exception e) { CwLog.Error($"[CwEntry] {m.DeclaringType.FullName}.{m.Name}", e.InnerException ?? e); }
        }

        sealed class Runner : MonoBehaviour
        {
            void LateUpdate()
            {
                for (int n = posted.Count; n > 0 && posted.TryDequeue(out Action a); n--) Guard("Post", a);
                CwEvents.Tick();
                Hotkeys.Tick();
                var f = Frame; if (f != null) foreach (Action h in f.GetInvocationList()) Guard("Frame", h);
            }
        }
    }

    /// <summary>Logging that is safe from any thread (lines from workers are queued to the main thread) and never repeats a
    /// "once" line. Shows in the mod console (F7) under Cityworks with the calling mod named.</summary>
    public static class CwLog
    {
        static readonly HashSet<string> once = new();

        /// <summary>An ordinary line.</summary>
        public static void Info(string msg) => Write(0, msg);
        /// <summary>A warning.</summary>
        public static void Warn(string msg) => Write(1, msg);
        /// <summary>An error with its exception.</summary>
        public static void Error(string what, Exception e) => Write(2, what + ": " + e);
        /// <summary>A line written only the first time its <paramref name="key"/> is seen this session.</summary>
        public static void Once(string key, string msg) { lock (once) if (!once.Add(key)) return; Write(1, msg); }

        static void Write(int level, string msg)
        {
            var m = CityworksMod.Instance; if (m == null) { Debug.Log("[Cityworks] " + msg); return; }
            if (!Cw.IsMainThread) { Cw.Post(() => Write(level, msg)); return; }
            if (level == 0) m.Log(msg); else if (level == 1) m.LogWarning(msg); else m.LogError(msg);
        }

        /// <summary>A text block for a bug report: game version, active mods, Cityworks features and patch health.</summary>
        public static string BugReport()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Game {World._?.version}, Unity {Application.unityVersion}, Cityworks API {Cw.ApiVersion}");
            foreach (SGMod m in SGModManager.Mods) if (m.Active) sb.AppendLine($"  mod: {m.Title} ({m.manifest?.id}){(m.HasCode ? " [code]" : "")}");
            foreach (var f in Cw.Features) sb.AppendLine($"  feature {f.Key}: {f.Value ?? "on"}");
            foreach (var h in Patches.Health()) sb.AppendLine($"  patch {h.Key}: {h.Value}");
            return sb.ToString();
        }
    }
}
