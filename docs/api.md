---
title: Styles, streets and map themes
---

# Cityworks for modders

> **Writing a code mod?** The general modding library (events, city data, safe patches, hotkeys, main-thread work, game facades) is in [LIBRARY.md](library.html), with a runnable example in `examples/HelloCityworks`.

Cityworks is a library as well as a tool. Everything it does is reachable through one class, `Cityworks.CityworksApi`.

## Use it from your mod

1. Reference `Cityworks.dll` in your csproj with `<Private>false</Private>`, so you don't ship a copy.
   - Keep `Cityworks.xml` next to the DLL; it gives you the API's documentation in your editor.
2. List Cityworks' Workshop id under `"dependencies"` in your `mod.json`. Steam then installs Cityworks with your mod.
3. Call the API from `OnCityReady` onward. Before that, the lists are empty.

## Zoning styles

**Style tokens.** A token says which styles a lot may use:

| Token | Meaning |
|---|---|
| `AllStyles` (`""`) | Any style: the game's own random pick |
| `VanillaOnly` | The game's own styles only |
| `PackStyles("German Oldtown Pack")` | Every style of one mod, by its title |
| `KindStyles("German Oldtown Pack", "Fachwerk")` | One kind of a mod's styles |
| Several joined by `|` | Any of them, as the Style checklist ticks them: `VanillaOnly + "|" + KindStyles(...)` |

A kind is the item name minus its last word when items share that start: "Fachwerk Slate" and "Fachwerk Red" are kind "Fachwerk".

**Members:**

| Member | What it does |
|---|---|
| `StyleChoices` | What the Style checklist offers, in order, as (label, token) pairs |
| `ZoningStyle` | The choice new zones get. Read or set it; setting it moves the dropdown too |
| `GetLotStyle(lotIndex)` | A lot's saved choice |
| `SetLotStyle(lotIndex, token)` | Set a lot's choice. It is saved with the city and applies from the lot's next rebuild |
| `StyleFits(set, token)` | Whether a style (an entry of `BuildingSets.lod0Sets`) fits a token |

## Streets

The game has only road segments, from junction to junction. Cityworks chains segments that carry straight on through a junction into streets and names each one. Names are picked from the street's position, so they stay the same across saves.

| Member | What it does |
|---|---|
| `GetStreetName(roadIndex)` / `GetStreetName(lot)` | A road segment's or a lot's street name, or null for paths |
| `SetStreetName(roadIndex, name)` | Rename that road's street (saved with the city); null or "" brings back the automatic name. Labels and house signs update at once |
| `StreetNamesVisible` | Show or hide the names drawn over the roads |

The names show over the roads only while the camera looks down on the city, so they never appear in street-level shots. Players rename a street by clicking its road with no tool open.

**Your own street names.** Put `Cityworks/streetnames.json` in your mod's folder; players pick it in Mods > Installed > Cityworks > Options > Street names ("Automatic" takes the first mod list, else Cityworks' own English names). `{0}` is the first word:

```json
{ "first": ["Linden", "Goethe"], "wide": ["{0}allee"], "normal": ["{0}straße", "{0}weg"], "small": ["{0}gasse"] }
```

`wide` is used for roads 18 m and wider, `small` for streets under 120 m, `normal` for the rest; a missing list falls back to `normal`.

## Garages

The game's underground parking (zoning panel toggle; automatic from 10 floors) works on any non-house lot: cars drive into the building's entrance column and disappear. For mod building styles Cityworks replaces the game's entrance block (which would be painted with your facade texture) with a garage portal on the street wall. Nothing to do in your pack.

## House numbers

| Member | What it does |
|---|---|
| `GetHouseNumber(lot)` | A lot's number: counted along its street, odd on the left, even on the right. 0 when it has none |
| `HouseNumbersVisible` | Show or hide every number |
| `RenumberHouses()` | Count every road again. Cityworks does this itself when lots or roads change |

