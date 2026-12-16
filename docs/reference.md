---
title: API reference
---

# API reference

Every public type in Cityworks.dll, from the documentation comments in the source.

## BannerWave

A landmark's banners wave: their cloth (the landmark file's sway rectangle) leaves the castle's mesh for a small
one of its own, whose vertices this moves each frame, more the further from the pole. The game's wind sway only
shivers a vertex by a few millimetres, too little to see on cloth.


## Cam

The camera. Main thread.

- **`FocusOn(LotUnit,Single)`**: Glides the camera to a lot.

- **`FocusOn(UnityEngine.Vector3,Single,Boolean)`**: Glides the camera to look at a point.

- **`Main`**: The game camera.


## CastlePlanner

Plans a castle the way the real ones stand, from the lot the player drew: the building tiles mark out the castle's
rectangle (the street row stays a forecourt), and the castle closes around a court inside it. A tower holds every
outer corner; the gatehouse stands in the front where the path comes in from the street, or in the middle; the
palas (the great hall) runs across the back, with a bower or a hall at its ends on a wide castle; knights' houses or
curtain walls make the sides and the front, a long wall split evenly with a tower between; the court gets a raised
upper terrace against the palas and a paved lower court inside the gate with a fountain. The plan also says how the
lot's tiles must be painted to match (building under the castle, walkway on the court and through the gate), and
planning that paint again gives the same castle. Coordinates are the kit's: metres, x across the lot, y from the
front (-y, the street) to the back, rotation in degrees counter-clockwise. No Unity types, so it runs in tests as is.

