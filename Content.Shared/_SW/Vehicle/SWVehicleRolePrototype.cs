using Robust.Shared.Prototypes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Content.Shared._SW.Vehicle;

[Prototype("swVehicleRole")]
public sealed partial class SWVehicleRolePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public LocId LocalizedName = "sw-base-role-name";

    [DataField("components")]
    public ComponentRegistry ComponentsAddToUser { get; private set; } = new();
}
