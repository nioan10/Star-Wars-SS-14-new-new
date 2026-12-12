using Content.Client.IconSmoothing;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Client._SW.IconSmoothing;

/// <summary>Preserves the north/south/east/west bit order of legacy cardinal RSI states.</summary>
public sealed partial class SWLegacyCardinalSpriteSmoothing : ISpriteSmoothState
{
    public bool RotateAdjacentKeys => false;

    [DataField(required: true)] public string Base { get; set; } = default!;
    [DataField(required: true)] public HashSet<string> Mask { get; set; } = default!;
    [DataField] public string LayerKey { get; set; } = "direction";
    [DataField] public int? Index { get; set; }
    [DataField] public ProtoId<ShaderPrototype>? Shader { get; set; }

    public void InitializeStates(Entity<SpriteComponent> entity, SpriteSystem sprite)
    {
        sprite.LayerMapSet(entity.AsNullable(), LayerKey, sprite.AddRsiLayer(entity.AsNullable(), Base + 0, index: Index));
    }

    public IEnumerable<SpriteLayer> EnumerateStates(HashSet<string>?[] layers, Entity<SpriteComponent> entity, SpriteSystem sprite)
    {
        // Current cache order: south, south-east, east, north-east, north, north-west, west, south-west.
        var bits = 0;
        if (layers[0] is { } south && south.Overlaps(Mask)) bits |= 2;
        if (layers[2] is { } east && east.Overlaps(Mask)) bits |= 4;
        if (layers[4] is { } north && north.Overlaps(Mask)) bits |= 1;
        if (layers[6] is { } west && west.Overlaps(Mask)) bits |= 8;
        yield return new SpriteLayer(LayerKey, Base + bits);
    }
}
