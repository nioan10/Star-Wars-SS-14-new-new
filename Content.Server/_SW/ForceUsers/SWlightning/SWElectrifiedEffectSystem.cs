using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using System;

namespace Content.Server._SW;

public sealed class SWElectrifiedEffectSystem : EntitySystem
{
    public void AddElectrifiedEffect(EntityUid target, float duration)
    {
        // Remove the old effect, if present
        if (TryComp<SWElectrifiedEffectComponent>(target, out var oldComp) && oldComp.EffectEntity.IsValid())
        {
            Del(oldComp.EffectEntity);
            RemComp<SWElectrifiedEffectComponent>(target);
        }

        var transform = Comp<TransformComponent>(target);
        var effect = Spawn("EffectElectrified", transform.Coordinates);

        // Attach the effect to the target
        var effectTransform = Comp<TransformComponent>(effect);
        effectTransform.AttachParent(target);

        // Adding a tracking component
        var comp = EnsureComp<SWElectrifiedEffectComponent>(target);
        comp.EffectEntity = effect;

        // Remove the effect after a specified time
        Timer.Spawn(TimeSpan.FromSeconds(duration), () =>
        {
            if (TryComp<SWElectrifiedEffectComponent>(target, out var c) && c.EffectEntity.IsValid())
            {
                Del(c.EffectEntity);
                RemComp<SWElectrifiedEffectComponent>(target);
            }
        });
    }
}

[RegisterComponent]
public sealed partial class SWElectrifiedEffectComponent : Component
{
    public EntityUid EffectEntity;
}
