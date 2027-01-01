namespace MidiRandomizer;

public static class RandomizerSelection
{
    public static IReadOnlyList<string> PreferShowXpressScenes(
        IReadOnlyList<string> scenes,
        bool showXpressConnected)
    {
        ArgumentNullException.ThrowIfNull(scenes);
        if (!showXpressConnected)
            return scenes;

        var showXpressScenes = scenes
            .Where(ShowXpressApiService.IsButtonMessageKey)
            .ToList();
        return showXpressScenes.Count > 0 ? showXpressScenes : scenes;
    }

    public static string GetSceneIdentity(string scene)
    {
        if (int.TryParse(scene, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var rawMessage))
        {
            var status = rawMessage & 0xFF;
            var command = status & 0xF0;
            if (command is 0x80 or 0x90)
            {
                var note = (rawMessage >> 8) & 0x7F;
                return $"note:{note}";
            }
        }

        return scene;
    }

    public static string? SelectScene(
        IReadOnlyList<string> scenes,
        IReadOnlySet<string> previousScenes,
        IReadOnlySet<string> selectedScenes,
        bool preventImmediateRepeat,
        Random random)
    {
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(previousScenes);
        ArgumentNullException.ThrowIfNull(selectedScenes);
        ArgumentNullException.ThrowIfNull(random);

        if (scenes.Count == 0)
            throw new InvalidOperationException("At least one scene is required.");

        var candidates = scenes.Where(scene => !string.IsNullOrWhiteSpace(scene));
        var eligible = (preventImmediateRepeat
                ? candidates.GroupBy(GetSceneIdentity, StringComparer.Ordinal).Select(group => group.First())
                : candidates.Distinct(StringComparer.Ordinal))
            .ToList();

        if (eligible.Count == 0)
            throw new InvalidOperationException("At least one scene is required.");

        if (preventImmediateRepeat)
            eligible.RemoveAll(scene =>
            {
                var identity = GetSceneIdentity(scene);
                return previousScenes.Contains(identity) || selectedScenes.Contains(identity);
            });

        return eligible.Count == 0 ? null : eligible[random.Next(eligible.Count)];
    }
}
