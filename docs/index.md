---
title: Cityworks
---

Cityworks is a modding library for Citystate Metropolis. On its own it adds two zoning tools. Mods made with it switch on the rest: street names, house numbers, Mixed zones, landmarks, map themes and more.

## Pages

- [The modding library](library.html): events, city data, safe patches, hotkeys, settings, and how to start a mod on Cityworks.
- [Styles, streets and map themes](api.html): zoning styles, street names, house numbers, nature themes, tree species and landforms.
- [API reference](reference.html): every public type and member, from the documentation comments.

## Guides

Step-by-step guides with code you can copy. Start with the first one: the others build on its project.

1. [Your first Cityworks mod](guides/first-mod.html): project setup, `mod.json`, `[CwEntry]`, building and installing.
2. [Reacting to the game](guides/events.html): lifecycle, time, lot and world events.
3. [Saving data with the city](guides/city-data.html): `CityData`, per-lot values and `LotKey`.
4. [Safe patches for game methods](guides/patches.html): `Patches.Prefix` and `Postfix`, order, game updates and `Health()`.
5. [Hotkeys, settings pages and messages](guides/hotkeys-settings-messages.html): rebindable keys, `[Setting]` pages, toasts, tooltips and translations.
6. [Threads and big jobs](guides/threads-and-big-jobs.html): `Cw.Post`, timers, coroutines, `Perf.Spread` and `Perf.Time`.
7. [Zoning styles from code](guides/zoning-styles.html): style tokens, the zoning choice and per-lot styles.
8. [Streets and house numbers from code](guides/streets-and-house-numbers.html): street names, numbers and your own name lists.
9. [Map themes and terrain](guides/map-themes.html): theme files, tree species, landforms and `HeightPass`.
10. [Making a building pack work with Cityworks](guides/building-packs.html): the names and files that switch on numbers, signs, roof corners, Mixed styles, upper floors, garages and bus shelters.
11. [Switching Cityworks features on](guides/features.html): `features.txt`, the files that switch features on, and `CwFeatures` in code.
12. [Adding landmarks](guides/landmarks.html): a signature building with its own tool, planned from the tiles the player paints.

## Start a mod in five steps

1. Copy `examples/HelloCityworks` from the [repository](https://github.com/FelixForLyfe/cityworks) and rename it.
2. Reference `Cityworks.dll` in your `.csproj` with `<Private>false</Private>`, so your mod never ships a copy.
3. Keep `Cityworks.xml` next to the DLL. Your editor then shows these docs as you type.
4. List the Cityworks Workshop id under `"dependencies"` in your `mod.json`. Steam installs Cityworks with your mod.
5. Put your start code in a static method marked `[CwEntry]`. Cityworks calls it once every mod has loaded.

## Bugs and ideas

Open an issue on [GitHub](https://github.com/FelixForLyfe/cityworks/issues). Add your `Player.log` from `%USERPROFILE%\AppData\LocalLow\Andy Sztark\Citystate Metropolis`.
