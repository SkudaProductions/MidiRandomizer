using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.VisualBasic;
using NAudio.Midi;

namespace MidiRandomizer;

public partial class MainWindow : Window
{
    private readonly MidiService _midi = new();
    private readonly string _settingsFile = Path.Combine(AppContext.BaseDirectory, "randomizer-settings.json");
    private readonly string _saveFilesDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MIDI Randomizer", "Saves");
    private readonly Dictionary<string, RandomizerProfile> _emptyRandomizers = new();
    private AppSettings _settings = new();
    private string? _activeName;
    private RandomizerSaveFile? _activeSaveFile;
    private bool _learningTriggers;
    private bool _capturing;
    private int _capturingSelectorIndex = -1;
    private bool _restoringMidiPorts;
    private readonly Dictionary<string, string?> _lastScene = new();
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public MainWindow()
    {
        InitializeComponent();
        _settings = LoadSettings();
        MigrateLegacyTriggers();
        _midi.MessageReceived += OnMidiMessage;
        RefreshPorts();
        RefreshRandomizers();
        LoadProfile();
        Loaded += (_, _) =>
        {
            if (MigrateLegacySaveFiles())
                SetupInitialSaveFile();
            TryReconnectMidi();
        };
        Closed += (_, _) => { SaveSettings(); _midi.Dispose(); };
    }

