using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace MidiRandomizer;

public sealed class MidiService : IDisposable
{
    private InputDevice? _input;
    private OutputDevice? _output;

    public event Action<int>? MessageReceived;
    public bool IsInputConnected => _input is not null;
    public bool IsOutputConnected => _output is not null;
    public bool IsConnected => _input is not null && _output is not null;

    public static IReadOnlyList<string> InputNames =>
        InputDevice.GetAll()
            .Select((device, index) => $"{index}: {device.Name}")
            .ToList();

    public static IReadOnlyList<string> OutputNames =>
        OutputDevice.GetAll()
            .Select((device, index) => $"{index}: {device.Name}")
            .ToList();

    public void Connect(int inputIndex, int outputIndex)
    {
        Disconnect();
        try
        {
            ConnectInput(inputIndex);
            ConnectOutput(outputIndex);
        }
        catch
        {
            Disconnect();
            throw;
        }
    }

    public void ConnectInput(int inputIndex)
    {
        DisconnectInput();
        var device = InputDevice.GetAll().ElementAtOrDefault(inputIndex)
            ?? throw new InvalidOperationException("The selected MIDI input is no longer available.");
        device.EventReceived += OnEventReceived;
        try
        {
            device.StartEventsListening();
            _input = device;
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    public void ConnectOutput(int outputIndex)
    {
        DisconnectOutput();
        _output = OutputDevice.GetAll().ElementAtOrDefault(outputIndex)
            ?? throw new InvalidOperationException("The selected MIDI output is no longer available.");
    }

    private void OnEventReceived(object? sender, MidiEventReceivedEventArgs e)
    {
        var raw = ToRawMessage(e.Event);
        if (raw >= 0)
            MessageReceived?.Invoke(raw);
    }

    public void SendRaw(int rawMessage)
    {
        if (_output is null)
            throw new InvalidOperationException("MIDI output is not connected.");

        var status = rawMessage & 0xFF;
        var data1 = (rawMessage >> 8) & 0x7F;
        var data2 = (rawMessage >> 16) & 0x7F;
        var channel = (FourBitNumber)((status & 0x0F));

        MidiEvent midiEvent = (status & 0xF0) switch
        {
            0x80 => new NoteOffEvent((SevenBitNumber)data1, (SevenBitNumber)data2) { Channel = channel },
            0x90 => new NoteOnEvent((SevenBitNumber)data1, (SevenBitNumber)data2) { Channel = channel },
            0xB0 => new ControlChangeEvent((SevenBitNumber)data1, (SevenBitNumber)data2) { Channel = channel },
            0xC0 => new ProgramChangeEvent((SevenBitNumber)data1) { Channel = channel },
            _ => throw new InvalidOperationException($"Unsupported MIDI message 0x{rawMessage:X8}.")
        };
        _output.SendEvent(midiEvent);
    }

    public void Disconnect()
    {
        DisconnectInput();
        DisconnectOutput();
    }

    private void DisconnectInput()
    {
        if (_input is null)
            return;
        try
        {
            _input.StopEventsListening();
            _input.EventReceived -= OnEventReceived;
        }
        catch { }
        _input.Dispose();
        _input = null;
    }

    private void DisconnectOutput()
    {
        _output?.Dispose();
        _output = null;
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
