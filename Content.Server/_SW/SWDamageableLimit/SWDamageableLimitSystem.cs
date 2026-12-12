using Content.Shared._SW;
using Content.Shared.Armor;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;

namespace Content.Server._SW.SWDamageableLimit;
public sealed partial class SWDamageableLimitSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageable = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWDamageableLimitComponent, SWAfterAllModifiersAppliedDamageModifyEvent>(OnDamage, after: [typeof(SharedArmorSystem)]);
    }

    private void OnDamage(Entity<SWDamageableLimitComponent> ent, ref SWAfterAllModifiersAppliedDamageModifyEvent args)
    {
        if (!TryComp<MobThresholdsComponent>(ent, out var comp))
        {
            return;
        }

        if (!TryComp<DamageableComponent>(ent, out var damageable))
        {
            return;
        }


        FixedPoint2 damageToDeath = 0;

        foreach (var (amount, type) in comp.Thresholds)
        {
            if (type == MobState.Dead)
            {
                damageToDeath = amount;
            }
        }

        var total = args.Damage.GetTotal();
        if (args.Damage.DamageDict.TryGetValue("Structural", out var value1))
        {
            total -= value1;
        }

        var maxDamage = damageToDeath + ent.Comp.TotalDamageToDeadAdd;
        var currentDamage = _damageable.GetAllDamage((ent.Owner, damageable));
        var curDamage = currentDamage.GetTotal();

        if (currentDamage.DamageDict.TryGetValue("Structural", out var value2))
        {
            curDamage -= value2;
        }

        var newDamageTotal = total + curDamage;

        if (newDamageTotal > maxDamage)
        {
            if (total >= 1f)
            {
                FixedPoint2 modifier = (maxDamage - curDamage) / total;
                args.Damage = args.Damage * modifier;
            }
            else
            {
                args.Damage = args.Damage * 0.0f;
            }
        }
    }
}
