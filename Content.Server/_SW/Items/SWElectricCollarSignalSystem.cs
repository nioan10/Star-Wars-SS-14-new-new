using Content.Server._SW;
using Content.Server.Stunnable;
using Content.Shared._SW.Items;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Inventory.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using System;

namespace Content.Server._SW.Items;

/// <summary>
///     Applies the shock to the wearer when the collar receives its device link signal,
///     and plays the equip sound server-side (single networked playback).
/// </summary>
public sealed partial class SWElectricCollarSignalSystem : EntitySystem
{
    private static readonly Robust.Shared.Prototypes.ProtoId<Content.Shared.Damage.Prototypes.DamageTypePrototype> ShockDamageType = "Shock";

    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private StunSystem _stun = default!;
    [Dependency] private SWElectrifiedEffectSystem _electrified = default!;
    [Dependency] private SWLightningSparksSystem _sparks = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWElectricCollarComponent, SignalReceivedEvent>(OnSignalReceived);
        SubscribeLocalEvent<SWElectricCollarComponent, GotEquippedEvent>(OnGotEquipped);
    }

    private void OnGotEquipped(Entity<SWElectricCollarComponent> ent, ref GotEquippedEvent args)
    {
        _audio.PlayPvs(ent.Comp.EquipSound, ent);
    }

    private void OnSignalReceived(Entity<SWElectricCollarComponent> ent, ref SignalReceivedEvent args)
    {
        if (args.Port != ent.Comp.Port)
            return;

        // Only shock while worn; the wearer is the item's parent when equipped.
        if (TryComp<ClothingComponent>(ent, out var clothing) && clothing.InSlot is null)
            return;

        var wearer = Transform(ent).ParentUid;
        if (!Exists(wearer))
            return;

        var seconds = (float) ent.Comp.StunTime.TotalSeconds;

        // Victim-side Sith lightning effects (no beam).
        _electrified.AddElectrifiedEffect(wearer, seconds);
        _sparks.AddLightningSparks(wearer, seconds);

        // Attach the initial sparks to the wearer so they follow it.
        var spark = Spawn("EffectSparks", Transform(wearer).Coordinates);
        _transform.SetParent(spark, wearer);

        _audio.PlayPvs(ent.Comp.ShockSound, wearer);

        var damage = ent.Comp.Damage.Empty
            ? new DamageSpecifier(_proto.Index<DamageTypePrototype>(ShockDamageType), 5)
            : ent.Comp.Damage;
        _damageable.TryChangeDamage(wearer, damage, true);

        _stun.TryAddStunDuration(wearer, ent.Comp.StunTime, dropHeldItems: false);
        _stun.TryKnockdown(wearer, ent.Comp.StunTime, true);
    }
}
