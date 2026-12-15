---
title: Hotkeys, settings pages and messages
---

# Hotkeys, settings pages and messages

You will give your mod a hotkey that players can rebind, a settings page that you describe with attributes on a plain class, and the ways to talk to the player: toasts, money popups, tooltips and translated text.

## Hotkeys

`Hotkeys.Register` adds a key with an optional Ctrl, Shift or Alt and a condition. The base key gets a row in the game's **Settings > Input > Mods**, so the player can rebind it. The game's shortcut rules apply: nothing fires while the player types in a field or while a mod window is open.

```csharp
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class HotkeyDemo
    {
        [CwEntry]
        public static void Run()
        {
            // Ctrl+H, while the zoning tool is open
            var hello = Hotkeys.Register(MyMod.Instance, "hello", "Greet the city", KeyCode.H, KeyMods.Ctrl,
                when: () => ToolManager._.openMainTool == "zoning");
            hello.Pressed += () => Say.Toast($"Hello! {City.Population:N0} people live here ({hello.Display})");

            // no condition: works any time a city is open
            Hotkeys.Register(MyMod.Instance, "pause", "Toggle pause", KeyCode.P, KeyMods.Ctrl | KeyMods.Shift)
                .Pressed += () => GameClock.Speed = GameClock.Paused ? 1 : 0;

            foreach (var (a, b) in Hotkeys.Conflicts())
                CwLog.Warn($"Hotkey {a.Display} is registered twice");
        }
    }
}
```

What the call takes:

| Argument | Meaning |
|---|---|
| `mod` | Your `SGCodeMod`. Keep a static `Instance`, as in [Your first Cityworks mod](first-mod.html) |
| `id` | A name that stays the same between versions |
| `label` | The text in the Input settings |
| `key`, `mods` | The default combination. `KeyMods.None` is the default for `mods` |
| `when` | A condition that must be true. It runs on the key press, never every frame |

A hotkey object has `Pressed` (the event), `Enabled` (set to false to mute it), `Held` (true while the combination is down) and `Display` (text like `Ctrl+H`).

## Settings pages

Mark the fields of a class with `[Setting]` and `CwSettings.Build` writes the controls for you:

| Field type | Attribute | Control |
|---|---|---|
| `bool` | `[Setting("Label")]` | Toggle |
| `int` or `float` | `[Setting("Label", min, max)]` | Slider (whole numbers for `int`) |
| `int` | `[Setting("Label", Choices = new[] { "A", "B" })]` | Dropdown. The field holds the index |
| `string` | `[Setting("Label")]` | Text box |
| enum | `[Setting("Label")]` | Dropdown of the names |

Add `Header = "Section"` to start a section above a field. Fields without the attribute are saved but get no control.

```csharp
using System.Collections.Generic;
using Cityworks;

namespace MyCityMod
{
    public enum Mood { Calm, Busy }

    public class MySettings
    {
        [Setting("Greet every year", Header = "Greetings")] public bool greet = true;
        [Setting("Message seconds", 1, 10)] public float seconds = 4f;
        [Setting("Lots to remember", 1, 50)] public int lots = 10;
        [Setting("Style", Choices = new[] { "Short", "Long" })] public int style;
        [Setting("Name")] public string name = "Mayor";
        [Setting("Mood")] public Mood mood;
        public List<string> seen = new List<string>();   // saved, no control
    }
}
```

