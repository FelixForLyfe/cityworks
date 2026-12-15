---
title: Threads and big jobs
---

# Threads and big jobs

A city can hold 10,000 lots, and Unity lets one thread, the main thread, touch game objects. This guide shows the tools for work that is too big or too slow for one frame: `Cw.Post` to hand results back from a worker thread, `Cw.After` and `Cw.Run` for timers and coroutines, `Perf.Spread` to cut a big loop into slices, and `Perf.Time` to measure. You will wire each one to a hotkey so you can run it in a city.

## The rules

- Game objects (`LotUnit`, `Transform`, UI) belong to the **main thread**. Reading them from a worker gives wrong values or crashes the game.
- A worker may use plain data: numbers, strings, lists, `Vector2` and `Vector3` values.
- `Cw.IsMainThread` tells you where you are.
- Map generation runs on a worker too, which is why `HeightPass` bodies follow the same rule (see [Map themes and terrain](map-themes.html)).

## Hand work to a worker, and the result back

Copy what you need into plain data on the main thread, compute on a worker, and use `Cw.Post` to return to the main thread:

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class WorkerDemo
    {
        // average distance of the lots from their middle, in metres
        public static void MeasureSpread()
        {
            var centres = new List<Vector2>();
            foreach (LotUnit lot in Lots.All()) centres.Add(new Vector2(lot.data.center.x, lot.data.center.z));
            if (centres.Count == 0) { Say.Toast("No lots yet"); return; }

            Task.Run(() =>
            {
                try
                {
                    Vector2 mean = Vector2.zero;
                    foreach (Vector2 c in centres) mean += c;
                    mean /= centres.Count;
                    double sum = 0;
                    foreach (Vector2 c in centres) sum += Math.Sqrt((c - mean).sqrMagnitude);
                    double average = sum / centres.Count;
                    Cw.Post(() => Say.Toast($"{centres.Count} lots, {average:N0} m from the middle on average"));
                }
                catch (Exception e) { CwLog.Error("MeasureSpread", e); }
            });
        }
    }
}
```

`Cw.Post(action)` queues the action for the next frame on the main thread. It never runs inside the caller, even when you call it from the main thread. `CwLog` is safe from any thread: lines from a worker wait for the main thread.

## Run something later

`Cw.After(seconds, action, realtime = false)` waits in game time, so the wait pauses with the game and shrinks with speed. Pass `realtime: true` to wait in real seconds. `Cw.Run(IEnumerator)` starts a coroutine on a runner that lives for the whole session, and `Cw.Stop` ends it.

```csharp
using System.Collections;
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class TimerDemo
    {
        static Coroutine countdown;

        [CwEntry]
        public static void Run()
        {
            CwEvents.LotBuilt += lot => Cw.After(10f, () =>
            {
                if (lot != null && lot.data != null) CwLog.Info($"Lot {lot.data.lotIndex} stood for 10 game seconds");
            });

            Hotkeys.Register(MyMod.Instance, "countdown", "Start a countdown", KeyCode.K, KeyMods.Ctrl).Pressed += () =>
            {
                Cw.Stop(countdown);
                countdown = Cw.Run(Countdown(3));
            };
        }

        static IEnumerator Countdown(int from)
        {
            for (int i = from; i > 0; i--)
            {
                Say.Toast(i.ToString(), 1f);
                yield return new WaitForSecondsRealtime(1f);
            }
            Say.Toast("Go!");
        }
    }
}
```

A coroutine that throws is logged and ends. It does not break the runner or other coroutines.

For work that must run every frame, `Cw.Frame` is an event on the main thread, raised after the game's own `Update`. Keep its handlers cheap, and do not loop over all lots in it.

## Spread a big loop over frames

`Perf.Spread(items, work, msPerFrame, done)` runs `work` on each item for about `msPerFrame` milliseconds per frame, then waits for the next frame. 10,000 lots finish in a moment, with no stutter.

```csharp
using System.Collections.Generic;
using System.Linq;
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class SpreadDemo
    {
        [CwEntry]
        public static void Run()
        {
            Hotkeys.Register(MyMod.Instance, "census", "Count lots by class", KeyCode.J, KeyMods.Ctrl).Pressed += CountByClass;
        }

        static void CountByClass()
        {
            var counts = new Dictionary<RCI, int>();
            var lots = Lots.All().ToList();                      // a copy: the city can change while the job runs
            Perf.Spread(lots, lot =>
            {
                if (lot == null || lot.data == null) return;     // the lot went away in the meantime
                counts.TryGetValue(lot.rci, out int n);
                counts[lot.rci] = n + 1;
            },
            msPerFrame: 2f,
            done: () => Say.Toast(string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value}"))));
        }
    }
}
```

`Spread` returns the coroutine. Pass it to `Cw.Stop` to cancel the job, for example when the player starts a new city:

```csharp
using System.Linq;
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class CancelDemo
    {
        static Coroutine job;

        [CwEntry]
        public static void Run()
        {
            CwEvents.SceneReady += () => { Cw.Stop(job); job = null; };
            CwEvents.CityReady += fromSave =>
                job = Perf.Spread(Lots.All().ToArray(), lot => { /* refresh the lot */ }, 1.5f);
        }
    }
}
```

## Measure with Perf.Time

`Perf.Time("name")` returns a disposable. Wrap the code you want to time in a `using` block. `Perf.Report()` returns the totals, slowest first.

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class TimeDemo
    {
        public static int CountBuilt()
        {
            int n = 0;
            using (Perf.Time("count built"))
            {
                foreach (LotUnit lot in Lots.All())
                    if (lot.data.state == LotState.Built) n++;
            }
            return n;
        }

        public static void Show() => CwLog.Info(Perf.Report());   // "count built: 1.2 ms in 3 runs, 0.400 ms each"
    }
}
```

## Good to know

- **Never loop over all lots every frame.** Use events, or `Perf.Spread`.
- **`Lots.All()` reads the live lot array.** Copy it with `ToList()` or `ToArray()` before a spread job, as the example does.
- **A slice is not interrupted.** `Perf.Spread` checks the clock after each item, so one slow item can still cost a frame. Split such work into smaller items.
- **An exception inside `work` is logged and the loop goes on** with the next item. The `done` callback still runs.
- **Spread jobs start on the main thread.** Call `Perf.Spread`, `Cw.Run` and `Cw.After` from the main thread. From a worker, call them inside `Cw.Post`.
- **`Cw.Post`, `CwLog` and `Cw.IsMainThread` are safe from every thread.** Call the rest of the library from the main thread.
- **Jobs outlive the city.** A coroutine keeps running after the player leaves a city. Stop it at `SceneReady` as shown above, or check that your data still exists.
- **Game time and real time differ.** `Cw.After` pauses when the game pauses. Use `realtime: true` for UI work.
