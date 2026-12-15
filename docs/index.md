---
title: Cityworks
---

Cityworks is a code mod for Citystate Metropolis and a library for other code mods.

## Pages

- [The modding library](library.html): events, city data, safe patches, hotkeys, settings, and how to start a mod on Cityworks.
- [Styles, streets and map themes](api.html): zoning styles, street names, house numbers, nature themes, tree species and landforms.
- [API reference](reference.html): every public type and member, from the documentation comments.

## Start a mod in five steps

1. Copy `examples/HelloCityworks` from the [repository](https://github.com/FelixForLyfe/cityworks) and rename it.
2. Reference `Cityworks.dll` in your `.csproj` with `<Private>false</Private>`, so your mod never ships a copy.
3. Keep `Cityworks.xml` next to the DLL. Your editor then shows these docs as you type.
4. List the Cityworks Workshop id under `"dependencies"` in your `mod.json`. Steam installs Cityworks with your mod.
5. Put your start code in a static method marked `[CwEntry]`. Cityworks calls it once every mod has loaded.

## Bugs and ideas

Open an issue on [GitHub](https://github.com/FelixForLyfe/cityworks/issues). Add your `Player.log` from `%USERPROFILE%\AppData\LocalLow\Andy Sztark\Citystate Metropolis`.
