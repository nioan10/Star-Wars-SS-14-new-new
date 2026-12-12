using Content.Shared._SW.Economy.Prototypes;
using Content.Shared.Echo.GameTicking.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared.Echo.Shipyard.Prototypes;

[Prototype]
public sealed partial class VesselPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Vessel name.
    /// </summary>
    [DataField("name")] public string Name = string.Empty;

    /// <summary>
    ///     Short description of the vessel.
    /// </summary>
    [DataField("description")] public string Description = string.Empty;

    /// <summary>
    ///     The price of the vessel
    /// </summary>
    [DataField("price", required: true)]
    public Dictionary<ProtoId<SWCurrencyPrototype>, float> Price = default!;

    /// <summary>
    ///     The category of the product. (e.g. Small, Medium, Large, Emergency, Special etc.)
    /// </summary>
    [DataField("category")]
    public string Category = string.Empty;

    /// <summary>
    ///     The group of the product. (e.g. Civilian, Syndicate, Contraband etc.)
    /// </summary>
    [DataField("fraction")]
    public string Fraction = "";

    /// <summary>
    ///     Relative directory path to the given shuttle, i.e. `/Maps/Shuttles/yourshittle.yml`
    /// </summary>
    [DataField("shuttlePath", required: true)]
    public ResPath ShuttlePath;

}
