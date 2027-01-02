using System.Linq;
using Content.Shared._SW.Holocomm;
using Content.Shared.Mobs;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.Player;

namespace Content.Server._SW.Holocomm;

/// <summary>Raised on the wearer when any active headset is removed or disabled.</summary>
[ByRefEvent]
public readonly record struct SWWearingHeadsetShutdownEvent;

public sealed partial class SWHolocommSystem
{
    private float _hudTimer;
    private readonly Dictionary<EntityUid, string> _hudLast = new();
    private readonly HashSet<EntityUid> _hudPending = new();

    private void InitializeHud()
    {
        SubscribeNetworkEvent<SWHolocommHudRefresh>(OnHudRefresh);
        SubscribeLocalEvent<SWHolocommWearingComponent, MobStateChangedEvent>(OnHudMobState);
        SubscribeLocalEvent<WearingHeadsetComponent, ComponentStartup>(OnHudHeadsetStartup);
        SubscribeLocalEvent<WearingHeadsetComponent, ComponentShutdown>(OnHudHeadsetShutdown);
    }

    private void OnHudRefresh(SWHolocommHudRefresh ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } actor)
        {
            _hudLast.Remove(actor);
            QueueHud(actor);
        }
    }

    private void OnHudMobState(Entity<SWHolocommWearingComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            ClearHud(ent.Owner);
        else
            QueueHud(ent.Owner);
    }

    private void OnHudHeadsetStartup(Entity<WearingHeadsetComponent> ent, ref ComponentStartup args)
    {
        if (HasComp<SWHolocommWearingComponent>(ent.Owner))
            QueueHud(ent.Owner);
    }

    private void OnHudHeadsetShutdown(Entity<WearingHeadsetComponent> ent, ref ComponentShutdown args)
    {
        if (HasComp<SWHolocommWearingComponent>(ent.Owner))
            ClearHud(ent.Owner);
        var ev = new SWWearingHeadsetShutdownEvent();
        RaiseLocalEvent(ent.Owner, ref ev);
    }

    private void QueueHud(EntityUid actor) => _hudPending.Add(actor);

    private void ClearHud(EntityUid actor)
    {
        _hudPending.Remove(actor);
        _hudLast.Remove(actor);
        if (TryComp<ActorComponent>(actor, out var session) && session.PlayerSession.AttachedEntity == actor)
            RaiseNetworkEvent(new SWHolocommHudState(GetNetEntity(actor), 0, Array.Empty<SWHolocommPreset>()), session.PlayerSession);
    }

    private SWHolocommPreset[] BuildPresets(SWHolocommComponent config, bool hideZero)
    {
        var presets = new List<SWHolocommPreset>();
        foreach (var (id, value) in config.Presets)
        {
            if (hideZero && value == 0)
                continue;
            var found = ProtoMan.TryIndex<RadioChannelPrototype>(id, out var channel);
            var name = id == "free" ? Loc.GetString("sw-holocomm-free") : found ? channel!.LocalizedName : id;
            var key = found && channel!.KeyCode != '\0' ? $":{channel.KeyCode}" : string.Empty;
            presets.Add(new SWHolocommPreset(id, name, key, value, config.Selected == id, id != CityChannel));
        }
        return presets.ToArray();
    }

    private void UpdateHud(float frameTime)
    {
        _hudTimer -= frameTime;
        if (_hudTimer <= 0)
        {
            _hudTimer = 1f;
            var wearers = EntityQueryEnumerator<SWHolocommWearingComponent>();
            while (wearers.MoveNext(out var actor, out _))
            {
                // Rare changes in ownership or enabled state have no dedicated event here.
                if (!TryGetDevice(actor, out _) || !TryGetIdentity(actor, out _, out _))
                {
                    if (_hudLast.ContainsKey(actor))
                        ClearHud(actor);
                }
                else if (!_hudLast.ContainsKey(actor))
                    QueueHud(actor);
            }
        }
        if (_hudPending.Count == 0)
            return;
        var pending = _hudPending.ToArray();
        _hudPending.Clear();
        foreach (var actor in pending)
        {
            if (!TryComp<ActorComponent>(actor, out var session) || session.PlayerSession.AttachedEntity != actor ||
                !TryGetDevice(actor, out var device) || !TryGetIdentity(actor, out _, out _))
            {
                ClearHud(actor);
                continue;
            }
            var number = EnsureNumber(actor);
            var presets = BuildPresets(Comp<SWHolocommComponent>(device), true);
            var signature = $"{number}|" + string.Join("|", presets.Select(p => $"{p.Id},{p.Frequency},{p.Selected},{p.Key},{p.Name}"));
            if (_hudLast.TryGetValue(actor, out var last) && signature == last)
                continue;
            _hudLast[actor] = signature;
            RaiseNetworkEvent(new SWHolocommHudState(GetNetEntity(actor), number, presets), session.PlayerSession);
        }
    }
}
