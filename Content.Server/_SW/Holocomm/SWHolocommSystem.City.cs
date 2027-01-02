using Content.Server.Radio.EntitySystems;
using Content.Server._SW.TaskSystem.RadioMissions;
using Content.Shared._SW.Holocomm;
using Content.Shared.Inventory.Events;
using Content.Shared.Examine;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;

namespace Content.Server._SW.Holocomm;

public sealed partial class SWHolocommSystem
{
    private const string CityChannel = "SWCity";

    private int CityFrequency()
    {
        if (!_frequencies.TryGetValue(CityChannel, out var value))
            _frequencies[CityChannel] = value = NewFrequency(_config ?? new SWHolocommComponent());
        return value;
    }

    private void InitializeCity()
    {
        SubscribeLocalEvent<HeadsetComponent, ComponentStartup>(OnCityStartup);
        SubscribeLocalEvent<EncryptionKeyHolderComponent, GotEquippedEvent>(OnCityEquipped, after: new[] { typeof(HeadsetSystem) });
        SubscribeLocalEvent<EncryptionKeyHolderComponent, EncryptionChannelsChangedEvent>(OnCityKeysChanged, after: new[] { typeof(HeadsetSystem) });
        SubscribeLocalEvent<HeadsetComponent, SWHolocommRadioLabelEvent>(OnCityLabel);
        SubscribeLocalEvent<HeadsetComponent, ExaminedEvent>(OnCityExamined);
        SubscribeLocalEvent<SWRadioMissionDeviceComponent, SWHolocommRadioLabelEvent>(OnCityMissionLabel);
    }

    private void OnCityStartup(Entity<HeadsetComponent> ent, ref ComponentStartup args) => ApplyCity(ent.Owner, ent.Comp);
    private void OnCityEquipped(EntityUid uid, EncryptionKeyHolderComponent keys, GotEquippedEvent args)
    {
        if (TryComp<HeadsetComponent>(uid, out var headset))
            ApplyCity(uid, headset);
    }

    private void OnCityKeysChanged(EntityUid uid, EncryptionKeyHolderComponent keys, EncryptionChannelsChangedEvent args)
    {
        if (TryComp<HeadsetComponent>(uid, out var headset))
            ApplyCity(uid, headset);
    }

    private void ApplyCity(EntityUid uid, HeadsetComponent headset)
    {
        if (!TryComp<EncryptionKeyHolderComponent>(uid, out var keys))
            return;
        CityFrequency();
        keys.Channels.Add(CityChannel);
        if (headset.Enabled && headset.IsEquipped)
            EnsureComp<ActiveRadioComponent>(uid).Channels.Add(CityChannel);
    }

    private void OnCityExamined(EntityUid uid, HeadsetComponent headset, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryComp<EncryptionKeyHolderComponent>(uid, out var keys) ||
            keys.HideChannelsOnExamine || keys.KeyContainer.ContainedEntities.Count != 0 ||
            !ProtoMan.TryIndex<RadioChannelPrototype>(CityChannel, out var channel))
            return;
        args.PushMarkup(Loc.GetString("examine-encryption-channel", ("color", channel.Color),
            ("key", $":{channel.KeyCode}"), ("id", channel.LocalizedName),
            ("freq", SWHolocommFrequency.Format(CityFrequency()))));
    }

    private void OnCityLabel(Entity<HeadsetComponent> ent, ref SWHolocommRadioLabelEvent args)
    {
        if (args.Channel == CityChannel)
            args.Label = SWHolocommFrequency.Format(CityFrequency());
    }

    private void OnCityMissionLabel(Entity<SWRadioMissionDeviceComponent> ent, ref SWHolocommRadioLabelEvent args)
    {
        if (args.Channel == CityChannel)
            args.Label = SWHolocommFrequency.Format(CityFrequency());
    }
}
