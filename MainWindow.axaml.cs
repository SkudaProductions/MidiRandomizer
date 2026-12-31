using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using System.Text.Json;

namespace MidiRandomizer;

public partial class MainWindow : Window
{
    private readonly MidiService _midi = new();
    private readonly string _settingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MIDI Randomizer", "randomizer-settings.json");
    private readonly string _saveFilesDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MIDI Randomizer", "Saves");
    private readonly Dictionary<string, RandomizerProfile> _emptyRandomizers = new();
    private readonly List<string> _midiOutputLines = [];
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private AppSettings _settings = new();
    private string? _activeName;
    private RandomizerSaveFile? _activeSaveFile;
    private bool _learningTriggers;
    private bool _capturing;
    private int _capturingSelectorIndex = -1;

    public MainWindow()
    {
        InitializeComponent();
        _settings = LoadSettings();
        _settings.SoftwareSynthOutputVolume = Math.Clamp(_settings.SoftwareSynthOutputVolume, 0, 100);
        MuteSoftwareSynthsCheck.IsChecked = _settings.MuteSoftwareSynthOutputs;
        SynthVolumeSlider.Value = _settings.SoftwareSynthOutputVolume;
        SynthVolumeText.Text = $"{_settings.SoftwareSynthOutputVolume}%";
        _midi.SetSoftwareSynthOutputSettings(
            _settings.MuteSoftwareSynthOutputs,
            _settings.SoftwareSynthOutputVolume);
        MigrateLegacyTriggers();
        _midi.MessageReceived += OnMidiMessage;

        OpenSaveButton.Click += (_, _) => ChangeSaveFile();
        AddRandomizerButton.Click += Add_Click;
        DeleteRandomizerButton.Click += DeleteRandomizer_Click;
        RenameButton.Click += Rename_Click;
        CopyRandomizerButton.Click += CopyRandomizer_Click;
        EnabledCheck.IsCheckedChanged += Enabled_Changed;
        PreventRepeat.IsCheckedChanged += Behavior_Changed;
        MuteSoftwareSynthsCheck.IsCheckedChanged += (_, _) => UpdateSoftwareSynthOutputSettings(persistSettings: true);
        SynthVolumeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
                UpdateSoftwareSynthOutputSettings(persistSettings: false);
        };
        RefreshPortsButton.Click += (_, _) => RefreshPorts();
        LearnTriggersButton.Click += LearnTriggers_Click;
        FinishTriggersButton.Click += FinishTriggers_Click;
        ClearTriggersButton.Click += ClearTriggers_Click;
        TestRandomSelectionButton.Click += (_, _) => RandomizeActiveProfile();
        AddSelectorButton.Click += AddSelector_Click;

        RandomizerList.SelectionChanged += RandomizerList_SelectionChanged;

