---
title: Map themes and terrain
---

# Map themes and terrain

A **map theme** changes the nature of a new map: which trees grow, how the ground and sea look, the light, and the shape of the land. A theme is one JSON file in your mod's folder, and it needs no code. When a theme needs terrain that the JSON cannot describe, a `HeightPass` in C# shapes the height map. You will write a theme file, add your own tree species, shape land with landforms, choose a theme from code, and write a custom terrain pass.

## Where the file goes

```text
My Theme Mod\
  mod.json
  Cityworks\
    mapthemes\
      highland-fjord.json
      textures\             (optional PNGs your theme points to)
```

Cityworks reads every `*.json` in `Cityworks\mapthemes` of each active mod. Players pick a theme under **Nature** in the new-map panel's extra options (the "..." button). The game remembers the last pick, and each city saves its theme so the look returns when the city loads.

A mod whose content is `mod.json` and this folder is a complete theme mod. Add `"dependencies": ["<Cityworks Workshop id>"]` to its `mod.json`.

## A first theme

```json
{
  "id": "highland-fjord",
  "name": "Highland fjord",
  "flora": [
    { "from": "MiddleMan", "to": ["Pine", "Pine", "SummerKing", "none"] },
    { "from": "Manila", "to": ["Summer55", "Pine"], "wet": ["MiddleMan"] }
  ],
  "wetFrom": 110,
  "ground": [
    { "layer": "WildGrass", "tint": [0.62, 0.78, 0.55] },
    { "layer": "Cliffs", "tint": [0.80, 0.82, 0.88] },
    { "layer": "Sand", "lookOf": "Gravel", "tint": [0.95, 0.95, 1.0] }
  ],
  "plants": [
    { "species": "Pine", "leaves": [0.70, 0.90, 0.80] }
  ],
  "sea": [
    { "name": "_WaterColor", "color": [0.03, 0.09, 0.12] },
    { "name": "_SwellHeight", "value": 2 }
  ],
  "light": {
    "temperature": -8,
    "saturation": -6,
    "fog": 3500,
    "fogHeight": 300,
    "fogColor": [0.70, 0.78, 0.85]
  },
  "landforms": [
    { "type": "fjords", "count": 3, "length": [1500, 3000], "width": [120, 260], "depth": 60, "walls": 160, "branches": 1 },
    { "type": "cliffs", "share": 0.3, "height": [30, 80], "width": 160, "face": 8, "stacks": 1 },
    { "type": "erosion", "share": 1 }
  ]
}
```

What each part does:

- **`id`** is what cities save. Keep it for good once you publish. It defaults to the file name. **`name`** is what the picker shows.
- **`flora`** swaps the species the game picked for each 4 m cell of wild land (and the trees and bushes on lots). `to` lists the replacements, and the game picks one per cell, so a name you repeat gets picked more often. `"none"` leaves the cell bare. `wet` is a second list for the map's wettest cells (river banks, shores, hollows), and `wetFrom` (0 to 255, default 110) sets how wet a cell must be.
- **`ground`** changes the game's ground layers: `WildGrass`, `Lawn`, `DirtLayer`, `Sand`, `Gravel`, `Cliffs`. `lookOf` gives a layer another layer's textures, and `tint` multiplies its colour. The game caps tint at 1, so a tint can darken the ground or shift its hue, and never brightens it.
- **`plants`** recolours species: `leaves`, `bark`, or `color` for every part. The colour multiplies the species' own and may go above 1, so `[1.7, 0.6, 0.3]` turns green leaves to autumn red.
- **`sea`** sets properties of the water material: a `color` (RGB) or a `value`. A property you leave out keeps the game's value.
- **`light`** sets the mood while the theme is on: `temperature`, `tint`, `saturation`, `contrast` (each -100 to 100), `exposure` (EV), `filter` (RGB), and haze with `fog` (metres you can see through it), `fogHeight` (the sea lies at 40) and `fogColor`. Leave `light` out to keep the game's own light.
- **`landforms`** adds fjords, cliffs, domes, mesas, towers, knolls and drumlins while the map is made. Each has a `type` and its own numbers (see below).

Flora swaps happen when the map is made. A city keeps its trees after that, even if the theme mod goes away. The ground, sea and light are set again at every load from the saved theme id.

### Species names

| Group | Species |
|---|---|
| Broadleaf | MiddleMan, BroadstateYoung |
| Conifers | Pine, SummerKing, Summer55 |
| Palms | Ralf, Ralfino, Raphaella |
| Tropical | Manila, Olongapo, Acacia 1 |
| Umbrella pine | SummerBonzai |
| Bushes | RiftBush, Rosier, Lilac, Small Bush |
| Grasses | Wild_A, Wild_B, Wild_C, Wild_D |

An unknown species name in `flora` or `plants` logs a warning and skips that entry.

