---
title: Streets and house numbers from code
---

# Streets and house numbers from code

The game knows road segments (one spline from junction to junction) and nothing else. Cityworks chains segments that carry straight on through a junction into **streets**, names each street, and numbers the homes along it. This guide shows how to read and change those names and numbers from code, and how to ship your own name lists.

Street names and house numbers are off until an active mod asks for them: a `Cityworks/streetnames.json` switches on street names, and `housenumbers` in `Cityworks/features.txt` switches on house numbers. A code mod can ship that file too. Check with `CwFeatures.On(CwFeatures.StreetNames)` before you rely on names. See [Switching Cityworks features on](features.html).

## How streets work

- Segments whose ends meet within 30 m and turn less than 40 degrees through a junction belong to one street.
- Names come from the street's position, so they stay the same across saves and change when the player rebuilds a street.
- Players rename a street by clicking its road with no tool open. Renames are saved with the city.
- Home numbers count along the street from its start: odd numbers on the left, even on the right.
- Residential lots in a mod's building style get numbers. The game's own buildings do not. A style needs number plates to show them (see [Making a building pack work with Cityworks](building-packs.html)).

## The members

| Member | What it does |
|---|---|
| `GetStreetName(roadIndex)` / `GetStreetName(lot)` | A road segment's or a lot's street name, or null for paths |
| `SetStreetName(roadIndex, name)` | Renames the street of that road and saves it with the city. Null or `""` brings back the automatic name. Returns false when the road has no street |
| `GetHouseNumber(lot)` | A lot's number. 0 when it has none |
| `StreetNamesVisible` | Show or hide the names drawn over the roads. Kept until the game closes |
| `HouseNumbersVisible` | Show or hide every number. Kept until the game closes |
| `RenumberHouses()` | Counts every road again. Cityworks does it when lots or roads change |

A road index is a position in `RoadManager.allRoads`. A lot's own road is `lot.data.accessAllRoadsIndex`.

## Example: show a lot's address

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class AddressToast
    {
        [CwEntry]
        public static void Run()
        {
            CwEvents.LotSelected += lot =>
            {
                if (lot == null) return;
                string street = CityworksApi.GetStreetName(lot);
                int number = CityworksApi.GetHouseNumber(lot);
                if (street == null) return;
                Say.Toast(number > 0 ? $"{number} {street}" : street);
            };
        }
    }
}
```

## Example: rename the selected lot's street

```csharp
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class MainStreet
    {
        [CwEntry]
        public static void Run()
        {
            Hotkeys.Register(MyMod.Instance, "main-street", "Name the selected street Main Street", KeyCode.M, KeyMods.Ctrl).Pressed += () =>
            {
                LotUnit lot = Lots.Selected;
                if (lot == null) { Say.Toast("Open a lot's panel first"); return; }
                bool ok = CityworksApi.SetStreetName(lot.data.accessAllRoadsIndex, "Main Street");
                Say.Toast(ok ? "Renamed" : "That road has no street");
            };

            Hotkeys.Register(MyMod.Instance, "street-labels", "Show or hide street names", KeyCode.N, KeyMods.Ctrl).Pressed += () =>
            {
                CityworksApi.StreetNamesVisible = !CityworksApi.StreetNamesVisible;
                CityworksApi.HouseNumbersVisible = CityworksApi.StreetNamesVisible;
            };
        }
    }
}
```

The labels and the street signs on buildings update at once after `SetStreetName`.

## Example: list every street

`GetStreetName` takes a road index, so you can walk the road array and collect the names:

```csharp
using System.Linq;
using Cityworks;

namespace MyCityMod
{
    public static class StreetDirectory
    {
        public static void Write()
        {
            var names = Enumerable.Range(0, RoadManager.allRoads.Length)
                .Select(i => CityworksApi.GetStreetName(i))
                .Where(n => n != null)
                .Distinct()
                .OrderBy(n => n)
                .ToList();
            string path = Dev.Save("streets", string.Join("\n", names));
            Say.Toast($"{names.Count} streets written to {path}");
        }
    }
}
```

Paths and walkways have no street, so their names come back null.

## Ship your own street names

Put `Cityworks\streetnames.json` in your mod's folder. It can sit in a mod that has no code. Players pick a list under **Mods > Installed > Cityworks > Options > Street names**. "Automatic" takes the first mod's list, or Cityworks' own English names when no mod gives one.

```json
{
  "first": ["Linden", "Goethe", "Schiller", "Rose"],
  "wide": ["{0}allee"],
  "normal": ["{0}straße", "{0}weg"],
  "small": ["{0}gasse"]
}
```

- **`first`** lists the first words. A file with no `first` words is ignored.
- **`{0}`** in the other lists stands for a first word. Cityworks combines every first word with every pattern, so 4 words and 3 patterns give 12 names. It picks one from the street's position, so the same street gets the same name in every save.
- **`wide`** serves roads 18 m wide and more, **`small`** serves streets under 120 m, and **`normal`** serves the rest. A list you leave out falls back to `normal`, so give `normal` at least one pattern.
- Cityworks writes names on the building signs with Latin-1 letters (the Western European range). A character outside that range shows as `?`.

## Good to know

- **Names exist after the city loads.** Before `CityReady` the street lists are empty and `GetStreetName` returns null.
- **A road index points into the current road array.** Read the name when you need it, and keep no road indices in your save data.
- **`RenumberHouses()` is seldom needed.** Cityworks counts again after every lot or road change. Call it after you change something Cityworks cannot see.
- **A rename follows the road, not the name.** Cityworks keys it by the midpoint of each segment, so a street that is extended or gets a junction keeps its name.
- **Visibility is a session setting.** `StreetNamesVisible` and `HouseNumbersVisible` stay as you set them across city loads, until the game closes.
- **Street names show while the camera looks down at the city.** They never appear in street-level shots.
- **Main thread.** Call these from events and hotkeys.
