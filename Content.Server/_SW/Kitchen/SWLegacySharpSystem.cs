using System.Linq;
using Content.Shared._SW.Kitchen;
using Content.Shared.Administration.Logs;
using Content.Shared.Body;
using Content.Shared.Database;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Gibbing;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Kitchen;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Server.Containers;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._SW.Kitchen;

public sealed partial class SWLegacySharpSystem : EntitySystem
{
    [Dependency] private SharedKitchenSpikeSystem _butcher = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private ContainerSystem _containers = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private GibbingSystem _gib = default!;
    [Dependency] private SharedDestructibleSystem _destructible = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ISharedAdminLogManager _logger = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<SWLegacySharpComponent, AfterInteractEvent>(OnInteract, before: [typeof(IngestionSystem)]);
        SubscribeLocalEvent<SWLegacySharpComponent, SWLegacySharpDoAfterEvent>(OnFinish);
        SubscribeLocalEvent<SWLegacySharpComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ButcherableComponent, GetVerbsEvent<InteractionVerb>>(OnVerb);
    }

    private void OnInteract(Entity<SWLegacySharpComponent> knife, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;
        args.Handled = TryStart(knife, target, args.User);
    }

    private bool TryStart(Entity<SWLegacySharpComponent> knife, EntityUid target, EntityUid user)
    {
        if (TerminatingOrDeleted(target) || EntityManager.IsQueuedForDeletion(target) ||
            (TryComp<MobStateComponent>(target, out var state) && !_mobs.IsDead(target, state)))
            return false;
        if (!_butcher.TryGetLegacyButchering(target, user, out var delay, out var wrongTool))
        {
            if (wrongTool)
                _popup.PopupEntity(Loc.GetString("butcherable-different-tool", ("target", target)), knife, user);
            return false;
        }
        if (knife.Comp.Butchering.ContainsKey(target))
            return false;

        var args = new DoAfterArgs(EntityManager, user, knife.Comp.ButcherDelayModifier * delay,
            new SWLegacySharpDoAfterEvent(), knife, target: target, used: knife)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = user != knife.Owner,
        };
        if (!_doAfter.TryStartDoAfter(args, out var id))
            return false;
        // Instant do-afters complete synchronously and never enter the active set.
        if (_doAfter.IsRunning(id))
            knife.Comp.Butchering[target] = id.Value;
        return true;
    }

    private void OnVerb(Entity<ButcherableComponent> target, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } held ||
            !HasComp<SWLegacySharpComponent>(held) || _containers.IsEntityInContainer(target) ||
            (TryComp<MobStateComponent>(target, out var state) && !_mobs.IsDead(target, state)) ||
            !_butcher.TryGetLegacyButchering(target, args.User, out _, out _))
            return;

        var user = args.User;
        var victim = target.Owner;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("butcherable-verb-name"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/cutlery.svg.192dpi.png")),
            Act = () =>
            {
                if (TryComp<SWLegacySharpComponent>(held, out var sharp))
                    TryStart((held, sharp), victim, user);
            },
        });
    }

    private void OnShutdown(Entity<SWLegacySharpComponent> knife, ref ComponentShutdown args)
    {
        foreach (var id in knife.Comp.Butchering.Values.ToArray())
            _doAfter.Cancel(id);
        knife.Comp.Butchering.Clear();
    }

    private void OnFinish(Entity<SWLegacySharpComponent> knife, ref SWLegacySharpDoAfterEvent args)
    {
        if (args.Target is not { } target)
            return;
        knife.Comp.Butchering.Remove(target);
        if (args.Cancelled || args.Handled || TerminatingOrDeleted(target) || EntityManager.IsQueuedForDeletion(target) ||
            (TryComp<MobStateComponent>(target, out var state) && !_mobs.IsDead(target, state)) ||
            !_butcher.TryGetLegacyButchering(target, args.User, out _, out _) ||
            !_destructible.CanDestroy(target))
            return;
        var spawns = _butcher.GetLegacyButcherSpawns(target, _random);
        if (spawns == null)
            return;
        var coords = _transform.GetMapCoordinates(target);
        EntityUid popupEnt = target;
        if (_containers.TryGetContainingContainer(target, out var container))
        {
            foreach (var proto in spawns)
                popupEnt = SpawnInContainerOrDrop(proto, container.Owner, container.ID);
        }
        else
        {
            foreach (var proto in spawns)
                popupEnt = Spawn(proto, coords.Offset(_random.NextVector2(0.25f)));
        }
        var popupType = HasComp<MobStateComponent>(target) ? PopupType.LargeCaution : PopupType.Small;
        _popup.PopupEntity(Loc.GetString("butcherable-knife-butchered-success", ("target", target),
            ("knife", Identity.Entity(knife, EntityManager))), popupEnt, args.User, popupType);

        if (HasComp<BodyComponent>(target))
            _gib.Gib(target);
        else
            _destructible.DestroyEntity(target);
        _logger.Add(LogType.Gib, $"{ToPrettyString(args.User):user} has butchered {ToPrettyString(target):target} with {ToPrettyString(knife):knife}");
        args.Handled = true;
    }
}