**Give your own building styles number plates:**
1. Put an `SG_BrandSign_0` empty at the bottom centre of each plate, facing out of the wall.
2. Make the plate's inner area 0.216 x 0.156 m.

Homes never get signs, so the game ignores the empty, and Cityworks draws the lot's number there. Cityworks only numbers mod styles.

**Street name plates:** put an `SG_BrandSign_1` empty at the bottom centre of a plate, facing out, with an inner area of 0.616 x 0.116 m. Cityworks writes the lot's street name there in white on enamel blue, squeezed to fit, and rewrites it when the street is renamed.

## Map themes

A map theme changes the nature of a new map: which trees and bushes grow and their colours, how the meadows, rocks and beaches look, dunes in the ground, and the colour, mood and surf of the sea. Players pick one under **Nature** in the new-map panel's extra options (the "⋯" button). The game remembers the last pick for the next map. Each city saves its theme, so its look comes back when it is loaded.

**Ship a theme:** put `Cityworks/mapthemes/<id>.json` in your mod's folder. No code is needed. Map Beautification Project is such a mod. Its `temperate.json`:

```json
{
  "id": "temperate", "name": "Temperate Europe",
  "flora": [ { "from": "Manila", "to": ["MiddleMan", "MiddleMan", "Summer55"] } ],
  "ground": [ { "layer": "WildGrass", "tint": [0.70, 0.92, 0.50] },
              { "layer": "Sand", "lookOf": "Gravel", "tint": [1.10, 1.02, 0.88] } ],
  "sea": [ { "name": "_WaterColor", "color": [0.06, 0.125, 0.105] }, { "name": "_WindSpeed", "value": 9 } ]
}
```

- **`id`** is what cities save. Keep it once published. It defaults to the file name, and `name` is what the picker shows.
- **`flora`** swaps the species the game picked for each 4 m cell of wild land, plus the trees and bushes on lots.
  - `to` lists the replacements; one is picked per cell, so repeating a name weighs it. `"none"` leaves the cell bare, which thins the plant out.
  - `wet` (optional) is a second list used on the map's wettest cells: river banks, lake shores, hollows. Use it for oases or riverside cottonwoods in a dry theme. The top-level `wetFrom` (0–255, default 110) sets how wet a cell must be, from the game's wetness map; 110 is roughly the wettest 8 % of the land.
  - Species go by their in-game names:

    | Group | Species |
    |---|---|
    | Broadleaf | MiddleMan, BroadstateYoung (young) |
    | Conifers | Pine, SummerKing, Summer55 |
    | Palms | Ralf, Ralfino, Raphaella (shrub) |
    | Tropical | Manila, Olongapo (tall), Acacia 1 |
    | Umbrella pine | SummerBonzai |
    | Bushes | RiftBush, Rosier (roses), Lilac, Small Bush |
    | Grasses | Wild_A, Wild_B, Wild_C, Wild_D |

  - The swap happens when the map is made. A city keeps its trees after that, even when the theme mod is removed.
- **`ground`** changes the game's ground layers: WildGrass, Lawn, DirtLayer, Sand (the beaches), Gravel, Cliffs.
  - `lookOf` gives a layer another layer's textures.
  - `tint` multiplies its colour (RGB). The game caps it at 1, so it can only darken or shift the hue.
  - `texture` and `normal` give the layer your own PNGs, as paths relative to the theme file; `tile` is the tile size in metres. Use this for ground brighter than any vanilla layer (tint can only darken).
  - Cliffs is also the rock: the boulders on hillsides are that layer, so tinting it recolours them.
