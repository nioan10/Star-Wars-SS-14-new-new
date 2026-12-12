using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Robust.Shared.Prototypes;
using Content.Shared.Roles;

namespace Content.Shared.Station;

/// <summary>Allows server systems to prepare a private snapshot for this equip operation.</summary>
[ByRefEvent]
public record struct PrepareStartingGearEvent(EntityUid Entity, IEquipmentLoadout Gear)
{
    public EntityUid? Saber;
}

/// <summary>Places a prepared starting saber after the other equipment has been equipped.</summary>
[ByRefEvent]
public record struct CompleteStartingSaberEvent(EntityUid Saber);

/// <summary>Allows the server to normalize a player loadout before equipment is combined.</summary>
[ByRefEvent]
public record struct PreparePlayerLoadoutEvent(
    ProtoId<RoleLoadoutPrototype> RoleId,
    RoleLoadoutPrototype Role,
    HumanoidCharacterProfile? Profile,
    EntityUid? Entity,
    RoleLoadout? Loadout,
    bool SuppressSaberKit)
{
    public bool AssembleSaberKit;
}

/// <summary>Authorizes the server to assemble the initial saber for this player body.</summary>
[ByRefEvent]
public readonly record struct AuthorizeStartingSaberEvent(EntityUid Entity);
