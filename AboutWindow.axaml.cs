using Avalonia.Controls;
using Avalonia.Interactivity;
using System.ComponentModel;
using System.Diagnostics;

namespace MidiRandomizer;

public partial class AboutWindow : Window
{
    private const string GitHubUrl = "https://github.com/SkudaProductions/MidiRandomizer";

    public AboutWindow()
    {
        InitializeComponent();
        CloseButton.Click += (_, _) => Close();
        GitHubButton.Click += GitHub_Click;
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
