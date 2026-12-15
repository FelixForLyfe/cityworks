---
title: Zoning styles from code
---

# Zoning styles from code

Cityworks adds a **Style** checklist to the zoning panel. It lets a player limit new zones to the game's own styles, to one building pack, or to one kind of building inside a pack. `CityworksApi` exposes the same choices to your code. You will list the styles on offer, cycle the zoning style with a hotkey, give a lot a style when it is zoned, and ask which building styles fit a choice.

## Style tokens

A style choice is a **token**, a string:

| Token | Meaning |
|---|---|
| `CityworksApi.AllStyles` (`""`) | Any style: the game's own random pick |
| `CityworksApi.VanillaOnly` | The game's own styles only |
| `CityworksApi.PackStyles("My Pack")` | Every style of one mod, by its title in `mod.json` |
| `CityworksApi.KindStyles("My Pack", "Fachwerk")` | One kind of a mod's styles |
| Tokens joined with `|` | Any of them, as when the player ticks several boxes |

A **kind** is an item name without its last word, when several items share that start. "Fachwerk Slate" and "Fachwerk Red" are kind "Fachwerk". An item that shares its start with no other is its own kind.

Join tokens to mix them:

```csharp
string token = CityworksApi.VanillaOnly + "|" + CityworksApi.KindStyles("My Pack", "Fachwerk");
```

## The members

| Member | What it does |
|---|---|
| `StyleChoices` | What the Style checklist offers, in order, as `(label, token)` pairs |
| `ZoningStyle` | The choice new zones get. Read or set it. Setting it moves the checklist too |
| `GetLotStyle(lotIndex)` | A lot's saved choice (`AllStyles` when it has none) |
| `SetLotStyle(lotIndex, token)` | Gives a lot a choice. It is saved with the city and applies from the lot's next rebuild |
| `StyleFits(set, token)` | Whether a building style (an entry of `BuildingSets.lod0Sets`) fits a token |

Call these once a city runs (from `CityReady` on). Before that the lists are empty.

## Example: cycle the zoning style with a hotkey

```csharp
using System.Linq;
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class StyleCycler
    {
        [CwEntry]
        public static void Run()
        {
            Hotkeys.Register(MyMod.Instance, "cycle-style", "Next zoning style", KeyCode.Y, KeyMods.Ctrl).Pressed += () =>
            {
                var choices = CityworksApi.StyleChoices;
                if (choices.Count == 0) { Say.Toast("No styles yet: open a city first"); return; }
                int at = choices.ToList().FindIndex(c => c.token == CityworksApi.ZoningStyle);
                var next = choices[(at + 1) % choices.Count];
                CityworksApi.ZoningStyle = next.token;
                Say.Toast("Zoning style: " + next.label);
            };
        }
    }
}
```

`StyleChoices` is an `IReadOnlyList` of tuples, so it has no `FindIndex`. The example copies it with `ToList()`.

## Example: pick a pack for every new zone

When the player zones a lot, give it a style from your own pack. The lot builds with that style from its next rebuild on, and keeps it when it grows into a richer class.

```csharp
using System.Linq;
using Cityworks;

namespace MyCityMod
{
    public static class PackZoner
    {
        const string Pack = "My Building Pack";    // the pack's title in its mod.json

        [CwEntry]
        public static void Run()
        {
            CwEvents.LotZoned += lot =>
            {
                string token = CityworksApi.PackStyles(Pack);
                bool known = CityworksApi.StyleChoices.Any(c => c.token == token);
                if (!known) { CwLog.Once("pack-missing", $"{Pack} is not loaded: zoning keeps the game's styles"); return; }
                CityworksApi.SetLotStyle(lot.data.lotIndex, token);
            };
        }
    }
}
```

Check `StyleChoices` first, as above, so a missing pack does not change anything. A kind that a lot's building family lacks falls back to the styles of the same mod.

## Example: which building styles fit a token

`StyleFits` takes an entry of the game's style list for a family. `Assets._.GetBuildingSets(lot)` gives the family of a lot, and `lod0Sets` holds its styles.

```csharp
using System.Linq;
using Cityworks;

namespace MyCityMod
{
    public static class StyleInspector
    {
        // log the styles of this lot's family that fit the zoning choice
        public static void Log(LotUnit lot)
        {
            Set[] styles = Assets._.GetBuildingSets(lot).lod0Sets;
            string token = CityworksApi.ZoningStyle;
            var fit = styles.Where(s => CityworksApi.StyleFits(s, token)).Select(s => s.name).ToList();
            CwLog.Info($"{fit.Count} of {styles.Length} styles fit '{token}': {string.Join(", ", fit)}");
        }
    }
}
```

A style's `name` reads `Pack title / Item name`. A style from the game's own set has no mod behind it.

## Read what a lot has

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class StyleToast
    {
        [CwEntry]
        public static void Run()
        {
            CwEvents.LotSelected += lot =>
            {
                if (lot == null) return;
                string token = CityworksApi.GetLotStyle(lot.data.lotIndex);
                Say.Toast(token.Length == 0 ? "Any style" : "Style choice: " + token);
            };
        }
    }
}
```

## Good to know

- **Main thread.** Call the style members from events, hotkeys and your entry method.
- **Tokens are text, so compare them as text.** Match `StyleChoices` entries by `token`, never by `label`. Labels follow the player's language.
- **`SetLotStyle` changes the choice, not the building.** The lot keeps its look until the game rebuilds it.
- **The choice is saved with the city.** `GetLotStyle` returns it after a load.
- **A pack title must match `mod.json`.** `PackStyles("my building pack")` is a different token.
- **The checklist takes `|`-joined tokens.** A joined token matches a style if any part does.
- **Your own styles come from a building pack.** See [Making a building pack work with Cityworks](building-packs.html) for the naming that creates kinds, Mixed styles and more.