    private AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsFile)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }
    private void SaveSettings()
    {
        if (_activeSaveFile is not null)
            WriteSaveFile(_activeSaveFile);
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
        File.WriteAllText(_settingsFile, JsonSerializer.Serialize(_settings, _json));
    }

    private string GetSaveFilePath(string id)
    {
        if (!Guid.TryParse(id, out var guid))
            throw new InvalidDataException("The save file has an invalid identifier.");
        return Path.Combine(_saveFilesDirectory, $"{guid:N}.json");
    }

    private void WriteSaveFile(RandomizerSaveFile saveFile)
    {
        if (string.IsNullOrWhiteSpace(saveFile.Name))
            throw new InvalidDataException("A save file must have a name.");
        saveFile.Randomizers ??= new();
        Directory.CreateDirectory(_saveFilesDirectory);
        File.WriteAllText(GetSaveFilePath(saveFile.Id), JsonSerializer.Serialize(saveFile, _json));
    }

    private RandomizerSaveFile ReadSaveFile(string id)
    {
        var saveFile = JsonSerializer.Deserialize<RandomizerSaveFile>(
            File.ReadAllText(GetSaveFilePath(id))) ??
            throw new JsonException("The save file did not contain valid Randomizer data.");
        if (!Guid.TryParse(saveFile.Id, out var savedId) ||
            !string.Equals(savedId.ToString("N"), Guid.Parse(id).ToString("N"), StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(saveFile.Name))
            throw new InvalidDataException("The save file's identifier or name is invalid.");
        saveFile.Randomizers ??= new();
        return saveFile;
    }

    private List<RandomizerSaveFile> LoadSaveFiles()
    {
        Directory.CreateDirectory(_saveFilesDirectory);
        var saveFiles = new List<RandomizerSaveFile>();
        foreach (var path in Directory.EnumerateFiles(_saveFilesDirectory, "*.json"))
        {
            try
            {
                var id = Path.GetFileNameWithoutExtension(path);
                saveFiles.Add(ReadSaveFile(id));
            }
            catch (JsonException ex)
            {
                MessageBox.Show(this, $"Could not read '{Path.GetFileName(path)}'.{Environment.NewLine}{ex.Message}",
                    "Invalid save file", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (InvalidDataException ex)
            {
                MessageBox.Show(this, $"Could not read '{Path.GetFileName(path)}'.{Environment.NewLine}{ex.Message}",
                    "Invalid save file", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        return saveFiles;
    }


    private Dictionary<string, RandomizerProfile> CurrentRandomizers =>
        _activeSaveFile?.Randomizers ?? _emptyRandomizers;

    private RandomizerProfile? Profile =>
        _activeName is not null && CurrentRandomizers.TryGetValue(_activeName, out var profile)
            ? profile
            : null;

    private void RefreshRandomizers()
    {
        var randomizers = CurrentRandomizers;
        RandomizerList.ItemsSource = null;
        RandomizerList.ItemsSource = randomizers.Select(kv => (kv.Value.Enabled ? "● " : "○ ") + kv.Key).ToList();
        AddRandomizerButton.IsEnabled = _activeSaveFile is not null;
        if (randomizers.Count == 0)
        {
            _activeName = null;
            RandomizerList.SelectedIndex = -1;
            return;
        }

        if (_activeName is null || !randomizers.ContainsKey(_activeName))
            _activeName = randomizers.Keys.First();
        RandomizerList.SelectedIndex = randomizers.Keys.ToList().IndexOf(_activeName);
    }
    private void RandomizerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RandomizerList.SelectedIndex < 0) return;
        _capturing = false;
        _capturingSelectorIndex = -1;
        _learningTriggers = false;
        _activeName = CurrentRandomizers.Keys.ElementAt(RandomizerList.SelectedIndex);
        LoadProfile();
    }
    private void LoadProfile()
    {
        var p = Profile;
        if (p is null)
        {
            RandomizerEditor.Visibility = Visibility.Collapsed;
            TestRandomSelectionButton.IsEnabled = false;
            CopyRandomizerButton.IsEnabled = false;
            UpdateCaptureControls();
            return;
        }

        RandomizerEditor.Visibility = Visibility.Visible;
        TestRandomSelectionButton.IsEnabled = true;
        CopyRandomizerButton.IsEnabled = true;
        ProfileTitle.Text = _activeName;
        EnabledCheck.IsChecked = p.Enabled;
        TriggerText.Foreground = _learningTriggers
            ? System.Windows.Media.Brushes.Gold
            : System.Windows.Media.Brushes.LightGray;
        PreventRepeat.IsChecked = p.PreventImmediateRepeat;
        TriggerText.Text = _learningTriggers
            ? $"Listening… {p.TriggerMessages.Count} learned"
            : p.TriggerMessages.Count == 0 ? "No triggers found"
            : p.TriggerMessages.Count == 1 ? "1 trigger included"
            : $"{p.TriggerMessages.Count} triggers included";
        UpdateCaptureControls();
    }
    private void UpdateCaptureControls()
    {
        RenderSelectors();
        LearnTriggersButton.Visibility = _learningTriggers ? Visibility.Collapsed : Visibility.Visible;
        FinishTriggersButton.Visibility = _learningTriggers ? Visibility.Visible : Visibility.Collapsed;
        ClearTriggersButton.IsEnabled = Profile?.TriggerMessages.Count > 0;
        AddSelectorButton.IsEnabled = Profile is not null && !_capturing;
    }
    private void RenderSelectors()
    {
        SelectorsPanel.Children.Clear();
        if (Profile is not { } profile) return;

        for (var index = 0; index < GetSelectorCount(profile); index++)
        {
            var selectorIndex = index;
            var scenes = GetSelectorScenes(profile, selectorIndex);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var captureButton = new Button
            {
                Content = _capturing && _capturingSelectorIndex == selectorIndex ? "Finish" : "Learn Scenes",
                Padding = new Thickness(8, 5, 8, 5),
                Tag = selectorIndex
            };
            captureButton.Click += _capturing && _capturingSelectorIndex == selectorIndex
                ? FinishCapture_Click
                : StartCapture_Click;
            actions.Children.Add(captureButton);

            var clearButton = new Button
            {
                Content = "Clear Scenes",
                Padding = new Thickness(8, 5, 8, 5),
                IsEnabled = scenes.Count > 0,
                Tag = selectorIndex
            };
            clearButton.Click += ClearSceneMappings_Click;
            actions.Children.Add(clearButton);

            if (selectorIndex > 0)
            {
                var removeButton = new Button
                {
                    Content = "Remove Selector",
                    Padding = new Thickness(8, 5, 8, 5),
                    IsEnabled = !_capturing,
                    Tag = selectorIndex
                };
                removeButton.Click += RemoveSelector_Click;
                actions.Children.Add(removeButton);
            }

            DockPanel.SetDock(actions, Dock.Right);
            var row = new DockPanel();
            row.Children.Add(actions);
            row.Children.Add(new TextBlock
            {
                Text = $"{scenes.Count} scenes",
                Foreground = System.Windows.Media.Brushes.LightGray,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            });

            var name = selectorIndex == 0
                ? "Selector 1"
                : string.IsNullOrWhiteSpace(profile.Selectors[selectorIndex - 1].Name)
                    ? $"Selector {selectorIndex + 1}"
                    : profile.Selectors[selectorIndex - 1].Name;
            SelectorsPanel.Children.Add(new GroupBox
            {
                Header = name,
                Content = row,
                Margin = new Thickness(2, 2, 2, 4)
            });
        }
    }
    private static int GetSelectorCount(RandomizerProfile profile) => 1 + profile.Selectors.Count;
    private static List<string> GetSelectorScenes(RandomizerProfile profile, int selectorIndex) =>
        selectorIndex == 0 ? profile.SceneMessages : profile.Selectors[selectorIndex - 1].SceneMessages;
    private static int GetTotalSceneCount(RandomizerProfile profile) =>
        profile.SceneMessages.Count + profile.Selectors.Sum(selector => selector.SceneMessages.Count);
    private void AddSelector_Click(object sender, RoutedEventArgs e)
    {
        if (_capturing || Profile is not { } profile) return;
        profile.Selectors.Add(new RandomizerSelector { Name = $"Selector {GetSelectorCount(profile) + 1}" });
        SaveSettings();
        LoadProfile();
        Write("Added selector.");
    }
    private void RemoveSelector_Click(object sender, RoutedEventArgs e)
    {
        if (_capturing || Profile is not { } profile ||
            sender is not Button { Tag: int selectorIndex } ||
            selectorIndex <= 0 || selectorIndex >= GetSelectorCount(profile))
            return;

        profile.Selectors.RemoveAt(selectorIndex - 1);
        for (var index = 0; index < profile.Selectors.Count; index++)
            profile.Selectors[index].Name = $"Selector {index + 2}";
        ClearLastScenesForCurrentProfile();
        SaveSettings();
        LoadProfile();
        Write($"Removed Selector {selectorIndex + 1}.");
    }
    private void ClearLastScenesForCurrentProfile()
    {
        if (_activeSaveFile is null || _activeName is null) return;
        var prefix = $"{_activeSaveFile.Id}\u001F{_activeName}\u001F";
        foreach (var key in _lastScene.Keys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            _lastScene.Remove(key);
    }
    private void MigrateLegacyTriggers()
    {
        _settings.RandomizersByShow ??= new();
        var migrated = false;
        foreach (var profile in _settings.RandomizersByShow.Values.SelectMany(randomizers => randomizers.Values))
        {
            profile.TriggerMessages ??= [];
            profile.Selectors ??= [];
            profile.LinkedPages ??= [];
            profile.SceneMessages ??= [];
            foreach (var selector in profile.Selectors)
                selector.SceneMessages ??= [];
            if (!string.IsNullOrWhiteSpace(profile.TriggerMessage))
            {
                if (!profile.TriggerMessages.Contains(profile.TriggerMessage))
                    profile.TriggerMessages.Add(profile.TriggerMessage);
                profile.TriggerMessage = null;
                migrated = true;
            }
            foreach (var linkedPage in profile.LinkedPages)
                profile.Selectors.Add(new RandomizerSelector
                {
                    Name = linkedPage.Name,
                    SceneMessages = linkedPage.SceneMessages ?? []
                });
            if (profile.LinkedPages.Count > 0)
            {
                profile.LinkedPages.Clear();
                migrated = true;
            }
        }
        if (migrated) SaveSettings();
    }

    private bool MigrateLegacySaveFiles()
    {
        _settings.RandomizersByShow ??= new();
        if (_settings.RandomizersByShow.Count == 0 && string.IsNullOrWhiteSpace(_settings.SelectedShowfile))
            return true;

        try
        {
            var saveFiles = LoadSaveFiles();
            RandomizerSaveFile? selectedSaveFile = null;
            var legacySelectedName = NormalizeLegacySaveName(_settings.SelectedShowfile);

            foreach (var pair in _settings.RandomizersByShow)
            {
                var name = NormalizeLegacySaveName(pair.Key);
                if (string.IsNullOrWhiteSpace(name)) name = pair.Key.Trim();
                var saveFile = saveFiles.FirstOrDefault(save =>
                    string.Equals(save.Name, name, StringComparison.OrdinalIgnoreCase));
                if (saveFile is null)
                {
                    saveFile = new RandomizerSaveFile { Name = name, Randomizers = pair.Value ?? new() };
                    saveFiles.Add(saveFile);
                }
                else if (pair.Value is not null)
                {
                    foreach (var randomizer in pair.Value)
                        saveFile.Randomizers.TryAdd(randomizer.Key, randomizer.Value);
                }

                WriteSaveFile(saveFile);
                if (selectedSaveFile is null &&
                    string.Equals(saveFile.Name, legacySelectedName, StringComparison.OrdinalIgnoreCase))
                    selectedSaveFile = saveFile;
            }

            if (_settings.RandomizersByShow.Count == 0 && !string.IsNullOrWhiteSpace(legacySelectedName))
            {
                selectedSaveFile = saveFiles.FirstOrDefault(save =>
                    string.Equals(save.Name, legacySelectedName, StringComparison.OrdinalIgnoreCase));
                if (selectedSaveFile is null)
                {
                    selectedSaveFile = new RandomizerSaveFile { Name = legacySelectedName };
                    WriteSaveFile(selectedSaveFile);
                }
            }

            selectedSaveFile ??= saveFiles.FirstOrDefault();
            _settings.SelectedSaveFileId = selectedSaveFile?.Id;
            _settings.RandomizersByShow.Clear();
            _settings.SelectedShowfile = null;
            _settings.ShowfilesDirectory = null;
            _settings.ShowSetupCompleted = false;
            SaveSettings();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            MessageBox.Show(this,
                $"Could not migrate the existing randomizer data to save files.{Environment.NewLine}{ex.Message}",
                "Save migration failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private static string NormalizeLegacySaveName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var trimmed = name.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFileName(trimmed);
    }

    private void SetupInitialSaveFile()
    {
        if (string.IsNullOrWhiteSpace(_settings.SelectedSaveFileId))
        {
            ChangeSaveFile();
            return;
        }

        try
        {
            _activeSaveFile = ReadSaveFile(_settings.SelectedSaveFileId);
            _activeName = _activeSaveFile.Randomizers.Keys.FirstOrDefault();
            UpdateCurrentSaveFileDisplay();
            RefreshRandomizers();
            LoadProfile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _activeSaveFile = null;
            UpdateCurrentSaveFileDisplay();
            MessageBox.Show(this,
                $"The previously selected save file could not be opened.{Environment.NewLine}{ex.Message}",
                "Save file unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            ChangeSaveFile();
        }
    }

    private void ChangeSave_Click(object sender, RoutedEventArgs e) => ChangeSaveFile();

    private void ChangeSaveFile()
    {
        _learningTriggers = false;
        _capturing = false;
        _capturingSelectorIndex = -1;
        LoadProfile();
        SaveSettings();
        List<RandomizerSaveFile> saveFiles;
        try
        {
            saveFiles = LoadSaveFiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this,
                $"Could not open the Randomizer save folder.{Environment.NewLine}{ex.Message}",
                "Save files unavailable", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var dialog = new OpenFileWindow(saveFiles, _activeSaveFile?.Id ?? _settings.SelectedSaveFileId) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedSaveFile is not { } selectedSaveFile) return;

        var previousSaveFile = _activeSaveFile;
        var previousSelectedId = _settings.SelectedSaveFileId;
        var previousActiveName = _activeName;
        try
        {
            if (dialog.IsNewSaveFile)
                WriteSaveFile(selectedSaveFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            MessageBox.Show(this,
                $"Could not create the save file.{Environment.NewLine}{ex.Message}",
                "Save creation failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _activeSaveFile = selectedSaveFile;
        _settings.SelectedSaveFileId = selectedSaveFile.Id;
        _activeName = selectedSaveFile.Randomizers.Keys.FirstOrDefault();
        try
        {
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            _activeSaveFile = previousSaveFile;
            _settings.SelectedSaveFileId = previousSelectedId;
            _activeName = previousActiveName;
            MessageBox.Show(this,
                $"Could not save the selected Randomizer Save File.{Environment.NewLine}{ex.Message}",
                "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        UpdateCurrentSaveFileDisplay();
        RefreshRandomizers();
        LoadProfile();
    }

    private void UpdateCurrentSaveFileDisplay()
    {
        CurrentSaveText.Text = _activeSaveFile?.Name ?? "No save file selected";
        CurrentSaveText.Foreground = System.Windows.Media.Brushes.LightSkyBlue;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSaveFile is null) return;
        var randomizers = _activeSaveFile.Randomizers;
        var name = Interaction.InputBox("Name the new randomizer:", "Add Randomizer", "New Randomizer").Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        if (randomizers.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))) { MessageBox.Show("That name already exists."); return; }
        randomizers[name] = new RandomizerProfile();
        _activeName = name; SaveSettings(); RefreshRandomizers(); LoadProfile();
    }
    private void Rename_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_activeName is null || Profile is not { } profile) return;
        var randomizers = CurrentRandomizers;
        var name = Interaction.InputBox("New randomizer name:", "Rename Randomizer", _activeName).Trim();
        if (string.IsNullOrWhiteSpace(name) || name == _activeName) return;
        if (randomizers.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))) { MessageBox.Show("That name already exists."); return; }
        randomizers.Remove(_activeName);
        randomizers[name] = profile;
        _activeName = name; SaveSettings(); RefreshRandomizers(); LoadProfile();
    }
    private void CopyRandomizer_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSaveFile is null || _activeName is null || Profile is not { } profile) return;

        List<RandomizerSaveFile> destinationSaveFiles;
        try
        {
            destinationSaveFiles = LoadSaveFiles()
                .Where(saveFile => !string.Equals(saveFile.Id, _activeSaveFile.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this,
                $"Could not load the available save files.{Environment.NewLine}{ex.Message}",
                "Copy unavailable", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (destinationSaveFiles.Count == 0)
        {
            MessageBox.Show(this, "Create another Randomizer Save File before copying to a different save.",
                "No destination save files", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RandomizerProfile copiedProfile;
        try
        {
            copiedProfile = JsonSerializer.Deserialize<RandomizerProfile>(JsonSerializer.Serialize(profile, _json))
                ?? throw new JsonException("The randomizer could not be copied.");
        }
        catch (JsonException ex)
        {
            MessageBox.Show(this,
                $"Could not prepare the randomizer for copying.{Environment.NewLine}{ex.Message}",
                "Copy failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var dialog = new CopyRandomizerWindow(destinationSaveFiles, _activeName) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.DestinationSaveFile is not { } selectedDestination) return;

        try
        {
            var destination = ReadSaveFile(selectedDestination.Id);
            var copyName = GetAvailableCopyName(destination.Randomizers, _activeName);
            destination.Randomizers.Add(copyName, copiedProfile);
            WriteSaveFile(destination);
            Write($"Copied \"{_activeName}\" to \"{destination.Name}\" as \"{copyName}\".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            MessageBox.Show(this,
                $"Could not copy the randomizer to the selected save file.{Environment.NewLine}{ex.Message}",
                "Copy failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string GetAvailableCopyName(
        Dictionary<string, RandomizerProfile> destinationRandomizers, string sourceName)
    {
        if (!destinationRandomizers.Keys.Any(name =>
                string.Equals(name, sourceName, StringComparison.OrdinalIgnoreCase)))
            return sourceName;

        var copyName = $"{sourceName} (Copy)";
        if (!destinationRandomizers.Keys.Any(name =>
                string.Equals(name, copyName, StringComparison.OrdinalIgnoreCase)))
            return copyName;

        for (var index = 2; ; index++)
        {
            copyName = $"{sourceName} (Copy {index})";
            if (!destinationRandomizers.Keys.Any(name =>
                    string.Equals(name, copyName, StringComparison.OrdinalIgnoreCase)))
                return copyName;
        }
    }
    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || Profile is not { } profile) return;
        profile.Enabled = EnabledCheck.IsChecked == true; SaveSettings(); RefreshRandomizers();
    }
    private void Behavior_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || Profile is not { } profile) return;
        profile.PreventImmediateRepeat = PreventRepeat.IsChecked == true; SaveSettings();
    }
    private void RefreshPorts()
    {
        var inputPorts = MidiService.InputNames;
        var outputPorts = MidiService.OutputNames;
        _restoringMidiPorts = true;
        try
        {
            InputPorts.ItemsSource = inputPorts;
            OutputPorts.ItemsSource = outputPorts;
            InputPorts.SelectedIndex = FindPortIndex(inputPorts, _settings.MidiInputPort, !_settings.AutoConnectMidiInput);
            OutputPorts.SelectedIndex = FindPortIndex(outputPorts, _settings.MidiOutputPort, !_settings.AutoConnectMidiOutput);
        }
        finally
        {
            _restoringMidiPorts = false;
        }
    }
    private static int FindPortIndex(IReadOnlyList<string> ports, string? savedPort, bool selectFirstWhenUnset)
    {
        if (string.IsNullOrWhiteSpace(savedPort)) return selectFirstWhenUnset && ports.Count > 0 ? 0 : -1;

        for (var i = 0; i < ports.Count; i++)
            if (string.Equals(ports[i], savedPort, StringComparison.OrdinalIgnoreCase))
                return i;

        var separator = savedPort.IndexOf(": ", StringComparison.Ordinal);
        var savedName = separator >= 0 ? savedPort[(separator + 2)..] : savedPort;
        var matchingIndex = -1;
        var matchingCount = 0;
        for (var i = 0; i < ports.Count; i++)
        {
            var current = ports[i];
            var currentSeparator = current.IndexOf(": ", StringComparison.Ordinal);
            var currentName = currentSeparator >= 0 ? current[(currentSeparator + 2)..] : current;
            if (!string.Equals(currentName, savedName, StringComparison.OrdinalIgnoreCase)) continue;
            matchingIndex = i;
            matchingCount++;
        }
        return matchingCount == 1 ? matchingIndex : -1;
    }
    private void InputPorts_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_restoringMidiPorts || InputPorts.SelectedItem is not string port) return;
        _settings.MidiInputPort = port;
        SaveSettings();
    }
    private void OutputPorts_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_restoringMidiPorts || OutputPorts.SelectedItem is not string port) return;
        _settings.MidiOutputPort = port;
        SaveSettings();
    }
    private void RememberSelectedMidiPorts()
    {
        if (InputPorts.SelectedItem is string inputPort) _settings.MidiInputPort = inputPort;
        if (OutputPorts.SelectedItem is string outputPort) _settings.MidiOutputPort = outputPort;
    }
    private void TryReconnectMidi()
    {
        var reconnectInput = _settings.AutoConnectMidiInput;
        var reconnectOutput = _settings.AutoConnectMidiOutput;
        if (!reconnectInput && !reconnectOutput) return;

        try
        {
            if (reconnectInput && InputPorts.SelectedIndex < 0)
                throw new InvalidOperationException("The previously selected MIDI input is unavailable. Refresh the MIDI ports and select an available input.");
            if (reconnectOutput && OutputPorts.SelectedIndex < 0)
                throw new InvalidOperationException("The previously selected MIDI output is unavailable. Refresh the MIDI ports and select an available output.");

            if (reconnectInput && reconnectOutput)
                _midi.Connect(InputPorts.SelectedIndex, OutputPorts.SelectedIndex);
            else if (reconnectInput)
                _midi.ConnectInput(InputPorts.SelectedIndex);
            else
                _midi.ConnectOutput(OutputPorts.SelectedIndex);

            UpdateMidiConnectionStatus();
        }
        catch (Exception ex)
        {
            UpdateMidiConnectionStatus();
            Write("Automatic MIDI reconnect failed: " + ex.Message);
            MessageBox.Show(ex.Message, "MIDI reconnect failed");
        }
    }
    private void RefreshPorts_Click(object sender, RoutedEventArgs e) => RefreshPorts();

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        RememberSelectedMidiPorts();
        if (_midi.IsConnected)
        {
            _midi.Disconnect();
            _settings.AutoConnectMidiInput = false;
            _settings.AutoConnectMidiOutput = false;
            SaveSettings();
            UpdateMidiConnectionStatus();
            Write("MIDI disconnected.");
            return;
        }
        if (InputPorts.SelectedIndex < 0 || OutputPorts.SelectedIndex < 0) { MessageBox.Show("Select both MIDI ports."); return; }
        try
        {
            _midi.Connect(InputPorts.SelectedIndex, OutputPorts.SelectedIndex);
            _settings.AutoConnectMidiInput = true;
            _settings.AutoConnectMidiOutput = true;
            SaveSettings();
            UpdateMidiConnectionStatus();
            Write("Connected MIDI input and output.");
        }
        catch (Exception ex)
        {
            UpdateMidiConnectionStatus();
            MessageBox.Show(ex.Message, "MIDI connection failed");
        }
    }

    private void UpdateMidiConnectionStatus()
    {
        ConnectButton.Content = _midi.IsConnected ? "Disconnect" : "Connect";
        if (_midi.IsConnected)
        {
            ConnectionStatus.Text = "● MIDI Connected";
            ConnectionStatus.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else if (_midi.IsInputConnected)
        {
            ConnectionStatus.Text = "● MIDI Input Connected";
            ConnectionStatus.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else if (_midi.IsOutputConnected)
        {
            ConnectionStatus.Text = "● MIDI Output Connected";
            ConnectionStatus.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else
        {
            ConnectionStatus.Text = "● MIDI Disconnected";
            ConnectionStatus.Foreground = System.Windows.Media.Brushes.IndianRed;
        }
    }

    private bool EnsureMidiInputConnected()
    {
        if (_midi.IsInputConnected) return true;
        if (InputPorts.SelectedIndex < 0)
        {
            MessageBox.Show(
                "Select the Randomizer input connected to your MIDI source. A physical controller is not required if a software control emits its MIDI message through that route.",
                "MIDI input required");
            return false;
        }

        try
        {
            _midi.ConnectInput(InputPorts.SelectedIndex);
            RememberSelectedMidiPorts();
            _settings.AutoConnectMidiInput = true;
            SaveSettings();
            UpdateMidiConnectionStatus();
            Write("Connected MIDI input for learning.");
            return true;
        }
        catch (Exception ex)
        {
            UpdateMidiConnectionStatus();
            MessageBox.Show(ex.Message, "MIDI input connection failed");
            return false;
        }
    }
    private void LearnTriggers_Click(object sender, RoutedEventArgs e)
    {
        if (Profile is null) { MessageBox.Show("Create or select a randomizer first."); return; }
        if (!EnsureMidiInputConnected()) return;
        _capturing = false;
        _capturingSelectorIndex = -1;
        _learningTriggers = true;
        UpdateCaptureControls();
        LoadProfile();
        Write("Listening for trigger messages. Activate each desired MIDI source control to add it.");
    }
    private void FinishTriggers_Click(object sender, RoutedEventArgs e)
    {
        _learningTriggers = false;
        UpdateCaptureControls();
        if (Profile is not { } profile) return;
        SaveSettings();
        LoadProfile();
        Write($"Trigger learning finished: {profile.TriggerMessages.Count} trigger(s).");
    }
    private void ClearTriggers_Click(object sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile) return;
        _learningTriggers = false;
        profile.TriggerMessages.Clear();
        SaveSettings();
        LoadProfile();
        Write("Cleared all learned triggers.");
    }
    private void StartCapture_Click(object sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile) { MessageBox.Show("Create or select a randomizer first."); return; }
        if (sender is not Button { Tag: int selectorIndex } || selectorIndex < 0 || selectorIndex >= GetSelectorCount(profile))
        {
            Write("Unable to identify the selector for scene learning.");
            return;
        }
        if (!EnsureMidiInputConnected()) return;
        _learningTriggers = false;
        _capturing = true;
        _capturingSelectorIndex = selectorIndex;
        UpdateCaptureControls();
        Write($"Learning Selector {selectorIndex + 1}. Activate each desired scene control once.");
    }
    private void FinishCapture_Click(object sender, RoutedEventArgs e)
    {
        var selectorIndex = _capturingSelectorIndex;
        _capturing = false;
        _capturingSelectorIndex = -1;
        UpdateCaptureControls();
        if (Profile is not { } profile) return;
        List<string> scenes = selectorIndex >= 0 && selectorIndex < GetSelectorCount(profile)
            ? GetSelectorScenes(profile, selectorIndex)
            : [];
        SaveSettings();
        LoadProfile();
        Write($"Selector {selectorIndex + 1} capture finished: {scenes.Count} scene(s).");
    }
    private void ClearSceneMappings_Click(object sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile) return;
        if (sender is not Button { Tag: int selectorIndex } || selectorIndex < 0 || selectorIndex >= GetSelectorCount(profile))
        {
            Write("Unable to identify the selector to clear.");
            return;
        }
        if (_capturing && _capturingSelectorIndex == selectorIndex)
        {
            _capturing = false;
            _capturingSelectorIndex = -1;
        }
        GetSelectorScenes(profile, selectorIndex).Clear();
        SaveSettings();
        LoadProfile();
        Write($"Cleared Selector {selectorIndex + 1} scenes.");
    }
    private void OnMidiMessage(int raw)
    {
        Dispatcher.BeginInvoke(() =>
        {
            Write("IN   " + MidiService.Describe(raw));
            if (_learningTriggers)
            {
                if (Profile is not { } profile) return;
                if (IsNoteRelease(raw)) return;
                var key = raw.ToString();
                if (!profile.TriggerMessages.Contains(key))
                {
                    profile.TriggerMessages.Add(key);
                    SaveSettings();
                    LoadProfile();
                    Write($"Learned trigger {profile.TriggerMessages.Count}.");
                }
                else
                {
                    Write("That trigger is already learned.");
                }
                return;
            }
            if (_capturing)
            {
                if (Profile is not { } profile) return;
                if (IsNoteRelease(raw)) return;
                var key = raw.ToString();
                var scenes = GetSelectorScenes(profile, _capturingSelectorIndex);
                if (!scenes.Contains(key))
                {
                    scenes.Add(key);
                    SaveSettings();
                    LoadProfile();
                }
                return;
            }

            var triggerMessage = raw.ToString();
            foreach (var (name, profile) in CurrentRandomizers)
            {
                if (profile.Enabled && profile.TriggerMessages.Contains(triggerMessage))
                    Randomize(name, profile);
            }
        });
    }
    private static bool IsNoteRelease(int raw)
    {
        var command = raw & 0xF0;
        var velocity = (raw >> 16) & 0x7F;
        return command == 0x80 || (command == 0x90 && velocity == 0);
    }
    private void Randomize_Click(object sender, RoutedEventArgs e) => RandomizeActiveProfile();
    private void RandomizeActiveProfile()
    {
        if (_activeName is null || Profile is not { } profile)
        {
            Write("Cannot randomize: open a save file and select a randomizer first.");
            return;
        }
        Randomize(_activeName, profile);
    }
    private void Randomize(string randomizerName, RandomizerProfile profile)
    {
        var saveFileId = _activeSaveFile?.Id;
        if (saveFileId is null)
        {
            Write("Cannot randomize: open a save file first.");
            return;
        }
        if (!_midi.IsOutputConnected) { Write("Cannot randomize: MIDI output is disconnected."); return; }
        var selections = new List<(string LastSceneKey, string Message, int SelectorIndex)>();
        for (var selectorIndex = 0; selectorIndex < GetSelectorCount(profile); selectorIndex++)
        {
            var scenes = GetSelectorScenes(profile, selectorIndex);
            if (scenes.Count == 0) continue;
            var eligible = scenes.ToList();
            var lastSceneKey = $"{saveFileId}\u001F{randomizerName}\u001F{selectorIndex}";
            var previous = _lastScene.GetValueOrDefault(lastSceneKey);
            if (profile.PreventImmediateRepeat && eligible.Count > 1 && previous is not null)
                eligible.Remove(previous);
            selections.Add((lastSceneKey, eligible[Random.Shared.Next(eligible.Count)], selectorIndex));
        }
        if (selections.Count == 0) { Write("No eligible scenes available."); return; }
        try
        {
            var descriptions = new List<string>();
            foreach (var selection in selections)
            {
                var raw = int.Parse(selection.Message);
                _midi.SendRaw(raw);
                _lastScene[selection.LastSceneKey] = selection.Message;
                descriptions.Add($"Selector {selection.SelectorIndex + 1}: {MidiService.Describe(raw)}");
            }
            Write($"{randomizerName} OUT  " + string.Join("; ", descriptions));
        }
        catch (Exception ex) { Write("MIDI send failed: " + ex.Message); }
    }
    private void Write(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Write(text)); return; }
        ActivityStatus.Text = text;
    }
}
