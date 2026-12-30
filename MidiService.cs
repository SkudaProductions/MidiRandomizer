using NAudio.Midi;

namespace ShowXpressRandomizer;

public sealed class MidiService : IDisposable
{
    private MidiIn? _input;
    private MidiOut? _output;
    public event Action<int>? MessageReceived;
    public bool IsInputConnected => _input is not null;
    public bool IsOutputConnected => _output is not null;
    public bool IsConnected => _input is not null && _output is not null;
    public static IReadOnlyList<string> InputNames =>
        Enumerable.Range(0, MidiIn.NumberOfDevices).Select(i => $"{i}: {MidiIn.DeviceInfo(i).ProductName}").ToList();
    public static IReadOnlyList<string> OutputNames =>
        Enumerable.Range(0, MidiOut.NumberOfDevices).Select(i => $"{i}: {MidiOut.DeviceInfo(i).ProductName}").ToList();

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
        var input = new MidiIn(inputIndex);
        input.MessageReceived += (_, e) =>
        {
            if (e.MidiEvent is not null)
                MessageReceived?.Invoke(e.RawMessage);
        };
        input.ErrorReceived += (_, e) => { };
        try
        {
            input.Start();
            _input = input;
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public void ConnectOutput(int outputIndex)
    {
        DisconnectOutput();
        _output = new MidiOut(outputIndex);
    }

    public void SendRaw(int rawMessage)
    {
        if (_output is null) throw new InvalidOperationException("MIDI output is not connected.");
        _output.Send(rawMessage);
    }
    public void Disconnect()
    {
        DisconnectInput();
        DisconnectOutput();
    }

    private void DisconnectInput()
    {
        if (_input is not null)
        {
            try { _input.Stop(); } catch { }
            _input.Dispose(); _input = null;
        }
    }

    private void DisconnectOutput()
    {
        _output?.Dispose(); _output = null;
    }
    public void Dispose() => Disconnect();

    public static string Describe(int raw)
    {
        int status = raw & 0xFF;
        int data1 = (raw >> 8) & 0x7F;
        int data2 = (raw >> 16) & 0x7F;
        int channel = (status & 0x0F) + 1;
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
