using Avalonia.Controls;

namespace MidiRandomizer;

public partial class MessageWindow : Window
{
    public bool Confirmed { get; private set; }

    public MessageWindow()
        : this("MIDI Randomizer", "")
    {
    }

    public MessageWindow(string title, string message, bool confirmation = false)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        NoButton.IsVisible = confirmation;
        if (confirmation)
        {
            OkButton.Content = "Yes";
            OkButton.Click += (_, _) => { Confirmed = true; Close(); };
            NoButton.Click += (_, _) => Close();
        }
        else
        {
            OkButton.Click += (_, _) => Close();
        }
    }

}
