# MIDI Randomizer — .NET 10 Avalonia

Cross-platform desktop application for Windows and macOS.

## Included
- Native cross-platform Avalonia desktop UI.
- MIDI input/output enumeration and connection via DryWetMIDI.
- Learn multiple MIDI trigger messages.
- Capture scene MIDI messages from all connected MIDI inputs.
- Send selected scene messages to all connected MIDI outputs.
- Prevent each selector from immediately repeating its own previous note (MIDI note identity is based on pitch, ignoring channel and velocity). Selector history is saved with the randomizer profile. If no alternate scene is available, skip that selector's output. Duplicate note messages are sent only once per trigger.
- Add, rename, enable/disable, and delete randomizers.
- Store each collection of randomizers in an independent Randomizer Save File.
- Create or select save files from the in-app list; save files are managed under `%LOCALAPPDATA%\MIDI Randomizer\Saves`.
- Copy a randomizer into another save file without changing the active save.
- Automatically migrate existing randomizer profiles into independent save files on first launch after upgrading.
- Automatically connect to and list every available MIDI input and output device at startup or when **Refresh** is clicked.

## Install
Prebuilt downloads, when available, are published on the [GitHub Releases page](https://github.com/SkudaProductions/MidiRandomizer/releases). The published builds are self-contained, so they do not require a separate .NET installation.

### Windows
1. Download the Windows x64 package and extract the entire package to a folder.
2. Run `MidiRandomizer.exe` from that folder.

### macOS
1. Download the package matching your Mac: **Apple Silicon (arm64)** or **Intel (x64)**.
2. Extract the entire package. If it contains a `.app` bundle, move it to Applications and open it. If it contains the publish output folder, launch the `MidiRandomizer` executable from that folder.

The macOS publish profiles do not create a signed `.dmg` or `.pkg` installer. macOS may warn about unsigned or unnotarized builds.

### Set up ShowXpress (v9)
Setup: On top of ShowXpress you must also use MIDI in either hardware form (keyboard or pad) or software form (loopMIDI).
1. Source Trigger: In ShowXpress make an empty trigger scene. Add it to a live page, make it a flash note (immidiate release), and set a unique MIDI note to the MIDI in. You must also copy the same MIDI to the output.
2. Random Scenes: In ShowXpress live mode ensure each scene that is going to be used with randmizer has a unique MIDI note. Same deal, you must clone that MIDI in to the MIDI out.
3. MIDI Randomizer Setup: Open MIDI Randomizer, create and name a new save file, then add and name a randomizer. MIDI Randomizer automatically connects to and lists all available MIDI devices. If you create a LoopMIDI port after opening the app, click **Refresh**. Generated messages are sent to every connected output, so make sure the intended ShowXpress MIDI input is among them.
4. MIDI Randomizer Trigger: In MIDI Randomizer select the "Learn Triggers" button. In ShowXpress live mode hit trigger scene we had created in step 1. Back in MIDI Randomizer select "Finish" to complete the mapping.
5. MIDI Randomizer Selector: In MIDI Randomizer select Learn Senes. In ShowXpress live mode hit each scene in the random grouping only once. In MIDI Randomizer select "Finish" to complete the mappings.


## MIDI scene capture explination
Each randomizer has one or more selectors. Add selectors as needed; Selector 1 cannot be removed. Learn scenes separately for each selector; each trigger sends one random scene from every selector with captured scenes. Each scene needs a unique MIDI note or value, and Randomizer ignores note releases. **Clear Scenes** clears only that selector. Randomizer does not infer the whole Live page from one click.

Every incoming trigger is checked against all enabled randomizers in the open save file, regardless of which randomizer is selected for editing. If multiple enabled randomizers share a trigger, each one runs.

Save files are independent of connected MIDI software and of one another. Use **Open** to select an existing Randomizer Save File or create a new one. Each new save starts with no randomizers; use **Add Randomizer** to create its first one. **Delete Randomizer** removes the selected profile, and **Delete Save** in the open dialog permanently removes a save file. Both actions ask for confirmation; deleting the open save clears it as the active save. The app stores save-file JSON under `%LOCALAPPDATA%\MIDI Randomizer\Saves` and does not modify external project files.
Use **Copy** beside the randomizer name to copy its settings and MIDI mappings to another save. If that save already contains the same randomizer name, the copy is automatically suffixed to avoid overwriting it.

## MIDI routing
MIDI Randomizer works with standard MIDI devices and software that expose MIDI input/output ports, including virtual MIDI cables such as [LoopMIDI](https://www.tobias-erichsen.de/software/loopmidi.html) on Windows. LoopMIDI is Windows-only; on macOS, use the built-in IAC Driver to create a virtual MIDI bus.

MIDI Randomizer automatically connects to every available MIDI input and output on startup and whenever **Refresh** is clicked. It listens to all connected inputs and sends each generated MIDI message to all connected outputs. Check the listed devices so messages are not sent to unintended hardware or software.

Software synth outputs, including Microsoft GS Wavetable Synth, are muted by default to prevent MIDI notes from playing through a piano sound. Uncheck **Mute** to enable them; **Volume** scales note velocity for synth outputs only. Other MIDI outputs, including lighting software, are unaffected.

### Create a virtual MIDI connection
**Windows:** Install and run LoopMIDI, then add a port. If MIDI Randomizer was already open, click **Refresh**. The source device and LoopMIDI port will appear in the **MIDI In** and **MIDI Out** lists and connect automatically. In the lighting software, select that same LoopMIDI port as its MIDI input.

**macOS:** Open **Audio MIDI Setup**, choose **Window > Show MIDI Studio**, and open **IAC Driver**. Enable **Device is online** and add a bus if needed. If MIDI Randomizer was already open, click **Refresh**. The IAC bus appears in the device lists and connects automatically; select it as the lighting software's MIDI input.


Newly connected devices are not detected until **Refresh** is clicked. MIDI input and output devices are rediscovered and reconnected on each refresh.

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

The Windows profile creates a self-contained single-file executable. The macOS profiles create self-contained publish folders; they do not package, sign, or notarize an app bundle. Signing and notarization may be needed for distribution outside a developer/test environment.

