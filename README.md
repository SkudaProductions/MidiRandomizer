# MIDI Randomizer — .NET 10 WPF

This is the C#/.NET replacement for the earlier Python diagnostic app.

## Included
- Native Windows WPF desktop UI.
- MIDI input/output enumeration and connection via NAudio.
- Learn multiple MIDI trigger messages.
- Capture scene MIDI messages from a connected MIDI source.
- Send selected scene messages to a connected MIDI destination.
- Prevent immediate repeats within each selector.
- Add, rename, and enable/disable randomizers.
- Store each collection of randomizers in an independent Randomizer Save File.
- Create or select save files from the in-app list; save files are managed under `%LOCALAPPDATA%\MIDI Randomizer\Saves`.
- Copy a randomizer into another save file without changing the active save.
- Automatically migrate existing show-associated randomizers into independent save files on first launch after upgrading.
- Keep MIDI port preferences in the app settings file beside the application.

## MIDI scene capture
Each randomizer has one or more selectors. Add selectors as needed; Selector 1 cannot be removed. Learn scenes separately for each selector; each trigger sends one random scene from every selector with captured scenes. Each scene needs a unique MIDI note or value, and Randomizer ignores note releases. **Clear Scenes** clears only that selector. Randomizer does not infer the whole Live page from one click.

Save files are independent of ShowXpress and of one another. Use **Open** to select an existing Randomizer Save File or create a new one. Each new save starts with no randomizers; use **Add Randomizer** to create its first one. The app stores save-file JSON under `%LOCALAPPDATA%\MIDI Randomizer\Saves` and does not modify lighting-controller files.
Use **Copy** beside the randomizer name to copy its settings and MIDI mappings to another save. If that save already contains the same randomizer name, the copy is automatically suffixed to avoid overwriting it.

## Build
1. Install the .NET 10 SDK for Windows: https://dotnet.microsoft.com/download/dotnet/10.0
2. Extract this ZIP.
3. Open `ShowXpressRandomizer.sln` in Visual Studio 2022 (with a .NET 10 SDK) or open the `.csproj`.
4. Restore NuGet packages and build.
5. Run the project.

Alternatively, from the folder containing the solution:
```powershell
dotnet restore
dotnet build -c Release
dotnet run --project .\ShowXpressRandomizer\ShowXpressRandomizer.csproj
```

## Standalone Windows executable
Publish a self-contained, single-file Windows x64 executable with:
```powershell
dotnet publish .\ShowXpressRandomizer.csproj -p:PublishProfile=Properties\PublishProfiles\MidiRandomizer-win-x64.pubxml
```
The executable is written to `bin\Release\net10.0-windows\win-x64\publish\MidiRandomizer.exe` and includes the .NET runtime and app icon. It can be distributed as a single file; it is not an installer.

## MIDI routing
Route the MIDI source to the Randomizer input to learn triggers and capture scenes; Learn and Start Capture connect that input automatically. For example, when using ShowXpress, its MIDI Out can be routed to the Randomizer input, and the Randomizer output can be routed to ShowXpress MIDI In. A physical controller can be unplugged if a software control emits its assigned MIDI message through that route.

Randomizer remembers the selected MIDI input and output ports and attempts to reconnect whichever directions were connected when the app was last used.

The app intentionally does not create or alter MIDI assignments in ShowXpress.

