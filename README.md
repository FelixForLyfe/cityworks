# Cityworks

Cityworks is a code mod for [Citystate Metropolis](https://store.steampowered.com/app/2828020/Citystate_Metropolis/). Players get street names, house numbers, shop signs, shops with homes above them and a say in which building styles a zone uses. Modders get a library that handles the parts every code mod needs.

Documentation: **https://felixforlyfe.github.io/cityworks/**

## For players

Subscribe to Cityworks on the Steam Workshop. Mods that build on it list it as a required item, and Steam installs it with them.

## For modders

Reference `Cityworks.dll` from your mod and you get:

- events for every moment of the game, with no Harmony patches of your own;
- data saved with the city, per city or per lot;
- rebindable hotkeys, settings pages and toasts;
- patches that switch themselves off when a game update removes their method;
- zoning styles, street names, house numbers and nature themes for new maps.

Start with [LIBRARY.md](LIBRARY.md) and the example mod in [examples/HelloCityworks](examples/HelloCityworks). [API.md](API.md) covers styles, streets and map themes.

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
