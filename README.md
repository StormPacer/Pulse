# Pulse

Pulse is a Beat Saber mod that loads mods written in JavaScript. Mods get the game's events, a UI kit for
menus, and patches on any game method. They reload when a file is saved.

It runs on Beat Saber for PC, versions 1.41.1, 1.44.1 and 1.47.0.

The documentation for mod authors, with examples, is at https://pulsebs.pages.dev/docs/.

## Requirements

- A .NET SDK. Any recent one works; the project targets .NET Framework 4.7.2 but builds against the game's own
  assemblies, so no Mono or .NET Framework install is needed. Tested with .NET 11.
- A Beat Saber install with these mods in `Plugins/`:
  - BSIPA 4.3.0 or newer
  - SiraUtil 3.2.0 or newer
  - SongCore. It is only needed to build; players without it can still run Pulse.

Jint, Acornima and System.Runtime.CompilerServices.Unsafe come from NuGet during the build.

## Build

1. Point the build at your game folder. Create `Pulse/Pulse.local.props`:

   ```xml
   <?xml version="1.0" encoding="utf-8"?>
   <Project>
     <PropertyGroup>
       <BeatSaberDir>/path/to/Beat Saber</BeatSaberDir>
     </PropertyGroup>
   </Project>
   ```

   The file is ignored by git. You can pass the folder on the command line instead:
   `-p:BeatSaberDir="/path/to/Beat Saber"`.

2. Build:

   ```sh
   dotnet build Pulse/Pulse.csproj               # Debug
   dotnet build Pulse/Pulse.csproj -c Release    # Release, also makes the zip
   ```

The output is in `Pulse/bin/<Configuration>/net472/`:

| Path | What it is |
| --- | --- |
| `Pulse.dll` | The mod |
| `Libs/` | Jint, Acornima and System.Runtime.CompilerServices.Unsafe |
| `Artifact/` | The install layout: `Plugins/` and `Libs/` |
| `zip/Pulse-<version>-bs<game version>.zip` | Release builds only: `Artifact/` zipped, ready to share |

### Building against another install

The reference paths come from `BeatSaberDir`. SongCore's can be set on its own, for installs that don't
have it:

| Property | Default |
| --- | --- |
| `SongCorePath` | `$(BeatSaberDir)/Plugins/SongCore.dll` |

```sh
dotnet build Pulse/Pulse.csproj -p:BeatSaberDir="/games/Beat Saber 1.47.0" -p:SongCorePath=/libs/SongCore.dll
```

The build reads the game version from the game folder (`Beat Saber_Data/globalgamemanagers`) and writes it into the
manifest and the zip name. Code that differs between game versions lives in `Pulse/Game/GameCompat.cs`, behind
`GAME_1_47`, which is set for 1.47.0 and newer.

## Release

`.github/workflows/build.yml` builds a Release zip for every supported game version on each push and pull request,
using [setup-beat-saber](https://github.com/nicoco007/setup-beat-saber) for the game's reference assemblies and
SiraUtil and SongCore from BeatMods. The zips are kept as workflow artifacts.

To publish, set `Version` in `Pulse/Directory.Build.props`, then push a matching tag (`v0.2.0` for 0.2.0). The workflow
attaches `Pulse-<version>-bs<game>.zip` for each game version to a GitHub release, and fails if the tag and `Version`
differ. To stop updating an old game version, remove it from the workflow's `matrix.game` list. The site's download
page keeps offering the last release that had a zip for it.

## Install

Copy the contents of `Artifact/` (or the zip) into the game folder, so that you get:

```
Beat Saber/
  Plugins/Pulse.dll
  Libs/Jint.dll
  Libs/Acornima.dll
  Libs/System.Runtime.CompilerServices.Unsafe.dll
```

On Windows the build does this for you after every build, into `BeatSaberDir`. If the game is running, BSIPA's
`IPA/Pending` folder is used and the update applies on the next launch. On Linux and macOS nothing is copied;
copy the files yourself.

Mods go in `Beat Saber/UserData/Pulse/mods/<folder>/`, each with a `mod.json`. Loose scripts go in
`UserData/Pulse/scripts/`.

## Layout

| Folder | Contents |
| --- | --- |
| `Pulse/` | The mod |
| `types/pulse.d.ts` | TypeScript declarations for the `pulse` API, embedded in the mod and written to `UserData/Pulse/types/` for editor autocomplete |

## AI Usage Transparency
As I am not well versed in modding Beat Saber, AI was used to help with the process of creating the mod. As a developer I have checked all the files created with AI and have done rigorous performance and e2e testing to make sure that the mod will not have unwanted consequences.

AI will also be used to help with updating the mod and or fixing bugs unless they are within the scope of JavaScript interpretation (which is done by me).