using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace MidiRandomizer;

public sealed class MidiService : IDisposable
{
    private readonly List<InputDevice> _inputs = [];
    private readonly List<OutputDevice> _outputs = [];

    public event Action<int>? MessageReceived;
    public bool IsInputConnected => _inputs.Count > 0;
    public bool IsOutputConnected => _outputs.Count > 0;
    public int ConnectedInputCount => _inputs.Count;
    public int ConnectedOutputCount => _outputs.Count;
    public bool SoftwareSynthOutputsMuted { get; private set; } = true;
    public int SoftwareSynthOutputVolume { get; private set; } = 100;
    public IReadOnlyList<string> InputStatuses { get; private set; } = [];
    public IReadOnlyList<string> OutputStatuses { get; private set; } = [];

    public void ConnectAllInputs()
    {
        DisconnectInput();
        var devices = InputDevice.GetAll().ToList();
        var statuses = new List<string>(devices.Count);
        for (var index = 0; index < devices.Count; index++)
        {
            var device = devices[index];
            var portName = $"{index + 1}: {device.Name}";
            try
            {
                device.EventReceived += OnEventReceived;
                device.StartEventsListening();
                _inputs.Add(device);
                statuses.Add($"{portName} — Connected");
            }
            catch (Exception ex)
            {
                device.EventReceived -= OnEventReceived;
                device.Dispose();
                statuses.Add($"{portName} — Could not connect: {ex.Message}");
            }
        }

        InputStatuses = statuses.Count > 0 ? statuses : ["No MIDI input devices found."];
    }

    public void ConnectAllOutputs()
    {
        DisconnectOutput();
        var devices = OutputDevice.GetAll().ToList();
        var statuses = new List<string>(devices.Count);
        for (var index = 0; index < devices.Count; index++)
        {
            var device = devices[index];
            var portName = $"{index + 1}: {device.Name}";
            try
            {
                _outputs.Add(device);
                var synthNote = IsSoftwareSynthOutput(device.Name)
                    ? " (software synth; volume/mute controlled)"
                    : string.Empty;
                statuses.Add($"{portName} — Connected{synthNote}");
            }
            catch (Exception ex)
            {
                device.Dispose();
                statuses.Add($"{portName} — Could not connect: {ex.Message}");
            }
        }

        OutputStatuses = statuses.Count > 0 ? statuses : ["No MIDI output devices found."];
    }

    public void SetSoftwareSynthOutputSettings(bool muted, int volume)
    {
        var shouldSilence = muted && !SoftwareSynthOutputsMuted;
        SoftwareSynthOutputsMuted = muted;
        SoftwareSynthOutputVolume = Math.Clamp(volume, 0, 100);
        if (shouldSilence)
            SendAllNotesOffToSoftwareSynths();
    }

    private void OnEventReceived(object? sender, MidiEventReceivedEventArgs e)
    {
        var raw = ToRawMessage(e.Event);
        if (raw >= 0)
            MessageReceived?.Invoke(raw);
    }

    public IReadOnlyList<string> SendRaw(int rawMessage)
    {
        if (_outputs.Count == 0)
            throw new InvalidOperationException("MIDI output is not connected.");

        var failures = new List<Exception>();
        var attemptedOutputs = 0;
        foreach (var output in _outputs)
        {
            var isSoftwareSynth = IsSoftwareSynthOutput(output.Name);
            if (isSoftwareSynth && SoftwareSynthOutputsMuted && IsAudibleNoteOn(rawMessage))
                continue;

            attemptedOutputs++;
            try
            {
                var outputMessage = isSoftwareSynth
                    ? ScaleSynthNoteVelocity(rawMessage)
                    : rawMessage;
                output.SendEvent(CreateMidiEvent(outputMessage));
            }
            catch (Exception ex)
            {
                failures.Add(new InvalidOperationException(
                    $"Could not send MIDI to output '{output.Name}'. {ex.Message}", ex));
            }
        }

        if (attemptedOutputs > 0 && failures.Count == attemptedOutputs)
            throw new AggregateException("MIDI output failed on all active devices.", failures);

        return failures.Select(failure => failure.Message).ToList();
    }

