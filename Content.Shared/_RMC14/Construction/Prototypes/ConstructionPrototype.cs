using Content.Shared._RMC14.Prototypes;
using Robust.Shared.Prototypes;

// ReSharper disable once CheckNamespace
namespace Content.Shared.Construction.Prototypes;

public sealed partial class ConstructionPrototype : IInheritingPrototype, ICMSpecific
{
    [DataField]
    public bool IsCM { get; private set; }
}
