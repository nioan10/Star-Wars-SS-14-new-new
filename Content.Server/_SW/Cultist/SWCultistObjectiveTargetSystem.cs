using Content.Shared.Body.Events;
using Content.Shared.Gibbing;

namespace Content.Server._SW.Cultist;

/// <summary>Installs target conditions and tracks the exact physical body across partial publication.</summary>
public sealed class SWCultistObjectiveTargetSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWCultistKillConditionComponent, ComponentShutdown>(OnKillConditionShutdown);
        SubscribeLocalEvent<SWCultistTargetBodyComponent, BeingGibbedEvent>(OnTargetGibbed);
    }

    public void Configure(EntityUid objective, SWCultistObjectiveSeed seed)
    {
        if (seed.Target is not { } target)
        {
            EnsureComp<SWCultistUnavailableConditionComponent>(objective);
            return;
        }
        if (seed.Item)
        {
            EnsureComp<SWCultistStealConditionComponent>(objective).Target = target;
            return;
        }
        var condition = EnsureComp<SWCultistKillConditionComponent>(objective);
        condition.Target = target;
        condition.ConfirmedGib = seed.ConfirmedGib;
        if (!TerminatingOrDeleted(target))
            EnsureComp<SWCultistTargetBodyComponent>(target).Objectives.Add(objective);
    }

    public void RegisterSeed(SWCultistObjectiveSeed seed)
    {
        if (!seed.Item && seed.Target is { } body && !TerminatingOrDeleted(body))
            EnsureComp<SWCultistTargetBodyComponent>(body).Pending.Add(seed);
    }

    public void ReleaseSeed(SWCultistObjectiveSeed seed)
    {
        if (!seed.Item && seed.Target is { } target &&
            TryComp<SWCultistTargetBodyComponent>(target, out var tracker))
        {
            tracker.Pending.Remove(seed);
            RemoveEmptyTracker(target, tracker);
        }
    }

    private void RemoveEmptyTracker(EntityUid body, SWCultistTargetBodyComponent tracker)
    {
        if (!TerminatingOrDeleted(body) && tracker.Pending.Count == 0 && tracker.Objectives.Count == 0)
            RemComp<SWCultistTargetBodyComponent>(body);
    }

    private void OnKillConditionShutdown(Entity<SWCultistKillConditionComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SWCultistTargetBodyComponent>(ent.Comp.Target, out var tracker))
        {
            tracker.Objectives.Remove(ent.Owner);
            RemoveEmptyTracker(ent.Comp.Target, tracker);
        }
    }

    private void OnTargetGibbed(Entity<SWCultistTargetBodyComponent> ent, ref BeingGibbedEvent args)
    {
        foreach (var objective in ent.Comp.Objectives)
            if (TryComp<SWCultistKillConditionComponent>(objective, out var condition) && condition.Target == ent.Owner)
                condition.ConfirmedGib = true;
        foreach (var seed in ent.Comp.Pending)
            seed.ConfirmedGib = true;
    }

}
