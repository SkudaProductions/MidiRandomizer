namespace MidiRandomizer;

public static class MidiMessageFilter
{
    public static bool ShouldIgnoreIncomingMessage(int raw, bool showXpressConnected = false)
    {
        if (showXpressConnected)
            return true;

        var status = raw & 0xFF;
        var command = status & 0xF0;
        var note = (raw >> 8) & 0x7F;
        var velocity = (raw >> 16) & 0x7F;

        if (command == 0x80 || (command == 0x90 && velocity == 0))
            return true;

        return status == 0x90 && note == 1 && velocity == 1;
    }
}
