using System.Linq;
using Content.Server._SW.ModularSaber;
using Content.Server.Antag;
using Content.Shared.Antag;
using Content.Shared.Antag.Components;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.Mind;
using Content.Shared._SW.ModularSaber;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Body.Events;
using Content.Shared.Gibbing;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Content.Shared.Ghost;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Objectives.Systems;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Server.Player;
using Robust.Shared.Containers;
using Robust.Shared.Audio;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._SW.Cultist;

public sealed partial class SWCultistGameRuleSystem : GameRuleSystem<SWCultistGameRuleComponent>
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private ServerGameTicker _serverTicker = default!;
    [Dependency] private MindSystem _minds = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private ServerAntagSelectionSystem _antags = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedIdCardSystem _idCards = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private SharedObjectivesSystem _objectives = default!;
    [Dependency] private SWCultistObjectiveTargetSystem _objectiveTargets = default!;

    // A player has at most one current spawn snapshot; the exact issued entity is retained.
    private readonly record struct IssuedCommandId(EntityUid Mind, EntityUid Body, EntityUid Card, ProtoId<JobPrototype> Job);
    private readonly record struct CultistItemTarget(EntityUid Item, EntityUid Owner, bool IsIdCard);
    private readonly Dictionary<NetUserId, IssuedCommandId> _issuedCommandIds = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWCultistObjectiveComponent, ObjectiveGetProgressEvent>(OnSurvivalProgress);
        SubscribeLocalEvent<SWCultistKillConditionComponent, ObjectiveGetProgressEvent>(OnKillProgress);
        SubscribeLocalEvent<SWCultistStealConditionComponent, ObjectiveGetProgressEvent>(OnStealProgress);
        SubscribeLocalEvent<SWCultistUnavailableConditionComponent, ObjectiveGetProgressEvent>(OnUnavailableProgress);
        SubscribeLocalEvent<SWCultistTrackedBodyComponent, BeingGibbedEvent>(OnCultistGibbed);
        SubscribeLocalEvent<SWCultistTrackedBodyComponent, EntityTerminatingEvent>(OnCultistBodyTerminating);
        SubscribeLocalEvent<SWCultistBodyTrackerComponent, MindGotAddedEvent>(OnCultistMindAdded);
        SubscribeLocalEvent<SWCultistGameRuleComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<RoundEndedEvent>(OnRoundEnded);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
    }

    protected override void Started(Entity<SWCultistGameRuleComponent, GameRuleComponent> rule, ref GameRuleStartedEvent args)
    {
        var component = rule.Comp1;
        component.SelectionAt = TimeSpan.FromSeconds(RobustRandom.Next(component.SelectionMinSeconds, component.SelectionMaxSeconds + 1));
    }

    protected override void ActiveTick(EntityUid uid, SWCultistGameRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound)
            return;
        if (!component.SelectionDone && GameTicker.RoundDuration() >= component.SelectionAt)
        {
            component.SelectionDone = true;
            Select(uid, component);
        }
        if (component.AutomaticSelectionPending)
        {
            ResolveAutomaticRoles(uid, component);
            if (component.AutomaticSelectionPending)
                return;
        }
        if (component.PendingObjectives is { Automatic: true } publication)
        {
            if (Timing.CurTime >= publication.RetryAt)
                TryPublishAutomaticObjectives(uid, component);
            if (component.PendingObjectives is { Automatic: true })
                return;
        }
        if (component.ManualPlan is { } manual)
        {
            if (!manual.Published && Timing.CurTime >= manual.RetryAt)
                TryPublishManual(uid, component, manual);
            if (!manual.Published || manual.Uncertain)
                return;
        }
        List<Exception>? errors = null;
        foreach (var (mind, body) in component.Members)
        {
            try
            {
                TickDelivery(component, mind, body);
            }
            catch (Exception error)
            {
                (errors ??= new()).Add(error);
            }
        }
        if (errors != null)
            throw new AggregateException("Cultist delivery processing failed", errors);
    }

    private void TickDelivery(SWCultistGameRuleComponent component, EntityUid mind, EntityUid body)
    {
        if (component.Delivered.Contains(mind) || component.Cancelled.Contains(mind))
            return;
        if (!FinishAttempt(component, mind))
        {
            if (component.NextAttempt.TryGetValue(mind, out var retry) && Timing.CurTime < retry)
                return;
            component.NextAttempt[mind] = Timing.CurTime + TimeSpan.FromSeconds(1);
            CleanupAttempt(component, mind);
            if (!FinishAttempt(component, mind))
                return;
        }
        if (TerminatingOrDeleted(body) || TerminatingOrDeleted(mind))
        {
            CancelPending(component, mind);
            return;
        }
        if (!CanReceive(mind, body) ||
            component.NextAttempt.TryGetValue(mind, out var next) && Timing.CurTime < next)
            return;
        component.NextAttempt[mind] = Timing.CurTime + TimeSpan.FromSeconds(1);
        TryDeliver(component, mind, body);
    }

    protected override void Ended(Entity<SWCultistGameRuleComponent> rule, ref GameRuleEndedEvent args)
    {
        CleanupObjectives(rule.Comp);
        CleanupPending(rule.Comp);
    }

    private void OnShutdown(Entity<SWCultistGameRuleComponent> ent, ref ComponentShutdown args)
    {
        CleanupObjectives(ent.Comp);
        CleanupPending(ent.Comp);
    }
    private void OnRoundEnded(RoundEndedEvent args) => CleanupAllPending();
    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        CleanupAllPending();
        _issuedCommandIds.Clear();
    }

    private void CleanupAllPending()
    {
        var query = EntityQueryEnumerator<SWCultistGameRuleComponent>();
        while (query.MoveNext(out _, out var rule))
        {
            CleanupObjectives(rule);
            CleanupPending(rule);
        }
    }

}
