# MIDI Randomizer — .NET 10 Avalonia

Cross-platform desktop application for Windows and macOS.

## Included
- Native cross-platform Avalonia desktop UI.
- MIDI input/output enumeration and connection via DryWetMIDI.
- Learn multiple MIDI trigger messages.
- Capture scene MIDI messages from a connected MIDI source.
- Send selected scene messages to a connected MIDI destination.
- Prevent each selector from immediately repeating its own previous note (MIDI note identity is based on pitch, ignoring channel and velocity). Selector history is saved with the randomizer profile. If no alternate scene is available, skip that selector's output so the current ShowXpress scene is not toggled off. Duplicate note messages are sent only once per trigger.
- Add, rename, enable/disable, and delete randomizers.
- Store each collection of randomizers in an independent Randomizer Save File.
- Create or select save files from the in-app list; save files are managed under `%LOCALAPPDATA%\MIDI Randomizer\Saves`.
- Copy a randomizer into another save file without changing the active save.
- Automatically migrate existing randomizer profiles into independent save files on first launch after upgrading.
- Keep MIDI port preferences in the app settings file beside the application.

## MIDI scene capture
Each randomizer has one or more selectors. Add selectors as needed; Selector 1 cannot be removed. Learn scenes separately for each selector; each trigger sends one random scene from every selector with captured scenes. Each scene needs a unique MIDI note or value, and Randomizer ignores note releases. **Clear Scenes** clears only that selector. Randomizer does not infer the whole Live page from one click.

Every incoming trigger is checked against all enabled randomizers in the open save file, regardless of which randomizer is selected for editing. If multiple enabled randomizers share a trigger, each one runs.

Save files are independent of connected MIDI software and of one another. Use **Open** to select an existing Randomizer Save File or create a new one. Each new save starts with no randomizers; use **Add Randomizer** to create its first one. **Delete Randomizer** removes the selected profile, and **Delete Save** in the open dialog permanently removes a save file. Both actions ask for confirmation; deleting the open save clears it as the active save. The app stores save-file JSON under `%LOCALAPPDATA%\MIDI Randomizer\Saves` and does not modify external project files.
Use **Copy** beside the randomizer name to copy its settings and MIDI mappings to another save. If that save already contains the same randomizer name, the copy is automatically suffixed to avoid overwriting it.

## Build
1. Install the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
2. Extract this ZIP.
3. Open `MidiRandomizer.sln` in Visual Studio 2022 or open `MidiRandomizer.csproj`.
4. Restore NuGet packages and build.
5. Run the project.

Alternatively, from the folder containing the solution:
```powershell
dotnet restore
dotnet build -c Release
dotnet run --project .\MidiRandomizer.csproj
```

In VS Code, open the project folder and choose **MIDI Randomizer** in Run and Debug, then press F5. The included launch configuration builds the project before starting it.

## Standalone builds
Publish a Windows x64 build:
```powershell
dotnet publish .\MidiRandomizer.csproj -p:PublishProfile=Properties\PublishProfiles\MidiRandomizer-win-x64.pubxml
```
Publish macOS Intel or Apple Silicon builds:
```powershell
dotnet publish .\MidiRandomizer.csproj -p:PublishProfile=Properties\PublishProfiles\MidiRandomizer-osx-x64.pubxml
dotnet publish .\MidiRandomizer.csproj -p:PublishProfile=Properties\PublishProfiles\MidiRandomizer-osx-arm64.pubxml
```

On macOS, distribute the published folder as an app bundle or package it into a `.dmg`/`.pkg`. macOS may require signing and notarization for installation outside a developer/test environment.

## MIDI routing
Route a MIDI source to the Randomizer input to learn triggers and capture scenes; Learn and Start Capture connect that input automatically. A physical controller can be unplugged if software controls emit MIDI messages through that route. Route the Randomizer output to the destination software's MIDI input to activate selected scenes.

Randomizer remembers the selected MIDI input and output ports and attempts to reconnect whichever directions were connected when the app was last used.

The app intentionally does not create or alter MIDI assignments in connected software.

