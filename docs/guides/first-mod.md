---
title: Your first Cityworks mod
---

# Your first Cityworks mod

You will set up a C# project, reference `Cityworks.dll`, write a mod that shows a message at the start of every year, and install it in the game. Every other guide builds on this project.

## What you need

- Citystate Metropolis from Steam.
- The .NET SDK (any version that builds `netstandard2.1`).
- `Cityworks.dll` and `Cityworks.xml` from the Cityworks release. Subscribed Workshop items sit in `steamapps\workshop\content\2828020\<Cityworks Workshop id>` in your Steam library.

## 1. Create the project

Make a folder for your mod and a `lib` folder inside it. Copy `Cityworks.dll` and `Cityworks.xml` into `lib`. Keep the XML file next to the DLL: your editor then shows the Cityworks documentation as you type.

Create `MyCityMod.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <AssemblyName>MyCityMod</AssemblyName>
    <RootNamespace>MyCityMod</RootNamespace>
    <Nullable>disable</Nullable>
    <GameDir Condition="'$(GameDir)' == ''">C:\Program Files (x86)\Steam\steamapps\common\Citystate Metropolis</GameDir>
    <ManagedDir>$(GameDir)\Citystate Metropolis_Data\Managed</ManagedDir>
    <CityworksDll Condition="'$(CityworksDll)' == ''">lib\Cityworks.dll</CityworksDll>
    <ModFolder>$(USERPROFILE)\AppData\LocalLow\Andy Sztark\Citystate Metropolis\Mods\My City Mod</ModFolder>
    <CopyLocalLockFileAssemblies>false</CopyLocalLockFileAssemblies>
    <GenerateDependencyFile>false</GenerateDependencyFile>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="$(ManagedDir)\*.dll" Exclude="$(ManagedDir)\System*.dll;$(ManagedDir)\mscorlib.dll;$(ManagedDir)\netstandard.dll;$(ManagedDir)\Microsoft.*.dll"><Private>false</Private></Reference>
    <Reference Include="Cityworks"><HintPath>$(CityworksDll)</HintPath><Private>false</Private></Reference>
  </ItemGroup>
  <Target Name="Deploy" AfterTargets="Build" Condition="'$(Deploy)' == 'true'">
    <MakeDir Directories="$(ModFolder)" />
    <Copy SourceFiles="$(TargetPath);mod.json" DestinationFolder="$(ModFolder)" />
  </Target>
</Project>
```

Three settings matter:

- **`GameDir`** points at your game folder. Pass `-p:GameDir="E:\Games\Citystate Metropolis"` if you installed it elsewhere.
- **The wildcard `Reference`** pulls in the game's own assemblies (`Assembly-CSharp.dll`, Unity, Harmony) and leaves out the .NET ones. Each carries `<Private>false</Private>`, so none of them is copied to your output.
- **`<Private>false</Private>` on Cityworks** keeps `Cityworks.dll` out of your mod folder. Players get the real one from the Cityworks mod. A second copy in your folder would load as a different assembly and your calls would never reach the running library.

## 2. Add mod.json

Create `mod.json` next to the project file:

```json
{
  "title": "My City Mod",
  "description": "Shows a message at the start of every year.",
  "author": "you",
  "version": "1.0.0",
  "dependencies": [ "<Cityworks Workshop id>" ]
}
```

`dependencies` lists the Workshop ids your mod needs. When you upload, Steam makes the Workshop page require those items, so players who subscribe to your mod also get Cityworks. Replace the placeholder with the number from the Cityworks Workshop page address.

The first time the game sees your folder it adds an `id` to `mod.json`. Keep it: it names your settings folder and your data in saved cities.

## 3. Write the mod

Create `MyMod.cs`:

```csharp
using Cityworks;

namespace MyCityMod
{
    // The game wants one SGCodeMod class per code mod.
    // Keep Cityworks types out of it (see "Why not OnLoad" below).
    public class MyMod : SGCodeMod
    {
        public static MyMod Instance;
        public override void OnLoad() => Instance = this;
    }

    public static class Start
    {
        // Cityworks calls this once, after every mod has loaded
        [CwEntry]
        public static void Run()
        {
            CwEvents.YearStarted += year => Say.Toast($"Year {year}: {City.Population:N0} people live here");
            CwLog.Info("My City Mod started");
        }
    }
}
```

`MyMod` holds the instance that a few Cityworks calls ask for (`Hotkeys.Register` and `CwSettings` take your `SGCodeMod`). `Start.Run` is where your mod does its work. Subscribe to events, register hotkeys and set up patches there.

### Why not OnLoad

The game loads mods one at a time and calls each mod's `OnLoad` straight after its DLL loads. A mod folder that sorts before Cityworks loads first, so `Cityworks.dll` is not in memory when your `OnLoad` runs. The first call into Cityworks then fails, and an exception in `OnLoad` removes your whole mod.

`[CwEntry]` avoids this. Cityworks scans every loaded assembly that references it when the first scene is ready, and calls each marked method once. The method must be `static`, must take no arguments, and may be public or private.

Follow two rules:

- Keep Cityworks types out of the fields, properties and method signatures of your `SGCodeMod` class. The game reads that class before Cityworks may be loaded.
- Do not call Cityworks from `OnLoad`. Store what you need (like `Instance`) and use it later.

If several mods have entry methods, `[CwEntry(Order = 5)]` sets the sequence: lower numbers run first, and the default is 0.

Code elsewhere that cannot wait for an entry can use `Cw.WhenReady(() => ...)`. It runs the action now when Cityworks is ready, and later when it is not.

## 4. Build and install

From your project folder, in a terminal:

```text
dotnet build -c Release -p:Deploy=true
```

The `Deploy` target copies `MyCityMod.dll` and `mod.json` into:

```text
%USERPROFILE%\AppData\LocalLow\Andy Sztark\Citystate Metropolis\Mods\My City Mod
```

Start the game, open **Mods** and tick both Cityworks and My City Mod. A DLL change takes effect at the next launch of the game. The mod console (F7) shows your `CwLog` lines under Cityworks. If the mod does not start, read `Player.log` in `%USERPROFILE%\AppData\LocalLow\Andy Sztark\Citystate Metropolis`.

A year takes 12 game months, about 12 minutes at speed 1, so run the game at speed 3 to see the toast sooner. For quicker feedback while you build, use a hotkey (see [Hotkeys, settings and messages](hotkeys-settings-messages.html)).

## Check that a feature works

Cityworks switches a feature off, with one line in the log, when the game method behind it is gone after a game update. Ask before you rely on one:

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class FeatureCheck
    {
        [CwEntry(Order = 1)]
        public static void Run()
        {
            if (!Cw.Has("events.speed")) CwLog.Warn("Speed events are off in this game version");
            foreach (var feature in Cw.Features)
                if (feature.Value != null) CwLog.Warn($"Cityworks feature {feature.Key} is off: {feature.Value}");
        }
    }
}
```

`Cw.Features` maps each feature name to `null` when it works, or to the reason it is off. `CwLog.BugReport()` returns the same list with the game version, the active mods and the health of every patch. Paste it into a bug report.

## Good to know

- Cityworks is ready when the first scene is. Before that, `Cw.Available` is false.
- `Cw.ApiVersion` is a `const`, so your compiled mod holds the value of the Cityworks you built against. It does not tell you the version the player runs.
- Every handler, patch body and entry method runs inside its own try/catch. A failure is logged with your mod's name, and the rest of the game goes on.
- Put your own types in a namespace. The game ignores exceptions from types that share a name with its own (`Utils`, `Settings`) when it blames a mod.
- Never ship the game's assemblies or `Cityworks.dll` in your mod folder.
- Keep `[CwEntry]` methods short and quick. They run while the game starts a scene.
