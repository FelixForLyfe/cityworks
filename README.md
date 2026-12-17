# Cityworks

Cityworks is a modding library for [Citystate Metropolis](https://store.steampowered.com/app/2828020/Citystate_Metropolis/). On its own it adds pickers that copy a building's zoning, a road's kind or a utility building, a zoning panel that remembers your settings, and game speed on keys 1 to 3. Mods made with it switch on the rest: street names, house numbers, shop signs, Mixed zones, landmarks, map themes and more. A feature stays off until an installed mod asks for it.

Documentation: **https://felixforlyfe.github.io/cityworks/**

## For players

Subscribe to Cityworks on the Steam Workshop, or to any mod that uses it: those list Cityworks as a required item, and Steam installs it with them.

## For modders

Reference `Cityworks.dll` from your mod and you get:

- events for every moment of the game, with no Harmony patches of your own;
- data saved with the city, per city or per lot;
- rebindable hotkeys, settings pages and toasts;
- patches that switch themselves off when a game update removes their method;
- zoning styles, street names, house numbers and nature themes for new maps;
- landmarks: signature buildings with a tool of their own, planned from the lot's painted tiles out of a mod's kit of parts, built without demand and visited by the town.

Content mods need no code: a `Cityworks/features.txt` file and the feature's own files switch features on.

Start with the [guides](https://felixforlyfe.github.io/cityworks/), [LIBRARY.md](LIBRARY.md) and the example mod in [examples/HelloCityworks](examples/HelloCityworks). [API.md](API.md) covers styles, streets and map themes.

## Building

You need the .NET SDK (6 or newer) and the game.

```
dotnet build -c Release
```

The build reads the game's assemblies from the default Steam folder. Pass `-p:GameDir="<your game folder>"` if yours is elsewhere. Cityworks.dll and Cityworks.xml land in `mod/Cityworks`, next to the mod's pictures and `mod.json`. Copy or link that folder into the game's Mods folder:

```
%USERPROFILE%\AppData\LocalLow\Andy Sztark\Citystate Metropolis\Mods
```

## Contributing

Bug reports and pull requests are welcome. For a bug, open an issue with what you did, what you expected, what happened, and your `Player.log` from the folder above the Mods folder.

## License

MIT. See [LICENSE](LICENSE). Citystate Metropolis and its assets belong to their developer; this repository holds none of the game's files.
