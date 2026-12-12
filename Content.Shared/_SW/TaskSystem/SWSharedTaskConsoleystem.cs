using Content.Shared.Access.Systems;
using Content.Shared.Ghost.Components;
using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Shared._SW.TaskSystem;

[Virtual]
public partial class SWSharedTaskConsoleystem : EntitySystem
{
    [Dependency] private AccessReaderSystem _accessReaderSystem = default!;
    [Dependency] private IComponentFactory _componentFactory = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TaskConsoleComponent, ActivatableUIOpenAttemptEvent>(OnOpen);
        if (_net.IsServer)
            SubscribeLocalEvent<TaskConsoleComponent, BoundUserInterfaceMessageAttempt>(OnBoundUiOpenAttempt);
    }

    protected void OnOpen(Entity<TaskConsoleComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled)
        {
            return;
        }
        if (CanView(args.User, ent))
        {
            return;
        }

        args.Cancel();
        if (!args.Silent)
        {
            _popup.PopupClient(Loc.GetString("sw-task-console-officers-only"), ent, args.User);
        }
    }

    private void OnBoundUiOpenAttempt(Entity<TaskConsoleComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.Cancelled || args.UiKey is not TaskConsoleUiKey.Key || args.Message is not OpenBoundInterfaceMessage)
            return;

        // Client requests always come from an attached player. Internal code can open a UI for an unattached entity.
        if (HasComp<ActorComponent>(args.Actor) && !CanView(args.Actor, ent))
            args.Cancel();
    }

    private bool CanView(EntityUid user, Entity<TaskConsoleComponent> console)
    {
        return HasOrdinaryAccess(user, console) || CanAdminGhostView(user, console);
    }

    public bool HasOrdinaryAccess(EntityUid user, Entity<TaskConsoleComponent> console)
    {
        return !HasComp<GhostComponent>(user) && _accessReaderSystem.IsAllowed(user, console);
    }

    // The client only predicts the interaction; the server decides from its own session state.
    private bool CanAdminGhostView(EntityUid user, Entity<TaskConsoleComponent> console)
    {
        if (!TryComp<GhostComponent>(user, out var ghost) || !ghost.CanGhostInteract)
            return false;

        if (_net.IsClient)
            return true;

        var ev = new SWTaskConsoleAdminGhostAccessEvent(user);
        RaiseLocalEvent(console.Owner, ref ev);
        return ev.Allowed;
    }

    /// <summary>
    /// Checks whether the user meets the console faction's officer requirements.
    /// Ranks are read from the faction prototype because clients never get the faction entity.
    /// </summary>
    public bool IsOfficer(EntityUid user, Entity<TaskConsoleComponent> console)
    {
        if (!TryComp<SWFactionMemberComponent>(user, out var member) || member.Faction != console.Comp.Faction)
        {
            return false;
        }

        if (member.IsLeader)
        {
            return true;
        }

        if (member.Job == null)
        {
            return false;
        }

        if (console.Comp.LeaderJobs.Contains(member.Job))
        {
            return true;
        }

        return _prototypeManager.TryIndex<EntityPrototype>(console.Comp.Faction, out var factionProto)
            && factionProto.TryGetComponent<SWFactionComponent>(out var faction, _componentFactory)
            && faction.CommandRanks.TryGetValue(member.Job, out var rank)
            && rank >= console.Comp.MinOfficerRank;
    }
}

[ByRefEvent]
public struct SWTaskConsoleAdminGhostAccessEvent(EntityUid user)
{
    public EntityUid User = user;
    public bool Allowed;
}