- **`Make(Single,Single,Collections.Generic.IList{CastlePlanner.Tile},Int32,Int32,Func{String,Single[]})`**: A castle on the lot's tiles (centres in the kit's frame), floors 5 to 7 (the palas's storeys), or null
when the painted castle is under 5 by 6 tiles.


## City

The city's numbers and money. Main thread.

- **`Balance`**: Money in the bank.

- **`Charge(Double,Nullable{UnityEngine.Vector3})`**: Takes money from the city (the game's loan rules apply); with a position, the red money popup shows there.

- **`Demand`**: Demand for homes, shops and industry (the zoning bars).

- **`Earn(Double,Nullable{UnityEngine.Vector3})`**: Gives the city money; with a position, the green money popup shows there.

- **`Indicator(Indicator)`**: A city indicator (land value, noise, pollution, ...), as the overlays show it.

- **`Population`**: Population.


## CityData

Your mod's data saved inside the city's save, with no file code. Values are kept per namespace (use your mod id), are
cleared when another city or a new map starts, and are written when the game saves. Any JSON-able type works,
nested classes too (Newtonsoft; the game's JsonUtility drops them). Objects you get are live: change them and they
are saved. A disabled mod's data stays in the save untouched. Main thread.


```csharp
var visits = CityData.Get("my.mod", "visits", () => new List<string>());
visits.Add("museum");                                            // saved with the city
var notes = CityData.Lots<string>("my.mod");
notes[lot] = "first house";                                     // stays with that lot, gone when the lot is

```

- **`Get``1(String,String,Func{``0})`**: The value under `key`, made with `create` (and kept) when there is none.

- **`Has(String,String)`**: Whether there is a value under `key`.

- **`Loaded`**: Raised with the namespace after a city's data loaded (only for namespaces the save has).

- **`Lots``1(String)`**: A value per lot. Lots are matched by index and position, so a value never moves to a new lot that got a
removed lot's index (the game reuses them). Values of lots that are gone are dropped when the city saves.

- **`Remove(String,String)`**: Removes the value under `key`.

- **`Set``1(String,String,``0)`**: Stores a value under `key`.


## CityworksApi

Cityworks for other mods. Reference Cityworks.dll (Private=false) and list Cityworks in your mod.json
"dependencies". Everything here is safe to call from OnCityReady on; before that the lists are empty.

- **`AllStyles`**: Style token: all styles, the game's own random pick (no change).

- **`ChooseMapTheme(String)`**: Use a theme (an id from MapThemes, or "" for none) as the "Nature" picker does: the ground and sea change
at once, and on the new-map screen the map's flora grows again. In a running city only the look changes: the
trees were picked when the map was made.

- **`CurrentMapTheme`**: The theme of the city or new map: its id, or "" for the game's own nature. Saved with the city.

- **`GetHouseNumber(LotUnit)`**: A lot's house number (odd on the left of its road, even on the right, counted from the road's
start); 0 when it shows none (not residential, or a style without number plates).

- **`GetLotStyle(Int32)`**: A lot's style choice, by LotUnit.data.lotIndex; AllStyles when it has none.

- **`GetStreetName(LotUnit)`**: The name of a lot's street (its access road's).

- **`GetStreetName(Int32)`**: The name of the street a road segment (an index into RoadManager.allRoads) belongs to; null when
it has none (paths). Road segments that carry on straight through a junction form one street.

- **`HouseNumbersVisible`**: Show or hide every house number. Kept across city loads until the game closes.

- **`KindStyles(String,String)`**: Style token for one kind of a mod's styles: the item name without its last word when items share
that start ("Fachwerk Slate" and "Fachwerk Red" are kind "Fachwerk"), else the whole item name.

- **`MapThemes`**: Every map theme the active mods give (their Cityworks/mapthemes/*.json), as (id, name) pairs.

- **`PackStyles(String)`**: Style token for every style of one mod, by its title (as in mod.json).

- **`RenumberHouses()`**: Count every road again (Cityworks does it itself when lots are built or removed and roads change).

- **`SetLotStyle(Int32,String)`**: Give a lot a style choice (AllStyles or null clears it). It is saved with the city and applies
from the lot's next rebuild (more floors, a richer class); a kind the lot's family lacks falls back to its
mod's styles.

- **`SetStreetName(Int32,String)`**: Rename the street a road belongs to (saved with the city); null or "" brings back the automatic
name. Labels and house signs update at once. False when the road has no street (a walkway).

- **`StreetNamesVisible`**: Show or hide the street names over the roads. Kept across city loads until the game closes.

- **`StyleChoices`**: The choices the Style dropdown offers, in its order: (label as shown, token).

- **`StyleFits(Set,String)`**: Whether a building style (an entry of BuildingSets.lod0Sets) fits a style token.

- **`VanillaOnly`**: Style token: the game's own styles only.

- **`ZoningStyle`**: The style choice new zones get (the Style checklist). Setting it ticks the checklist to match;
several tokens joined by "|" mean any of them.


## Context

What a patch body sees.

- **`Args`**: The game method's arguments; a prefix may change them.

- **`Instance`**: The object the game method runs on (null for a static method).

- **`Method`**: The method being patched.

- **`Result`**: The return value (postfix: may be replaced; prefix returning false: set it).


## Cw

The heart of the Cityworks library: readiness, feature flags and main-thread work.
Everything here may be called from any thread unless noted.

- **`After(Single,Action,Boolean)`**: Runs `a` after `seconds`; game time (paused and sped up with the game) unless
`realtime`. Main thread.

- **`ApiVersion`**: Raised by one for every breaking change of the public library. Check it if you need a newer Cityworks.

- **`Available`**: True once Cityworks has loaded and its patches are in.

- **`Features`**: Every feature and why it is off (null when on), for a bug report.

- **`Frame`**: Raised every frame on the main thread, after the game's own Update. Keep it cheap; see `Perf`.

- **`Has(String)`**: Whether a library feature works in this game version. A feature whose game method was not found or kept failing
is switched off (and logged once) instead of throwing. Names: "events.speed", "events.tool", "events.props",
"events.roads", "events.terrain", "events.select", "events.budget". For the features mods switch on (street names,
house numbers, landmarks...), see `CwFeatures`.

- **`IsMainThread`**: True on Unity's main thread, where game objects may be touched.

- **`Post(Action)`**: Runs `a` on the main thread: from a worker (map generation runs on one) it runs at the next
frame; on the main thread too (it never runs inside the caller).

- **`Run(Collections.IEnumerator)`**: Starts a coroutine on Cityworks' own runner, which lives for the whole session. Main thread.

- **`Stop(UnityEngine.Coroutine)`**: Stops a coroutine started with `IEnumerator)`.

- **`WhenReady(Action)`**: Runs `a` once Cityworks is ready: now if it is, else as soon as it is. Main thread.


## CwEntryAttribute

Marks a `public static void Name()` method that Cityworks calls once, on the main thread, when the first scene
is ready (every mod is loaded by then). Use it instead of touching Cityworks in your own `OnLoad`: a mod whose
folder sorts before Cityworks loads first and cannot see Cityworks.dll yet, so calls there fail.


```csharp
public static class MyStart { [CwEntry] public static void Start() { CwEvents.YearStarted += y => Say.Toast("Year " + y); } }

```

- **`Order`**: Lower runs first, when several mods have entries. Default 0.


## CwEvents

Every game moment a mod wants to react to, in one place, with no Harmony of your own. Each handler runs in its own
try/catch (a throwing handler is logged with its mod's name and the others still run). All are raised on the main
thread. Subscribe from a `CwEntryAttribute` method (or any time later); the game's own SGModAPI events
are repeated here so one class covers everything.


```csharp
CwEvents.LotZoned += lot => CwLog.Info("zoned lot " + lot.data.lotIndex);
CwEvents.YearStarted += year => Say.Toast("Happy new year " + year);

```

- **`AfterSave`**: A save finished: true when it worked.

- **`BeforeSave`**: The game is saving; the argument is Cityworks' folder inside the save. Use `CityData` rather than files.

- **`CityClosing`**: The city is closing (back to menu, another city, quit).

- **`CityReady`**: A city is ready to play: true when it came from a save, false for a new map.

- **`DayPassed`**: A game day passed (every 2 s of game time while the city runs; not while warming up).

- **`LanguageChanged`**: The player changed the language.

- **`LoadCompleted`**: A save finished loading: true when it worked.

- **`LotBuilt`**: A lot's building was (re)built.

- **`LotRemoved`**: A lot is about to be removed (also when it is only redesigned: check `lot.data.state` afterwards).

- **`LotSelected`**: The player opened a lot's info panel; null when it closed.

- **`LotZoned`**: The player zoned a lot with the zoning tool (it is still empty).

- **`MonthStarted`**: A month started (30 days).

- **`MonthlyBudget`**: The monthly budget ran (taxes in, upkeep out); the argument is the balance after it.

- **`PassCompleted`**: The simulation finished a pass over the lots (several per day).

- **`PauseChanged`**: The game paused (true) or resumed (false), by button, key or a window.

- **`PropAdded`**: A prop (bench, tree pot, statue...) was placed or loaded.

- **`PropRemoving`**: A prop is about to be removed.

- **`Quitting`**: The application is quitting.

- **`RoadAdded`**: A road was added (built or loaded).

- **`RoadNetworkChanged`**: The road network changed (after building or removing; not during a city load).

- **`RoadsRemoving`**: Roads are about to be removed (still intact when raised).

- **`SceneReady`**: A scene (main menu, new map, a city) is ready; reset per-city state here. Before a saved city is rebuilt.

- **`SpeedChanged`**: The game speed button changed: 0 pause, 1, 2, 3.

- **`TerrainEdited`**: The terrain was edited (raised once per frame however many tiles changed).

- **`ToolChanged`**: A main tool opened (its name, e.g. "roads", "zoning") or "" when tools closed.

- **`YearStarted`**: A year started; the argument is the year number (1 is the second year).


## CwFeatures

Which Cityworks features the installed mods use. On its own Cityworks adds only its zoning tools (the picker and the
remembered zoning choice); every other feature stays off until an active mod asks for it. A mod asks in
`<mod>/Cityworks/features.txt`, one feature id per line (`#` starts a comment), or by shipping the
feature's own files: `Cityworks/streetnames.json` turns on street names, `Cityworks/mapthemes/` map themes,
`Cityworks/landmarks/` landmarks, `signage.txt` shop signs, `roof-corners.txt` roof corners,
`upper-rows.txt` storey variety and `shared-maps.txt` shared texture maps.

- **`Chimneys`**: Quieter chimney smoke: one home chimney in six smokes, as a thin wood fire.

- **`Garages`**: Garage doors instead of the game's underground parking ramps, on lots in a mod style.

- **`HouseNumbers`**: House numbers on homes (on the prop anchors where a house number plate sits).

- **`Landmarks`**: The Landmarks panel (Cityworks/landmarks/*.json).

- **`MapThemes`**: Map themes (Cityworks/mapthemes/*.json).

- **`Mixed`**: The Mixed zones (shops below, homes above; offices above shops) in the zoning panel.

- **`On(String)`**: True when an active mod uses the feature.

- **`Refresh()`**: Reads the mods again (after mods were turned on or off).

- **`Signage`**: Shop signs, posters and door plates (signage.txt).

- **`StreetNames`**: Street names on the roads, and the names on street signs. Settings > Street names picks the list.

- **`Styles`**: The Style row in the zoning panel. Also on whenever an active mod adds building styles.

- **`Used`**: Every feature in use, with the titles of the mods that use it.


## CwLog

Logging that is safe from any thread (lines from workers are queued to the main thread) and never repeats a
"once" line. Shows in the mod console (F7) under Cityworks with the calling mod named.

- **`BugReport()`**: A text block for a bug report: game version, active mods, Cityworks features and patch health.

- **`Error(String,Exception)`**: An error with its exception.

- **`Info(String)`**: An ordinary line.

- **`Once(String,String)`**: A line written only the first time its `key` is seen this session.

- **`Warn(String)`**: A warning.


## CwSettings

Settings with no UI code: mark fields with `SettingAttribute`, load once, show in your OnSettingsUI.
Saved as JSON with Newtonsoft (nested classes and lists survive, unlike the kit's JsonUtility), in your mod's
settings folder, every time the player changes something.


```csharp
public class MySettings { [Setting("Show labels")] public bool labels = true; [Setting("Size", 1, 20)] public float size = 4;
[Setting("Mode", Choices = new[] { "Calm", "Busy" })] public int mode; public List<string> hidden = new(); }
static MySettings S;  // in your [CwEntry] method: S = CwSettings.Load<MySettings>(mod);
public override void OnSettingsUI(SGModSettingsUI ui) => CwSettings.Build(this, ui, S, () => Apply());

```

- **`Build``1(SGCodeMod,SGModSettingsUI,``0,Action)`**: Adds a control for every [Setting] field to the settings page; each change is saved, then
`changed` runs.

- **`Load``1(SGCodeMod)`**: The mod's settings, or new defaults. Call it from your [CwEntry] method or later: in your own OnLoad, Cityworks may not be loaded yet.

- **`Save``1(SGCodeMod,``0)`**: Writes the settings now.


## CwText

Translated text at runtime (on top of a mod's Loc folder). Main thread.

- **`Add(String,Collections.Generic.IDictionary{String,String})`**: Adds texts for a language ("English", "German", ...): key to text.

- **`Get(String,Object[])`**: The text for a key in the player's language (English when missing), with {0}-style arguments filled in.


## Dev

Looking inside the game while it runs, for modders: what a UI panel is made of (with the
methods its buttons call), what fields a game object holds. Write the text to a file and read it.


```csharp
Dev.Save("zoning-panel", Dev.DumpUI(LotDesigner._.transform));   // -> Cityworks settings folder/dev/zoning-panel.txt
Dev.Save("world", Dev.Describe(World._));

```


Main thread.

- **`Describe(Object,Int32)`**: The public fields and properties of an object (and of the objects they hold, to `depth`).

- **`DumpUI(UnityEngine.Transform,Int32)`**: The hierarchy under `root`: each object with its active state, components, texts,
sprites and the persistent listeners of its buttons, toggles and dropdowns.

- **`Save(String,String)`**: Writes text to Cityworks' settings folder/dev/<name>.txt and returns the path.


## GameClock

The game calendar and speed. A day is 2 s of game time at speed 1; a month is 30 days; speeds 2 and 3 run
1.8x and 2.6x. Main thread.

- **`Day`**: Day of the month, 0-29.

- **`Month`**: Month of the year, 0-11.

- **`Paused`**: True while the game is paused (button, key or a window).

- **`Speed`**: The speed button: 0 pause, 1, 2, 3. Setting it presses the button.

- **`TotalMonths`**: Months since the city was founded.

- **`Year`**: Years since the city was founded (what the city title shows).


## HeightField

The new map's height pixels while the game makes it: 8193 x 8193, one per metre, before rivers are guided and the
ground is eroded (so rivers and erosion follow your shapes). Heights are metres, 0 to 1500.
Runs on a worker thread: no Unity objects here (log with `CwLog`, which is thread safe).

- **`Item`**: Height in metres at pixel column x, row z (row 0 = north edge; see `Single)`).

- **`MetresPerUnit`**: Metres per pixel unit (0..65535 = 0..1500 m).

- **`N`**: Pixels per side.

- **`Pixels`**: The raw pixels, row by row (index z * N + x, row 0 = north edge). Change them in place.

- **`SeaLevel`**: The sea level in metres.

- **`Seed`**: The map's seed: use it so the same seed gives the same map.

- **`Theme`**: The Cityworks map theme chosen ("" for none).

- **`ToPixel(Single,Single)`**: Pixel (column, row) of a world position.

- **`ToWorld(Int32,Int32)`**: World position (metres, map centre is 0) of pixel column x, row z. Rows run north to south: row 0 is the north edge.


## HeightPass

An ordered pipeline of height-map shapers for new maps. Every mod adds its pass; they run one after another in
`order` (lower first) on the generator's worker thread. Cityworks' own map themes use it: terraces 100, dunes 200,
landforms 300. A pass that throws is logged and skipped; the map is still made.


```csharp
HeightPass.Add("my.mod.crater", 400, f => { for (int z = 4000; z < 4200; z++) for (int x = 4000; x < 4200; x++) f[x, z] -= 20f; });

```


Maps made from a heightmap image skip this (the game does not guide rivers there).

- **`Add(String,Int32,Action{HeightField})`**: Adds (or replaces, by id) a pass.

- **`Ids`**: The passes in the order they run.

- **`Remove(String)`**: Removes a pass.


## Hotkey

One registered hotkey.

- **`Display`**: The combination as text, e.g. "Ctrl+L".

- **`Enabled`**: False stops it firing.

- **`Held`**: True while the combination is held.

- **`Pressed`**: Raised when the key combination is pressed.


## Hotkeys

Hotkeys with Ctrl/Shift/Alt and a "when" condition, raised as an event (no Update of your own). The base key gets a
row in the game's Settings > Input > Mods, so the player can rebind it; the game's shortcut rules apply (nothing
fires while typing or with the mod window open). Main thread.


```csharp
Hotkeys.Register(this, "labels", "Toggle street labels", KeyCode.L, KeyMods.Ctrl).Pressed += () => Labels.Toggle();

```

- **`Conflicts()`**: Pairs of hotkeys (from any mod using Cityworks) that share a combination.

- **`Register(SGCodeMod,String,String,UnityEngine.KeyCode,KeyMods,Func{Boolean})`**: Registers a hotkey for your mod. Call it from your [CwEntry] method: in your own OnLoad, Cityworks may not be loaded yet.


## KeyMods

Which modifier keys a hotkey needs.


## LandmarkFile

A landmark a mod gives: a signature building with a tool of its own in the Landmarks panel. The player draws its lot
and paints its tiles as for any lot; the lot is built at once (it needs no demand) and people come to visit it.
One JSON file per landmark in `<mod>/Cityworks/landmarks/`:


```csharp
{ "name": "Neuschwanstein Castle", "group": "Castles", "card": "castle.png", "planner": "castle", "kit": "castle-kit",
"textures": "burg", "width": 48, "depth": 60, "minWidth": 24, "minDepth": 30, "minFloors": 5, "maxFloors": 7, "minFootprint": 40 }

```


`planner` "castle" plans the building from the painted tiles with the parts in the `kit` folder (one mesh
per part, format LMK2 below); without a planner, `meshes` names a folder of whole buildings, one per lot size,
`<width>x<depth>.bin` (format LMK1), and the size that fits the lot best stands there.
`width`/`depth` are the lot the tool starts with, `minWidth`/`minDepth` (metres), `minFloors` and
`minFootprint` (percent of the lot built) the least the landmark needs to look right; the tool holds the lot
designer to them. `textures` names a folder in `Cityworks/landmarks/textures/` holding `albedo.png`, and
optionally `normal.png` and `mask.png` (R metallic, G occlusion, B detail, A smoothness). `card` is the
panel picture, square. Groups become the panel's tabs. `quarter` (a style token as in the zoning Style box) and
`quarterRadius` (metres) grow a quarter round the built landmark: new lots in reach that have no style picked take
those styles, where their family has them.
Meshes are in Blender space (metres, Z up, the front at -Y). LMK1: "LMK1", int vertex count, then per vertex 8 floats
(position xyz, normal xyz, uv), three vertices per triangle. LMK2: "LMK2", int vertex count, int index count, the
vertices as in LMK1, then the triangles' int indices.


## LandmarkLod

A castle's distance version. Its balusters, rails, string courses and sills are a few centimetres across:
from a little way off they are thinner than a pixel, and DLSS makes such detail glitter. The distance version leaves
out the raised pieces (connected bits of the mesh) and the flat faces narrower than its limits, from where a
baluster shrinks to two pixels; the walls behind stay, so nothing opens up.


## LandmarkPanel

The Landmarks tool: a toolbar button in the bar's empty slot, a tab per landmark group in the sub-bar (as
Props, Fences and Paths) and the landmarks' cards in the game's decorations box. A card opens the zoning tool on the
landmark's zone with the landmark as the brush: the player draws the lot, and the landmark stands there once it is built.


## LandmarkProps

Every part of a planned landmark's kit is a prop as well: towers, walls, halls and gardens for the player to set
round the landmark by hand. The game draws placed props from the shared Prop_0 sheet only, so these draw
themselves with the landmark's own textures (in the world, as the placing ghost and on the menu card).


## LotKey

A lot's lasting key: its index plus its centre to the metre, so a reused index is told apart.

- **`Of(LotUnit)`**: The key of a lot.

- **`Resolve(String)`**: The lot a key belongs to, or null when that lot is gone.


## Lots

Finding lots. There can be 10,000: never loop over `All` every frame; use events or spread the
work (`Action)`). Main thread.

- **`All()`**: Every lot that exists (zoned, built, abandoned).

- **`ByIndex(Int32)`**: The lot with this index, or null.

- **`Count`**: How many lots exist.

- **`Near(UnityEngine.Vector3,Single)`**: Lots whose centre is within `radius` metres (the game's own spatial lookup).

- **`Selected`**: The lot whose info panel is open, or null.


## LotStore`1

A value per lot; see `String)`.

- **`All()`**: Every lot with a value that still exists, and its value.

- **`Count`**: How many values are stored.

- **`Has(LotUnit)`**: Whether the lot has a value.

- **`Item`**: The lot's value, or default when it has none.

- **`Remove(LotUnit)`**: Removes the lot's value.


## Patches

Harmony with a safety net. A game update can rename or remove any method; a patch body can throw on a method the
simulation calls every day. These helpers:
find the method (private too) and, when it is gone, log one line and return false instead of throwing
(an exception in your OnLoad removes your whole mod);
run your body in try/catch, and after 5 failures switch it off for the session (so one bug cannot stop the city);
report every patch's state in `Health` and `BugReport`.
Bodies run on whatever thread calls the game method (almost always the main thread).


```csharp
Patches.Postfix(typeof(Budget), "CashIn", ctx => CwLog.Info("month paid: " + Budget._.balance));
Patches.Prefix(typeof(Smoke), "Register", ctx => !MySettings.noSmoke);   // false skips the game's method

```

- **`Health()`**: Every patch made here: id ("Type.Method by Mod") and state ("ok, 1234 calls" / "off after 5 failures").

- **`Postfix(Type,String,Action{Patches.Context},Int32,Type[])`**: Runs `body` after the game's `method` of `type`.
Several mods patching one method through here share one Harmony patch, run in `order`.
Returns false (and logs once) when the method is not in this game version.

- **`Prefix(Type,String,Func{Patches.Context,Boolean},Int32,Type[])`**: Runs `body` before the game's method; returning false skips the game's method (set
`Result` for one that returns a value). Use sparingly: skipping breaks other mods' prefixes.


## Perf

Keeping the game smooth: spread big jobs over frames and time your code. Main thread.

- **`Report()`**: Total and average time per named block this session, slowest first.

- **`Spread``1(Collections.Generic.IEnumerable{``0},Action{``0},Single,Action)`**: Runs `work` on every item, a few milliseconds per frame, so 10,000 lots never stall a frame.
`done` runs after the last one. Returns the coroutine (stop it with `Coroutine)`).

- **`Time(String)`**: Times a block: `using (Perf.Time("labels")) { ... }`. Totals are in `Report`.


## Say

Telling the player something, the game's way. Main thread.

- **`Money(Double,UnityEngine.Vector3)`**: A money popup (green for gains, red for costs) at a world position.

- **`Toast(String,Single)`**: The short message the game shows by the cursor.

- **`Tooltip(UnityEngine.Component,Func{String})`**: A tooltip for any UI element, the game's own (follows reskins); the text is asked for each time it shows.


## SettingAttribute

Shows a field of a settings class in the game's mod settings page. Ranges make a slider;
`Choices` on an int makes a dropdown; bool a toggle; string a text box.

- **`SettingAttribute(String)`**: The label of the field.

- **`SettingAttribute(String,Single,Single)`**: A slider from min to max.

- **`Choices`**: Dropdown entries for an int field (the field holds the index).

- **`Header`**: A header shown above this field.

- **`Label`**: The label shown.

- **`Max`**: Slider range (when Min < Max).

- **`Min`**: Slider range (when Min < Max).

