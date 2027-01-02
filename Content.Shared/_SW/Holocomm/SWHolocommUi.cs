using System.Linq;
using Robust.Shared.Serialization;

namespace Content.Shared._SW.Holocomm;

[Serializable, NetSerializable]
public enum SWHolocommUiKey : byte { Key }
[Serializable, NetSerializable]
public enum SWHolocommOp : byte { Tune, Select, Dial, Accept, Decline, End, Rotate, Broadcast, StopBroadcast, Refresh }
[Serializable, NetSerializable]
public enum SWHolocommCall : byte { Idle, Outgoing, Incoming, Active, Broadcasting, Receiving }

[Serializable, NetSerializable]
public sealed class SWHolocommRequest(SWHolocommOp op, string channel = "", int number = 0, int expectedFrequency = 0, Guid sessionId = default) : BoundUserInterfaceMessage
{
    public readonly SWHolocommOp Op = op;
    public readonly string Channel = channel;
    public readonly int Number = number;
    public readonly int ExpectedFrequency = expectedFrequency;
    public readonly Guid SessionId = sessionId;
}

[Serializable, NetSerializable]
public sealed class SWHolocommPreset(string id, string name, string key, int frequency, bool selected, bool canTune = true)
{
    public readonly string Id = id;
    public readonly string Name = name;
    public readonly string Key = key;
    public readonly int Frequency = frequency;
    public readonly bool Selected = selected;
    public readonly bool CanTune = canTune;
}

[Serializable, NetSerializable]
public sealed class SWHolocommContact(string name, string job, int number)
{
    public readonly string Name = name;
    public readonly string Job = job;
    public readonly int Number = number;
}

[Serializable, NetSerializable]
public sealed class SWHolocommConfirmation(SWHolocommOp op, string channel, int previousFrequency, int frequency)
{
    public readonly SWHolocommOp Op = op;
    public readonly string Channel = channel;
    public readonly int PreviousFrequency = previousFrequency;
    public readonly int Frequency = frequency;
}

[Serializable, NetSerializable]
public sealed class SWHolocommState(int personalNumber, string faction, SWHolocommPreset[] presets, bool commander, bool canRotate, SWHolocommContact[] contacts, SWHolocommCall call, string peer, string notice, bool enabled, SWHolocommPreset[] directory, SWHolocommConfirmation? confirmation = null, Guid sessionId = default) : BoundUserInterfaceMessage
{
    public readonly int PersonalNumber = personalNumber;
    public readonly string Faction = faction;
    public readonly SWHolocommPreset[] Presets = presets;
    public readonly bool Commander = commander;
    public readonly bool CanRotate = canRotate;
    public readonly SWHolocommContact[] Contacts = contacts;
    public readonly SWHolocommCall Call = call;
    public readonly string Peer = peer;
    public readonly string Notice = notice;
    public readonly bool Enabled = enabled;
    public readonly SWHolocommPreset[] Directory = directory;
    public readonly SWHolocommConfirmation? Confirmation = confirmation;
    public readonly Guid SessionId = sessionId;
}

/// <summary>Frequency values are stored as integer hundredths.</summary>
public static class SWHolocommFrequency
{
    public static string Format(int value) => $"{value / 100}.{value % 100:D2}";
    public static string FormatShift(int value) => (value < 0 ? "-" : "+") + Format(Math.Abs(value));

    public static bool TryParse(string text, bool shift, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text)) return false;
        var sign = 1;
        if (text[0] is '+' or '-')
        {
            if (!shift) return false;
            sign = text[0] == '-' ? -1 : 1;
            text = text[1..];
        }
        else if (shift) return false;
        var parts = text.Replace(',', '.').Split('.');
        if (parts.Length > 2 || parts[0].Length == 0 || parts[0].Length > 3 ||
            !parts[0].All(char.IsAsciiDigit) ||
            parts.Length == 2 && (parts[1].Length is < 1 or > 2 || !parts[1].All(char.IsAsciiDigit)))
            return false;
        if (!int.TryParse(parts[0], out var whole)) return false;
        var fractional = parts.Length == 2 ? int.Parse(parts[1]) * (parts[1].Length == 1 ? 10 : 1) : 0;
        value = sign * (whole * 100 + fractional);
        return true;
    }
}
