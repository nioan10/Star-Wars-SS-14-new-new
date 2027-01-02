using System.Linq;
using Content.Shared._SW.Holocomm;
using Content.Shared.Mobs.Systems;
using Content.Shared.Radio;
using Robust.Shared.Prototypes;

namespace Content.Server._SW.Holocomm;

/// <summary>One-shot access for the last-radio action. It never changes the device's selected preset.</summary>
public sealed partial class SWHolocommSystem
{
    private (EntityUid Actor, EntityUid Device, string Preset, int Frequency, string Route)? _lastRadio;

    public bool IsProtectedLastRadioChannel(ProtoId<RadioChannelPrototype> channel) => _protected.Contains(channel.Id);

    public bool TryGetLastRadioPresets(EntityUid actor, EntityUid device, out (string Id, int Frequency)[] result)
    {
        result = [];
        if (!_mobs.IsCritical(actor) || !TryGetReceivingDevice(actor, out var current) || current != device ||
            !TryComp<SWHolocommComponent>(device, out var component)) return false;
        var ordered = component.Presets.OrderByDescending(pair => pair.Key == component.Selected);
        var seen = new HashSet<int>();
        result = ordered.Where(pair => pair.Value >= component.MinFrequency && pair.Value <= component.MaxFrequency && seen.Add(pair.Value))
            .Select(pair => (pair.Key, pair.Value)).ToArray();
        return true;
    }

    public bool IsLastRadioPresetCurrent(EntityUid actor, EntityUid device, string preset, int frequency)
    {
        return _mobs.IsCritical(actor) && TryGetReceivingDevice(actor, out var current) && current == device &&
               TryComp<SWHolocommComponent>(device, out var component) && frequency >= component.MinFrequency &&
               frequency <= component.MaxFrequency && component.Presets.TryGetValue(preset, out var actual) && actual == frequency;
    }

    public bool TrySendLastRadio(EntityUid actor, EntityUid device, string preset, int frequency, string message)
    {
        if (_lastRadio != null || !IsLastRadioPresetCurrent(actor, device, preset, frequency)) return false;
        var component = Comp<SWHolocommComponent>(device);
        var route = component.Carrier.Id;
        if (preset == CityChannel)
            route = CityChannel;
        else if (_frequencies.TryGetValue("SWEmpireRegular", out var current) && current == frequency)
            route = "SWEmpireRegular";
        if (!ProtoMan.TryIndex<RadioChannelPrototype>(route, out var channel)) return false;
        _lastRadio = (actor, device, preset, frequency, route);
        try { return _radio.TrySendRadioMessage(actor, message, channel, device, wrapOverride: "sw-last-radio-message-wrap"); }
        finally { _lastRadio = null; }
    }

    private bool TryGetLastRadioTransmission(EntityUid device, string route, out int frequency)
    {
        frequency = 0;
        if (_lastRadio is not { } last || last.Device != device || last.Route != route ||
            !IsLastRadioPresetCurrent(last.Actor, device, last.Preset, last.Frequency)) return false;
        frequency = last.Frequency;
        return true;
    }

    private bool TryGetHolocommTransmission(EntityUid device, string route, out int frequency)
    {
        if (TryGetLastRadioTransmission(device, route, out frequency)) return true;
        frequency = 0;
        return TryComp<SWHolocommComponent>(device, out var component) &&
               TryGetDevice(Transform(device).ParentUid, out var current) && current == device &&
               component.Presets.TryGetValue(route == component.Carrier.Id ? component.Selected : route, out frequency) &&
               frequency >= component.MinFrequency && frequency <= component.MaxFrequency;
    }
}
