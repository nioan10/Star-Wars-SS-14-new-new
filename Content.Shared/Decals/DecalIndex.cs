using Robust.Shared.Serialization;

namespace Content.Shared.Decals;

[Serializable, NetSerializable]
public readonly record struct DecalIndex(Vector2i Chunk, ushort Id)
{
    /// <summary>Stable draw order for both the in-game overlay and map rendering.</summary>
    public static int CompareDrawOrder(DecalIndex x, Decal xDecal, DecalIndex y, Decal yDecal)
    {
        var z = xDecal.ZIndex.CompareTo(yDecal.ZIndex);
        if (z != 0)
            return z;

        if (xDecal.LegacyOrder.HasValue != yDecal.LegacyOrder.HasValue)
            return xDecal.LegacyOrder.HasValue ? -1 : 1;

        var legacy = Nullable.Compare(xDecal.LegacyOrder, yDecal.LegacyOrder);
        if (legacy != 0)
            return legacy;

        var chunkX = x.Chunk.X.CompareTo(y.Chunk.X);
        if (chunkX != 0)
            return chunkX;
        var chunkY = x.Chunk.Y.CompareTo(y.Chunk.Y);
        return chunkY != 0 ? chunkY : x.Id.CompareTo(y.Id);
    }

    public override string ToString()
    {
        return $"{Chunk.X},{Chunk.Y}:{Id}";
    }
}
