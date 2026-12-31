using Avalonia.Controls;

namespace MidiRandomizer;

public partial class SaveFileWindow : Window
{
    public RandomizerSaveFile? SelectedSaveFile { get; private set; }
    public RandomizerSaveFile? SaveFileToDelete { get; private set; }
    public bool IsNewSaveFile { get; private set; }
    public string? NewSaveNameValue { get; private set; }

    public SaveFileWindow()
        : this([], null)
    {
    }

    public SaveFileWindow(IReadOnlyList<RandomizerSaveFile> saveFiles, string? selectedId)
    {
        InitializeComponent();
        SaveFileList.ItemsSource = saveFiles
            .OrderBy(save => save.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        SaveFileList.SelectedItem = saveFiles.FirstOrDefault(save =>
            string.Equals(save.Id, selectedId, StringComparison.OrdinalIgnoreCase));
        NewSaveName.Text = "New Randomizer";
        SaveFileList.SelectionChanged += (_, _) =>
            OpenButton.IsEnabled = SaveFileList.SelectedItem is RandomizerSaveFile;
        OpenButton.Click += (_, _) =>
        {
            if (SaveFileList.SelectedItem is not RandomizerSaveFile selected)
                return;
            SelectedSaveFile = selected;
            IsNewSaveFile = false;
            Close();
        };
        CancelButton.Click += (_, _) => Close();
        DeleteButton.Click += (_, _) =>
        {
            if (SaveFileList.SelectedItem is RandomizerSaveFile selected)
            {
                SaveFileToDelete = selected;
                Close();
            }
        };
        CreateButton.Click += (_, _) =>
        {
            var name = NewSaveName.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(name))
            {
                NewSaveNameValue = name;
                Close();
            }
        };
    }

}
