using Content.Server._SW.TransferSystem;
using Content.Shared._SW.TaskSystem;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;
using System.Linq;

namespace Content.Server._SW.TaskSystem.StealObjectTask;

public sealed partial class SWCollectObjectTaskSystem : EntitySystem
{
    [Dependency] private SWTasksGameRuleSystem _sWTasks = default!;
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWCollectObjectTaskComponent, SWTaskInitEvent>(OnTaskInit);
        SubscribeLocalEvent<SWCollectObjectTaskComponent, SWGetProgressEvent>(OnGetProgress);
        SubscribeLocalEvent<TryTransferObject>(OnTransfer);
    }

    private void OnTransfer(ref TryTransferObject ev)
    {
        var queryTasks = EntityQueryEnumerator<SWCollectObjectTaskComponent>();
        while (queryTasks.MoveNext(out var uid, out var comp))
        {
            if (!_sWTasks.IsTaskNotExpired(uid))
            {
                continue;
            }

            foreach (var requirement in comp.ObjectsCollected)
            {
                var protolist = requirement.ObjectsPrototypes;
                TryPrototype(ev.PlacedUid, out var proto);
                if (proto == null)
                {
                    return;
                }
                var taskComp = EnsureComp<SWTaskComponent>(uid);
                if (protolist.Contains(proto.ID)
                    && ev.OwnerFaction == taskComp.OwningFaction
                    && comp.ObjectsCollected.Find(x => x.ObjectsPrototypes == protolist)?.Number
                    < comp.ObjectsToCollect.Find(x => x.ObjectsPrototypes == protolist)?.Number)
                {
                    var tmp = comp.ObjectsCollected.Find(x => x.ObjectsPrototypes == protolist);
                    if (tmp != null)
                    {
                        tmp.Number++;
                    }
                    ev.Handled = true;
                }
            }
        }
    }

    private void OnTaskInit(Entity<SWCollectObjectTaskComponent> ent, ref SWTaskInitEvent args)
    {
        //инициализируем количество собранных объектов нулями
        foreach (var req in ent.Comp.ObjectsToCollect)
        {
            ent.Comp.ObjectsCollected.Add(new ObjectRequirement(0, req.ObjectsPrototypes));
        }
    }

    private void OnGetProgress(Entity<SWCollectObjectTaskComponent> ent, ref SWGetProgressEvent args)
    {
        FixedPoint2 countAll = ent.Comp.ObjectsToCollect.Sum(item => item.Number);
        FixedPoint2 collected = ent.Comp.ObjectsCollected.Sum(item => item.Number);
        var p = collected / countAll;
        args.Progress = p > 1.0 ? 1.0 : p;
        args.Handled = true;
    }
}
