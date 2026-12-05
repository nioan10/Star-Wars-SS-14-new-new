using Content.Shared.Nutrition.Components;
using Content.Shared.Storage;
using Robust.Shared.Random;

namespace Content.Shared.Kitchen;

public sealed partial class SharedKitchenSpikeSystem
{
    // Read the same remaining yields as the spike; do not keep a second registry.
    public bool TryGetLegacyButchering(EntityUid target, EntityUid user, out float delay, out bool wrongTool)
    {
        delay = 0;
        wrongTool = false;
        if (!TryComp<ButcherableComponent>(target, out var butcher))
            return false;
        wrongTool = butcher.Type != ButcheringType.Knife && target != user;
        delay = butcher.ButcherDelay;
        return !wrongTool;
    }

    public List<string>? GetLegacyButcherSpawns(EntityUid target, IRobustRandom random)
    {
        return TryComp<ButcherableComponent>(target, out var butcher)
            ? EntitySpawnCollection.GetSpawns(butcher.SpawnedEntities, random)
            : null;
    }
}
