# Building Tantrum's Battlegrounds Toolkit

The project and its DLL are named `HsbgCardLookup`, the name the toolkit had as an HDT plugin.

## Stack
- **Language**: C# 7.3
- **Framework**: .NET Framework 4.7.2, WPF
- **Toolchain**: Visual Studio 2022 (MSBuild) or the .NET SDK 8 or newer (`dotnet build`)
- **Program**: a standalone tray program (`Standalone/`) that hosts `HsbgCardLookup.dll`

## Building from Source
1. Clone the repository. Everything the build needs is in it.
2. Build `HsbgCardLookup.sln`, then `Standalone/Standalone.csproj`, in Visual Studio 2022 or with its MSBuild.
3. Run `Standalone\bin\Release\TantrumsToolkitStandalone.exe`.

`installer/build.ps1` does the same build and makes the Setup; the GitHub Actions workflow in `.github/workflows/build.yml` runs it.

## Building on Linux
Only the .NET SDK is needed; the .NET Framework reference assemblies come from NuGet. In the repository's folder:

```sh
dotnet build Standalone/Standalone.csproj -c Release
```

The program is `Standalone/bin/Release/TantrumsToolkitStandalone.exe`. It is a Windows program and runs under Wine or
Proton. The Setup can only be built on Windows.

To install that build, start Battle.net and run `installer/linux/install.sh`. It copies the program into Battle.net's
Wine prefix (`drive_c/TantrumsBattlegroundsToolkit-built`), starts it and adds a menu entry. Run it again after every
build. A copy installed this way does not update itself.

## Scripts
- `.\installer\build.ps1`: Builds Release and the Setup wizard into `installer\out\` (needs Inno Setup 6).
- `.\package.ps1`: Runs it and copies the Setup into `dist/`.

## Project Structure
- `HsbgCardLookup/`: Main project source code.
  - `Config/`: Persisted XML settings.
  - `Game/`: Game state reading and HUD logic.
  - `Ui/`: WPF overlays, floating cards, and settings UI.
  - `Net/`: API and update notification clients.
  - `Localization/`: the language service (`CardLanguage`: game content and the plugin's own texts), the
    locale registry, the vocabulary table and the snapshot sync client.
  - `data/ui/<language>.json`: the plugin's UI strings; `en.json` is the key source, every other file
    is a partial overlay (a missing key renders English).
  - `data/locale-terms.json`: the game's words per language (tribes, keywords, card types, spell
    schools, trinket tiers, categories) for the search and the filter labels.

## Localization tooling
- `node tools/check-ui-strings.js [--strict]` holds every `data/ui/<language>.json` to `en.json`: valid
  JSON, no unknown keys, identical `{n}` placeholders; `--strict` also fails on missing keys.
- `libs/`: The bundled WebP decoder (ImageSharp + its `System.*` closure) and Json.NET, all committed.
- `dist/`: Build artifacts (after running scripts).
