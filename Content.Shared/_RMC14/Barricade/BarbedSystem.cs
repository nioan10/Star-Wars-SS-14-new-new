using Content.Shared._RMC14.Barricade.Components;
using Content.Shared.Climbing.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Network;

namespace Content.Shared._RMC14.Barricade;

public sealed partial class BarbedSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedStackSystem _stacks = default!;
    [Dependency] private SharedToolSystem _toolSystem = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private INetManager _netManager = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BarbedComponent, AttackedEvent>(OnAttacked);
        SubscribeLocalEvent<BarbedComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<BarbedComponent, BarbedDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<BarbedComponent, CutBarbedDoAfterEvent>(WireCutterOnDoAfter);
        SubscribeLocalEvent<BarbedComponent, DoorStateChangedEvent>(OnDoorStateChanged);
        SubscribeLocalEvent<BarbedComponent, AttemptClimbEvent>(OnClimbAttempt);
    }

    private void OnClimbAttempt(Entity<BarbedComponent> barbed, ref AttemptClimbEvent args)
    {
        if (barbed.Comp.IsBarbed)
        {
            args.Cancelled = true;
            _popupSystem.PopupClient(Loc.GetString("barbed-wire-cant-climb"), barbed.Owner, args.User);
        }
    }

    public void OnInteractUsing(EntityUid uid, BarbedComponent component, InteractUsingEvent args)
    {
        if (!component.IsBarbed && HasComp<BarbedWireComponent>(args.Used))
        {
            var doAfterEventArgs = new DoAfterArgs(EntityManager, args.User, component.WireTime, new BarbedDoAfterEvent(), uid, used: args.Used)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                NeedHand = true,
            };
            _popupSystem.PopupClient(Loc.GetString("barbed-wire-slot-wiring"), uid, args.User);
            _doAfterSystem.TryStartDoAfter(doAfterEventArgs);
            return;
        }

        if (component.IsBarbed && HasComp<BarbedWireComponent>(args.Used))
        {
            _popupSystem.PopupClient(Loc.GetString("barbed-wire-slot-insert-full"), uid, args.User);
            return;
        }

        if (component.IsBarbed && TryComp<ToolComponent>(args.Used, out var tool))
        {
            if (_toolSystem.HasQuality(args.Used, component.RemoveQuality, tool))
            {
                _popupSystem.PopupClient(Loc.GetString("barbed-wire-cutting-action-begin"), uid, args.User);
                var wirecutterDoAfterEventArgs = new DoAfterArgs(EntityManager, args.User, component.CutTime, new CutBarbedDoAfterEvent(), uid, used: args.Used)
                {
                    BreakOnMove = true,
                    BreakOnDamage = true,
                    NeedHand = true,
                };
                _doAfterSystem.TryStartDoAfter(wirecutterDoAfterEventArgs);
            }
        }
    }

    private void OnDoAfter(Entity<BarbedComponent> barbed, ref BarbedDoAfterEvent args)
    {
        if (args.Used == null || args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        if (TryComp<StackComponent>(args.Used.Value, out var stackComp))
        {
            _stacks.TryUse(args.Used.Value, 1);
        }

        barbed.Comp.IsBarbed = true;
        Dirty(barbed);

        UpdateAppearance(barbed);

        _popupSystem.PopupClient(Loc.GetString("barbed-wire-slot-insert-success"), barbed.Owner, args.User);
    }

    private void WireCutterOnDoAfter(Entity<BarbedComponent> barbed, ref CutBarbedDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        if (_netManager.IsClient)
            return;

        var coordinates = _transform.GetMoverCoordinates(barbed);
        Spawn(barbed.Comp.Spawn, coordinates);

        barbed.Comp.IsBarbed = false;
        Dirty(barbed);

        UpdateAppearance(barbed);

        _popupSystem.PopupClient(Loc.GetString("barbed-wire-cutting-action-finish"), barbed.Owner, args.User);
    }

    private void OnAttacked(EntityUid uid, BarbedComponent component, AttackedEvent args)
    {
        if (component.IsBarbed)
        {
            _damageableSystem.TryChangeDamage(args.User, component.ThornsDamage);
            _popupSystem.PopupClient(Loc.GetString("barbed-wire-damage"), uid, args.User, PopupType.SmallCaution);
        }
    }

    private void OnDoorStateChanged(Entity<BarbedComponent> barbed, ref DoorStateChangedEvent args)
    {
        UpdateAppearance(barbed);
    }

    private void UpdateAppearance(Entity<BarbedComponent> barbed)
    {
        var open = TryComp(barbed, out DoorComponent? door) && door.State == DoorState.Open;

        var visual = (barbed.Comp.IsBarbed, open) switch
        {
            (true, true) => BarbedWireVisuals.WiredOpen,
            (true, false) => BarbedWireVisuals.WiredClosed,
            _ => BarbedWireVisuals.UnWired,
        };

        _appearance.SetData(barbed, BarbedWireVisualLayers.Wire, visual);
    }
}
