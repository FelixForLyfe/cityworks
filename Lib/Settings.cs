using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;

namespace Cityworks
{
    /// <summary>Shows a field of a settings class in the game's mod settings page. Ranges make a slider;
    /// <see cref="Choices"/> on an int makes a dropdown; bool a toggle; string a text box.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class SettingAttribute : Attribute
    {
        /// <summary>The label shown.</summary>
        public string Label { get; }
        /// <summary>Slider range (when Min &lt; Max).</summary>
        public float Min { get; set; }
        /// <summary>Slider range (when Min &lt; Max).</summary>
        public float Max { get; set; }
        /// <summary>Dropdown entries for an int field (the field holds the index).</summary>
        public string[] Choices { get; set; }
        /// <summary>A header shown above this field.</summary>
        public string Header { get; set; }
        /// <summary>The label of the field.</summary>
        public SettingAttribute(string label) { Label = label; }
        /// <summary>A slider from min to max.</summary>
        public SettingAttribute(string label, float min, float max) { Label = label; Min = min; Max = max; }
    }

    /// <summary>
    /// Settings with no UI code: mark fields with <see cref="SettingAttribute"/>, load once, show in your OnSettingsUI.
    /// Saved as JSON with Newtonsoft (nested classes and lists survive, unlike the kit's JsonUtility), in your mod's
    /// settings folder, every time the player changes something.
    /// <code>
    /// public class MySettings { [Setting("Show labels")] public bool labels = true; [Setting("Size", 1, 20)] public float size = 4;
    ///                           [Setting("Mode", Choices = new[] { "Calm", "Busy" })] public int mode; public List&lt;string&gt; hidden = new(); }
    /// static MySettings S;  // in your [CwEntry] method: S = CwSettings.Load&lt;MySettings&gt;(mod);
    /// public override void OnSettingsUI(SGModSettingsUI ui) => CwSettings.Build(this, ui, S, () => Apply());
    /// </code>
    /// </summary>
    public static class CwSettings
    {
        const string File_ = "settings.cw.json";

        /// <summary>The mod's settings, or new defaults. Call it from your [CwEntry] method or later: in your own OnLoad, Cityworks may not be loaded yet.</summary>
        public static T Load<T>(SGCodeMod mod) where T : new()
        {
            string path = Path.Combine(mod.SettingsFolder ?? "", File_);
            try { if (File.Exists(path)) return JsonConvert.DeserializeObject<T>(File.ReadAllText(path)) ?? new T(); }
            catch (Exception e) { mod.LogWarning("Settings unreadable, using defaults: " + e.Message); }
            return new T();
        }

        /// <summary>Writes the settings now.</summary>
        public static void Save<T>(SGCodeMod mod, T settings)
        {
            try { Directory.CreateDirectory(mod.SettingsFolder); File.WriteAllText(Path.Combine(mod.SettingsFolder, File_), JsonConvert.SerializeObject(settings, Formatting.Indented)); }
            catch (Exception e) { mod.LogWarning("Settings not saved: " + e.Message); }
        }

        /// <summary>Adds a control for every [Setting] field to the settings page; each change is saved, then
        /// <paramref name="changed"/> runs.</summary>
        public static void Build<T>(SGCodeMod mod, SGModSettingsUI ui, T settings, Action changed = null)
        {
            foreach (MemberInfo m in typeof(T).GetMembers(BindingFlags.Public | BindingFlags.Instance))
            {
                var a = m.GetCustomAttribute<SettingAttribute>(); if (a == null) continue;
                Type t; Func<object> get; Action<object> set;
                if (m is FieldInfo f) { t = f.FieldType; get = () => f.GetValue(settings); set = v => f.SetValue(settings, v); }
                else if (m is PropertyInfo p && p.CanRead && p.CanWrite) { t = p.PropertyType; get = () => p.GetValue(settings); set = v => p.SetValue(settings, v); }
                else continue;
                if (!string.IsNullOrEmpty(a.Header)) ui.AddHeader(a.Header);
                void Apply(object v) { set(v); Save(mod, settings); if (changed != null) Cw.Guard("settings changed", changed); }
                if (t == typeof(bool)) ui.AddToggle(a.Label, (bool)get(), v => Apply(v));
                else if (t == typeof(int) && a.Choices != null) ui.AddDropdown(a.Label, a.Choices, Math.Max(0, Math.Min(a.Choices.Length - 1, (int)get())), v => Apply(v));
                else if ((t == typeof(float) || t == typeof(int)) && a.Min < a.Max)
                    ui.AddSlider(a.Label, a.Min, a.Max, Convert.ToSingle(get()), v => Apply(t == typeof(int) ? (object)(int)Math.Round(v) : v), wholeNumbers: t == typeof(int));
                else if (t == typeof(string)) ui.AddInput(a.Label, (string)get() ?? "", v => Apply(v));
                else if (t.IsEnum) { var names = Enum.GetNames(t); ui.AddDropdown(a.Label, names, Array.IndexOf(names, get().ToString()), v => Apply(Enum.Parse(t, names[v]))); }
                else CwLog.Once("setting:" + typeof(T).Name + m.Name, $"[Setting] {typeof(T).Name}.{m.Name}: {t.Name} has no control (bool, int, float, string, enum)");
            }
        }
    }
}
