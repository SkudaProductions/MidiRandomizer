using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace ShowXpressRandomizer;

public partial class ShowSetupWindow : Window
{
    private readonly ObservableCollection<RandomizerSaveFile> _saveFiles;

    public RandomizerSaveFile? SelectedSaveFile { get; private set; }
    public bool IsNewSaveFile { get; private set; }

    public ShowSetupWindow(IReadOnlyList<RandomizerSaveFile> saveFiles, string? selectedSaveFileId)
    {
        InitializeComponent();
        _saveFiles = new ObservableCollection<RandomizerSaveFile>(
            saveFiles.OrderBy(save => save.Name, StringComparer.OrdinalIgnoreCase));
        SaveFileSelector.ItemsSource = _saveFiles;
        SaveFileSelector.SelectedItem = _saveFiles.FirstOrDefault(save =>
            string.Equals(save.Id, selectedSaveFileId, StringComparison.OrdinalIgnoreCase));
        NewSaveNameText.Text = "New Randomizer";
        UpdateOpenButton();
    }

    private void SaveFileSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateOpenButton();

    private void UpdateOpenButton() =>
        OpenSelectedButton.IsEnabled = SaveFileSelector.SelectedItem is RandomizerSaveFile;

    private void OpenSelectedSave_Click(object sender, RoutedEventArgs e)
    {
        if (SaveFileSelector.SelectedItem is not RandomizerSaveFile selectedSaveFile) return;
        SelectedSaveFile = selectedSaveFile;
        IsNewSaveFile = false;
        DialogResult = true;
    }

    private void CreateSave_Click(object sender, RoutedEventArgs e)
    {
        var name = NewSaveNameText.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "Enter a name for the new save file.", "Name required",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_saveFiles.Any(save => string.Equals(save.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "A save file with that name already exists. Select it from the list instead.",
                "Save already exists", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedSaveFile = new RandomizerSaveFile { Name = name };
        IsNewSaveFile = true;
        DialogResult = true;
    }
}
