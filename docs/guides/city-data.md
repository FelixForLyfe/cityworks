---
title: Saving data with the city
---

# Saving data with the city

`CityData` saves your mod's values inside the city's save, with no file code. You will build a mod that counts the lots a player zones, remembers how often each lot was rebuilt, and keeps a list of the city's first five lots to report which of them still stand.

## How it stores data

- Values live under a **namespace** (use your mod id) and a **key**. Any type Newtonsoft can write works: numbers, strings, lists, dictionaries, your own classes, nested classes too. A class needs a public parameterless constructor and public fields or properties.
- Objects you get from `CityData.Get` are live. Change one and the game saves the change with the city.
- The data is cleared when another city or a new map starts, and written when the game saves.
- A disabled mod's data stays in the save untouched. It is there when the mod returns.

Each namespace is saved as one JSON file named after it, so use letters, digits and dots (`my.city.mod`). An empty namespace throws.

## Example: a city scrapbook

Define a class for your values:

```csharp
using System.Collections.Generic;

namespace MyCityMod
{
    public class Scrapbook
    {
        public int zoned;                                     // lots the player zoned
        public List<string> pioneers = new List<string>();    // LotKey of the first five lots
    }
}
```

Then fill it from events:

```csharp
using System.Linq;
using Cityworks;

namespace MyCityMod
{
    public static class ScrapbookMod
    {
        const string Ns = "my.city.mod";

        [CwEntry]
        public static void Run()
        {
            CwEvents.LotZoned += lot =>
            {
                var book = CityData.Get(Ns, "scrapbook", () => new Scrapbook());
                book.zoned++;
                if (book.pioneers.Count < 5) book.pioneers.Add(LotKey.Of(lot));
            };

            // a count per lot that stays with that lot
            CwEvents.LotBuilt += lot =>
            {
                var builds = CityData.Lots<int>(Ns);
                builds[lot] = builds[lot] + 1;
            };

            CwEvents.LotSelected += lot =>
            {
                if (lot == null) return;
                var builds = CityData.Lots<int>(Ns);
                if (builds.Has(lot)) Say.Toast($"Built {builds[lot]} times");
            };

            CwEvents.YearStarted += year =>
            {
                var book = CityData.Get(Ns, "scrapbook", () => new Scrapbook());
                int standing = book.pioneers.Count(key => LotKey.Resolve(key) != null);
                Say.Toast($"Year {year}: {standing} of {book.pioneers.Count} pioneer lots still stand, {book.zoned} lots zoned");
            };
        }
    }
}
```

Walk through it:

1. `CityData.Get(Ns, "scrapbook", () => new Scrapbook())` returns the saved `Scrapbook`, or makes one with your factory and keeps it. Call it each time you need the value. A new city replaces what it returns.
2. `book.zoned++` changes the live object, so the new count is saved with no further call.
3. `CityData.Lots<int>(Ns)` gives a value per lot. Reading a lot that has no value returns the default (0 here). `Has`, `Remove`, `Count` and `All()` (every living lot with its value) round out the store.
4. `LotKey.Of(lot)` makes a text key that outlives the lot's index, and `LotKey.Resolve(key)` turns it back into a lot, or null when that lot is gone.

## Plain values

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class PlainValues
    {
        const string Ns = "my.city.mod";

        public static int NextTicket()
        {
            int ticket = CityData.Get(Ns, "ticket", () => 0) + 1;
            CityData.Set(Ns, "ticket", ticket);       // numbers are copies: store them back
            return ticket;
        }

        public static void Forget()
        {
            if (CityData.Has(Ns, "ticket")) CityData.Remove(Ns, "ticket");
        }
    }
}
```

## Rebuild caches after a load

Saved data arrives before `CityReady`. If you keep a cache that you derive from it (a set, an index), rebuild it when `CityData.Loaded` reports your namespace, and clear it at `SceneReady`:

```csharp
using System.Collections.Generic;
using Cityworks;

namespace MyCityMod
{
    public static class PioneerIndex
    {
        const string Ns = "my.city.mod";
        static readonly HashSet<string> keys = new HashSet<string>();

        public static bool IsPioneer(LotUnit lot) => keys.Contains(LotKey.Of(lot));

        // call it where ScrapbookMod adds a pioneer
        public static void Add(LotUnit lot) => keys.Add(LotKey.Of(lot));

        [CwEntry]
        public static void Run()
        {
            CwEvents.SceneReady += keys.Clear;
            CityData.Loaded += ns =>
            {
                if (ns != Ns) return;
                keys.Clear();
                foreach (string key in CityData.Get(Ns, "scrapbook", () => new Scrapbook()).pioneers) keys.Add(key);
            };
        }
    }
}
```

`CityData.Loaded` fires once per namespace that the save holds, so a new city or an old save without your data never raises it.

## Good to know

- **Main thread.** `CityData` is not thread safe. From a worker, use `Cw.Post` to come back first.
- **Numbers and strings are copies.** `CityData.Get<int>` returns a value, so call `CityData.Set` after you change it. Classes, lists and dictionaries are live.
- **Do not keep the store in a field.** `CityData.Lots<T>(ns)` and `CityData.Get` hand you objects that a new city replaces. Ask each time, as the examples do.
- **Lots are told apart by index and position.** The game reuses a removed lot's index. `LotKey` adds the lot's centre, rounded to the metre, so a new lot on an old index never inherits the old value. A lot whose centre moves gets a new key.
- **Dead lots are dropped on save.** Values for lots that no longer exist are removed when the city saves.
- **Pick the type once.** Reading a key as another type than the one you stored logs an error and returns your factory's value (or the default).
- **Use your own namespace.** Two mods that share one overwrite each other's keys.
- **Unsaved values vanish.** Data reaches the disk when the game saves the city.
- **Reset derived state at `SceneReady`.** Your own static fields do not clear themselves between cities.
