using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._SW.Kitchen;

[RegisterComponent]
public sealed partial class SWLegacySharpComponent : Component
{
    [DataField]
    public float ButcherDelayModifier = 1f;

    public readonly Dictionary<EntityUid, DoAfterId> Butchering = new();
}

[Serializable, NetSerializable]
public sealed partial class SWLegacySharpDoAfterEvent : SimpleDoAfterEvent;
