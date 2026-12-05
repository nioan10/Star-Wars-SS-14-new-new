using Content.Server._SW.Cultist;
using Content.Server.GameTicking;
using Content.Shared._SW.TaskSystem;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._SW.TaskSystem;

/// <summary>Configuration and round-local materialization state on a faction entity.</summary>
[RegisterComponent]
public sealed partial class SWEliminateCultFactionComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Task;

    public EntityUid? MaterializedTask;
}

[RegisterComponent]
public sealed partial class SWEliminateCultTaskComponent : Component;

/// <summary>The task's score has already been credited by its owner.</summary>
[RegisterComponent]
public sealed partial class SWTaskScoreAwardedComponent : Component;

/// <summary>The normal task rule was started with automatic tasks enabled.</summary>
[RegisterComponent]
public sealed partial class SWEliminateCultEnabledComponent : Component;

public sealed partial class SWEliminateCultTaskSystem : EntitySystem
{
    [Dependency] private SWCultistGameRuleSystem _cult = default!;
    [Dependency] private SWFactionGameruleSystem _factions = default!;
    [Dependency] private SWTasksGameRuleSystem _tasks = default!;
    [Dependency] private ServerGameTicker _ticker = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GameRuleStartedEvent>(OnTasksStarted);
        SubscribeLocalEvent<RoundEndTextAppendEvent>(OnRoundEnd, before: [typeof(SWTasksGameRuleSystem)]);
    }

    private void OnTasksStarted(ref GameRuleStartedEvent args)
    {
        if (TryComp<SWTaskGameruleComponent>(args.Rule.Owner, out var rule) && !rule.ManualTasksOnly)
            EnsureComp<SWEliminateCultEnabledComponent>(args.Rule.Owner);
    }

    private bool Enabled()
    {
        var rules = EntityQueryEnumerator<SWEliminateCultEnabledComponent>();
        return rules.MoveNext(out _, out _);
    }

    /// <summary>Returns only the public text, without creating a live task or exposing its result.</summary>
    public (string Name, string Description)? GetPendingCard(string? factionId)
    {
        if (factionId == null || !Enabled() || _factions.GetFactionEntity(factionId) is not { } faction ||
            !TryComp<SWEliminateCultFactionComponent>(faction, out var config) || config.MaterializedTask != null)
            return null;

        var proto = _prototypes.Index(config.Task);
        var task = (SWTaskComponent) proto.Components["SWTask"].Component;
        return (task.Name, task.Description);
    }

    private void OnRoundEnd(ref RoundEndTextAppendEvent args)
    {
        if (_ticker.RunLevel != GameRunLevel.PostRound || !Enabled())
            return;

        // Evaluate once for all factions before the regular scorer chooses winners.
        bool? success = null;
        foreach (var (factionId, faction) in _factions.GetFactions())
        {
            if (faction == null || !TryComp<SWEliminateCultFactionComponent>(faction.Value, out var config) ||
                config.MaterializedTask != null || !HasComp<SWTaskContainerComponent>(faction.Value))
                continue;

            success ??= _cult.AllAssignedCultistsDead();
            var task = _tasks.AddTask(factionId, config.Task.Id);
            if (task == null)
                continue;

            config.MaterializedTask = task.Value.Owner;
            task.Value.Comp.Completeness = success.Value ? 1 : 0;
            if (success.Value)
            {
                var score = _tasks.GetTaskScore(task.Value);
                EnsureComp<SWTaskScoreAwardedComponent>(task.Value);
                faction.Value.Comp.CurrentScore += score;
            }
        }
    }
}
