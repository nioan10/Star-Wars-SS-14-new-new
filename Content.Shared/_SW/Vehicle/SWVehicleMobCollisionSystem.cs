using Content.Shared.Mobs.Systems;
using Content.Shared.Stunnable;
using Robust.Shared.Physics.Events;

namespace Content.Shared._SW.Vehicle;

public sealed partial class SWVehicleMobCollisionSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedStunSystem _stun = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SWVehicleMobCollisionComponent, StartCollideEvent>(OnStartCollide);
    }

    private void OnStartCollide(Entity<SWVehicleMobCollisionComponent> ent, ref StartCollideEvent args)
    {
        if (args.OurBody.LinearVelocity.Length() < ent.Comp.MinimumSpeed ||
            HasComp<SWInVehicleComponent>(args.OtherEntity) ||
            HasComp<KnockedDownComponent>(args.OtherEntity) ||
            !_mobState.IsAlive(args.OtherEntity))
        {
            return;
        }

        if (ent.Comp.KnockdownTime is { } knockdownTime)
            _stun.TryCrawling(args.OtherEntity, knockdownTime, drop: false);
        else
            _stun.TryUpdateParalyzeDuration(args.OtherEntity, ent.Comp.ParalyzeTime);
    }
}
