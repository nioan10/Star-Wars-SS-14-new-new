using Content.Shared.Maps;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.GameTicking.Prototypes;

/// <summary>
///     A round-start setup preset, such as which antagonists to spawn.
/// </summary>
[Prototype]
public sealed partial class GamePresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public string[] Alias = Array.Empty<string>();

    [DataField("name")]
    public string ModeTitle = "????";

    [DataField]
    public string Description = string.Empty;

    [DataField("swDisallowedSpecies")]
    public HashSet<ProtoId<SpeciesPrototype>> SWDisallowedSpecies = new();

    [DataField]
    public bool ShowInVote;

    [DataField]
    public int? MinPlayers;

    [DataField]
    public int? MaxPlayers;

    [DataField]
    public IReadOnlyList<EntProtoId> Rules { get; private set; } = Array.Empty<EntProtoId>();

    /// <summary>
    /// If specified, the gamemode will only be run with these maps.
    /// If none are elligible, the global fallback will be used.
    /// </summary>
    [DataField("supportedMaps")]
    public ProtoId<GameMapPoolPrototype>? MapPool;
}
