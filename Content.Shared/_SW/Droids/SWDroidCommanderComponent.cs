using Robust.Shared.Prototypes;
using Robust.Shared.Map;

namespace Content.Shared._SW.Droids;

[RegisterComponent]
public sealed partial class SWDroidCommanderComponent : Component
{
    [DataField]
    public EntProtoId TakeCommandAction = "ActionSWDroidTakeCommand";

    [DataField]
    public EntityUid? TakeCommandActionEntity;

    [DataField]
    public EntProtoId RelinquishCommandAction = "ActionSWDroidRelinquishCommand";

    [DataField]
    public EntityUid? RelinquishCommandActionEntity;

    [DataField]
    public EntProtoId CommandMenuAction = "ActionSWDroidCommandMenu";

    [DataField]
    public EntityUid? CommandMenuActionEntity;

    [DataField]
    public EntProtoId OrderFollowAction = "ActionSWDroidOrderFollow";

    [DataField]
    public EntityUid? OrderFollowActionEntity;

    [DataField]
    public EntProtoId OrderStayAction = "ActionSWDroidOrderStay";

    [DataField]
    public EntityUid? OrderStayActionEntity;

    [DataField]
    public EntProtoId OrderGoToAction = "ActionSWDroidOrderGoTo";

    [DataField]
    public EntityUid? OrderGoToActionEntity;

    [DataField]
    public EntProtoId OrderAttackAction = "ActionSWDroidOrderAttack";

    [DataField]
    public EntityUid? OrderAttackActionEntity;

    [DataField]
    public EntProtoId OrderDismissAction = "ActionSWDroidOrderDismiss";

    [DataField]
    public EntityUid? OrderDismissActionEntity;

    [DataField]
    public SWDroidOrderType CurrentOrder = SWDroidOrderType.Follow;

    public EntityCoordinates? CurrentGoToTarget;

    public EntityUid? CurrentAttackTarget;

    [DataField]
    public Dictionary<SWDroidOrderType, string> OrderCallouts = new()
    {
        { SWDroidOrderType.Stay, "SWDroidCommandStay" },
        { SWDroidOrderType.Follow, "SWDroidCommandFollow" },
        { SWDroidOrderType.GoTo, "SWDroidCommandGoTo" },
        { SWDroidOrderType.Attack, "SWDroidCommandAttack" },
        { SWDroidOrderType.Dismiss, "SWDroidCommandDismiss" }
    };

    public readonly HashSet<EntityUid> Droids = new();
}
