---
title: Safe patches for game methods
---

# Safe patches for game methods

When no event covers what you need, you can run code before or after any game method. `Patches` wraps Harmony so that a game update, or a bug in your code, cannot take your mod or the city down. You will build three patches: a speed cap (a prefix that changes an argument), a lower parking threshold (a postfix that changes a result), and a health report for your patches.

## What you get over plain Harmony

- A method that a game update removed or renamed logs one line and returns `false` from `Patches.Postfix` or `Patches.Prefix`. Plain Harmony throws, and an exception in `OnLoad` removes your whole mod.
- Your body runs inside a try/catch. After 5 failures Cityworks switches that body off for the session, so one bug cannot stop a method the simulation calls every day.
- Many mods can patch one method. Cityworks installs a single Harmony patch per method and runs the bodies in an order you set.
- `Patches.Health()` reports every patch and its state.

## Example 1: a prefix that changes an argument

A prefix runs before the game's method. Its body returns `true` to let the game's method run, or `false` to skip it. The patch below caps the game speed at 2.

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class SpeedCap
    {
        [CwEntry]
        public static void Run()
        {
            bool patched = Patches.Prefix(typeof(MainInterface), nameof(MainInterface.SetGameSpeed), ctx =>
            {
                if ((int)ctx.Args[0] > 2) ctx.Args[0] = 2;   // the game's method sees the new value
                return true;                                // false would skip it
            });
            if (!patched) CwLog.Warn("Speed cap is off in this game version");
        }
    }
}
```

The body gets a `Patches.Context`:

| Member | Holds |
|---|---|
| `Instance` | The object the method runs on. Null for a static method |
| `Args` | The method's arguments as `object[]`. A prefix can change them |
| `Result` | The return value. A postfix can replace it. A prefix that returns `false` sets it |
| `Method` | The `MethodBase` that is patched |

## Example 2: a postfix that changes a result

A postfix runs after the game's method. The next patch makes a lot require underground parking from 8 floors, where the game starts at 10.

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class ParkingRule
    {
        [CwEntry]
        public static void Run()
        {
            Patches.Postfix(typeof(LotUnit), nameof(LotUnit.RequireUndergroundParking), ctx =>
            {
                if ((bool)ctx.Result) return;
                var lot = (LotUnit)ctx.Instance;
                if (lot.data != null && lot.data.floorsReal >= 8) ctx.Result = true;
            });
        }
    }
}
```

Cast `ctx.Result` and `ctx.Args` entries to the real type. A cast that fails counts as a failure of your body.

## Order, and several patches on one method

Both methods take an `order` (default 0). Lower values run first, and equal values keep the order in which you added them. This matters when two mods change the same argument or result:

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class OrderedPatch
    {
        [CwEntry]
        public static void Run()
        {
            // runs after every patch with a lower order
            Patches.Postfix(typeof(Budget), "CashIn", ctx => CwLog.Info("books closed"), order: 100);
        }
    }
}
```

Rules for several patches on one method:

- Every prefix registered through `Patches` runs, even after another prefix returned `false`. The game's method is skipped when any of them returned `false`.
- Skipping the game's method changes the behavior that other mods count on. Return `false` with care.
- The lookup finds private methods too.
- To pick an overload, pass its parameter types: `Patches.Postfix(typeof(Foo), "Bar", body, args: new[] { typeof(int) })`.

## Check your patches

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class PatchReport
    {
        [CwEntry(Order = 100)]
        public static void Run()
        {
            Cw.After(5f, () =>
            {
                foreach (var patch in Patches.Health())
                    CwLog.Info($"{patch.Key}: {patch.Value}");   // "ok, 1234 calls, 0 failures" or "off after 5 failures"
            }, realtime: true);
        }
    }
}
```

Each key reads `Type.Method by YourAssembly`. `CwLog.BugReport()` includes the same lines.

## Find the method to patch

Before you patch, look at what the game does. `Dev` writes what it sees to a text file:

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class LookAround
    {
        // call it from a hotkey or an event while the zoning panel is open
        public static void Dump()
        {
            string panel = Dev.Save("zoning-panel", Dev.DumpUI(LotDesigner._.transform));
            string state = Dev.Save("world", Dev.Describe(World._));
            CwLog.Info("Wrote " + panel + " and " + state);
        }
    }
}
```

- `Dev.DumpUI(transform)` lists a UI hierarchy: each object with its components, texts, sprites and the methods its buttons call. Those method names are good patch targets.
- `Dev.Describe(object)` lists the public fields and properties of an object, one level deep by default.
- `Dev.Save(name, text)` writes into the `dev` folder inside Cityworks' settings folder and returns the path.

The game's code is in `Assembly-CSharp.dll`. Open it with ILSpy or dnSpy to read method bodies.

## Good to know

- **A patch body runs on the thread that calls the game method**, almost always the main thread. Touch Unity objects from the main thread (`Cw.IsMainThread`). If you are not on it, queue the work with `Cw.Post`.
- **A game update can change a signature.** A method that still exists with other arguments will make your `ctx.Args` casts fail. After 5 failures the body goes off. Check the log after each game update.
- **A missing method returns `false`.** Read the result and turn your feature off, or at least log it.
- **A body that is switched off stays off** until the game restarts.
- **Do not patch what an event gives you.** `CwEvents` already patches many methods once, and shares them. Use the event.
- **Keep bodies short.** A patch on a simulation method runs thousands of times a day. Use `Perf.Time` (see [Threads and big jobs](threads-and-big-jobs.html)) to measure.
- **Postfix bodies run when a prefix skipped the game's method.** Harmony runs postfixes either way. Check your assumptions about `Result` in that case.
- **Never call `Loc.ClearModTexts()`.** It removes the texts of every mod.
