using Content.Shared._SW.Economy;
using Content.Shared._SW.TaskSystem;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client._SW.Economy;

/// <summary>
/// Applies spire sprite layers and glow from the networked component state.
/// Faction suffix/color come from the faction prototype (SWFactionComponent),
/// not from code dictionaries (lead review).
/// </summary>
public sealed partial class SWFactionSpireVisualSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedPointLightSystem _pointLight = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IComponentFactory _componentFactory = default!;

    private const string NeutralSuffix = "none";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SWFactionSpireComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SWFactionSpireComponent, AfterAutoHandleStateEvent>(OnAfterState);
    }

    private void OnStartup(Entity<SWFactionSpireComponent> ent, ref ComponentStartup args)
    {
        Apply(ent);
    }

    private void OnAfterState(Entity<SWFactionSpireComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        Apply(ent);
    }

    private void Apply(Entity<SWFactionSpireComponent> ent)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        var comp = ent.Comp;
        var entity = new Entity<SpriteComponent?>(ent.Owner, sprite);

        var ownerSuffix = NeutralSuffix;
        var ownerColor = Color.White;
        if (TryGetFactionVisuals(comp.OwnerFaction, out var suffix, out var color))
        {
            ownerSuffix = suffix;
            ownerColor = color;
        }

        var glitchSuffix = ownerSuffix;
        var glowColor = ownerColor;
        if (comp.IsCapturing && TryGetFactionVisuals(comp.CapturingFaction, out var capSuffix, out var capColor))
        {
            glitchSuffix = capSuffix;
            glowColor = capColor;
        }

        _sprite.LayerSetRsiState(entity, 0, "spire_active");
        _sprite.LayerSetRsiState(entity, 1, $"screen_{ownerSuffix}");
        _sprite.LayerSetRsiState(entity, 2, $"glitch_{glitchSuffix}");
        _sprite.LayerSetVisible(entity, 2, comp.IsCapturing);
        _sprite.LayerSetVisible(entity, 3, comp.BeamActive);

        if (TryComp<PointLightComponent>(ent, out var light))
        {
            _pointLight.SetColor(ent.Owner, glowColor, light);
        }
    }

    private bool TryGetFactionVisuals(string factionId, out string suffix, out Color color)
    {
        suffix = NeutralSuffix;
        color = Color.White;

        if (factionId == string.Empty)
            return false;

        if (_prototype.TryIndex<EntityPrototype>(factionId, out var proto) &&
            proto.TryGetComponent<SWFactionComponent>(out var faction, _componentFactory))
        {
            suffix = faction.SpireScreenSuffix;
            color = faction.SpireGlowColor;
            return true;
        }

        return false;
    }
}
