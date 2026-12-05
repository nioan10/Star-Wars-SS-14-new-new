using System.Collections.Generic;
using Content.Shared._SW.Vehicle;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client._SW.Vehicle;

public sealed partial class SWTurretAimSystem : EntitySystem
{
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly Dictionary<EntityUid, float> _lastSent = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_player.LocalEntity is not { } local)
            return;

        if (!TryComp<SWInVehicleComponent>(local, out var inVehicle))
            return;

        var turretUid = inVehicle.Vehicle;

        if (!TryComp<SWTurretAimComponent>(turretUid, out _))
            return;

        if (!TryComp(turretUid, out TransformComponent? turretXform))
            return;

        if (!_input.MouseScreenPosition.IsValid)
            return;

        var mapPos = _eye.PixelToMap(_input.MouseScreenPosition);
        if (mapPos.MapId == MapId.Nullspace)
            return;

        var turretMap = _transform.GetMapCoordinates(turretUid, xform: turretXform);
        if (mapPos.MapId != turretMap.MapId)
            return;

        var angle = (mapPos.Position - turretMap.Position).ToWorldAngle();
        var theta = (float) angle.Theta;

        if (_lastSent.TryGetValue(turretUid, out var last) && MathF.Abs(theta - last) < 0.005f)
            return;

        _lastSent[turretUid] = theta;
        RaiseNetworkEvent(new SWTurretAimEvent { Angle = theta });
    }
}
