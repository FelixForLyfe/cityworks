using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Cityworks
{
    /// <summary>
    /// Looking inside the game while it runs, for modders: what a UI panel is made of (with the
    /// methods its buttons call), what fields a game object holds. Write the text to a file and read it.
    /// <code>
    /// Dev.Save("zoning-panel", Dev.DumpUI(LotDesigner._.transform));   // -> Cityworks settings folder/dev/zoning-panel.txt
    /// Dev.Save("world", Dev.Describe(World._));
    /// </code>
    /// Main thread.
    /// </summary>
    public static class Dev
    {
        /// <summary>The hierarchy under <paramref name="root"/>: each object with its active state, components, texts,
        /// sprites and the persistent listeners of its buttons, toggles and dropdowns.</summary>
        public static string DumpUI(Transform root, int maxDepth = 12)
        {
            var sb = new StringBuilder();
            void Walk(Transform t, int d)
            {
                sb.Append(' ', d * 2).Append(t.gameObject.activeSelf ? "" : "(off) ").Append(t.name);
                if (t is RectTransform rt) sb.Append($"  [{rt.rect.width:0}x{rt.rect.height:0} @ {rt.anchoredPosition.x:0},{rt.anchoredPosition.y:0}]");
                foreach (Component c in t.GetComponents<Component>())
                {
                    if (c == null || c is Transform) continue;
                    sb.Append("  ").Append(c.GetType().Name);
                    switch (c)
                    {
                        case TMPro.TMP_Text tx: sb.Append($"\"{Short(tx.text)}\""); break;
                        case Text ut: sb.Append($"\"{Short(ut.text)}\""); break;
                        case Image im when im.sprite != null: sb.Append($"<{im.sprite.name}>"); break;
                        case Button b: sb.Append(Listeners(b.onClick)); break;
                        case Toggle tg: sb.Append(Listeners(tg.onValueChanged)); break;
                        case TMPro.TMP_Dropdown dd: sb.Append(Listeners(dd.onValueChanged)); break;
                    }
                }
                sb.AppendLine();
                if (d < maxDepth) foreach (Transform ch in t) Walk(ch, d + 1);
            }
            if (root != null) Walk(root, 0);
            return sb.ToString();
        }

        /// <summary>The public fields and properties of an object (and of the objects they hold, to <paramref name="depth"/>).</summary>
        public static string Describe(object o, int depth = 1)
        {
            var sb = new StringBuilder();
            void Go(object x, int d, string indent)
            {
                if (x == null) { sb.AppendLine(indent + "null"); return; }
                Type t = x.GetType();
                foreach (MemberInfo m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance))
                {
                    object v;
                    try { v = m is FieldInfo f ? f.GetValue(x) : m is PropertyInfo p && p.GetIndexParameters().Length == 0 && p.CanRead && p.DeclaringType.Assembly == t.Assembly ? p.GetValue(x) : (object)Skip; }
                    catch { continue; }
                    if (ReferenceEquals(v, Skip)) continue;
                    string s = v is ICollection c ? $"{v.GetType().Name} [{c.Count}]" : v is UnityEngine.Object uo ? (uo == null ? "null" : $"{uo.GetType().Name} '{uo.name}'") : Short(v?.ToString() ?? "null");
                    sb.AppendLine($"{indent}{m.Name} = {s}");
                    if (d < depth && v != null && !(v is string) && !v.GetType().IsPrimitive && !(v is UnityEngine.Object) && !(v is ICollection) && v.GetType().Assembly == t.Assembly) Go(v, d + 1, indent + "  ");
                }
            }
            sb.AppendLine(o?.GetType().FullName ?? "null");
            Go(o, 0, "  ");
            return sb.ToString();
        }

        /// <summary>Writes text to Cityworks' settings folder/dev/&lt;name&gt;.txt and returns the path.</summary>
        public static string Save(string name, string text)
        {
            string dir = Path.Combine(CityworksMod.Instance?.SettingsFolder ?? Application.persistentDataPath, "dev");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, name + ".txt");
            File.WriteAllText(path, text);
            CwLog.Info("Dev: wrote " + path);
            return path;
        }

        static readonly object Skip = new object();
        static string Short(string s) { s = s.Replace("\n", " "); return s.Length > 60 ? s.Substring(0, 57) + "..." : s; }

        static string Listeners(UnityEventBase e)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < e.GetPersistentEventCount(); i++) sb.Append($" ->{e.GetPersistentTarget(i)?.GetType().Name}.{e.GetPersistentMethodName(i)}");
            return sb.ToString();
        }
    }
}
