using Content.Server._SW.TaskSystem.SWAddMoneyOnCompleted;
using Content.Server._SW.TaskSystem.RadioMissions;
using Content.Server.Communications;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Shared._SW.Economy.Prototypes;
using Content.Shared._SW.TaskSystem;
using Content.Shared.Administration;
using Content.Shared.Communications;
using Content.Shared.Ghost.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Content.Server._SW.TaskSystem;
public sealed partial class TaskConsoleSystem : EntitySystem
{
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private SWSharedTaskConsoleystem _sharedConsole = default!;
    [Dependency] private UserInterfaceSystem _uiSystem = default!;
    [Dependency] private SWTasksGameRuleSystem _sWTasks = default!;
    [Dependency] private SWRadioMissionSystem _radioMissions = default!;
    [Dependency] private SWEliminateCultTaskSystem _cultTask = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototype = default!;

    /// <summary>
    /// Task progress has no change event: most tasks compute it on request, so open consoles poll it.
    /// </summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private TimeSpan _nextRefresh;
    private readonly HashSet<(EntityUid Console, EntityUid Actor)> _adminGhostViewers = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TaskConsoleComponent, BoundUIOpenedEvent>(OnOpened);
        SubscribeLocalEvent<TaskConsoleComponent, BoundUIClosedEvent>(OnClosed);
        SubscribeLocalEvent<TaskConsoleComponent, SWTaskConsoleAdminGhostAccessEvent>(OnAdminGhostAccess);
        _admins.OnPermsChanged += OnAdminPermsChanged;
    }

    public override void Shutdown()
    {
        _admins.OnPermsChanged -= OnAdminPermsChanged;
        base.Shutdown();
    }

    private void OnAdminPermsChanged(AdminPermsChangedEventArgs args)
    {
        ValidateAdminGhostViewers();
    }

    private void OnOpened(Entity<TaskConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (HasComp<GhostComponent>(args.Actor) && !_sharedConsole.HasOrdinaryAccess(args.Actor, ent))
        {
            if (!CanAdminGhostView(args.Actor))
            {
                _uiSystem.CloseUi(ent.Owner, TaskConsoleUiKey.Key, args.Actor);
                return;
            }

            _adminGhostViewers.Add((ent.Owner, args.Actor));
        }
        UpdateTaskConsoleInterface(ent.Owner, ent.Comp);
    }

    private void OnClosed(Entity<TaskConsoleComponent> ent, ref BoundUIClosedEvent args)
    {
        if (Equals(args.UiKey, TaskConsoleUiKey.Key))
            _adminGhostViewers.Remove((ent.Owner, args.Actor));
    }

    private void OnAdminGhostAccess(Entity<TaskConsoleComponent> ent, ref SWTaskConsoleAdminGhostAccessEvent args)
    {
        args.Allowed = CanAdminGhostView(args.User);
    }

    private bool CanAdminGhostView(EntityUid user)
    {
        return Prototype(user)?.ID == ServerGameTicker.AdminObserverPrototypeName.Id
            && TryComp<GhostComponent>(user, out var ghost) && ghost.CanGhostInteract
            && TryComp<ActorComponent>(user, out var actor) && actor.PlayerSession.AttachedEntity == user
            && _admins.HasAdminFlag(actor.PlayerSession, AdminFlags.Admin);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        ValidateAdminGhostViewers();

        if (_timing.CurTime < _nextRefresh)
        {
            return;
        }

        _nextRefresh = _timing.CurTime + RefreshInterval;

        var query = EntityQueryEnumerator<TaskConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_uiSystem.IsUiOpen(uid, TaskConsoleUiKey.Key))
            {
                UpdateTaskConsoleInterface(uid, comp);
            }
        }
    }

    private void ValidateAdminGhostViewers()
    {
        // Track subscriptions, not permissions: revalidate even if the ghost component is removed.
        foreach (var (console, actor) in _adminGhostViewers.ToArray())
        {
            if (!TryComp<TaskConsoleComponent>(console, out var component) ||
                !_uiSystem.IsUiOpen(console, TaskConsoleUiKey.Key, actor))
            {
                _adminGhostViewers.Remove((console, actor));
                continue;
            }

            if (_sharedConsole.HasOrdinaryAccess(actor, (console, component)) || CanAdminGhostView(actor))
                continue;

            _adminGhostViewers.Remove((console, actor));
            _uiSystem.CloseUi(console, TaskConsoleUiKey.Key, actor);
        }

    }

    private void UpdateTaskConsoleInterface(EntityUid uid, TaskConsoleComponent comp)
    {
        List<Entity<SWTaskComponent>> list = _sWTasks.GetFactionTasks(comp.Faction);
        List<TaskInfo> listComp = new();
        foreach(var task in list)
        {
            // A task aimed at a person is worth what the target's job is worth, not its base score.
            var score = _sWTasks.GetTaskScore(task);
            var scoreText = score > 0 ? Loc.GetString("sw-task-console-score", ("score", score)) : string.Empty;
            var description = task.Comp.Description;
            var broadcastStatus = _radioMissions.GetCounterpartBroadcastStatus(task.Owner);
            if (broadcastStatus != null)
                description += "\n" + broadcastStatus;
            listComp.Add(new TaskInfo(task.Comp.Name, description, task.Comp.Completeness, GetRewards(task, score), scoreText, broadcastStatus != null));
        }
        if (_cultTask.GetPendingCard(comp.Faction) is { } card)
            listComp.Add(new TaskInfo(card.Name, card.Description, null, new List<string>(), string.Empty));
        var state = new TaskConsoleBounderUserInterfaceState(listComp);

        ValidateAdminGhostViewers();
        _uiSystem.SetUiState(uid, TaskConsoleUiKey.Key, state);
    }

    private List<string> GetRewards(Entity<SWTaskComponent> task, int score)
    {
        var rewards = new List<string>();

        if (TryComp<SWAddMoneyOnCompletedComponent>(task, out var money))
            AddMoneyRewards(rewards, money.Amount, 1);

        if (TryComp<SWAddMoneyBasedOnTargetScoreComponent>(task, out var perScore))
            AddMoneyRewards(rewards, perScore.MoneyPerScore, score);

        return rewards;
    }

    private void AddMoneyRewards(List<string> rewards, Dictionary<ProtoId<SWCurrencyPrototype>, float> money, int times)
    {
        foreach (var (currency, amount) in money)
        {
            var name = Loc.GetString(_prototype.Index(currency).ShortName);
            rewards.Add(Loc.GetString("sw-task-console-reward", ("currency", name), ("amount", amount * times)));
        }
    }
}
