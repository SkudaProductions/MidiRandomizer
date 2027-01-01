using Xunit;

namespace MidiRandomizer.Tests;

public sealed class RandomizerSelectionTests
{
    [Fact]
    public void PreventImmediateRepeat_NeverReturnsPreviousScene()
    {
        var scenes = new[] { "100", "101", "102" };
        var previousScenes = new HashSet<string>(StringComparer.Ordinal);
        var random = new Random(12345);

        for (var i = 0; i < 100; i++)
        {
            var selected = RandomizerSelection.SelectScene(
                scenes,
                previousScenes,
                new HashSet<string>(StringComparer.Ordinal),
                preventImmediateRepeat: true,
                random)!;

            Assert.DoesNotContain(selected, previousScenes);
            previousScenes.Clear();
            previousScenes.Add(selected);
        }
    }

    [Fact]
    public void ShowXpressScenesArePreferredWhenTheApiIsConnected()
    {
        var midiScene = "12345";
        var showXpressScene = ShowXpressApiService.CreateButtonMessageKey("Scene A");

        var candidates = RandomizerSelection.PreferShowXpressScenes(
            [midiScene, showXpressScene],
            showXpressConnected: true);

        Assert.Equal([showXpressScene], candidates);
    }

    [Fact]
    public void MidiScenesRemainAvailableWhenTheApiIsDisconnectedOrHasNoMappings()
    {
        var midiScene = "12345";
        var showXpressScene = ShowXpressApiService.CreateButtonMessageKey("Scene A");

        Assert.Equal(
            [midiScene, showXpressScene],
            RandomizerSelection.PreferShowXpressScenes(
                [midiScene, showXpressScene],
                showXpressConnected: false));
        Assert.Equal(
            [midiScene],
            RandomizerSelection.PreferShowXpressScenes(
                [midiScene],
                showXpressConnected: true));
    }

