using Content.Server._SW.Holocomm;
using System.Numerics;
using Content.Server._SW.TaskSystem.PairedObjective;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Shared._SW.TaskSystem;
using Content.Shared.Chat;
using Content.Shared.Destructible;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Content.Shared.Speech;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._SW.TaskSystem.RadioMissions;

public sealed partial class SWRadioMissionSystem : EntitySystem
{
    [Dependency] private SWHolocommSystem _holocomm = default!;
    [Dependency] private ServerGameTicker _ticker = default!;
    [Dependency] private SWFactionGameruleSystem _factions = default!;
    [Dependency] private SWTasksGameRuleSystem _tasks = default!;
    [Dependency] private SWPairedObjectiveSystem _paired = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedRadioDeviceSystem _microphone = default!;
    [Dependency] private SharedRadioSystem _radio = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWRadioMissionComponent, SWTaskCheckRequirementsEvent>(OnCheck);
        SubscribeLocalEvent<SWRadioMissionComponent, SWTaskInitEvent>(OnInit);
        SubscribeLocalEvent<SWRadioMissionComponent, SWGetProgressEvent>(OnProgress);
        SubscribeLocalEvent<SWRadioMissionComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SWRadioMissionDeviceComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<SWRadioMissionDeviceComponent, DestructionEventArgs>(OnDestroyed);
        SubscribeLocalEvent<SWRadioMissionDeviceComponent, ListenAttemptEvent>(OnListenAttempt);
    }

    private EntityUid? FindPrototype(string proto)
    {
        var query = EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var meta, out var xform))
        {
            if (meta.EntityPrototype?.ID == proto && xform.MapID == _ticker.DefaultMap &&
                xform.GridUid != null && xform.ParentUid == xform.GridUid && !_containers.IsEntityInContainer(uid))
                return uid;
        }
        return null;
    }

    private EntityUid? FindConsole(string faction)
    {
        var query = EntityQueryEnumerator<TaskConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var console, out var xform))
        {
            if (console.Faction == faction && xform.MapID == _ticker.DefaultMap && xform.GridUid != null &&
                xform.ParentUid == xform.GridUid && !_containers.IsEntityInContainer(uid))
                return uid;
        }
        return null;
    }

    private bool ValidHiddenCountertask(SWHiddenRadioCountertask counter, string owner)
    {
        return !string.IsNullOrEmpty(counter.Faction) && counter.Faction != owner &&
               ProtoMan.TryIndex(counter.Task, out var prototype) && prototype.Components.ContainsKey("SWTask") &&
               _factions.GetFactionEntity(counter.Faction) is { } faction &&
               HasComp<SWTaskContainerComponent>(faction.Owner);
    }

    private static bool ValidSettings(SWRadioMissionComponent mission)
    {
        return float.IsFinite(mission.Distance) && mission.Distance > 0 && mission.Duration > TimeSpan.Zero &&
               (mission.Broadcasts.Count == 0 ||
                (mission.BroadcastChannel != null && mission.BroadcastInterval is { } interval && interval > TimeSpan.Zero));
    }

    private void OnCheck(Entity<SWRadioMissionComponent> ent, ref SWTaskCheckRequirementsEvent args)
    {
        if (!TryComp<SWTaskComponent>(ent, out var task) || _ticker.DefaultMap == MapId.Nullspace ||
            FindConsole(task.OwningFaction) == null || FindPrototype(ent.Comp.Target.Id) == null ||
            !ValidSettings(ent.Comp) ||
            (ent.Comp.HiddenCountertask is { } counter && !ValidHiddenCountertask(counter, task.OwningFaction)))
            args.Cancel();
    }
    private void OnInit(Entity<SWRadioMissionComponent> ent, ref SWTaskInitEvent args)
    {
        if (ent.Comp.MissionInitialized || !ValidSettings(ent.Comp))
            return;
        var console = TryComp<SWTaskComponent>(ent, out var task) ? FindConsole(task.OwningFaction) : null;
        var target = FindPrototype(ent.Comp.Target.Id);
        if (console == null || target == null)
            return;
        ent.Comp.MissionInitialized = true;
        ent.Comp.TargetEntity = target;
        var device = Spawn(ent.Comp.Portable, Transform(console.Value).Coordinates);
        var link = EnsureComp<SWRadioMissionDeviceComponent>(device);
        link.Task = ent.Owner;
        ent.Comp.Device = device;
    }

    private bool IsLive(EntityUid uid, SWRadioMissionComponent mission)
    {
        if (_ticker.RunLevel != GameRunLevel.InRound || !mission.MissionInitialized || mission.Resolved ||
            TerminatingOrDeleted(uid) || !TryComp<SWTaskComponent>(uid, out var task) ||
            _factions.GetFactionEntity(task.OwningFaction) is not { } faction ||
            !TryComp<SWTaskContainerComponent>(faction.Owner, out var container))
            return false;
        return container.CurrentTasks.Exists(t => t.Owner == uid);
    }

    private bool ValidPosition(EntityUid device, SWRadioMissionComponent mission)
    {
        if (mission.TargetEntity is not { } target || TerminatingOrDeleted(target) ||
            TerminatingOrDeleted(device) || _containers.IsEntityInContainer(device) ||
            _containers.IsEntityInContainer(target))
            return false;
        var d = Transform(device);
        var t = Transform(target);
        return d.MapID == _ticker.DefaultMap && t.MapID == d.MapID && d.GridUid is { } grid &&
               t.GridUid == grid && d.ParentUid == grid && t.ParentUid == grid && d.Anchored &&
               Vector2.DistanceSquared(_transform.GetWorldPosition(device), _transform.GetWorldPosition(target)) <=
               mission.Distance * mission.Distance;
    }

    private void OnUse(Entity<SWRadioMissionDeviceComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || ent.Comp.Installed)
            return;
        args.Handled = true;
        if (ent.Comp.Task is not { } uid || !TryComp<SWRadioMissionComponent>(uid, out var mission) ||
            mission.Device != ent.Owner || !IsLive(uid, mission) ||
            !_hands.TryGetActiveItem(args.User, out var held) || held != ent.Owner ||
            !TryComp<SWTaskComponent>(uid, out var task) || !TryComp<SWFactionMemberComponent>(args.User, out var member) || member.Faction != task.OwningFaction)
        {
            _popup.PopupEntity(Loc.GetString("sw-radio-mission-invalid-user"), args.User, args.User);
            return;
        }
        Advance(uid, mission);
        if (!IsLive(uid, mission))
            return;
        var user = Transform(args.User);
        if (user.MapID != _ticker.DefaultMap || user.GridUid is not { } grid || user.ParentUid != grid ||
            mission.TargetEntity is not { } target || TerminatingOrDeleted(target) ||
            Transform(target).GridUid != grid || Transform(target).MapID != user.MapID ||
            Vector2.DistanceSquared(_transform.GetWorldPosition(args.User), _transform.GetWorldPosition(target)) > mission.Distance * mission.Distance)
        {
            _popup.PopupEntity(Loc.GetString("sw-radio-mission-invalid-place"), args.User, args.User);
            return;
        }
        var coords = _transform.ToCoordinates(grid, _transform.GetMapCoordinates(args.User));
        if (!TryComp<MapGridComponent>(grid, out var gridComp) || _maps.GetTileRef(grid, gridComp, coords).Tile.IsEmpty)
        {
            _popup.PopupEntity(Loc.GetString("sw-radio-mission-invalid-place"), args.User, args.User);
            return;
        }
        var installed = Spawn(mission.Installed, coords);
        if (!ValidPosition(installed, mission))
        {
            QueueDel(installed);
            _popup.PopupEntity(Loc.GetString("sw-radio-mission-invalid-place"), args.User, args.User);
            return;
        }
        var link = EnsureComp<SWRadioMissionDeviceComponent>(installed);
        link.Task = uid;
        link.Installed = true;
        mission.Device = installed;
        QueueDel(ent.Owner);
        _popup.PopupEntity(Loc.GetString("sw-radio-mission-installed"), args.User, args.User);
        Advance(uid, mission);
    }

    private void OnDestroyed(Entity<SWRadioMissionDeviceComponent> ent, ref DestructionEventArgs args)
    {
        if (ent.Comp.Task is not { } uid || !TryComp<SWRadioMissionComponent>(uid, out var mission) ||
            mission.Device != ent.Owner || !IsLive(uid, mission))
            return;
        Advance(uid, mission);
        if (!IsLive(uid, mission))
            return;
        Resolve(uid, mission, false, true);
    }

    private void OnListenAttempt(Entity<SWRadioMissionDeviceComponent> ent, ref ListenAttemptEvent args)
    {
        if (!ent.Comp.Installed || ent.Comp.Task is not { } uid ||
            !TryComp<SWRadioMissionComponent>(uid, out var mission) || !IsLive(uid, mission) ||
            mission.Device != ent.Owner || mission.Started == null || !ValidPosition(ent.Owner, mission) ||
            !HasComp<MobStateComponent>(args.Source))
            args.Cancel();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<SWRadioMissionComponent>();
        while (query.MoveNext(out var uid, out var mission))
        {
            if (TryComp<SWPairedObjectiveComponent>(uid, out var paired) && paired.Resolved)
            {
                mission.Resolved = true;
                mission.Won = paired.Won;
            }
            if (IsLive(uid, mission))
                Advance(uid, mission);
            else
                SetMicrophone(mission, false);
        }
    }

    private void Advance(EntityUid uid, SWRadioMissionComponent mission)
    {
        if (!IsLive(uid, mission) || !TryComp<SWTaskComponent>(uid, out var task))
            return;
        var now = _timing.CurTime;
        var valid = mission.Device is { } device && TryComp<SWRadioMissionDeviceComponent>(device, out var link) &&
                    link.Installed && ValidPosition(device, mission);
        if (!valid)
        {
            mission.Started = null;
            SetMicrophone(mission, false);
        }
        else
        {
            mission.Started ??= now;
            if (mission.Started.Value + mission.Duration <= now &&
                (task.TimeOfBlocking == null || mission.Started.Value + mission.Duration <= task.TimeOfBlocking))
            {
                Resolve(uid, mission, true, false);
                return;
            }
        }
        if (task.TimeOfBlocking is { } deadline && now >= deadline)
        {
            Resolve(uid, mission, false, false);
            return;
        }
        if (!valid)
            return;
        SetMicrophone(mission, true);
        if (mission.Broadcasts.Count > 0 && mission.BroadcastChannel is { } channel && mission.BroadcastInterval is { } interval && interval > TimeSpan.Zero && now >= mission.NextBroadcast && mission.Device is { } source)
        {
            mission.NextBroadcast = now + interval;
            var message = Loc.GetString(_random.Pick(mission.Broadcasts));
            _holocomm.SendSystemMessage(source, message, channel, source);
            _chat.TrySendInGameICMessage(source, message.TrimEnd('!', '.', '?') + "!!", InGameICChatType.Speak, false, checkRadioPrefix: false, ignoreActionBlocker: true);
        }
    }

    private void SetMicrophone(SWRadioMissionComponent mission, bool enabled)
    {
        if (mission.Device is { } device && TryComp<RadioMicrophoneComponent>(device, out var mic) && mission.MicrophoneOn != enabled)
        {
            _microphone.SetMicrophoneEnabled((device, mic), null, enabled, true);
            mission.MicrophoneOn = enabled;
        }
    }

    private void Resolve(EntityUid uid, SWRadioMissionComponent mission, bool won, bool destroyed)
    {
        if (!IsLive(uid, mission))
            return;
        if (HasComp<SWPairedObjectiveComponent>(uid) && !_paired.ResolveObjective(uid, won))
            return;
        mission.Resolved = true;
        mission.Won = won;
        SetMicrophone(mission, false);
        if (!HasComp<SWPairedObjectiveComponent>(uid) && TryComp<SWTaskComponent>(uid, out var task))
        {
            task.Completeness = won ? 1 : 0;
            if (won)
            {
                RaiseLocalEvent(uid, new SWOnTaskCompleteEvent());
            }
            else if (destroyed && mission.HiddenCountertask is { } countertask &&
                     ValidHiddenCountertask(countertask, task.OwningFaction))
            {
                var counter = _tasks.AddTask(countertask.Faction, countertask.Task.Id);
                if (counter is { } completed)
                {
                    completed.Comp.Completeness = 1;
                    RaiseLocalEvent(completed.Owner, new SWOnTaskCompleteEvent());
                }
            }
        }
    }

    /// <summary>Returns public broadcast status only for an open radio mission's counterpart.</summary>
    public string? GetCounterpartBroadcastStatus(EntityUid counterpart)
    {
        if (!TryComp<SWPairedObjectiveCounterpartComponent>(counterpart, out var link) ||
            TerminatingOrDeleted(link.Source) ||
            !TryComp<SWPairedObjectiveComponent>(link.Source, out var paired) ||
            !TryComp<SWRadioMissionComponent>(link.Source, out var mission) ||
            paired.Counterpart?.Owner != counterpart)
            return null;

        if (IsLive(link.Source, mission))
            Advance(link.Source, mission);

        if (paired.Resolved)
            return Loc.GetString(paired.Won ? "sw-radio-mission-counterpart-lost" : "sw-radio-mission-counterpart-won");

        if (!IsLive(link.Source, mission) || mission.Started is not { } started)
            return Loc.GetString("sw-radio-mission-counterpart-waiting");

        var seconds = (int) Math.Ceiling(Math.Max(0, (started + mission.Duration - _timing.CurTime).TotalSeconds));
        var remaining = $"{seconds / 60:00}:{seconds % 60:00}";
        return Loc.GetString("sw-radio-mission-counterpart-active", ("time", remaining));
    }

    private void OnProgress(Entity<SWRadioMissionComponent> ent, ref SWGetProgressEvent args)
    {
        if (IsLive(ent.Owner, ent.Comp))
            Advance(ent.Owner, ent.Comp);
        args.Progress = ent.Comp.Won ? 1 : 0;
        if (!ent.Comp.Resolved && ent.Comp.Started is { } started && ent.Comp.Duration > TimeSpan.Zero)
            args.Progress = Math.Clamp(Math.Floor((_timing.CurTime - started).TotalSeconds / ent.Comp.Duration.TotalSeconds * 100), 0, 99) / 100;
        args.Handled = true;
    }

    private void OnShutdown(Entity<SWRadioMissionComponent> ent, ref ComponentShutdown args)
    {
        SetMicrophone(ent.Comp, false);
        if (ent.Comp.Device is { } device && !TerminatingOrDeleted(device))
            QueueDel(device);
    }
}