- **`species`** adds new kinds of tree made from the game's own: each borrows a tree species the theme does not use (`slot`) and fills it with a reshaped copy of another (`from`), in the game's own style. `{ "name": "Coast redwood", "slot": "Manila", "from": "Pine", "height": 2.6, "width": 0.9, "taper": 0.55, "trunk": 1.6 }`
  - Shape: `height` and `width` scale it; `taper` (0–1) narrows the crown toward the top (spruce, cypress); `flat` (0–1) presses the crown down (umbrella thorn, stone pine); `droop` (0–1) hangs the branch tips (willow); `trunk` swells the base (baobab, sequoia); `lean` tilts it in degrees.
  - `"mesh": "boulder"` makes a half-buried rock in the ground's Cliffs stone instead, for river banks and outcrops.
  - `"leaves": "textures/leaves_oak.png"` and `"bark"` give the species its own texture, a PNG beside the theme's json painted on the source species' atlas (same size and layout, so the mesh's UVs still fit). A `<name>_n.png` next to it is its normal map, packed like the game's (R=1, G=y, B=y, A=x), linear. The log names the atlas each one replaced, to check it was painted on the right one. A `<name>_lod.png` next to it, if there, replaces the far LOD's own small atlas (1024 px or less, another layout), so the tree keeps its colour far away. Conifers can set `"tiers"` (the crown repeated this many times down the trunk), `"tierDrop"` (each copy lowered by this share of the height) and `"tierGrow"` (each copy this much wider). `"lift"` (0–0.5) raises the crown on a longer bare trunk by that share of the height (the trunk's lower 40 % stretches). Every leaf cluster is turned about its twig by up to `"jitter"` degrees (default 25) and resized by up to ±half of `"sizes"` (default 0.35), the same for every tree of the species, so its crown is its own; 0 for both keeps the source's crown. `"stems"` (2–4) grows several trunks from one foot, each leaning out by about `"stemLean"` degrees (default 18): forked palms, birch and willow clumps. A theme species shows its own name and a picture of its own tree in the game's tree tool, in place of the slot it borrows.
  - Use the `name` in `flora` (`to`, `wet`) and `plants` like any species. Cells the game itself gave the slot species grow the new one unless `flora` swaps them.
  - Only tree species can be slots or sources, and each slot once per theme. The game's tree renderer is rebuilt around the placed trees when the set changes, so a city switches live; a city saved with the theme shows the slot's own species again without it.
