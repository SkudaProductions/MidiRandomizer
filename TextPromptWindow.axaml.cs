using Avalonia.Controls;

namespace MidiRandomizer;

public partial class TextPromptWindow : Window
{
    public string? Result { get; private set; }

    public TextPromptWindow()
        : this("MIDI Randomizer", "", "")
    {
    }

    public TextPromptWindow(string title, string prompt, string defaultValue = "")
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        ValueText.Text = defaultValue;
        ValueText.Focus();
        CancelButton.Click += (_, _) => Close();
        OkButton.Click += (_, _) =>
        {
            Result = ValueText.Text?.Trim();
            Close();
        };
    }

}