    [Fact]
    public void PreventImmediateRepeat_RemovesDuplicateMappingsBeforeSelection()
    {
        var scenes = new[] { "100", "100", "101" };
        var selected = RandomizerSelection.SelectScene(
            scenes,
            new HashSet<string>(["100"], StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            preventImmediateRepeat: true,
            new Random(1));

        Assert.Equal("101", selected);
    }

    [Fact]
    public void WhenRepeatPreventionIsDisabled_PreviousSceneCanBeReturned()
    {
        var selected = RandomizerSelection.SelectScene(
            new[] { "100" },
            new HashSet<string>(["100"], StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            preventImmediateRepeat: false,
            new Random(1));

        Assert.Equal("100", selected);
    }

    [Fact]
    public void PreventImmediateRepeat_SkipsOnlySceneWhenItWasJustTriggered()
    {
        var selected = RandomizerSelection.SelectScene(
            new[] { "100" },
            new HashSet<string>(["100"], StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            preventImmediateRepeat: true,
            new Random(1));

        Assert.Null(selected);
    }

    [Fact]
    public void PreventImmediateRepeat_DoesNotSendSameSceneTwiceInOneTrigger()
    {
        var scenes = new[] { "100", "101" };
        var selectedThisRun = new HashSet<string>(StringComparer.Ordinal);
        var first = RandomizerSelection.SelectScene(
            scenes,
            new HashSet<string>(StringComparer.Ordinal),
            selectedThisRun,
            preventImmediateRepeat: true,
            new Random(1));
        Assert.NotNull(first);
        selectedThisRun.Add(first);

        var second = RandomizerSelection.SelectScene(
            scenes,
            new HashSet<string>(StringComparer.Ordinal),
            selectedThisRun,
            preventImmediateRepeat: true,
            new Random(1));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void PreventImmediateRepeat_TracksEachSelectorIndependentlyAcrossRuns()
    {
        var scenes = new[] { "100", "101", "102", "103" };
        string? lastSelectorOne = null;
        string? lastSelectorTwo = null;
        var random = new Random(1);

        for (var i = 0; i < 100; i++)
        {
            var selectedThisRun = new HashSet<string>(StringComparer.Ordinal);
            var selectorOne = RandomizerSelection.SelectScene(
                scenes,
                Identities(lastSelectorOne),
                selectedThisRun,
                preventImmediateRepeat: true,
                random)!;
            Assert.NotEqual(lastSelectorOne, selectorOne);
            selectedThisRun.Add(RandomizerSelection.GetSceneIdentity(selectorOne));

            var selectorTwo = RandomizerSelection.SelectScene(
                scenes,
                Identities(lastSelectorTwo),
                selectedThisRun,
                preventImmediateRepeat: true,
                random)!;
            Assert.NotEqual(lastSelectorTwo, selectorTwo);
            Assert.NotEqual(selectorOne, selectorTwo);

            lastSelectorOne = selectorOne;
            lastSelectorTwo = selectorTwo;
        }
    }

    [Fact]
    public void PreventImmediateRepeat_TreatsSameNoteWithDifferentVelocityAsRepeat()
    {
        var previousNote = NoteOn(note: 60, velocity: 64);
        var sameNoteDifferentVelocity = NoteOn(note: 60, velocity: 110);
        var otherNote = NoteOn(note: 61, velocity: 64);

        var selected = RandomizerSelection.SelectScene(
            [sameNoteDifferentVelocity, otherNote],
            new HashSet<string>(
                [RandomizerSelection.GetSceneIdentity(previousNote)],
                StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            preventImmediateRepeat: true,
            new Random(1));

        Assert.Equal(otherNote, selected);
    }

    [Fact]
    public void PreventImmediateRepeat_SkipsVelocityVariantOfOnlyPreviouslyTriggeredNote()
    {
        var previousNote = NoteOn(note: 60, velocity: 64);
        var sameNoteDifferentVelocity = NoteOn(note: 60, velocity: 110);

        var selected = RandomizerSelection.SelectScene(
            [sameNoteDifferentVelocity],
            new HashSet<string>(
                [RandomizerSelection.GetSceneIdentity(previousNote)],
                StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            preventImmediateRepeat: true,
            new Random(1));

        Assert.Null(selected);
    }

    [Fact]
    public void NoteIdentity_IgnoresChannelAndVelocity()
    {
        Assert.Equal(
            RandomizerSelection.GetSceneIdentity(NoteOn(note: 60, velocity: 64, channel: 0)),
            RandomizerSelection.GetSceneIdentity(NoteOn(note: 60, velocity: 120, channel: 9)));
    }

    [Fact]
    public void IncomingNoteReleaseMessagesAreIgnored()
    {
        Assert.True(MidiMessageFilter.ShouldIgnoreIncomingMessage(int.Parse(NoteOn(note: 60, velocity: 0))));
        Assert.True(MidiMessageFilter.ShouldIgnoreIncomingMessage(int.Parse(NoteOn(note: 0, velocity: 0))));
        Assert.True(MidiMessageFilter.ShouldIgnoreIncomingMessage(NoteOff(note: 60, velocity: 64)));
    }

    [Fact]
    public void MidiMessagesAreIgnoredWhileShowXpressIsConnected()
    {
        Assert.True(MidiMessageFilter.ShouldIgnoreIncomingMessage(
            int.Parse(NoteOn(note: 60, velocity: 64)),
            showXpressConnected: true));
    }

    [Fact]
    public void DefaultChannelOneNoteOneVelocityOneReleaseIsIgnored()
    {
        Assert.True(MidiMessageFilter.ShouldIgnoreIncomingMessage(int.Parse(NoteOn(note: 1, velocity: 1))));
        Assert.False(MidiMessageFilter.ShouldIgnoreIncomingMessage(int.Parse(NoteOn(note: 1, velocity: 2))));
    }

    private static string NoteOn(int note, int velocity, int channel = 0) =>
        (0x90 | channel | (note << 8) | (velocity << 16)).ToString(
            System.Globalization.CultureInfo.InvariantCulture);

    private static int NoteOff(int note, int velocity, int channel = 0) =>
        0x80 | channel | (note << 8) | (velocity << 16);

    private static IReadOnlySet<string> Identities(string? scene) =>
        scene is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(
                [RandomizerSelection.GetSceneIdentity(scene)],
                StringComparer.Ordinal);
}