- **`plants`** recolours species, each `{ "species": "MiddleMan", "leaves": [r, g, b], "bark": [r, g, b] }` or `"color"` for every part. The colour multiplies the species' own and may go above 1, so green leaves can turn autumn red with `[1.7, 0.6, 0.3]`. Parts whose material is named bark count as bark. Each species has its own material, so others stay as they are.
- **`mapColors`** colours the new-map panel's map (bottom left) for the theme: `low` (at sea level), `hills`, `high`, `rock` and `peak` (each a fifth of the way up to 1000 m), `sand` (beaches), `forest` (the tree dots), all `[r, g, b]` 0–1, and `trees` (0–1, how dense the tree dots are; 0.15 for a sand desert). Game values: low `[0.25, 0.59, 0.43]`, hills `[1, 0.8, 0.52]`, high `[0.59, 0.43, 0.25]`, rock `[0.79, 0.74, 0.68]`, peak white, sand `[0.87, 0.8, 0.6]`, forest `[0.16, 0.36, 0.2]`. Left out, they are worked out from the theme's `ground`. Once a map is made the panel map is painted again from the finished ground, so dunes, mesas and fjords show on it.
- **`grassTint`** sets the game's wild grass wetness tint as `dry`, `moist` and `wet` colours (game values `[1.12, 1.06, 0.95]`, white, `[0.82, 0.92, 0.80]`). On bare sand or snow, set all three to `[1, 1, 1]`, or wet hollows show as lime patches.
- **`dunes`** (`{ "height": 18, "length": 220, "wind": 60 }`) raises wind-blown dune ridges on the land while the map is made: metres high, metres from crest to crest, and the wind's direction in degrees. Beaches and cliffs keep their shape. Choosing a dunes theme on the new-map screen makes the map again with the same seed. `flatten` (0–1) first presses hills and mountains down toward the plain, so the dunes rule the land.
- **`landforms`** adds landforms while the map is made, on top of the map's own hills (its height settings stay), at random per seed. A list of `{ "type": ... }`:
  - `"fjords"`: `count`, `length` [min, max] m, `width` [min, max] m of water, `depth` m below the sea, `walls` m: the mountains either side. `branches` (default 1; 0 = none, 2 = twice as many): how thickly arms split off. A drowned valley network: a trunk winds inland from the coast (it starts out under the sea, so the mouth stays open), arms branch off it and smaller arms off those, each tapering to a point. Valley floors climb inland, so the water runs out and each arm carries on as a dry valley. Steep walls at the water, easing to ridged mountains.
  - `"cliffs"`: `share` of the coast (0–1), `height` [min, max] m, `width` m inland, `face` m (steepness: small is sheer), `stacks` (0 none, 1 default, 2 twice as many sea stacks). Coastal hills cut off by the sea: sheer in places, steep rocky slopes in others, coves and beaches between.
  - `"dome"` (inselbergs, granite domes), `"mesa"` (flat-topped buttes with a talus apron), `"tower"` (clusters of rounded karst towers), `"knoll"` (small groups of ice-smoothed rock knobs), `"drumlin"` (long smooth glacial hills, all lined up along one ice-flow direction per map): `density` per km², `radius` [min, max] m, `height` [min, max] m. They stand on land away from the sea; mesas, towers and domes only on fairly flat ground, so they never stack into peaks. A dome is never taller than 0.55 × its radius, a tower never taller than 0.9 × its radius (steeper ground is capped at about 55°, which would grind them into cones).
  - No landform face is steeper than about 52–64° (varying along the face). The game's terrain texture smears into vertical streaks on anything steeper.
  - `"erosion"`: `share` is the strength (default 1, 0 off) of the rain erosion run over everything the landforms changed: gullies and fans on the slopes; sheer rock faces stay.
  Steep ground takes the Cliffs layer's look by itself, so a theme's `Cliffs` ground entry colours them. Rivers are guided after, so they find their way through.
- **`terraces`** (`{ "step": 16, "cliff": 0.32 }`, use sparingly: it overrides the player's own mountain settings) cuts the land into flat benches with steep risers while the map is made, like mesas and canyon walls: `step` is the bench height in metres, `cliff` the share of each step that is cliff. Coasts keep their shape; the map is made again with the same seed, as for dunes. Custom heightmaps get neither dunes nor terraces.
- **`light`** sets the mood while the theme is on: `temperature` and `tint` (white balance, −100 to 100), `saturation` and `contrast` (−100 to 100), `exposure` (EV), `filter` (RGB colour), and haze with `fog` (metres you can see through it; smaller is thicker), `fogHeight` (the world height in metres where it thins out; the sea lies at 40) and `fogColor` (RGB). Leave it out to keep the game's own light.
- **`sea`** sets properties of the water material (`FLOW/Surface_Transparent`), as a `color` (RGB) or a `value`. Useful ones:
  - `_WaterColor` (deep water), `_ClarityColor` and `_ClarityDistance` (shallows), `_CrestColor` (light through waves);
  - `_CausticsStrength`, `_WindSpeed`, `_Whitecaps`, `_SwellHeight` (0-8), `_SwellPeriod` (3-16 s);
  - surf: `_BreakerFoam` (0-2), `_BreakerWidth` (0.02-0.5), `_SplashSize`, `_SplashReach` (0.1-6), `_SwashHeight` (how far waves run up the beach, 0-1), `_FoamSpray`, `_FoamLeftBehind` (0-4).
  - A property your theme doesn't set keeps the game's value.

From code:

| Member | What it does |
|---|---|
| `MapThemes` | Every theme the active mods give, as (id, name) pairs |
| `CurrentMapTheme` | The theme id of the city or new map ("" = the game's own) |
| `ChooseMapTheme(id)` | Use a theme as the picker does. On the new-map screen the map's flora grows again; in a running city only the ground and sea change |
