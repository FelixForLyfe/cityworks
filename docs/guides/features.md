---
title: Switching Cityworks features on
---

# Switching Cityworks features on

Cityworks installed on its own adds the pickers (zoning, roads and utilities), the remembered zoning choice and the speed keys. Everything else stays off until an active mod asks for it. A player who installs your mod gets the features your mod uses, and nothing more. Remove your mod and those features switch off again.

This guide shows how a content mod asks for a feature, and how a code mod checks which features are on.

## Ask for a feature with features.txt

Put a file named `features.txt` in a `Cityworks` folder inside your mod, one feature id per line. A `#` starts a comment.

```
Cityworks/features.txt

# Cityworks features this pack uses
housenumbers
garages
mixed
chimneys
```

| Id | What it switches on |
|---|---|
| `streetnames` | Street names on the roads, the name on street signs, renaming by clicking a road, the Street names options |
| `housenumbers` | House numbers on homes, and the Show house numbers option |
| `garages` | Garage doors instead of underground parking ramps, on lots in a mod style |
| `chimneys` | Calmer chimney smoke: one home chimney in six smokes, thin and grey |
| `mixed` | The two Mixed zones (R+C and C+O) in the zoning panel |
| `styles` | The Style row in the zoning panel. It also comes on by itself when any active mod adds building styles |
| `mapthemes` | Map themes for new maps |
| `landmarks` | The Landmarks button and panel |
| `signage` | Shop signs, posters, opening hours and door plates |

## Or ship the feature's own files

Some features switch on when your mod ships the files they read. You don't need to list these in `features.txt`.

| File or folder in your mod | Switches on |
|---|---|
| `Cityworks/streetnames.json` | `streetnames` |
| `Cityworks/mapthemes/` | `mapthemes` |
| `Cityworks/landmarks/` | `landmarks` |
| `signage.txt` | `signage` |
| `roof-corners.txt` | roof corners |
| `upper-rows.txt` | varied upper floors |
| `eras.txt` | style eras in the Style list |
| `floors.txt` | how tall each style gets |
| `shared-maps.txt` | shared texture maps |

Bus shelters need no file: Cityworks puts a prop named `Bus Shelter` at the game's bus stops when an active mod has one.

## Check features from code

`CwFeatures.On` tells you whether any active mod uses a feature. `CwFeatures.Used` lists every feature in use and the mods that asked for it.

```csharp
using Cityworks;

namespace MyMod
{
    public static class FeatureReport
    {
        [CwEntry]
        static void Start()
        {
            CwEvents.CityReady += loaded =>
            {
                if (!CwFeatures.On(CwFeatures.StreetNames)) return;      // no mod gives street names: nothing to label
                foreach (var kv in CwFeatures.Used)
                    CwLog.Info($"{kv.Key}: {string.Join(", ", kv.Value)}");
            };
        }
    }
}
```

A code mod that needs a feature can switch it on too: ship a `Cityworks/features.txt` next to your DLL.

## Good to know

- Cityworks reads the files each time a city or map loads. A mod turned on or off in the Mods window takes effect at the next load.
- The ids are lower case. Unknown ids are kept, so a future Cityworks feature can read them.
- Cityworks writes the features in use to `Player.log` as `Features in use: ...`. Look there first when a feature doesn't show up.
