# SX Randomizer — .NET 10 Avalonia

Cross-platform desktop application for Windows and macOS.

## Included
- Native cross-platform Avalonia desktop UI.
- MIDI input/output discovery and connection via DryWetMIDI.
- Optional direct ShowXpress Live API connection for named-button input/output.
- Learn multiple MIDI or ShowXpress button triggers.
- Capture MIDI scene messages or ShowXpress Live button names.
- Send selected MIDI messages to connected outputs or press/release ShowXpress buttons directly.
- Prevent each selector from immediately repeating its own previous note (MIDI note identity is based on pitch, ignoring channel and velocity). Selector history is saved with the randomizer profile. If no alternate scene is available, skip that selector's output. Duplicate note messages are sent only once per trigger.
- Add, rename, enable/disable, and delete randomizers.
- Store each collection of randomizers in an independent Randomizer Save File.
- Create or select save files from the in-app list; save files remain under `%LOCALAPPDATA%\MIDI Randomizer\Saves` to preserve existing user data.
- Copy a randomizer into another save file without changing the active save.
- Automatically migrate existing randomizer profiles into independent save files on first launch after upgrading.
- Automatically connect to every available MIDI input and output device at startup or when **Refresh Midi Connection** is clicked; show connection status without listing device names.

## Install
Prebuilt downloads, when available, are published on the [GitHub Releases page](https://github.com/SkudaProductions/MidiRandomizer/releases). The published builds are self-contained, so they do not require a separate .NET installation.

### Windows
1. Download the Windows x64 package and extract the entire package to a folder.
2. Run `SXRandomizer.exe` from that folder.

### macOS
1. Download the package matching your Mac: **Apple Silicon (arm64)** or **Intel (x64)**.
2. Extract the entire package. If it contains a `.app` bundle, move it to Applications and open it. If it contains the publish output folder, launch the `SXRandomizer` executable from that folder.

The macOS publish profiles do not create a signed `.dmg` or `.pkg` installer. macOS may warn about unsigned or unnotarized builds.

### External App (optional)
The direct API is a ShowXpress-specific alternative to MIDI routing. It lets SX Randomizer learn Live button presses and trigger named ShowXpress buttons directly.

1. In ShowXpress, enable **Main menu > Preferences > Network > External App**, then restart ShowXpress.
2. Open **Live > Live Settings > External control** and enable external control. Set a password only if you want one.
3. In SX Randomizer, open **External App**. For ShowXpress on the same computer, keep the local IP at `127.0.0.1` and port at `7348`; enter the password if configured, or leave it blank.
4. SX Randomizer attempts to connect and refreshes the Live button list automatically when the app starts. Opening **External App** retries the connection if needed. Click **Refresh External App** on the main window to refresh the list after changing the Live interface. Use **Learn Triggers** and press a Live button to make it a trigger. To use a whole Live page as a selector's scene pool, choose it from that selector's **ShowXpress Live page** list; its buttons become the selector's scenes. Otherwise, use **Learn Scenes** and press each scene button to add it to that selector.
5. When triggered, SX Randomizer sends a button press and release for each selected ShowXpress scene. You do not need LoopMIDI for this direct connection.

The host, port, and application name are remembered in app settings. A configured password is stored in Windows Credential Manager or macOS Keychain and can be removed with **Forget Saved Password**. If ShowXpress or external hardware is not producing Live button-press events for your trigger source, use the MIDI workflow below for triggers; MIDI and API mappings can coexist.

While the API is connected, API button presses take priority and MIDI input is ignored to prevent duplicate triggers. If a selector is linked to a Live page, the buttons on that page are used instead of its manually learned scenes while connected. If the page is unavailable, manually learned scenes remain available as a fallback.

### ShowXpress v9 MIDI setup
Use this workflow if you prefer MIDI or need to trigger from a MIDI controller:

1. In ShowXpress, make an empty trigger scene, add it to a Live page, set it as a flash note with immediate release, and assign a unique MIDI note to MIDI In. Copy the same MIDI mapping to MIDI Out.
2. In ShowXpress Live mode, assign a unique MIDI note to each scene used by the randomizer, and copy each MIDI mapping to MIDI Out.
3. In SX Randomizer, create a save file and randomizer. The app automatically connects to and lists available MIDI devices. If you create a LoopMIDI port after opening the app, click **Refresh Midi Connection**. Generated messages go to every connected MIDI output, so ensure the intended ShowXpress MIDI input is among them.
4. Select **Learn Triggers**, activate the trigger scene, then select **Finish**.
5. For each selector, select **Learn Scenes**, activate every scene in that random group once, then select **Finish**.


## Scene capture
Each randomizer has one or more selectors. Add selectors as needed; Selector 1 cannot be removed. Learn scenes separately for each selector; each trigger sends one random scene from every selector with configured scenes. MIDI scenes need unique MIDI notes or values, and note releases are ignored. In ShowXpress API mode, the button's Live name is used instead. A selector can use captured scenes or link to a whole ShowXpress Live page. Learning scenes clears any page link and disables that selector's page picker until **Clear Scenes** is used; clearing also removes a page link. Randomizer does not infer the whole Live page from one click.

Every incoming trigger is checked against all enabled randomizers in the open save file, regardless of which randomizer is selected for editing. If multiple enabled randomizers share a trigger, each one runs.

Save files are independent of connected MIDI software and of one another. Use **Open** to select an existing Randomizer Save File or create a new one. Each new save starts with no randomizers; use **Add Randomizer** to create its first one. **Delete Randomizer** removes the selected profile, and **Delete Save** in the open dialog permanently removes a save file. Both actions ask for confirmation; deleting the open save clears it as the active save. The app stores save-file JSON under the existing `%LOCALAPPDATA%\MIDI Randomizer\Saves` directory to preserve access to files created by previous versions; it does not modify external project files.
Use **Copy** beside the randomizer name to copy its settings and MIDI mappings to another save. If that save already contains the same randomizer name, the copy is automatically suffixed to avoid overwriting it.

## MIDI routing
SX Randomizer works with standard MIDI devices and software that expose MIDI input/output ports, including virtual MIDI cables such as [LoopMIDI](https://www.tobias-erichsen.de/software/loopmidi.html) on Windows. LoopMIDI is Windows-only; on macOS, use the built-in IAC Driver to create a virtual MIDI bus.

SX Randomizer automatically connects to every available MIDI input and output on startup and whenever **Refresh Midi Connection** is clicked. The MIDI status shows whether an input and output are connected, without listing device names. It listens to all connected inputs and sends each generated MIDI message to all connected outputs, so ensure only intended devices are connected.

Software synth outputs, including Microsoft GS Wavetable Synth, are muted by default to prevent MIDI notes from playing through a piano sound. In the **About** window, uncheck **Mute** to enable them; **Volume** scales note velocity for synth outputs only. Other MIDI outputs, including lighting software, are unaffected.

### Create a virtual MIDI connection
**Windows:** Install and run LoopMIDI, then add a port. If SX Randomizer was already open, click **Refresh Midi Connection**. The source device and LoopMIDI port connect automatically; check the MIDI status to confirm an input and output are connected. In the lighting software, select that same LoopMIDI port as its MIDI input.

**macOS:** Open **Audio MIDI Setup**, choose **Window > Show MIDI Studio**, and open **IAC Driver**. Enable **Device is online** and add a bus if needed. If SX Randomizer was already open, click **Refresh Midi Connection**. The IAC bus connects automatically; check the MIDI status to confirm an input and output are connected, then select it as the lighting software's MIDI input.


Newly connected devices are not detected until **Refresh Midi Connection** is clicked. MIDI input and output devices are rediscovered and reconnected on each refresh.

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

In VS Code, open the project folder and choose **SX Randomizer** in Run and Debug, then press F5. The included launch configuration builds the project before starting it.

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