A small class loads the settings and builds the page:

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class SettingsPage
    {
        static MySettings loaded;

        // the current settings, loaded on first use
        public static MySettings Current => loaded ??= CwSettings.Load<MySettings>(MyMod.Instance);

        // called from MyMod.OnSettingsUI
        public static void Build(SGCodeMod mod, SGModSettingsUI ui)
        {
            CwSettings.Build(mod, ui, Current, () => CwLog.Info("settings changed: greet=" + Current.greet));
        }
    }
}
```

Then call it from your mod class (a new version of `MyMod.cs` from the first guide):

```csharp
namespace MyCityMod
{
    public class MyMod : SGCodeMod
    {
        public static MyMod Instance;
        public override void OnLoad() => Instance = this;
        public override void OnSettingsUI(SGModSettingsUI ui) => SettingsPage.Build(this, ui);
    }
}
```

The settings page shows in **Mods > Installed > Options**. Every change is saved as JSON in your mod's settings folder (file `settings.cw.json`), then your `changed` callback runs. Read `SettingsPage.Current` wherever you need a value:

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class GreetingFeature
    {
        [CwEntry]
        public static void Run()
        {
            CwEvents.YearStarted += year =>
            {
                MySettings s = SettingsPage.Current;
                if (s.greet) Say.Toast($"Happy year {year}, {s.name}", s.seconds);
            };
        }
    }
}
```

The `SettingsPage` class keeps every Cityworks call out of `MyMod`. The game reads `MyMod` before Cityworks may be loaded, and the Cityworks types stay in a class the game reads later. `CwSettings.Save(mod, settings)` writes the file at any time.

## Messages

| Call | Shows |
|---|---|
| `Say.Toast(text, seconds = 4)` | The short message the game shows by the cursor |
| `Say.Money(change, position)` | A money popup at a world position. Green for gains, red for costs |
| `Say.Tooltip(component, () => text)` | A tooltip on any UI element. The game asks your function each time it shows |

```csharp
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class MessageDemo
    {
        // a tip of 25 on the lot the player selected
        public static void Tip(LotUnit lot)
        {
            City.Earn(25);
            Say.Money(25, lot.data.center);
        }

        // hang a live tooltip on any UI component, for example one you found with Dev.DumpUI
        public static void Explain(Component element) =>
            Say.Tooltip(element, () => $"Balance: {City.Balance:N0}");
    }
}
```

`City.Earn(amount, popupAt)` and `City.Charge(amount, popupAt)` change the city's money. With a position they show the popup too, so `City.Earn(25, lot.data.center)` replaces the two calls above.

## Translated text

`CwText.Add` registers texts for a language at runtime, and `CwText.Get` reads one in the player's language (English when the key is missing). Prefix keys with your mod's name. `{0}` placeholders fill from the arguments.

```csharp
using System.Collections.Generic;
using Cityworks;

namespace MyCityMod
{
    public static class Texts
    {
        [CwEntry]
        public static void Run()
        {
            CwText.Add("English", new Dictionary<string, string> { ["mycity.hello"] = "{0} people live in {1}" });
            CwText.Add("German", new Dictionary<string, string> { ["mycity.hello"] = "{0} Menschen leben in {1}" });
            CwEvents.YearStarted += year => Say.Toast(CwText.Get("mycity.hello", City.Population, "Springfield"));
        }
    }
}
```

The language names are `English`, `French`, `Portuguese Brazil`, `Simplified Chinese`, `Russian`, `German`, `Spanish`, `Japanese`, `Italian`, `Polish`, `Korean`, `Turkish`, `Dutch` and `Thai`. For many texts, ship a `Loc\<Language>.json` file in your mod folder instead (see the official kit's `CodeMods.md`).

## Good to know

- **Register hotkeys in your `[CwEntry]` method**, as the example mod does. Keep each `id` the same between versions.
- **Two hotkeys with one combination both fire.** Check `Hotkeys.Conflicts()` and pick unusual keys.
- **A modifier set is exact.** A hotkey on Ctrl+H does not fire while Shift is also held. A hotkey with `KeyMods.None` does not fire while Ctrl, Shift or Alt is held.
- **The `when` condition can throw.** Cityworks logs it and counts the press as false.
- **`CwSettings.Load` returns defaults** when the file is missing or unreadable, and logs a warning in the unreadable case.
- **Settings need public members.** Private fields get no control and no save.
- **A type without a control is logged once.** `CwSettings.Build` handles `bool`, `int`, `float`, `string` and enums.
- **`Say.Toast` and the rest are main-thread calls.** From a worker, wrap them in `Cw.Post`.
