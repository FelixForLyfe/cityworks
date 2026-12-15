using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Cityworks
{
    /// <summary>
    /// Harmony with a safety net. A game update can rename or remove any method; a patch body can throw on a method the
    /// simulation calls every day. These helpers:
    /// <list type="bullet">
    /// <item>find the method (private too) and, when it is gone, log one line and return false instead of throwing
    /// (an exception in your OnLoad removes your whole mod);</item>
    /// <item>run your body in try/catch, and after 5 failures switch it off for the session (so one bug cannot stop the city);</item>
    /// <item>report every patch's state in <see cref="Health"/> and <see cref="CwLog.BugReport"/>.</item>
    /// </list>
    /// Bodies run on whatever thread calls the game method (almost always the main thread).
    /// <code>
    /// Patches.Postfix(typeof(Budget), "CashIn", ctx => CwLog.Info("month paid: " + Budget._.balance));
    /// Patches.Prefix(typeof(Smoke), "Register", ctx => !MySettings.noSmoke);   // false skips the game's method
    /// </code>
    /// </summary>
    public static class Patches
    {
        /// <summary>What a patch body sees.</summary>
        public sealed class Context
        {
            /// <summary>The object the game method runs on (null for a static method).</summary>
            public object Instance;
            /// <summary>The game method's arguments; a prefix may change them.</summary>
            public object[] Args;
            /// <summary>The return value (postfix: may be replaced; prefix returning false: set it).</summary>
            public object Result;
            /// <summary>The method being patched.</summary>
            public MethodBase Method;
        }

        sealed class Entry { public string id; public int order; public Func<Context, bool> pre; public Action<Context> post; public int fails; public bool off; public long calls; }

        static readonly Dictionary<MethodBase, List<Entry>> byMethod = new();
        static readonly Dictionary<string, Entry> byId = new();
        static Harmony harmony;

        /// <summary>Runs <paramref name="body"/> after the game's <paramref name="method"/> of <paramref name="type"/>.
        /// Several mods patching one method through here share one Harmony patch, run in <paramref name="order"/>.
        /// Returns false (and logs once) when the method is not in this game version.</summary>
        public static bool Postfix(Type type, string method, Action<Context> body, int order = 0, Type[] args = null)
            => Add(type, method, args, new Entry { post = body }, order, Owner(body));

        /// <summary>Runs <paramref name="body"/> before the game's method; returning false skips the game's method (set
        /// <see cref="Context.Result"/> for one that returns a value). Use sparingly: skipping breaks other mods' prefixes.</summary>
        public static bool Prefix(Type type, string method, Func<Context, bool> body, int order = 0, Type[] args = null)
            => Add(type, method, args, new Entry { pre = body }, order, Owner(body));

        /// <summary>Every patch made here: id ("Type.Method by Mod") and state ("ok, 1234 calls" / "off after 5 failures").</summary>
        public static IReadOnlyDictionary<string, string> Health()
        {
            var d = new Dictionary<string, string>();
            lock (byId) foreach (var kv in byId) { var e = kv.Value; d[byId.Count > 0 && d.ContainsKey(e.id) ? kv.Key : e.id] = e.off ? $"off after {e.fails} failures" : $"ok, {e.calls} calls, {e.fails} failures"; }
            return d;
        }

        static string Owner(Delegate d) => Cw.Owner(d);

        static bool Add(Type type, string name, Type[] args, Entry e, int order, string owner)
        {
            MethodBase m = type == null ? null : (args == null ? AccessTools.Method(type, name) : AccessTools.Method(type, name, args));
            e.id = $"{type?.Name}.{name} by {owner}"; e.order = order;
            if (m == null) { CwLog.Once("nomethod:" + e.id, $"Patch skipped: {type?.FullName}.{name} is not in this game version ({owner})"); return false; }
            harmony ??= new Harmony("cityworks.patches");
            lock (byId)
            {
                byId[e.id + "#" + byId.Count] = e;
                if (!byMethod.TryGetValue(m, out var list))
                {
                    byMethod[m] = list = new List<Entry>();
                    bool isVoid = m is MethodInfo mi && mi.ReturnType == typeof(void);
                    try
                    {
                        if (isVoid) harmony.Patch(m, prefix: new HarmonyMethod(typeof(Patches), nameof(PreVoid)), postfix: new HarmonyMethod(typeof(Patches), nameof(PostVoid)));
                        else harmony.Patch(m, prefix: new HarmonyMethod(typeof(Patches), nameof(PreValue)), postfix: new HarmonyMethod(typeof(Patches), nameof(PostValue)));
                    }
                    catch (Exception ex) { byMethod.Remove(m); CwLog.Error("Patch " + e.id, ex); return false; }
                }
                int at = list.FindIndex(x => x.order > order);   // stable: same order keeps the order of adding
                if (at < 0) list.Add(e); else list.Insert(at, e);
            }
            return true;
        }

        static bool PreVoid(object __instance, object[] __args, MethodBase __originalMethod) { object r = null; return Pre(__instance, __args, __originalMethod, ref r); }
        static void PostVoid(object __instance, object[] __args, MethodBase __originalMethod) { object r = null; Post(__instance, __args, __originalMethod, ref r); }
        static bool PreValue(object __instance, object[] __args, MethodBase __originalMethod, ref object __result) => Pre(__instance, __args, __originalMethod, ref __result);
        static void PostValue(object __instance, object[] __args, MethodBase __originalMethod, ref object __result) => Post(__instance, __args, __originalMethod, ref __result);

        static bool Pre(object inst, object[] args, MethodBase m, ref object result)
        {
            List<Entry> list; lock (byId) if (!byMethod.TryGetValue(m, out list)) return true;
            Context ctx = null; bool run = true;
            for (int i = 0; i < list.Count; i++)
            {
                Entry e = list[i]; if (e.pre == null || e.off) continue;
                ctx ??= new Context { Instance = inst, Args = args, Method = m, Result = result };
                e.calls++;
                try { if (!e.pre(ctx)) { run = false; result = ctx.Result; } }
                catch (Exception ex) { Fail(e, ex); }
            }
            return run;
        }

        static void Post(object inst, object[] args, MethodBase m, ref object result)
        {
            List<Entry> list; lock (byId) if (!byMethod.TryGetValue(m, out list)) return;
            Context ctx = null;
            for (int i = 0; i < list.Count; i++)
            {
                Entry e = list[i]; if (e.post == null || e.off) continue;
                ctx ??= new Context { Instance = inst, Args = args, Method = m, Result = result };
                e.calls++;
                try { e.post(ctx); } catch (Exception ex) { Fail(e, ex); }
            }
            if (ctx != null) result = ctx.Result;
        }

        static void Fail(Entry e, Exception ex)
        {
            e.fails++;
            CwLog.Error("Patch " + e.id, ex);
            if (e.fails >= 5) { e.off = true; CwLog.Warn($"Patch {e.id} switched off for this session after {e.fails} failures"); }
        }
    }
}
