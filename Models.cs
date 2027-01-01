namespace MidiRandomizer;

public sealed class RandomizerProfile
{
    public bool Enabled { get; set; } = true;
    public string? TriggerMessage { get; set; }
    public List<string> TriggerMessages { get; set; } = [];
    public List<string> SceneMessages { get; set; } = [];
    public List<RandomizerSelector> Selectors { get; set; } = [];
    public List<string> ExcludedMessages { get; set; } = [];
    public bool PreventImmediateRepeat { get; set; } = true;
    public string? LastSceneMessage { get; set; }
    public string? ShowXpressPageName { get; set; }
    public List<LinkedPage> LinkedPages { get; set; } = [];
}
public sealed class RandomizerSelector
{
    public string Name { get; set; } = "Selector";
    public List<string> SceneMessages { get; set; } = [];
    public string? LastSceneMessage { get; set; }
    public string? ShowXpressPageName { get; set; }
}
public sealed class LinkedPage
{
    public string Name { get; set; } = "Linked page";
    public List<string> SceneMessages { get; set; } = [];
    public List<string> ExcludedMessages { get; set; } = [];
}
public sealed class AppSettings
{
    public string? SelectedSaveFileId { get; set; }
    public string? SelectedShowfile { get; set; }
    public bool ShowSetupCompleted { get; set; }
    public string? ShowfilesDirectory { get; set; }
    public string ShowXpressHost { get; set; } = "127.0.0.1";
    public int ShowXpressPort { get; set; } = 7348;
    public string ShowXpressApplicationName { get; set; } = "SX Randomizer";
    public bool MuteSoftwareSynthOutputs { get; set; } = true;
    public int SoftwareSynthOutputVolume { get; set; } = 100;
    public Dictionary<string, Dictionary<string, RandomizerProfile>> RandomizersByShow { get; set; } = new();
}
public sealed class RandomizerSaveFile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Save";
    public Dictionary<string, RandomizerProfile> Randomizers { get; set; } = new();
}