        RefreshPorts();
        RefreshRandomizers();
        LoadProfile();
        Opened += (_, _) =>
        {
            MigrateLegacySaveFiles();
            SetupInitialSaveFile();
        };
        Closing += (_, _) =>
        {
            SaveSettings();
            _midi.Dispose();
        };
    }

    private async void About_Click(object? sender, RoutedEventArgs e)
    {
        await new AboutWindow().ShowDialog(this);
    }

    private AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsFile)) ?? new AppSettings();

            var legacySettingsFile = Path.Combine(AppContext.BaseDirectory, "randomizer-settings.json");
            if (!OperatingSystem.IsWindows() && File.Exists(legacySettingsFile))
            {
                var legacy = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(legacySettingsFile));
                if (legacy is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
                    File.WriteAllText(_settingsFile, JsonSerializer.Serialize(legacy, _json));
                    return legacy;
                }
            }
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
                saveFiles.Add(ReadSaveFile(Path.GetFileNameWithoutExtension(path)));
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
            {
                _ = ShowMessageAsync("Invalid save file",
                    $"Could not read '{Path.GetFileName(path)}'.{Environment.NewLine}{ex.Message}");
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
        RandomizerList.ItemsSource = randomizers
            .Select(kv => (kv.Value.Enabled ? "● " : "○ ") + kv.Key)
            .ToList();
        AddRandomizerButton.IsEnabled = _activeSaveFile is not null;
        if (randomizers.Count == 0)
        {
            _activeName = null;
            RandomizerList.SelectedIndex = -1;
            DeleteRandomizerButton.IsEnabled = false;
            return;
        }

        if (_activeName is null || !randomizers.ContainsKey(_activeName))
            _activeName = randomizers.Keys.First();
        RandomizerList.SelectedIndex = randomizers.Keys.ToList().IndexOf(_activeName);
        DeleteRandomizerButton.IsEnabled = _activeSaveFile is not null;
    }

    private void RandomizerList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (RandomizerList.SelectedIndex < 0)
            return;
        _capturing = false;
        _capturingSelectorIndex = -1;
        _learningTriggers = false;
        _activeName = CurrentRandomizers.Keys.ElementAt(RandomizerList.SelectedIndex);
        LoadProfile();
    }

    private void LoadProfile()
    {
        var profile = Profile;
        if (profile is null)
        {
            RandomizerEditor.IsVisible = false;
            return;
        }

        RandomizerEditor.IsVisible = true;
        ProfileTitle.Text = _activeName;
        EnabledCheck.IsChecked = profile.Enabled;
        PreventRepeat.IsChecked = profile.PreventImmediateRepeat;
        TriggerText.Text = _learningTriggers
            ? $"Listening… {profile.TriggerMessages.Count} learned"
            : profile.TriggerMessages.Count == 0
                ? "No triggers found"
                : profile.TriggerMessages.Count == 1
                    ? "1 trigger included"
                    : $"{profile.TriggerMessages.Count} triggers included";
        TriggerText.Foreground = new SolidColorBrush(
            _learningTriggers ? Color.Parse("#F2C94C") : Color.Parse("#A8B0BA"));
        LearnTriggersButton.IsVisible = !_learningTriggers;
        FinishTriggersButton.IsVisible = _learningTriggers;
        ClearTriggersButton.IsEnabled = profile.TriggerMessages.Count > 0;
        AddSelectorButton.IsEnabled = !_capturing;
        TestRandomSelectionButton.IsEnabled = true;
        CopyRandomizerButton.IsEnabled = true;
        DeleteRandomizerButton.IsEnabled = true;
        RenderSelectors();
    }

    private void RenderSelectors()
    {
        SelectorsPanel.Children.Clear();
        if (Profile is not { } profile)
            return;

        for (var index = 0; index < GetSelectorCount(profile); index++)
        {
            var selectorIndex = index;
            var scenes = GetSelectorScenes(profile, selectorIndex);
            var isCapturingSelector = _capturing && _capturingSelectorIndex == selectorIndex;
            var actions = new WrapPanel { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            var captureButton = new Button
            {
                Content = isCapturingSelector ? "Finish" : "Learn Scenes",
                IsVisible = isCapturingSelector || scenes.Count == 0,
                Margin = new Thickness(2),
                Tag = selectorIndex
            };
            captureButton.Click += isCapturingSelector
                ? FinishCapture_Click
                : StartCapture_Click;
            actions.Children.Add(captureButton);

            var clearButton = new Button
            {
                Content = "Clear Scenes",
                Margin = new Thickness(2),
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
                    Margin = new Thickness(2),
                    IsEnabled = !_capturing,
                    Tag = selectorIndex
                };
                removeButton.Click += RemoveSelector_Click;
                actions.Children.Add(removeButton);
            }

            var row = new DockPanel();
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            row.Children.Add(new TextBlock
            {
                Text = $"{scenes.Count} scenes",
                Foreground = new SolidColorBrush(Color.Parse("#A8B0BA")),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            });

            var name = selectorIndex == 0
                ? "Selector 1"
                : string.IsNullOrWhiteSpace(profile.Selectors[selectorIndex - 1].Name)
                    ? $"Selector {selectorIndex + 1}"
                    : profile.Selectors[selectorIndex - 1].Name;
            SelectorsPanel.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(Color.Parse("#414A55")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 2),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = name, FontWeight = FontWeight.Bold, Margin = new Thickness(0,0,0,5) },
                        row
                    }
                }
            });
        }
    }

    private static int GetSelectorCount(RandomizerProfile profile) => 1 + profile.Selectors.Count;
    private static List<string> GetSelectorScenes(RandomizerProfile profile, int selectorIndex) =>
        selectorIndex == 0 ? profile.SceneMessages : profile.Selectors[selectorIndex - 1].SceneMessages;

    private static int GetTotalSceneCount(RandomizerProfile profile) =>
        profile.SceneMessages.Count + profile.Selectors.Sum(selector => selector.SceneMessages.Count);

    private void AddSelector_Click(object? sender, RoutedEventArgs e)
    {
        if (_capturing || Profile is not { } profile)
            return;
        profile.Selectors.Add(new RandomizerSelector { Name = $"Selector {GetSelectorCount(profile) + 1}" });
        SaveSettings();
        LoadProfile();
        Write("Added selector.");
    }

    private void RemoveSelector_Click(object? sender, RoutedEventArgs e)
    {
        if (_capturing || Profile is not { } profile ||
            sender is not Button { Tag: int selectorIndex } ||
            selectorIndex <= 0 || selectorIndex >= GetSelectorCount(profile))
            return;

        profile.Selectors.RemoveAt(selectorIndex - 1);
        for (var index = 0; index < profile.Selectors.Count; index++)
            profile.Selectors[index].Name = $"Selector {index + 2}";
        SaveSettings();
        LoadProfile();
        Write($"Removed Selector {selectorIndex + 1}.");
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
        if (migrated)
            SaveSettings();
    }

    private void MigrateLegacySaveFiles()
    {
        _settings.RandomizersByShow ??= new();
        if (_settings.RandomizersByShow.Count == 0 && string.IsNullOrWhiteSpace(_settings.SelectedShowfile))
            return;

        try
        {
            var saveFiles = LoadSaveFiles();
            RandomizerSaveFile? selectedSaveFile = null;
            var legacySelectedName = NormalizeLegacySaveName(_settings.SelectedShowfile);

            foreach (var pair in _settings.RandomizersByShow)
            {
                var name = NormalizeLegacySaveName(pair.Key);
                if (string.IsNullOrWhiteSpace(name))
                    name = pair.Key.Trim();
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

            selectedSaveFile ??= saveFiles.FirstOrDefault();
            _settings.SelectedSaveFileId = selectedSaveFile?.Id;
            _settings.RandomizersByShow.Clear();
            _settings.SelectedShowfile = null;
            _settings.ShowfilesDirectory = null;
            _settings.ShowSetupCompleted = false;
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _ = ShowMessageAsync("Save migration failed",
                $"Could not migrate existing randomizer data.{Environment.NewLine}{ex.Message}");
        }
    }

    private static string NormalizeLegacySaveName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;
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
            _ = ShowMessageAsync("Save file unavailable",
                $"The previously selected save file could not be opened.{Environment.NewLine}{ex.Message}");
            ChangeSaveFile();
        }
    }

    private async void ChangeSaveFile()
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
            await ShowMessageAsync("Save files unavailable",
                $"Could not open the Randomizer save folder.{Environment.NewLine}{ex.Message}");
            return;
        }

        var dialog = new SaveFileWindow(saveFiles, _activeSaveFile?.Id ?? _settings.SelectedSaveFileId);
        await dialog.ShowDialog(this);

        if (dialog.SaveFileToDelete is { } saveToDelete)
        {
            if (!await ShowConfirmationAsync("Delete Save File",
                    $"Permanently delete \"{saveToDelete.Name}\" and all of its randomizers?"))
                return;
            DeleteSaveFile(saveToDelete);
            ChangeSaveFile();
            return;
        }

        if (dialog.SaveFileToRename is { } saveToRename)
        {
            var prompt = new TextPromptWindow("Rename Save File", "New save file name:", saveToRename.Name);
            await prompt.ShowDialog(this);
            var renamedName = prompt.Result;
            if (string.IsNullOrWhiteSpace(renamedName) ||
                string.Equals(renamedName, saveToRename.Name, StringComparison.Ordinal))
                return;
            if (saveFiles.Any(save =>
                    !string.Equals(save.Id, saveToRename.Id, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(save.Name, renamedName, StringComparison.OrdinalIgnoreCase)))
            {
                await ShowMessageAsync("Save already exists",
                    "A save file with that name already exists.");
                return;
            }

            try
            {
                var renamedSave = ReadSaveFile(saveToRename.Id);
                renamedSave.Name = renamedName;
                WriteSaveFile(renamedSave);
                if (string.Equals(_activeSaveFile?.Id, renamedSave.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _activeSaveFile = renamedSave;
                    UpdateCurrentSaveFileDisplay();
                }
                Write($"Renamed save file \"{saveToRename.Name}\" to \"{renamedName}\".");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                await ShowMessageAsync("Rename failed",
                    $"Could not rename the save file.{Environment.NewLine}{ex.Message}");
            }
            return;
        }

        if (dialog.SaveFileToCopy is { } saveToCopy)
        {
            try
            {
                var sourceSave = ReadSaveFile(saveToCopy.Id);
                var copiedSave = JsonSerializer.Deserialize<RandomizerSaveFile>(
                    JsonSerializer.Serialize(sourceSave, _json)) ??
                    throw new JsonException("The save file could not be copied.");
                copiedSave.Id = Guid.NewGuid().ToString("N");
                copiedSave.Name = GetAvailableSaveFileCopyName(saveFiles, sourceSave.Name);
                WriteSaveFile(copiedSave);
                SelectSaveFile(copiedSave);
                Write($"Copied save file \"{sourceSave.Name}\" as \"{copiedSave.Name}\".");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                await ShowMessageAsync("Copy failed",
                    $"Could not copy the save file.{Environment.NewLine}{ex.Message}");
            }
            return;
        }

        if (dialog.NewSaveNameValue is { } newName)
        {
            if (saveFiles.Any(save => string.Equals(save.Name, newName, StringComparison.OrdinalIgnoreCase)))
            {
                await ShowMessageAsync("Save already exists",
                    "A save file with that name already exists.");
                return;
            }

            var newSave = new RandomizerSaveFile { Name = newName };
            try
            {
                WriteSaveFile(newSave);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                await ShowMessageAsync("Save creation failed",
                    $"Could not create the save file.{Environment.NewLine}{ex.Message}");
                return;
            }
            SelectSaveFile(newSave);
            return;
        }

        if (dialog.SelectedSaveFile is { } selectedSaveFile)
            SelectSaveFile(selectedSaveFile);
    }

    private static string GetAvailableSaveFileCopyName(
        IReadOnlyCollection<RandomizerSaveFile> saveFiles, string sourceName)
    {
        var existingNames = saveFiles
            .Select(save => save.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copyName = $"{sourceName} (Copy)";
        if (!existingNames.Contains(copyName))
            return copyName;

        for (var index = 2; ; index++)
        {
            copyName = $"{sourceName} (Copy {index})";
            if (!existingNames.Contains(copyName))
                return copyName;
        }
    }

    private void SelectSaveFile(RandomizerSaveFile selectedSaveFile)
    {
        var previousSaveFile = _activeSaveFile;
        var previousSelectedId = _settings.SelectedSaveFileId;
        var previousActiveName = _activeName;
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
            _ = ShowMessageAsync("Save failed",
                $"Could not save the selected Randomizer Save File.{Environment.NewLine}{ex.Message}");
            return;
        }
        UpdateCurrentSaveFileDisplay();
        RefreshRandomizers();
        LoadProfile();
    }

    private void DeleteSaveFile(RandomizerSaveFile saveFile)
    {
        try
        {
            var path = GetSaveFilePath(saveFile.Id);
            if (!File.Exists(path))
                throw new FileNotFoundException("The save file no longer exists.", path);
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _ = ShowMessageAsync("Delete failed",
                $"Could not delete \"{saveFile.Name}\".{Environment.NewLine}{ex.Message}");
            return;
        }

        var wasActiveSaveFile = string.Equals(_activeSaveFile?.Id, saveFile.Id, StringComparison.OrdinalIgnoreCase);
        if (wasActiveSaveFile)
        {
            _activeSaveFile = null;
            _activeName = null;
            _learningTriggers = false;
            _capturing = false;
            _capturingSelectorIndex = -1;
            _settings.SelectedSaveFileId = null;
            UpdateCurrentSaveFileDisplay();
            RefreshRandomizers();
            LoadProfile();
        }
        Write($"Deleted save file \"{saveFile.Name}\".");
    }

    private void UpdateCurrentSaveFileDisplay()
    {
        CurrentSaveText.Text = _activeSaveFile?.Name ?? "No save file selected";
    }

    private async void Add_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeSaveFile is null)
            return;
        var prompt = new TextPromptWindow("Add Randomizer", "Name the new randomizer:", "New Randomizer");
        await prompt.ShowDialog(this);
        var name = prompt.Result;
        if (string.IsNullOrWhiteSpace(name))
            return;
        if (_activeSaveFile.Randomizers.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            await ShowMessageAsync("Name exists", "That name already exists.");
            return;
        }
        _activeSaveFile.Randomizers[name] = new RandomizerProfile();
        _activeName = name;
        SaveSettings();
        RefreshRandomizers();
        LoadProfile();
    }

    private async void DeleteRandomizer_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeSaveFile is null || _activeName is null ||
            !_activeSaveFile.Randomizers.TryGetValue(_activeName, out var profile))
            return;
        var randomizerName = _activeName;
        if (!await ShowConfirmationAsync("Delete Randomizer",
                $"Permanently delete the randomizer \"{randomizerName}\"?"))
            return;
        _activeSaveFile.Randomizers.Remove(randomizerName);
        _activeName = null;
        try
        {
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            _activeSaveFile.Randomizers[randomizerName] = profile;
            _activeName = randomizerName;
            await ShowMessageAsync("Delete failed",
                $"Could not delete the randomizer.{Environment.NewLine}{ex.Message}");
            return;
        }
        RefreshRandomizers();
        LoadProfile();
        Write($"Deleted randomizer \"{randomizerName}\".");
    }

    private async void Rename_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeName is null || Profile is not { } profile)
            return;
        var prompt = new TextPromptWindow("Rename Randomizer", "New randomizer name:", _activeName);
        await prompt.ShowDialog(this);
        var name = prompt.Result;
        if (string.IsNullOrWhiteSpace(name) || name == _activeName)
            return;
        if (CurrentRandomizers.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            await ShowMessageAsync("Name exists", "That name already exists.");
            return;
        }
        CurrentRandomizers.Remove(_activeName);
        CurrentRandomizers[name] = profile;
        _activeName = name;
        SaveSettings();
        RefreshRandomizers();
        LoadProfile();
    }

    private async void CopyRandomizer_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeSaveFile is null || _activeName is null || Profile is not { } profile)
            return;

        var destinationSaveFiles = LoadSaveFiles()
            .Where(saveFile => !string.Equals(saveFile.Id, _activeSaveFile.Id, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (destinationSaveFiles.Count == 0)
        {
            await ShowMessageAsync("No destination save files",
                "Create another Randomizer Save File before copying to a different save.");
            return;
        }

        var dialog = new SaveFileWindow(destinationSaveFiles, null);
        await dialog.ShowDialog(this);
        if (dialog.SelectedSaveFile is not { } selectedDestination)
            return;

        try
        {
            var copiedProfile = JsonSerializer.Deserialize<RandomizerProfile>(
                JsonSerializer.Serialize(profile, _json)) ??
                throw new JsonException("The randomizer could not be copied.");
            var destination = ReadSaveFile(selectedDestination.Id);
            var copyName = GetAvailableCopyName(destination.Randomizers, _activeName);
            destination.Randomizers.Add(copyName, copiedProfile);
            WriteSaveFile(destination);
            Write($"Copied \"{_activeName}\" to \"{destination.Name}\" as \"{copyName}\".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            await ShowMessageAsync("Copy failed",
                $"Could not copy the randomizer to the selected save file.{Environment.NewLine}{ex.Message}");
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

    private void Enabled_Changed(object? sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile)
            return;
        profile.Enabled = EnabledCheck.IsChecked == true;
        SaveSettings();
        RefreshRandomizers();
    }

    private void Behavior_Changed(object? sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile)
            return;
        profile.PreventImmediateRepeat = PreventRepeat.IsChecked == true;
        SaveSettings();
    }

    private void RefreshPorts()
    {
        var errors = new List<string>();
        _midi.Disconnect();
        try
        {
            _midi.ConnectAllInputs();
            InputPorts.ItemsSource = _midi.InputStatuses;
        }
        catch (Exception ex)
        {
            InputPorts.ItemsSource = new[] { $"MIDI input scan failed: {ex.Message}" };
            errors.Add($"Input scan failed: {ex.Message}");
        }
        try
        {
            _midi.ConnectAllOutputs();
            OutputPorts.ItemsSource = _midi.OutputStatuses;
        }
        catch (Exception ex)
        {
            OutputPorts.ItemsSource = new[] { $"MIDI output scan failed: {ex.Message}" };
            errors.Add($"Output scan failed: {ex.Message}");
        }

        UpdateMidiConnectionStatus();
        Write($"MIDI devices refreshed: {_midi.ConnectedInputCount} input(s), {_midi.ConnectedOutputCount} output(s) connected.");
        if (errors.Count > 0)
            _ = ShowMessageAsync("MIDI refresh failed", string.Join(Environment.NewLine, errors));
    }

    private void UpdateMidiConnectionStatus()
    {
        ConnectionStatus.Text =
            $"● MIDI In: {_midi.ConnectedInputCount} | Out: {_midi.ConnectedOutputCount}";
        ConnectionStatus.Foreground = _midi.ConnectedInputCount > 0 || _midi.ConnectedOutputCount > 0
            ? new SolidColorBrush(Color.Parse("#90EE90"))
            : new SolidColorBrush(Color.Parse("#F07C78"));
    }

    private void UpdateSoftwareSynthOutputSettings(bool persistSettings)
    {
        var volume = (int)Math.Round(SynthVolumeSlider.Value);
        var muted = MuteSoftwareSynthsCheck.IsChecked == true;
        _settings.MuteSoftwareSynthOutputs = muted;
        _settings.SoftwareSynthOutputVolume = volume;
        SynthVolumeText.Text = $"{volume}%";

        try
        {
            _midi.SetSoftwareSynthOutputSettings(muted, volume);
        }
        catch (Exception ex)
        {
            Write("Could not update software synth output: " + ex.Message);
            _ = ShowMessageAsync("Software synth output failed", ex.Message);
        }

        if (!persistSettings)
            return;
        try
        {
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _ = ShowMessageAsync("Settings save failed",
                $"Could not save the MIDI output settings.{Environment.NewLine}{ex.Message}");
        }
    }

    private async Task<bool> EnsureMidiInputConnected()
    {
        if (_midi.IsInputConnected)
            return true;
        await ShowMessageAsync("MIDI input unavailable",
            "No MIDI input devices are connected. Connect a device and click Refresh.");
        return false;
    }

    private async void LearnTriggers_Click(object? sender, RoutedEventArgs e)
    {
        if (Profile is null)
        {
            await ShowMessageAsync("No randomizer", "Create or select a randomizer first.");
            return;
        }
        if (!await EnsureMidiInputConnected())
            return;
        _capturing = false;
        _capturingSelectorIndex = -1;
        _learningTriggers = true;
        LoadProfile();
        Write("Listening for trigger messages. Activate each desired MIDI source control to add it.");
    }

    private void FinishTriggers_Click(object? sender, RoutedEventArgs e)
    {
        _learningTriggers = false;
        if (Profile is not { } profile)
            return;
        SaveSettings();
        LoadProfile();
        Write($"Trigger learning finished: {profile.TriggerMessages.Count} trigger(s).");
    }

    private void ClearTriggers_Click(object? sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile)
            return;
        _learningTriggers = false;
        profile.TriggerMessages.Clear();
        SaveSettings();
        LoadProfile();
        Write("Cleared all learned triggers.");
    }

    private async void StartCapture_Click(object? sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile)
        {
            await ShowMessageAsync("No randomizer", "Create or select a randomizer first.");
            return;
        }
        if (sender is not Button { Tag: int selectorIndex } ||
            selectorIndex < 0 || selectorIndex >= GetSelectorCount(profile))
        {
            Write("Unable to identify the selector for scene learning.");
            return;
        }
        if (!await EnsureMidiInputConnected())
            return;
        _learningTriggers = false;
        _capturing = true;
        _capturingSelectorIndex = selectorIndex;
        LoadProfile();
        Write($"Learning Selector {selectorIndex + 1}. Activate each desired scene control once.");
    }

    private void FinishCapture_Click(object? sender, RoutedEventArgs e)
    {
        var selectorIndex = _capturingSelectorIndex;
        _capturing = false;
        _capturingSelectorIndex = -1;
        if (Profile is not { } profile)
            return;
        var scenes = selectorIndex >= 0 && selectorIndex < GetSelectorCount(profile)
            ? GetSelectorScenes(profile, selectorIndex)
            : [];
        SaveSettings();
        LoadProfile();
        Write($"Selector {selectorIndex + 1} capture finished: {scenes.Count} scene(s).");
    }

    private void ClearSceneMappings_Click(object? sender, RoutedEventArgs e)
    {
        if (Profile is not { } profile)
            return;
        if (sender is not Button { Tag: int selectorIndex } ||
            selectorIndex < 0 || selectorIndex >= GetSelectorCount(profile))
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
        Dispatcher.UIThread.Post(() =>
        {
            if (MidiMessageFilter.ShouldIgnoreIncomingMessage(raw))
                return;

            MidiInputStatus.Text = MidiService.Describe(raw);
            _midiOutputLines.Clear();
            MidiOutputStatus.Text = "(no output for this input)";
            if (_learningTriggers)
            {
                MidiOutputStatus.Text = "(inactive while learning triggers)";
                if (Profile is not { } profile)
                    return;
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
                MidiOutputStatus.Text = "(inactive while learning scenes)";
                if (Profile is not { } profile)
                    return;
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
            var matchingRandomizers = CurrentRandomizers
                .Where(pair => pair.Value.Enabled && pair.Value.TriggerMessages.Contains(triggerMessage))
                .ToList();
            if (matchingRandomizers.Count == 0)
            {
                MidiOutputStatus.Text = "(no enabled randomizer matched this input)";
                return;
            }
            foreach (var pair in matchingRandomizers)
                Randomize(pair.Key, pair.Value);
        });
    }

    private void RandomizeActiveProfile()
    {
        if (_activeName is null || Profile is not { } profile)
        {
            Write("Cannot randomize: open a save file and select a randomizer first.");
            return;
        }
        _midiOutputLines.Clear();
        MidiOutputStatus.Text = "(no output)";
        Randomize(_activeName, profile);
    }

    private void Randomize(string randomizerName, RandomizerProfile profile)
    {
        var saveFileId = _activeSaveFile?.Id;
        if (saveFileId is null)
        {
            AppendMidiOutput($"{randomizerName}: no save file is open");
            Write("Cannot randomize: open a save file first.");
            return;
        }
        if (!_midi.IsOutputConnected)
        {
            AppendMidiOutput($"{randomizerName}: MIDI output is disconnected");
            Write("Cannot randomize: MIDI output is disconnected.");
            return;
        }

        var selectedScenes = new HashSet<string>(StringComparer.Ordinal);
        var selections = new List<(string Message, int SelectorIndex)>();
        var skippedSelectors = new List<int>();
        for (var selectorIndex = 0; selectorIndex < GetSelectorCount(profile); selectorIndex++)
        {
            var scenes = GetSelectorScenes(profile, selectorIndex);
            if (scenes.Count == 0)
                continue;
            var previousScene = selectorIndex == 0
                ? profile.LastSceneMessage
                : profile.Selectors[selectorIndex - 1].LastSceneMessage;
            IReadOnlySet<string> previousScenes = previousScene is null
                ? new HashSet<string>(StringComparer.Ordinal)
                : new HashSet<string>(
                    [RandomizerSelection.GetSceneIdentity(previousScene)],
                    StringComparer.Ordinal);
            var selected = RandomizerSelection.SelectScene(
                scenes,
                previousScenes,
                selectedScenes,
                profile.PreventImmediateRepeat,
                Random.Shared);
            if (selected is null)
            {
                skippedSelectors.Add(selectorIndex);
                continue;
            }
            selectedScenes.Add(RandomizerSelection.GetSceneIdentity(selected));
            selections.Add((selected, selectorIndex));
        }

        if (selections.Count == 0)
        {
            if (skippedSelectors.Count > 0)
            {
                foreach (var index in skippedSelectors)
                    AppendMidiOutput($"{randomizerName} — Selector {index + 1}: skipped; no non-repeating scene available");
                Write(string.Join("; ", skippedSelectors.Select(index =>
                    $"Selector {index + 1}: skipped; no non-repeating scene available")));
            }
            else
            {
                AppendMidiOutput($"{randomizerName}: no eligible scenes available");
                Write("No eligible scenes available.");
            }
            return;
        }

        var sentDescriptions = new List<string>();
        var sendFailures = new List<string>();
        var historyChanged = false;
        try
        {
            foreach (var selection in selections)
            {
                var raw = int.Parse(selection.Message);
                sendFailures.AddRange(_midi.SendRaw(raw));
                if (selection.SelectorIndex == 0)
                    profile.LastSceneMessage = selection.Message;
                else
                    profile.Selectors[selection.SelectorIndex - 1].LastSceneMessage = selection.Message;
                historyChanged = true;
                sentDescriptions.Add($"Selector {selection.SelectorIndex + 1}: {MidiService.Describe(raw)}");
            }
        }
        catch (Exception ex)
        {
            if (historyChanged)
                PersistSceneHistory();
            var failureMessage = string.Join("; ", sendFailures.Append(ex.Message));
            AppendMidiOutput($"{randomizerName}: MIDI send failed: {failureMessage}");
            Write("MIDI send failed: " + failureMessage);
            return;
        }

        if (historyChanged)
            PersistSceneHistory();
        foreach (var description in sentDescriptions)
            AppendMidiOutput($"{randomizerName} — {description}");
        if (sendFailures.Count > 0)
        {
            var failureMessage = string.Join("; ", sendFailures.Distinct(StringComparer.Ordinal));
            AppendMidiOutput($"{randomizerName}: MIDI output failed on some devices: {failureMessage}");
            Write("MIDI output failed on some devices: " + failureMessage);
        }
        foreach (var index in skippedSelectors)
            AppendMidiOutput($"{randomizerName} — Selector {index + 1}: skipped; no non-repeating scene available");
        sentDescriptions.AddRange(skippedSelectors.Select(index =>
            $"Selector {index + 1}: skipped; no non-repeating scene available"));
        Write($"{randomizerName} OUT  " + string.Join("; ", sentDescriptions));
    }

    private void AppendMidiOutput(string line)
    {
        _midiOutputLines.Add(line);
        MidiOutputStatus.Text = string.Join(Environment.NewLine, _midiOutputLines);
    }

    private void PersistSceneHistory()
    {
        try
        {
            SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Write("Scene selection was sent, but its repeat history could not be saved: " + ex.Message);
        }
    }

    private void Write(string text)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Write(text));
            return;
        }
        ActivityStatus.Text = text;
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new MessageWindow(title, message);
        await dialog.ShowDialog(this);
    }

    private async Task<bool> ShowConfirmationAsync(string title, string message)
    {
        var dialog = new MessageWindow(title, message, confirmation: true);
        await dialog.ShowDialog(this);
        return dialog.Confirmed;
    }
}
