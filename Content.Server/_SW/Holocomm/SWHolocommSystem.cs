using System.Linq;
using Content.Server.Radio.EntitySystems;
using Content.Server.Ghost.Roles.Components;
using Content.Server._SW.GlobalWar.Identity;
using Content.Server._SW.GlobalWar.Spawning;
using Content.Shared._SW.GlobalWar;
using Content.Shared.Ghost;
using Content.Shared._SW.Holocomm;
using Content.Shared._SW.TaskSystem;
using Content.Shared.GameTicking;
using Content.Shared.Inventory;
using Content.Shared.Containers;
using Content.Shared.Inventory.Events;
using Content.Shared.Chat;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.UserInterface;
using Robust.Server.Console;
using Robust.Shared.Player;
using Robust.Shared.Placement;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._SW.Holocomm;

public sealed partial class SWHolocommSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private IConGroupController _consoleGroups = default!;
    [Dependency] private SWGlobalWarIdentitySystem _campaignIdentity = default!;
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private IRobustRandom _random = default!;

    private readonly Dictionary<string, int> _frequencies = new();
    private readonly HashSet<int> _usedFrequencies = new();
    private readonly Dictionary<EntityUid, int> _numbers = new();
    private readonly Dictionary<int, EntityUid> _numberOwners = new();
    private readonly Dictionary<(EntityUid Actor, SWHolocommOp Op), TimeSpan> _nextRequest = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextRefresh = new();
    private readonly HashSet<string> _protected = new();
    private SWHolocommComponent? _config;
    private readonly HashSet<EntityUid> _pendingGhostIdentity = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWHolocommComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SWHolocommComponent, GotEquippedEvent>(OnEquipped, after: new[] { typeof(HeadsetSystem) });
        SubscribeLocalEvent<SWHolocommComponent, GotUnequippedEvent>(OnUnequipped);
        SubscribeLocalEvent<SWHolocommComponent, EncryptionChannelsChangedEvent>(OnKeysChanged, after: new[] { typeof(HeadsetSystem) });
        SubscribeLocalEvent<SWHolocommComponent, SWHolocommOpenActionEvent>(OnOpenAction);
        SubscribeLocalEvent<SWHolocommComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<SWHolocommComponent, BoundUIOpenedEvent>(OnOpened);
        SubscribeLocalEvent<SWHolocommComponent, SWHolocommRequest>(OnRequest);
        SubscribeLocalEvent<SWHolocommWearingComponent, EntitySpokeEvent>(OnHeadsetSpeak, before: new[] { typeof(HeadsetSystem), typeof(RadioSystem) });
        SubscribeLocalEvent<SWHolocommComponent, SWHolocommRadioLabelEvent>(OnRadioLabel);
        SubscribeLocalEvent<SWHolocommComponent, SWHolocommCrossMapAttemptEvent>(OnCrossMapAttempt);
        SubscribeLocalEvent<RadioSendAttemptEvent>(OnRadioSend);
        SubscribeLocalEvent<RadioReceiveAttemptEvent>(OnRadioReceive);
        SubscribeLocalEvent<PlacementEntityEvent>(OnPlacement);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawn, after: [typeof(SWGlobalWarSpawnSystem)]);
        SubscribeLocalEvent<SWHolocommWearingComponent, GhostRoleSpawnerUsedEvent>(OnGhostRoleSpawned);
        SubscribeLocalEvent<SWHolocommGhostIdentityComponent, PlayerAttachedEvent>(OnGhostAttached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRestart);
        InitializeCalls();
        InitializeHud();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateCalls(frameTime);
        UpdateGhostIdentities();
        UpdateHud(frameTime);
    }

    private void OnStartup(Entity<SWHolocommComponent> ent, ref ComponentStartup args)
    {
        _config ??= ent.Comp;
        foreach (var channel in ent.Comp.FactionChannels.Values.SelectMany(channels => channels).Distinct())
        {
            _protected.Add(channel.Id);
            if (!_frequencies.ContainsKey(channel.Id))
                _frequencies[channel.Id] = NewFrequency(ent.Comp);
        }
        _protected.Add(ent.Comp.Carrier.Id);
    }

    private int NewFrequency(SWHolocommComponent config)
    {
        // Bound the loop even if a broken configuration exhausts the range.
        for (var i = 0; i <= config.MaxFrequency - config.MinFrequency; i++)
        {
            var value = _random.Next(config.MinFrequency, config.MaxFrequency + 1);
            if (_usedFrequencies.Add(value))
                return value;
        }
        return 0;
    }

    private void OnPlacement(PlacementEntityEvent args)
    {
        if (args.PlacementEventAction != PlacementEventAction.Create ||
            !_players.TryGetSessionById(args.PlacerNetUserId, out var placer) || !_consoleGroups.CanAdminPlace(placer) ||
            !TryComp<SWHolocommComponent>(args.EditedEntity, out var device) || device.PresetsInitialized)
            return;

        device.Presets.TryAdd("free", 0);
        InitializePresets(args.EditedEntity, device);
        ApplyChannels(args.EditedEntity, device);
    }

    private void InitializePresets(EntityUid uid, SWHolocommComponent device)
    {
        // Only the immutable initial keys of this exact prototype grant preset frequencies.
        if (MetaData(uid).EntityPrototype is { } prototype &&
            prototype.TryComp<ContainerFillComponent>(out var fill, EntityManager.ComponentFactory) &&
            fill.Containers.TryGetValue(EncryptionKeyHolderComponent.KeyContainerName, out var initialKeys))
        {
            foreach (var key in initialKeys)
            {
                if (!ProtoMan.TryIndex(key, out EntityPrototype? keyPrototype) ||
                    !keyPrototype.TryComp<EncryptionKeyComponent>(out var keyData, EntityManager.ComponentFactory))
                    continue;
                device.OriginalDefault ??= keyData.DefaultChannel?.Id;
                foreach (var channel in keyData.Channels)
                    if (_frequencies.TryGetValue(channel.Id, out var value))
                        device.Presets.TryAdd(channel.Id, value);
            }
        }
        device.Selected = device.OriginalDefault != null && device.Presets.ContainsKey(device.OriginalDefault)
            ? device.OriginalDefault : device.Presets.Keys.FirstOrDefault(x => x != "free") ?? "free";
        device.PresetsInitialized = true;
    }

    private void OnGhostRoleSpawned(Entity<SWHolocommWearingComponent> ent, ref GhostRoleSpawnerUsedEvent args)
    {
        if (!TryComp<GhostRoleComponent>(args.Spawner, out var role) || role.JobProto is not { } job)
            return;
        var identity = EnsureComp<SWHolocommGhostIdentityComponent>(ent.Owner);
        identity.Job = job;
        identity.Mind = null;
    }

    private void OnGhostAttached(Entity<SWHolocommGhostIdentityComponent> ent, ref PlayerAttachedEvent args) =>
        _pendingGhostIdentity.Add(ent.Owner);

    private void UpdateGhostIdentities()
    {
        if (_pendingGhostIdentity.Count == 0) return;
        foreach (var actor in _pendingGhostIdentity)
        {
            if (!TryComp<SWHolocommGhostIdentityComponent>(actor, out var identity) ||
                !TryGetOwnedMind(actor, out var mind) || identity.Mind != null && identity.Mind != mind)
                continue;
            identity.Mind ??= mind;
            if (_inventory.TryGetSlotEntity(actor, "ears", out var device) && TryComp<SWHolocommComponent>(device, out var component))
                InitializeDevice(device.Value, component, actor);
        }
        _pendingGhostIdentity.Clear();
    }

    private bool TryGetOwnedMind(EntityUid actor, out EntityUid mind)
    {
        mind = default;
        return TryComp<ActorComponent>(actor, out var session) && session.PlayerSession.AttachedEntity == actor &&
               _minds.TryGetMind(actor, out mind, out var data) && data.OwnedEntity == actor && data.VisitingEntity == null &&
               data.UserId == session.PlayerSession.UserId;
    }

    private void OnPlayerSpawn(PlayerSpawnCompleteEvent args)
    {
        EnsureNumber(args.Mob);
        if (_inventory.TryGetSlotEntity(args.Mob, "ears", out var device) &&
            TryComp<SWHolocommComponent>(device, out var component))
            InitializeDevice(device.Value, component, args.Mob);
    }

    private void OnRestart(RoundRestartCleanupEvent args)
    {
        ResetCalls();
        _hudLast.Clear();
        _hudPending.Clear();
        _frequencies.Clear();
        _usedFrequencies.Clear();
        _numbers.Clear();
        _numberOwners.Clear();
        _nextRequest.Clear();
        _nextRefresh.Clear();
        _pendingGhostIdentity.Clear();
        _protected.Clear();
        _config = null;
        var devices = EntityQueryEnumerator<SWHolocommComponent>();
        while (devices.MoveNext(out _, out var device))
        {
            device.PresetsInitialized = false;
            device.Presets.Clear();
            device.Selected = "free";
            device.OriginalDefault = null;
        }
    }

    private void OnEquipped(Entity<SWHolocommComponent> ent, ref GotEquippedEvent args)
    {
        if (!args.SlotFlags.HasFlag(SlotFlags.EARS))
            return;
        EnsureComp<SWHolocommWearingComponent>(args.EquipTarget);
        InitializeDevice(ent.Owner, ent.Comp, args.EquipTarget);
    }

    private void InitializeDevice(EntityUid uid, SWHolocommComponent device, EntityUid wearer)
    {
        EnsureNumber(wearer);
        device.Presets.TryAdd("free", 0);
        if (!device.PresetsInitialized && TryGetFaction(wearer, out var faction) && faction == device.Faction)
        {
            InitializePresets(uid, device);
        }
        ApplyChannels(uid, device);
        QueueHud(wearer);
    }

    private void OnHeadsetSpeak(EntityUid actor, SWHolocommWearingComponent component, EntitySpokeEvent args)
    {
        if (args.Channel?.ID != "Common" || !TryGetDevice(actor, out var device) ||
            !TryComp<SWHolocommComponent>(device, out var holocomm) || !ProtoMan.TryIndex(holocomm.Carrier, out var channel))
            return;
        // The fixed base intercom uses the ordinary channel; other presets use the carrier.
        if (holocomm.Selected == "SWEmpireRegular" &&
            holocomm.Presets.TryGetValue(holocomm.Selected, out var selected) &&
            _frequencies.TryGetValue(holocomm.Selected, out var current) && selected == current &&
            ProtoMan.TryIndex<RadioChannelPrototype>(holocomm.Selected, out var fixedChannel))
            channel = fixedChannel;
        args.Channel = channel;
    }

    private void OnUnequipped(Entity<SWHolocommComponent> ent, ref GotUnequippedEvent args)
    {
        if (!args.SlotFlags.HasFlag(SlotFlags.EARS))
            return;
        ClearHud(args.EquipTarget);
        DisconnectCalls(args.EquipTarget);
        RemComp<SWHolocommWearingComponent>(args.EquipTarget);
        _ui.CloseUi(ent.Owner, SWHolocommUiKey.Key, args.EquipTarget);
    }

    private void OnKeysChanged(EntityUid uid, SWHolocommComponent component, EncryptionChannelsChangedEvent args) => ApplyChannels(uid, component);

    private void ApplyChannels(EntityUid uid, SWHolocommComponent device)
    {
        if (!TryComp<EncryptionKeyHolderComponent>(uid, out var keys))
            return;
        keys.Channels.UnionWith(device.FactionChannels.Values.SelectMany(channels => channels));
        keys.Channels.Add(device.Carrier);
        keys.DefaultChannel = device.Presets.ContainsKey("SWRepublic") ? "SWRepublic" : device.OriginalDefault;
        if (TryComp<HeadsetComponent>(uid, out var headset) && headset.Enabled && headset.IsEquipped)
            EnsureComp<ActiveRadioComponent>(uid).Channels.UnionWith(keys.Channels);
    }

    private bool TryGetDevice(EntityUid actor, out EntityUid device)
    {
        device = default;
        if (TerminatingOrDeleted(actor) || !TryComp<ActorComponent>(actor, out var session) ||
            session.PlayerSession.AttachedEntity != actor || !_mobs.IsAlive(actor) ||
            !_inventory.TryGetSlotEntity(actor, "ears", out var found) || found is not { } item ||
            !TryComp<SWHolocommComponent>(item, out _) ||
            !TryComp<HeadsetComponent>(item, out var headset) || !headset.Enabled || !headset.IsEquipped)
            return false;
        device = item;
        return true;
    }

    private bool TryGetReceivingDevice(EntityUid actor, out EntityUid device)
    {
        device = default;
        if (TerminatingOrDeleted(actor) || !TryComp<ActorComponent>(actor, out var session) ||
            session.PlayerSession.AttachedEntity != actor || !(_mobs.IsAlive(actor) || _mobs.IsCritical(actor)) ||
            !_inventory.TryGetSlotEntity(actor, "ears", out var found) || found is not { } item ||
            !TryComp<SWHolocommComponent>(item, out _) || !TryComp<HeadsetComponent>(item, out var headset) ||
            !headset.Enabled || !headset.IsEquipped)
            return false;
        device = item;
        return true;
    }

    private bool TryGetIdentity(EntityUid actor, out EntityUid mind, out ProtoId<JobPrototype> job)
    {
        mind = default;
        job = default;
        if (!TryGetOwnedMind(actor, out mind)) return false;
        if (_jobs.MindTryGetJobId(mind, out var id) && id != null)
        {
            job = id.Value;
            return true;
        }
        if (TryComp<SWHolocommGhostIdentityComponent>(actor, out var ghost) && ghost.Mind == mind)
        {
            job = ghost.Job;
            return true;
        }
        return false;
    }

    private bool TryGetFaction(EntityUid actor, out string faction)
    {
        faction = string.Empty;
        if (!TryGetIdentity(actor, out var mind, out var job)) return false;
        if (TryComp<ActorComponent>(actor, out var session) &&
            _campaignIdentity.TryGetActor(session.PlayerSession, actor, out var campaignMind, out var campaignFaction) && campaignMind == mind)
        {
            if (campaignFaction is not (SWGlobalWarFaction.Empire or SWGlobalWarFaction.Republic)) return false;
            faction = campaignFaction == SWGlobalWarFaction.Empire ? "EmpireFaction" : "RepublicFaction";
            return true;
        }
        // Ghost-spawned reinforcements take their job from the server spawner, not the equipment or a display component.
        if (TryComp<SWHolocommGhostIdentityComponent>(actor, out var ghost) && ghost.Mind == mind &&
            !_jobs.MindTryGetJobId(mind, out _) && _config != null)
        {
            string? found = null;
            foreach (var id in _config.FactionChannels.Keys)
            {
                if (!ProtoMan.TryIndex<EntityPrototype>(id, out var candidate) ||
                    !candidate.TryComp<SWFactionComponent>(out var factionData, EntityManager.ComponentFactory) ||
                    !factionData.RelatedJobs.Contains(job)) continue;
                if (found != null) return false;
                found = id;
            }
            if (found == null) return false;
            faction = found;
            return true;
        }
        if (!TryComp<SWFactionMemberComponent>(actor, out var member) ||
            !ProtoMan.TryIndex<EntityPrototype>(member.Faction, out var proto) ||
            !proto.TryComp<SWFactionComponent>(out var data, EntityManager.ComponentFactory) || !data.RelatedJobs.Contains(job))
            return false;
        faction = member.Faction;
        return true;
    }

    private bool IsCommander(EntityUid actor) => TryGetDevice(actor, out var device) &&
        TryGetFaction(actor, out var faction) && TryGetIdentity(actor, out var mind, out var job) && _jobs.MindTryGetJobId(mind, out _) &&
        Comp<SWHolocommComponent>(device) is var config && config.CommandJobs.Contains(job) && config.FactionChannels.ContainsKey(faction);

    private bool CanRotate(EntityUid actor, SWHolocommComponent device) =>
        TryGetFaction(actor, out var faction) && device.FactionChannels.ContainsKey(faction) &&
        TryGetIdentity(actor, out var mind, out var job) && _jobs.MindTryGetJobId(mind, out _) && device.RotationJobs.Contains(job);

    private int EnsureNumber(EntityUid actor)
    {
        if (_config == null || !TryGetIdentity(actor, out var mind, out _) || !TryGetFaction(actor, out _))
            return 0;
        if (_numbers.TryGetValue(mind, out var existing))
            return existing;
        for (var i = 0; i <= _config.MaxNumber - _config.MinNumber; i++)
        {
            var number = _random.Next(_config.MinNumber, _config.MaxNumber + 1);
            if (_numberOwners.ContainsKey(number))
                continue;
            _numbers.Add(mind, number);
            _numberOwners.Add(number, mind);
            return number;
        }
        return 0;
    }

    private bool TryGetSubscriber(int number, out EntityUid actor)
    {
        actor = default;
        if (!_numberOwners.TryGetValue(number, out var mind) || !TryComp<MindComponent>(mind, out var data) ||
            data.OwnedEntity is not { } body || !TryGetIdentity(body, out var actual, out _) || actual != mind ||
            !TryGetDevice(body, out _))
            return false;
        actor = body;
        return true;
    }

    private IEnumerable<EntityUid> FactionSubscribers(string faction, bool passive = false)
    {
        foreach (var (_, mind) in _numberOwners)
            if (TryComp<MindComponent>(mind, out var data) && data.OwnedEntity is { } body &&
                (passive ? TryGetReceivingDevice(body, out _) : TryGetDevice(body, out _)) &&
                TryGetFaction(body, out var actual) && actual == faction)
                yield return body;
    }

    private void OnOpenAction(Entity<SWHolocommComponent> ent, ref SWHolocommOpenActionEvent args)
    {
        if (!TryGetDevice(args.Performer, out var device) || device != ent.Owner)
            return;
        args.Handled = true;
        PushState(args.Performer, open: true);
    }

    private void OnOpenAttempt(Entity<SWHolocommComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (!TryGetDevice(args.User, out var device) || device != ent.Owner)
            args.Cancel();
    }

    private void OnOpened(Entity<SWHolocommComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (!Equals(args.UiKey, SWHolocommUiKey.Key))
            return;
        if (!TryGetDevice(args.Actor, out var device) || device != ent.Owner)
            _ui.CloseUi(ent.Owner, SWHolocommUiKey.Key, args.Actor);
        else
            PushState(args.Actor);
    }

    private void OnRequest(Entity<SWHolocommComponent> ent, ref SWHolocommRequest args)
    {
        var actor = args.Actor;
        if (args.Channel == null || args.Channel.Length > 128)
            return;
        if (!TryGetDevice(actor, out var device) || device != ent.Owner || !_ui.IsUiOpen(device, SWHolocommUiKey.Key, actor))
            return;
        if (args.Op == SWHolocommOp.Refresh)
        {
            if (_nextRefresh.TryGetValue(actor, out var refresh) && _callTime.CurTime < refresh)
                return;
            _nextRefresh[actor] = _callTime.CurTime + TimeSpan.FromSeconds(ent.Comp.RequestDelay);
            PushState(actor);
            return;
        }
        var requestKey = (actor, args.Op);
        if (_nextRequest.TryGetValue(requestKey, out var next) && _callTime.CurTime < next)
            return;
        _nextRequest[requestKey] = _callTime.CurTime + TimeSpan.FromSeconds(ent.Comp.RequestDelay);
        var notice = string.Empty;
        SWHolocommConfirmation? confirmation = null;
        switch (args.Op)
        {
            case SWHolocommOp.Tune:
                if (ent.Comp.Presets.TryGetValue(args.Channel, out var previous) && args.Number >= ent.Comp.MinFrequency && args.Number <= ent.Comp.MaxFrequency)
                {
                    ent.Comp.Presets[args.Channel] = args.Number;
                    confirmation = new SWHolocommConfirmation(SWHolocommOp.Tune, args.Channel, previous, args.Number);
                }
                break;
            case SWHolocommOp.Select:
                if (ent.Comp.Presets.ContainsKey(args.Channel))
                    ent.Comp.Selected = args.Channel;
                break;
            case SWHolocommOp.Rotate:
                if (CanRotate(actor, ent.Comp) && TryGetFaction(actor, out var faction) &&
                    ent.Comp.FactionChannels.TryGetValue(faction, out var allowed) && allowed.Contains(args.Channel) &&
                    _frequencies.TryGetValue(args.Channel, out var old))
                {
                    var proposed = (long) old + args.Number;
                    if (args.ExpectedFrequency != old)
                        notice = Loc.GetString("sw-holocomm-shift-stale");
                    else if (args.Number == 0 || proposed < ent.Comp.MinFrequency || proposed > ent.Comp.MaxFrequency)
                        notice = Loc.GetString("sw-holocomm-shift-invalid");
                    else if (!_usedFrequencies.Add((int) proposed))
                        notice = Loc.GetString("sw-holocomm-shift-unavailable");
                    else
                    {
                        var frequency = (int) proposed;
                        _frequencies[args.Channel] = frequency;
                        ent.Comp.Presets[args.Channel] = frequency;
                        confirmation = new SWHolocommConfirmation(SWHolocommOp.Rotate, args.Channel, old, frequency);
                        var name = ProtoMan.TryIndex<RadioChannelPrototype>(args.Channel, out var channel) ? channel.LocalizedName : args.Channel;
                        notice = Loc.GetString("sw-holocomm-rotated", ("channel", name), ("old", SWHolocommFrequency.Format(old)), ("new", SWHolocommFrequency.Format(frequency)),
                            ("delta", SWHolocommFrequency.FormatShift(args.Number)));
                    }
                }
                break;
            default:
                HandleCall(device, actor, args);
                return;
        }
        QueueHud(actor);
        PushState(actor, notice, confirmation: confirmation);
    }

    private void PushState(EntityUid actor, string notice = "", bool open = false, SWHolocommConfirmation? confirmation = null)
    {
        if (!TryGetDevice(actor, out var device))
            return;
        if (open && !_ui.IsUiOpen(device, SWHolocommUiKey.Key, actor))
            _ui.TryOpenUi(device, SWHolocommUiKey.Key, actor);
        if (!_ui.IsUiOpen(device, SWHolocommUiKey.Key, actor))
            return;
        var config = Comp<SWHolocommComponent>(device);
        var presets = BuildPresets(config, false);
        var commander = IsCommander(actor);
        var contacts = new List<SWHolocommContact>();
        if (commander && TryGetFaction(actor, out var ownFaction))
        {
            foreach (var member in FactionSubscribers(ownFaction))
            {
                if (member == actor || !TryGetIdentity(member, out _, out var job))
                    continue;
                var number = EnsureNumber(member);
                var jobName = ProtoMan.TryIndex(job, out JobPrototype? proto) ? proto.LocalizedName : job.Id;
                if (number != 0)
                    contacts.Add(new SWHolocommContact(Name(member), jobName, number));
            }
        }
        var directory = new List<SWHolocommPreset>();
        if (CanRotate(actor, config) && TryGetFaction(actor, out var directoryFaction) &&
            config.FactionChannels.TryGetValue(directoryFaction, out var factionChannels))
        {
            foreach (var id in factionChannels)
                if (_frequencies.TryGetValue(id.Id, out var current) && ProtoMan.TryIndex(id, out var channel))
                    directory.Add(new SWHolocommPreset(id.Id, channel.LocalizedName, "", current, false));
        }
        var call = GetCallState(actor);
        _ui.ServerSendUiMessage(device, SWHolocommUiKey.Key,
            new SWHolocommState(EnsureNumber(actor), TryGetFaction(actor, out var faction) ? faction : "", presets,
                commander, CanRotate(actor, config), contacts.ToArray(), call.Call, call.Peer, notice, true, directory.ToArray(), confirmation, sessionId: GetCallSessionId(actor)), actor);
    }
}
