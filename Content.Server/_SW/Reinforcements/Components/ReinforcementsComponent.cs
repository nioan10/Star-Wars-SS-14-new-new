using Robust.Shared.Prototypes;

namespace Content.Server._SW.Reinforcements.Components;

[RegisterComponent]
public sealed partial class ReinforcementsComponent : Component
{
    [DataField("roles")]
    public HashSet<EntProtoId> Channels = new();
}
