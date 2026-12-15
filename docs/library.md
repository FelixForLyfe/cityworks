---
title: The modding library
---

# Cityworks: the modding library for Citystate Metropolis

Cityworks handles the parts every code mod needs, so a mod can contain only its own idea:

- events for every moment of the game, with no Harmony of your own;
- data saved with the city;
- hotkeys;
- safe patching that survives game updates;
- main-thread work from worker threads;
- spreading big jobs over frames.

It sits on top of the official mod kit (`Modding\Docs\CodeMods.md`) and fills its gaps without replacing it.

The map and nature features are documented in [API.md](api.html): themes, tree species, landforms, styles, streets and house numbers.

## Start in two minutes

1. Copy `examples/HelloCityworks` and rename it.
2. Reference `Cityworks.dll` in the `.csproj` with `<Private>false</Private>`. Never ship a copy of it.
3. In your `mod.json` `"dependencies"`, list the Cityworks Workshop id so players get it.
4. Put your start code in a static method marked `[CwEntry]`:

```csharp
using Cityworks;

public class MyMod : SGCodeMod                 // the kit wants this; keep Cityworks types out of it
{
    public static MyMod Instance;
    public override void OnLoad() => Instance = this;
}

public static class MyStart
{
    [CwEntry]                                  // called once, when every mod is loaded
    public static void Start()
    {
        CwEvents.LotZoned += lot => Say.Toast("Zoned!");
        CwEvents.YearStarted += year => CwLog.Info("year " + year);
    }
}
```

**Why `[CwEntry]` and not `OnLoad`:** mods load one by one, each `OnLoad` straight after its DLL. If your mod folder sorts before Cityworks, Cityworks.dll is not loaded yet when your `OnLoad` runs, and any call into it fails. Cityworks calls `[CwEntry]` methods when the first scene is ready, after every mod has loaded.

For the same reason, keep Cityworks types out of the fields and method signatures of your `SGCodeMod` class. Use `Cw.WhenReady(...)` if you need it from elsewhere.

## What is in it

| Class | What for | Thread |
|---|---|---|
| `Cw` | `WhenReady`, `Available`, `Has("feature")`, `Post` (to the main thread), `After`, `Run` (coroutines), `Frame` event, `IsMainThread` | any (`Post`), else main |
| `CwEvents` | **Lifecycle:** `SceneReady`, `CityReady(bool fromSave)`, `CityClosing`, `BeforeSave`, `AfterSave`, `LoadCompleted`, `Quitting`, `LanguageChanged`. **Time:** `DayPassed`, `MonthStarted`, `YearStarted(int)`, `SpeedChanged(int)`, `PauseChanged(bool)`, `MonthlyBudget(double)`, `PassCompleted`. **Lots:** `LotZoned`, `LotBuilt`, `LotRemoved`, `LotSelected`. **World:** `RoadAdded`, `RoadsRemoving`, `RoadNetworkChanged`, `PropAdded`, `PropRemoving`, `TerrainEdited`, `ToolChanged(string)` | main |
| `CityData` | `Get/Set/Has/Remove(ns, key)` for any JSON-able value, nested classes too, saved in the city. `Lots<T>(ns)` keeps a value per lot that never jumps to a new lot reusing the index. `Loaded` event | main |
| `Patches` | `Postfix/Prefix(type, "Method", body, order)`: returns false instead of throwing when the method is gone; a body that fails 5 times is switched off; one shared Harmony patch per method with ordering; `Health()` | the game method's |
| `Hotkeys` | `Register(mod, id, label, key, KeyMods.Ctrl, when)` with a `.Pressed` event. Rebindable in the game's Input settings; `Conflicts()` | main |
| `Perf` | `Spread(items, work, msPerFrame)` handles 10,000 lots without a stutter; `Time("name")` and `Report()` | main |
| `GameClock` | `Day`, `Month`, `Year`, `TotalMonths`, `Speed` (get/set), `Paused` | main |
| `Lots` | `All()`, `Count`, `ByIndex`, `Near(pos, r)`, `Selected` | main |
| `City` | `Population`, `Balance`, `Demand`, `Indicator(...)`, `Charge(amount, popupAt)`, `Earn(...)` | main |
| `Cam` | `Main`, `FocusOn(point or lot)` | main |
| `Say` | `Toast(text)`, `Money(change, where)`, `Tooltip(uiElement, () => text)` | main |
| `CwText` | `Add(language, texts)`, `Get(key, args)` | main |
| `CwLog` | `Info/Warn/Error/Once`: safe from workers, appears in the F7 console. `BugReport()` | any |
| `HeightPass` | `Add(id, order, field => ...)`: shape every new map's heights (8193², metres) before rivers and erosion; Cityworks' themes run at 100/200/300 | **worker** |
| `CwSettings` | `Load<T>(mod)`, `Build(mod, ui, settings, changed)`: fields marked `[Setting("Label", min, max)]` become toggles, sliders, dropdowns, text boxes; nested classes saved | main |
| `Dev` | `DumpUI(transform)` (hierarchy, texts, sprites, what buttons call), `Describe(obj)`, `Save(name, text)`: look inside the running game | main |
| `LotKey` | `Of(lot)`, `Resolve(key)`: a lot id that stays right when indices are reused | main |

Every handler and patch body runs in its own try/catch. A broken handler is logged with its mod's name, and everything else keeps running.

## Recipes

**Save a value with the city**
```csharp
var stats = CityData.Get("my.mod", "stats", () => new MyStats());   // live object: change it, it is saved
stats.visits++;
```

**Remember something per lot**
```csharp
CwEvents.LotBuilt += lot => { var n = CityData.Lots<int>("my.mod"); n[lot] = n[lot] + 1; };
```
Ask `CityData` each time instead of keeping the store in a field: a new city replaces it.

**Patch a game method safely**
```csharp
if (!Patches.Postfix(typeof(Budget), "CashIn", c => CwLog.Info("paid")))
    CwLog.Warn("my feature is off in this game version");
```

**Work from a worker thread**
```csharp
Task.Run(() => { var result = Heavy(); Cw.Post(() => Apply(result)); });
```

**Do something to every lot without a stutter**
```csharp
Perf.Spread(Lots.All(), lot => Repaint(lot), msPerFrame: 2f, done: () => Say.Toast("done"));
```

**A Ctrl+key hotkey that only works with a tool open**
```csharp
Hotkeys.Register(MyMod.Instance, "flip", "Flip the thing", KeyCode.F, KeyMods.Ctrl, when: () => ToolManager._.openMainTool == "zoning")
       .Pressed += Flip;
```

## Rules the library follows (and that your mod should too)

- **Never loop over all lots every frame.** Use the events, or `Perf.Spread`.
- **Reset per-city state at `CwEvents.SceneReady`.** The mod object lives for the whole game session.
- **Touch game objects only on the main thread.** Map generation runs on a worker; use `Cw.Post`.
- **Clone the game's own UI controls rather than drawing your own.** Reskin mods (Modern UI) then style yours too.
- **Never call `Loc.ClearModTexts()`.** It wipes every mod's texts.
