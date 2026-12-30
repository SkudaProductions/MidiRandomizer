using System.Windows;
using System.Windows.Controls;

namespace ShowXpressRandomizer;

public partial class CopyRandomizerWindow : Window
{
    public RandomizerSaveFile? DestinationSaveFile { get; private set; }

    public CopyRandomizerWindow(IReadOnlyList<RandomizerSaveFile> destinationSaveFiles, string randomizerName)
    {
        InitializeComponent();
        PromptText.Text = $"Choose the save file to receive a copy of \"{randomizerName}\":";
        DestinationSelector.ItemsSource = destinationSaveFiles
            .OrderBy(saveFile => saveFile.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void DestinationSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        CopyButton.IsEnabled = DestinationSelector.SelectedItem is RandomizerSaveFile;

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (DestinationSelector.SelectedItem is not RandomizerSaveFile destinationSaveFile) return;
        DestinationSaveFile = destinationSaveFile;
        DialogResult = true;
    }
}
