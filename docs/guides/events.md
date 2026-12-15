---
title: Reacting to the game
---

# Reacting to the game

`CwEvents` gives you one place to hook every moment you may care about: the scene loading, a month passing, a lot being zoned, a road being built. You subscribe with `+=`, and you write no Harmony patch and no `Update` loop. You will build three small features: a city lifecycle log, a monthly money report, and a watcher for the zoning tool and the road network.

All events run on the main thread, and each handler runs in its own try/catch. A handler that throws is logged with its mod's name and the other handlers still run. Subscribe from your `[CwEntry]` method (see [Your first Cityworks mod](first-mod.html)).

## The events

| Group | Event | Raised when |
|---|---|---|
| Lifecycle | `SceneReady` | A scene (menu, new map, city) is ready. This comes before a saved city is rebuilt |
| | `CityReady(bool fromSave)` | A city is ready to play. The argument is true for a loaded save |
| | `CityClosing` | The city closes (menu, another city, quit) |
| | `BeforeSave(string folder)` / `AfterSave(bool ok)` | The game saves |
| | `LoadCompleted(bool ok)` | A save finished loading |
| | `Quitting` | The application quits |
| | `LanguageChanged` | The player picked another language |
| Time | `DayPassed` | A game day passed (every 2 s of game time while the city runs) |
| | `MonthStarted` | A month started (30 days) |
| | `YearStarted(int year)` | A year started. The argument counts from 1, the second year |
| | `SpeedChanged(int speed)` | The speed button changed: 0 pause, 1, 2, 3 |
| | `PauseChanged(bool paused)` | The game paused or resumed, by button, key or window |
| | `MonthlyBudget(double balance)` | The monthly budget ran. The argument is the balance after it |
| | `PassCompleted` | The simulation finished a pass over the lots (several per day) |
| Lots | `LotZoned(LotUnit)` | The player zoned a lot with the zoning tool. It is still empty |
| | `LotBuilt(LotUnit)` | A lot's building was built or rebuilt |
| | `LotRemoved(LotUnit)` | A lot is about to be removed. A redesign raises it too |
| | `LotSelected(LotUnit)` | The info panel of a lot opened. The argument is null when it closes |
| World | `RoadAdded(SplineComputer)` | A road was built or loaded |
| | `RoadsRemoving(IList<SplineComputer>)` | Roads are about to go. They are still intact |
| | `RoadNetworkChanged` | The network changed, after building or removing. Not raised during a city load |
| | `PropAdded(GameObject)` / `PropRemoving(GameObject)` | A prop was placed or loaded, or is about to go |
| | `TerrainEdited` | The terrain changed. Raised once per frame however many tiles changed |
| | `ToolChanged(string tool)` | A main tool opened (`"roads"`, `"zoning"`) or `""` when tools closed |

## Example 1: log the life of a city

Per-city state belongs in a field that you reset at `SceneReady`. Your mod object lives for the whole game session, so a counter that you never reset carries city A's numbers into city B.

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class CityLifecycle
    {
        static int builds;

        [CwEntry]
        public static void Run()
        {
            // a scene starts: forget the last city
            CwEvents.SceneReady += () => builds = 0;
            CwEvents.CityReady += fromSave => Say.Toast(fromSave ? "Welcome back" : "A new city begins");
            CwEvents.LotBuilt += lot => builds++;
            CwEvents.CityClosing += () => CwLog.Info($"City closing after {builds} build events");
        }
    }
}
```

Your `[CwEntry]` method runs in the first scene. Cityworks raises `SceneReady` for that scene right after your entry methods return, so a handler you subscribe in the entry also gets the first scene.

## Example 2: a monthly money report

`MonthlyBudget` hands you the balance after the monthly books close. Keep the last balance and show the difference.

```csharp
using System;
using Cityworks;

namespace MyCityMod
{
    public static class MonthlyReport
    {
        static double lastBalance;
        static bool haveLast;

        [CwEntry]
        public static void Run()
        {
            CwEvents.SceneReady += () => haveLast = false;
            CwEvents.MonthlyBudget += balance =>
            {
                if (haveLast)
                {
                    double change = balance - lastBalance;
                    Say.Toast($"Month {GameClock.Month + 1}: {(change >= 0 ? "+" : "-")}{Math.Abs(change):N0}");
                }
                lastBalance = balance;
                haveLast = true;
            };
            CwEvents.SpeedChanged += speed => CwLog.Info("speed " + speed);
            CwEvents.PauseChanged += paused => CwLog.Info(paused ? "paused" : "running");
        }
    }
}
```

`GameClock` reads the calendar: `Day` (0 to 29), `Month` (0 to 11), `Year`, `TotalMonths`, `Speed` and `Paused`.

## Example 3: watch tools and roads

`RoadNetworkChanged` can fire many times while a player drags a long road. React once after things settle by starting a short timer with `Cw.After`, and ignore changes that arrive while the timer runs.

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class WorldWatcher
    {
        static bool roadsPending;

        [CwEntry]
        public static void Run()
        {
            CwEvents.SceneReady += () => roadsPending = false;
            CwEvents.ToolChanged += tool =>
            {
                if (tool == "zoning") Say.Toast("Zoning: pick a Style first");
            };
            CwEvents.RoadNetworkChanged += () =>
            {
                if (roadsPending) return;
                roadsPending = true;
                Cw.After(1f, () =>
                {
                    roadsPending = false;
                    CwLog.Info($"Road network settled, {Lots.Count} lots in the city");
                }, realtime: true);
            };
            CwEvents.PropAdded += prop => CwLog.Once("first-prop", "First prop seen: " + prop.name);
        }
    }
}
```

`Cw.After(seconds, action, realtime)` waits in game time by default, so it pauses with the game. Pass `realtime: true` to wait in real seconds.

## Good to know

- **Reset per-city state at `SceneReady`.** Every city load starts a new scene, and your fields survive it.
- **Do not loop over all lots every frame.** A city can hold 10,000 lots. React to `LotBuilt` and its siblings, or use [`Perf.Spread`](threads-and-big-jobs.html).
- **`LotZoned` fires for the lot's first moment.** The lot is empty. Wait for `LotBuilt` if you need the building.
- **`LotBuilt` also fires on rebuilds.** A lot that gets a richer class or another style raises it again.
- **`LotRemoved` fires before the removal, and also for a redesign.** Read `lot.data.state` afterwards if the difference matters to you.
- **`LotSelected` passes null** when the panel closes. Check for it.
- **`CityReady(fromSave)`** is the place to start work that needs a running city. Saved data arrives before it (see [Saving data with the city](city-data.html)).
- **Some events depend on a game method.** `SpeedChanged`, `MonthlyBudget`, `LotSelected`, roads, props, `TerrainEdited` and `ToolChanged` use patches. After a game update, a feature can switch off. `Cw.Has("events.speed")` answers per feature: the names are `events.speed`, `events.budget`, `events.select`, `events.roads`, `events.props`, `events.terrain` and `events.tool`.
- **Handlers are not removed for you.** Subscribe once. Subscribing in a method that runs on every `SceneReady` adds a second handler each time.
- **Keep handlers fast.** `PropAdded` runs for every prop during a city load.
