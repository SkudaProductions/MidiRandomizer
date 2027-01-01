using Avalonia.Controls;
using Avalonia.Interactivity;
using System.ComponentModel;
using System.Diagnostics;

namespace MidiRandomizer;

public partial class AboutWindow : Window
{
    private const string GitHubUrl = "https://github.com/SkudaProductions/MidiRandomizer";

    public event Action<bool, int, bool>? SoftwareSynthOutputSettingsChanged;

    public AboutWindow()
        : this(muteSoftwareSynths: true, volume: 100)
    {
    }

    public AboutWindow(bool muteSoftwareSynths, int volume)
    {
        InitializeComponent();
        MuteSoftwareSynthsCheck.IsChecked = muteSoftwareSynths;
        SynthVolumeSlider.Value = volume;
        SynthVolumeText.Text = $"{volume}%";
        CloseButton.Click += (_, _) => Close();
        GitHubButton.Click += GitHub_Click;
        MuteSoftwareSynthsCheck.IsCheckedChanged += (_, _) =>
            NotifySoftwareSynthOutputSettingsChanged(persistSettings: true);
        SynthVolumeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
                NotifySoftwareSynthOutputSettingsChanged(persistSettings: false);
        };
    }

    private void NotifySoftwareSynthOutputSettingsChanged(bool persistSettings)
    {
        var volume = (int)Math.Round(SynthVolumeSlider.Value);
        var muted = MuteSoftwareSynthsCheck.IsChecked == true;
        SynthVolumeText.Text = $"{volume}%";
        SoftwareSynthOutputSettingsChanged?.Invoke(muted, volume, persistSettings);
    }

    private async void GitHub_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(GitHubUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            await new MessageWindow("Could not open GitHub", ex.Message).ShowDialog(this);
        }
    }
}