## Your own tree species

`species` builds new trees from the game's own. Each one borrows a tree slot that your theme does not use (`slot`), and fills it with a reshaped copy of another tree (`from`):

```json
{
  "id": "redwood-coast",
  "name": "Redwood coast",
  "species": [
    { "name": "Coast redwood", "slot": "Olongapo", "from": "Pine", "height": 2.6, "width": 0.9, "taper": 0.55, "trunk": 1.6 }
  ],
  "flora": [
    { "from": "MiddleMan", "to": ["MiddleMan", "Coast redwood"] }
  ]
}
```

The shape fields are `height`, `width`, `taper` (0 to 1, narrows the crown toward the top), `flat` (0 to 1, presses the crown down), `droop` (0 to 1, hangs the branch tips), `trunk` (base girth) and `lean` (degrees). More fields: `tiers`, `tierDrop` and `tierGrow` (conifers), `lift`, `stems`, `stemLean`, `jitter`, `sizes`, `"mesh": "boulder"` (a half-buried rock instead of a tree), and `leaves` and `bark` (PNG paths next to the theme file, painted on the source species' atlas). Use the species `name` in `flora` and `plants` as you use any species.

Slots and sources must be tree species, and each slot may be used once per theme. A city saved with the theme shows the slot's own species again when the theme is missing.

Every tree species from every installed theme also gets a species of its own and a button in the tree tool (Terrain > Flora), so players can plant it on any map. Its tooltip shows your `name`. Boulders (`"mesh": "boulder"`) stay out of the menu. Cityworks numbers these species in the order it first meets them and keeps the numbers in `Cityworks/flora-ids.txt` in the game's data folder, because cities save trees by number. A city with planted theme trees needs the theme mod to show them.

## Land: landforms, dunes and terraces

```json
{
  "id": "dune-sea",
  "name": "Dune sea",
  "flora": [
    { "from": "MiddleMan", "to": ["none", "none", "none", "Acacia 1"] },
    { "from": "Manila", "to": ["none", "Acacia 1"] }
  ],
  "ground": [
    { "layer": "WildGrass", "lookOf": "Sand", "tint": [1.0, 0.90, 0.70] },
    { "layer": "Lawn", "lookOf": "Sand", "tint": [1.0, 0.92, 0.75] }
  ],
  "grassTint": { "dry": [1, 1, 1], "moist": [1, 1, 1], "wet": [1, 1, 1] },
  "mapColors": {
    "low": [0.87, 0.80, 0.60],
    "hills": [0.90, 0.75, 0.50],
    "sand": [0.87, 0.80, 0.60],
    "forest": [0.45, 0.50, 0.25],
    "trees": 0.15
  },
  "dunes": { "height": 18, "length": 220, "wind": 60, "flatten": 0.6 },
  "landforms": [
    { "type": "mesa", "density": 0.3, "radius": [80, 200], "height": [40, 90] }
  ]
}
```

- **`dunes`** raises wind-blown ridges: `height` in metres, `length` from crest to crest in metres, `wind` as a direction in degrees, and `flatten` (0 to 1) to press hills toward a plain first. Beaches and cliffs keep their shape.
- **`terraces`**, such as `{ "step": 16, "cliff": 0.32 }`, cuts the land into flat benches with steep risers. `step` is the bench height in metres and `cliff` is the share of each step that is cliff. It overrides the player's own mountain settings, so use it with care.
- **`landforms`** entries are `fjords` (`count`, `length`, `width`, `depth`, `walls`, `branches`), `cliffs` (`share`, `height`, `width`, `face`, `stacks`), `dome`, `mesa`, `tower`, `knoll` and `drumlin` (each `density` per km2, `radius` [min, max] and `height` [min, max]), and `erosion` (`share`, default 1). The numbers `[min, max]` are metres. No face is steeper than about 52 to 64 degrees, because the game's terrain texture streaks on anything steeper.
- **`mapColors`** paints the new-map panel's preview map. Left out, the colours come from your `ground`.
- **`grassTint`** sets the wild grass tint for `dry`, `moist` and `wet` ground. On bare sand or snow, set all three to `[1, 1, 1]`, or wet hollows show as lime patches.

A theme with `dunes` or `terraces` makes the map again with the same seed when the player picks it on the new-map screen. Maps made from a heightmap image get neither, and no landforms either.

The [API page](../api.html) lists every field of the theme file, including `texture` and `normal` for your own ground images.

## Choose a theme from code

`CityworksApi` lists the themes the active mods give and lets you pick one the way the **Nature** picker does:

```csharp
using System.Linq;
using Cityworks;
using UnityEngine;

namespace MyCityMod
{
    public static class ThemePicker
    {
        [CwEntry]
        public static void Run()
        {
            Hotkeys.Register(MyMod.Instance, "next-theme", "Next map theme", KeyCode.T, KeyMods.Ctrl | KeyMods.Alt).Pressed += () =>
            {
                var themes = CityworksApi.MapThemes;
                if (themes.Count == 0) { Say.Toast("No map themes are installed"); return; }
                var list = themes.ToList();
                int at = list.FindIndex(t => t.id == CityworksApi.CurrentMapTheme);
                var next = list[(at + 1) % list.Count];
                CityworksApi.ChooseMapTheme(next.id);
                Say.Toast("Map theme: " + next.name);
            };
        }
    }
}
```

`CurrentMapTheme` is the theme id of the city or new map, and `""` means the game's own nature. `ChooseMapTheme("")` removes the theme. On the new-map screen the flora grows again. In a running city the ground and sea change, and the trees stay as the map made them.

## Shape the terrain with HeightPass

For land that JSON cannot describe, add a **height pass**. The game makes a new map as a height field of 8193 by 8193 pixels, one per metre, and `HeightPass` lets your code change it before rivers are guided and the ground erodes, so rivers and erosion follow your shapes. Cityworks' own themes run at orders 100 (terraces), 200 (dunes) and 300 (landforms). Pick a higher order to work on their result, or a lower one to run first.

The pass below digs a round crater at a place picked from the map's seed. It runs for the theme `craters` and skips every other map.

```csharp
using System;
using Cityworks;

namespace MyCityMod
{
    public static class CraterPass
    {
        [CwEntry]
        public static void Run()
        {
            HeightPass.Add("my.city.mod.crater", 400, DigCrater);
        }

        // runs on a worker thread: no Unity objects here
        static void DigCrater(HeightField f)
        {
            if (f.Theme != "craters") return;
            var rng = new Random((int)f.Seed);                       // the same seed gives the same map
            float worldX = rng.Next(-2500, 2500), worldZ = rng.Next(-2500, 2500);
            const float radius = 300f, depth = 40f;

            var (cx, cz) = HeightField.ToPixel(worldX, worldZ);
            int r = (int)radius;
            for (int z = Math.Max(0, cz - r); z <= Math.Min(HeightField.N - 1, cz + r); z++)
                for (int x = Math.Max(0, cx - r); x <= Math.Min(HeightField.N - 1, cx + r); x++)
                {
                    float d = (float)Math.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)) / radius;
                    if (d >= 1f) continue;
                    float bowl = 0.5f * (1f + (float)Math.Cos(Math.PI * d));   // 1 in the middle, 0 at the rim
                    f[x, z] = Math.Max(0f, f[x, z] - depth * bowl);
                }
            CwLog.Info($"crater at {worldX:0}, {worldZ:0}, sea level {f.SeaLevel} m");
        }
    }
}
```

The matching theme file, `craters.json`, can be as small as:

```json
{ "id": "craters", "name": "Crater lands", "ground": [ { "layer": "Cliffs", "tint": [0.85, 0.8, 0.75] } ] }
```

The `HeightField` you receive:

| Member | Meaning |
|---|---|
| `f[x, z]` | Height in metres at pixel column `x`, row `z`. Get and set |
| `Pixels` | The raw `ushort` pixels (65535 = 1500 m), row by row at index `z * N + x`. Change them in place |
| `HeightField.N` | 8193, the pixels per side |
| `HeightField.ToWorld(x, z)` | World position in metres (the map centre is 0) of a pixel. Row 0 is the north edge |
| `HeightField.ToPixel(worldX, worldZ)` | The pixel of a world position |
| `SeaLevel` | Sea level in metres |
| `Seed` | The map's seed |
| `Theme` | The Cityworks theme id chosen, `""` for none |

`HeightPass.Add` with an id you used before replaces that pass. `HeightPass.Remove(id)` removes one, and `HeightPass.Ids` lists the passes in running order with their orders.

## Good to know

- **The pass runs on a worker thread.** Touch no Unity object, and log with `CwLog`. Heights are plain numbers, and heights from 0 to 1500 m are the allowed range.
- **A pass that throws is logged and skipped.** The map is still made.
- **Check `f.Theme`.** Without a check your pass shapes every new map of every player.
- **Make it deterministic.** Seed your random numbers from `f.Seed` so a seed gives the same map each time.
- **Limit your loops.** The field holds 67 million pixels. A loop over all of them takes seconds. Work on the area you change, as the crater does.
- **A custom heightmap image skips passes.** The game does not guide rivers on those maps.
- **Keep `id` stable.** Cities save the theme id. If you rename it, old cities lose the look.
- **Cityworks reads the theme files when a scene starts.** After you edit one, return to the menu and start the map again.
- **Textures** (`texture`, `normal`, `leaves`, `bark`) are paths relative to the theme file. A missing file logs a warning and the game's own look stays.
- **Two mods with one theme id:** the second is skipped with a warning.