    private void SendAllNotesOffToSoftwareSynths()
    {
        var failures = new List<Exception>();
        foreach (var output in _outputs.Where(output => IsSoftwareSynthOutput(output.Name)))
        {
            for (var channel = 0; channel < 16; channel++)
            {
                try
                {
                    output.SendEvent(CreateMidiEvent((0xB0 | channel) | (123 << 8)));
                }
                catch (Exception ex)
                {
                    failures.Add(new InvalidOperationException(
                        $"Could not mute software synth output '{output.Name}'. {ex.Message}", ex));
                }
            }
        }

        if (failures.Count > 0)
            throw new AggregateException("Could not stop all active software synth notes.", failures);
    }

    private int ScaleSynthNoteVelocity(int rawMessage)
    {
        if ((rawMessage & 0xF0) != 0x90)
            return rawMessage;

        var velocity = (rawMessage >> 16) & 0x7F;
        var scaledVelocity = (velocity * SoftwareSynthOutputVolume + 50) / 100;
        return (rawMessage & ~(0x7F << 16)) | (scaledVelocity << 16);
    }

    private static bool IsAudibleNoteOn(int rawMessage) =>
        (rawMessage & 0xF0) == 0x90 && ((rawMessage >> 16) & 0x7F) > 0;

    private static bool IsSoftwareSynthOutput(string name) =>
        name.Contains("synth", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("wavetable", StringComparison.OrdinalIgnoreCase);

    private static MidiEvent CreateMidiEvent(int rawMessage)
    {
        var status = rawMessage & 0xFF;
        var data1 = (rawMessage >> 8) & 0x7F;
        var data2 = (rawMessage >> 16) & 0x7F;
        var channel = (FourBitNumber)(status & 0x0F);

        return (status & 0xF0) switch
        {
            0x80 => new NoteOffEvent((SevenBitNumber)data1, (SevenBitNumber)data2) { Channel = channel },
            0x90 => new NoteOnEvent((SevenBitNumber)data1, (SevenBitNumber)data2) { Channel = channel },
            0xB0 => new ControlChangeEvent((SevenBitNumber)data1, (SevenBitNumber)data2) { Channel = channel },
            0xC0 => new ProgramChangeEvent((SevenBitNumber)data1) { Channel = channel },
            _ => throw new InvalidOperationException($"Unsupported MIDI message 0x{rawMessage:X8}.")
        };
    }

    public void Disconnect()
    {
        DisconnectInput();
        DisconnectOutput();
    }

    private void DisconnectInput()
    {
        foreach (var input in _inputs)
        {
            try
            {
                input.StopEventsListening();
                input.EventReceived -= OnEventReceived;
            }
            catch { }
            input.Dispose();
        }
        _inputs.Clear();
    }

    private void DisconnectOutput()
    {
        foreach (var output in _outputs)
            output.Dispose();
        _outputs.Clear();
    }

    public void Dispose() => Disconnect();

    private static int ToRawMessage(MidiEvent midiEvent)
    {
        return midiEvent switch
        {
            NoteOffEvent e => (0x80 | ((int)e.Channel)) |
                              ((int)e.NoteNumber << 8) |
                              ((int)e.Velocity << 16),
            NoteOnEvent e => (0x90 | ((int)e.Channel)) |
                             ((int)e.NoteNumber << 8) |
                             ((int)e.Velocity << 16),
            ControlChangeEvent e => (0xB0 | ((int)e.Channel)) |
                                    ((int)e.ControlNumber << 8) |
                                    ((int)e.ControlValue << 16),
            ProgramChangeEvent e => (0xC0 | ((int)e.Channel)) |
                                    ((int)e.ProgramNumber << 8),
            _ => -1
        };
    }

    public static string Describe(int raw)
    {
        var status = raw & 0xFF;
        var data1 = (raw >> 8) & 0x7F;
        var data2 = (raw >> 16) & 0x7F;
        var channel = (status & 0x0F) + 1;
        return (status & 0xF0) switch
        {
            0x80 => $"Note Off · Ch {channel} · Note {data1} · Vel {data2}",
            0x90 => $"Note On · Ch {channel} · Note {data1} · Vel {data2}",
            0xB0 => $"CC · Ch {channel} · Controller {data1} · Value {data2}",
            0xC0 => $"Program Change · Ch {channel} · Program {data1}",
            _ => $"MIDI 0x{raw:X8}"
        };
    }
}
