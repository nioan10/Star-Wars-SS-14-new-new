using Content.Server._SW.Force.Components;
using Content.Server.Beam;
using Content.Server.Hands.Systems;
using Content.Server.Popups;
using Content.Server.Store.Systems;
using Content.Shared.Actions;
using Content.Shared.Alert;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Tag;
using Robust.Server.Containers;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._SW.Force.Systems;

public sealed partial class ForceSystem : EntitySystem
{
    [Dependency] private StoreSystem _storeSystem = default!;
    [Dependency] private SharedActionsSystem _action = default!;
    [Dependency] private AlertsSystem _alertsSystem = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private BeamSystem _beam = default!;
    [Dependency] private ContainerSystem _containerSystem = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private HandsSystem _handsSystem = default!;
    [Dependency] private PhysicsSystem _physicsSystem = default!;
    [Dependency] private PopupSystem _popupSystem = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private PullingSystem _pullingSystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ForceComponent, ComponentInit>(OnInitForce);
        SubscribeLocalEvent<DarkForceComponent, ComponentInit>(OnInitDark);
        SubscribeLocalEvent<LightForceComponent, ComponentInit>(OnInitLight);

        InitializeAbilities();
        InitializeMastery();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<InDashingComponent>();
        while (query.MoveNext(out var target, out var comp))
        {
            if (!TryComp(target, out TransformComponent? transformComponent))
                break;

            if (!TryComp<PhysicsComponent>(target, out var physicsComponent))
                break;

            comp.ActiveCooldown -= frameTime;

            if (comp.ActiveCooldown <= 0F)
            {
                _physicsSystem.SetBodyStatus(target, physicsComponent, BodyStatus.OnGround);
                RemComp<InDashingComponent>(target);
            }
        }
    }

    private void OnInitForce(EntityUid uid, ForceComponent comp, ComponentInit args)
    {
        SetupActions(uid, comp.AbilitiesPrototypes);

        if (TryComp<DarkForceComponent>(uid, out var darkForceComponent))
        {
            if (_alertsSystem.IsShowingAlert(uid, darkForceComponent.SithMasteryAlerts[darkForceComponent.Mastery]))
                return;

            _alertsSystem.ShowAlert(uid, darkForceComponent.SithMasteryAlerts[darkForceComponent.Mastery]);
        }

        if (TryComp<LightForceComponent>(uid, out var lightForceComponent))
        {
            if (_alertsSystem.IsShowingAlert(uid, lightForceComponent.JediMasteryAlerts[lightForceComponent.Mastery]))
                return;

            _alertsSystem.ShowAlert(uid, lightForceComponent.JediMasteryAlerts[lightForceComponent.Mastery]);
        }
    }

    #region darkForce

    private void OnInitDark(EntityUid uid, DarkForceComponent comp, ComponentInit args)
    {
        SetupActions(uid, comp.AbilitiesDarkPrototypes);
    }

    #endregion

    #region lightForce

    private void OnInitLight(EntityUid uid, LightForceComponent comp, ComponentInit args)
    {
        SetupActions(uid, comp.AbilitiesLightPrototypes);
    }

    #endregion

    #region Helpers

    private void SetupActions(EntityUid uid, List<string> actionsPrototype)
    {
        if (actionsPrototype.Count <= 0)
            return;

        foreach (var action in actionsPrototype)
        {
            _action.AddAction(uid, action);
        }
    }

    #endregion
}
