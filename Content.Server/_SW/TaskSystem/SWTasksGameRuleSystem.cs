using Content.Server._SW.Gamerules.TimerSpeedup;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Shared._SW.TaskSystem;
using Content.Shared.Atmos.Components;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Content.Shared.GameTicking;
using Content.Shared.Random;
using Content.Shared.Random.Helpers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Schema;

namespace Content.Server._SW.TaskSystem;

public sealed partial class SWTasksGameRuleSystem : GameRuleSystem<SWTaskGameruleComponent>
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SWFactionGameruleSystem _swFaction = default!;
    [Dependency] IPrototypeManager _prototypeManager = default!;
    [Dependency] private Robust.Shared.Serialization.Manager.ISerializationManager _serialization = default!;
    [Dependency] private SWTimerSpeedupSystem _timerSpeedup = default!;
    ISawmill _sawmill = default!;
    public static LocId TimeDescriptionId = "sw-time-limit-task";

    public override void Initialize()
    {
        base.Initialize();
        _sawmill = Logger.GetSawmill("taskSystem");
        SubscribeLocalEvent<SWTaskGameruleComponent, SWTaskProgressUpdateEvent>(OnTaskComplete);
        SubscribeLocalEvent<SWTaskComponent, SWTaskProvideDescriptionEvent>(OnGetDescription);
        SubscribeLocalEvent<SWTaskComponent, ComponentRemove>(OnTaskRemoved);
        SubscribeLocalEvent<SWManualControlledTaskComponent, MapInitEvent>(OnMapInit);
    }

    private void OnTaskRemoved(Entity<SWTaskComponent> task, ref ComponentRemove args)
    {
        var containers = AllEntityQuery<SWTaskContainerComponent>();
        while (containers.MoveNext(out _, out var container))
        {
            container.CurrentTasks.RemoveAll(entry => entry.Owner == task.Owner);
        }
    }

    private void OnMapInit(Entity<SWManualControlledTaskComponent> ent, ref MapInitEvent args)
    {
        var faction = _swFaction.GetFactionEntity(ent.Comp.Faction);
        if (faction == null)
        {
            return;
        }

        var taskCont = EnsureComp<SWTaskContainerComponent>(faction.Value);
        var taskComp = EnsureComp<SWTaskComponent>(ent);
        var task = new Entity<SWTaskComponent>(ent, taskComp);
        taskCont.CurrentTasks.Add(task);
        InitTask(task);
    }

    private void OnGetDescription(Entity<SWTaskComponent> ent, ref SWTaskProvideDescriptionEvent args)
    {
        if (ent.Comp.TimeLimit == null)
        {
            return;
        }
        ent.Comp.Description += "\n" + Loc.GetString(TimeDescriptionId, ("time", ent.Comp.TimeLimit.Value));
    }

    private void OnTaskComplete(Entity<SWTaskGameruleComponent> ent, ref SWTaskProgressUpdateEvent args)
    {
        if (!TryComp<SWTaskComponent>(args.Task, out var comp))
        {
            return;
        }
        comp.Completeness = args.NewProgress;
        if (comp.Completeness == 1.0)
        {
            RaiseLocalEvent(args.Task, new SWOnTaskCompleteEvent());
            //QueueDel(args.Task);
        }
    }

    protected override void Started(Entity<SWTaskGameruleComponent, GameRuleComponent> rule, ref GameRuleStartedEvent args)
    {
        var uid = rule.Owner;
        var component = rule.Comp1;
        var gameRule = rule.Comp2;

        component.TimeToAddStartTasks = _timing.CurTime
            + TimeSpan.FromSeconds(_timerSpeedup.Scale(component.DelayBeforeAddingStartTasksInSeconds));
        var factions = _swFaction.GetFactions();
        foreach (var (_, factionEntity) in factions)
        {
            if (!TryComp<SWTaskContainerComponent>(factionEntity, out var comp))
            {
                continue;
            }
            comp.NextAddTime = _timing.CurTime + TimeSpan.FromSeconds(
                _timerSpeedup.Scale(component.DelayBeforeAddingStartTasksInSeconds + comp.AddIntervalInSeconds));
        }
    }
    public void AddStartTasks()
    {
        var notFilledFactions = _swFaction.GetFactions();
        var factionsNames = notFilledFactions.Keys.ToList();
        bool anyTaskAdded = true;
        //we use it to avoid adding the same task multiple times
        Dictionary<string, List<string>> addedTasksProtos =
            factionsNames.ToDictionary(key => key, key => new List<string>());
        while (anyTaskAdded && notFilledFactions.Count() > 0)
        {
            anyTaskAdded = false;
            var factions = notFilledFactions;
            foreach (var (faction, factionEntity) in factions)
            {
                if (factionEntity == null)
                {
                    continue;
                }
                if (!TryComp<SWTaskContainerComponent>(factionEntity.Value.Owner, out var comp))
                {
                    continue;
                }
                if (comp.CurrentTasks.Count() < comp.StartAmountOfTasks)
                {
                    var factionWithComp = new Entity<SWTaskContainerComponent>(factionEntity.Value.Owner, comp);
                    var addedTask = AddRandomTask(factionWithComp, faction, addedTasksProtos[faction]);
                    anyTaskAdded = anyTaskAdded || (addedTask != null);
                    if (addedTask != null)
                    {
                        var proto = Prototype(addedTask.Value);
                        if (proto != null)
                        {
                            addedTasksProtos[faction].Add(proto.ID);
                        }
                    }
                    comp.NextAddTime = _timing.CurTime + TimeSpan.FromSeconds(_timerSpeedup.Scale(comp.AddIntervalInSeconds));
                }
            }
        }
        _sawmill.Debug("added start tasks");
    }

    protected override void ActiveTick(EntityUid uid, SWTaskGameruleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        if (component.ManualTasksOnly)
        {
            return;
        }

        if (!component.StartTasksAdded && component.TimeToAddStartTasks <= _timing.CurTime)
        {
            AddStartTasks();
            component.StartTasksAdded = true;
        }

        var query = EntityQueryEnumerator<SWTaskContainerComponent>();
        while (query.MoveNext(out var factionUid, out var comp))
        {
            if (comp.NextAddTime <= _timing.CurTime)
            {
                TryPrototype(factionUid, out var proto);
                if (proto != null)
                {
                    AddRandomTask(new Entity<SWTaskContainerComponent>(factionUid, comp), proto.ID);
                    comp.NextAddTime = _timing.CurTime + TimeSpan.FromSeconds(_timerSpeedup.Scale(comp.AddIntervalInSeconds));
                }
            }
        }

        var taskQuery = EntityQueryEnumerator<SWTaskComponent>();
        while (taskQuery.MoveNext(out var taskUid, out var taskComp))
        {
            if (IsTaskNotExpired(taskUid, taskComp))
            {
                UpdateTaskProgress(taskUid, taskComp);
                if (taskComp.Completeness == 1.0)
                {
                    RaiseLocalEvent(taskUid, new SWOnTaskCompleteEvent());
                    //QueueDel(taskUid);
                }
            }
        }
    }

    public bool IsTaskNotExpired(EntityUid taskUid, SWTaskComponent? taskComp = null)
    {
        if (!Resolve(taskUid, ref taskComp))
        {
            return false;
        }
        return taskComp.TimeOfBlocking == null || _timing.CurTime <= taskComp.TimeOfBlocking;
    }

    protected override void AppendRoundEndText(Entity<SWTaskGameruleComponent> rule, ref RoundEndTextAppendEvent args)
    {
        if (!HasComp<GameRuleComponent>(rule))
            return;
        var query = EntityQueryEnumerator<SWFactionComponent>();
        while (query.MoveNext(out var fuid, out var factionComp))
        {
            if (!TryComp<SWTaskContainerComponent>(fuid, out var taskComp))
            {
                continue;
            }
            args.AddLine($"Фракция {factionComp.Name}:");
            foreach (var task in taskComp.CurrentTasks)
            {
                //Subtasks are managed by other system
                if (task.Comp.ParentTask != null)
                {
                    continue;
                }
                UpdateTaskProgress(task.Owner, task.Comp);
                string text = $"""- Задание "{task.Comp.Name}": """;
                if (task.Comp.Completeness == 1.0)
                {
                    var ev = new SWTaskGetScoreEvent();
                    RaiseLocalEvent(task.Owner, ref ev);
                    int score = task.Comp.Score;
                    if (ev.Handled)
                    {
                        score = ev.Score;
                        task.Comp.Score = ev.Score;
                    }
                    if (!HasComp<SWTaskScoreAwardedComponent>(task))
                        factionComp.CurrentScore += score;
                    text += $"Выполнено. Очков получено: {score}.";
                }
                else
                {
                    text += "Не выполнено.";
                }
                args.AddLine(text);
            }
        }


        query = EntityQueryEnumerator<SWFactionComponent>(); //reset query
        HashSet<Entity<SWFactionComponent>> res = CalculateWinner(query);
        if (res.Count() != 0)
        {
            args.AddLine("Победа присуждена следующим фракциям:");
            foreach (var fact in res)
            {
                args.AddLine($"- {fact.Comp.Name}");
            }
        }
        else
        {
            args.AddLine("Ничья");
        }
    }

    /// <summary>
    /// The factions that win if the round ends now. With <paramref name="liveScore"/> false, major factions are
    /// compared by <see cref="SWFactionComponent.CurrentScore"/>, which is only filled at round end; with true, by
    /// <see cref="GetLiveScore"/>. An empty set is a draw.
    /// </summary>
    public HashSet<Entity<SWFactionComponent>> GetWinners(bool liveScore = false)
    {
        return CalculateWinner(EntityQueryEnumerator<SWFactionComponent>(), liveScore);
    }

    /// <summary>
    /// The faction's score right now: its round-end score so far plus every completed top-level task.
    /// Unlike <see cref="AppendRoundEndText"/> it changes nothing.
    /// </summary>
    public int GetLiveScore(Entity<SWFactionComponent> faction)
    {
        var score = faction.Comp.CurrentScore;
        if (!TryComp<SWTaskContainerComponent>(faction, out var taskComp))
        {
            return score;
        }

        foreach (var task in taskComp.CurrentTasks)
        {
            if (task.Comp.ParentTask != null)
            {
                continue;
            }

            if (HasComp<SWTaskScoreAwardedComponent>(task))
                continue;

            UpdateTaskProgress(task.Owner, task.Comp);
            if (task.Comp.Completeness == 1.0)
            {
                score += GetTaskScore(task);
            }
        }
        return score;
    }

    /// <summary>
    /// The score a completed task gives, the same way <see cref="AppendRoundEndText"/> counts it.
    /// </summary>
    public int GetTaskScore(Entity<SWTaskComponent> task)
    {
        var ev = new SWTaskGetScoreEvent();
        RaiseLocalEvent(task.Owner, ref ev);
        return ev.Handled ? ev.Score : task.Comp.Score;
    }

    /// <summary>
    /// Marks a task as completed whatever its real progress is, and pays its reward. For design tests.
    /// </summary>
    public void ForceCompleteTask(Entity<SWTaskComponent> task)
    {
        EnsureComp<SWForceCompletedTaskComponent>(task);
        task.Comp.Completeness = 1.0;
        RaiseLocalEvent(task.Owner, new SWOnTaskCompleteEvent());
    }

    private HashSet<Entity<SWFactionComponent>> CalculateWinner(EntityQueryEnumerator<SWFactionComponent> query,
        bool liveScore = false)
    {
        HashSet<Entity<SWFactionComponent>> majorFactions = new();
        HashSet<Entity<SWFactionComponent>> minorFactions = new();
        HashSet<Entity<SWFactionComponent>> majorCompletedAllTasks = new();
        HashSet<Entity<SWFactionComponent>> minorCompletedAllTasks = new();
        while (query.MoveNext(out var fuid, out var fComp))
        {
            if (!TryComp<SWTaskContainerComponent>(fuid, out var taskComp))
            {
                continue;
            }
            if (fComp.IsMajor)
            {
                majorFactions.Add(new Entity<SWFactionComponent>(fuid, fComp));
                if (FactionCompletedAllTasks(fuid, fComp) &&
                    taskComp.CurrentTasks.Any())
                {
                    majorCompletedAllTasks.Add(new Entity<SWFactionComponent>(fuid, fComp));
                }
            }
            else
            {
                minorFactions.Add(new Entity<SWFactionComponent>(fuid, fComp));
                if (FactionCompletedAllTasks(fuid, fComp) &&
                    taskComp.CurrentTasks.Any())
                {
                    minorCompletedAllTasks.Add(new Entity<SWFactionComponent>(fuid, fComp));
                }
            }
        }

        if (majorFactions.Count() == majorCompletedAllTasks.Count())
        {
            return new HashSet<Entity<SWFactionComponent>>(); // пустой список, то есть победителей нет, то бишь ничья
        }

        if (majorCompletedAllTasks.Count() > 0)
        {
            return majorCompletedAllTasks;
        }
        int maxScoreAmongMajors = 0;

        foreach (var fact in majorFactions)
        {
            maxScoreAmongMajors = Math.Max(liveScore ? GetLiveScore(fact) : fact.Comp.CurrentScore, maxScoreAmongMajors);
        }

        HashSet<Entity<SWFactionComponent>> majorsWithMaxScore = new();
        foreach (var fact in majorFactions)
        {
            if ((liveScore ? GetLiveScore(fact) : fact.Comp.CurrentScore) == maxScoreAmongMajors)
            {
                majorsWithMaxScore.Add(fact);
            }
        }

        HashSet<Entity<SWFactionComponent>> minorScoreMoreMajors = new();

        foreach (var fact in minorFactions)
        {
            if (GetTotalScore(fact) > maxScoreAmongMajors)
            {
                minorScoreMoreMajors.Add(fact);
            }
        }

        if (majorCompletedAllTasks.Count() == 0
            && minorCompletedAllTasks.Count() != 0
            && minorScoreMoreMajors.Count() > 0
            && minorScoreMoreMajors.Intersect(minorCompletedAllTasks).Count() > 0)
        {
            return minorScoreMoreMajors.Intersect(minorCompletedAllTasks).ToHashSet();
        }
        else
        {
            return majorsWithMaxScore;
        }
    }

    private int GetTotalScore(Entity<SWFactionComponent> ent)
    {
        if (!TryComp<SWTaskContainerComponent>(ent, out var taskComp))
        {
            return 0;
        }

        int res = 0;
        foreach (var task in taskComp.CurrentTasks)
        {
            res += task.Comp.Score;
        }
        return res;
    }

    private bool FactionCompletedAllTasks(EntityUid factionUid, SWFactionComponent comp, bool ignoreSubTasks = true)
    {
        if (!TryComp<SWTaskContainerComponent>(factionUid, out var taskComp))
        {
            return true;
        }
        foreach (var task in taskComp.CurrentTasks)
        {
            if (ignoreSubTasks && task.Comp.ParentTask != null)
            {
                continue;
            }
            if (task.Comp.Completeness != 1.0)
            {
                return false;
            }
        }
        return true;
    }

    private void UpdateTaskProgress(EntityUid taskUid, SWTaskComponent? comp = null)
    {
        if (comp == null)
        {
            if (!TryComp(taskUid, out comp))
            {
                _sawmill.Error("Tried to update task progress on object that doesn't semm to be a task");
                return;
            }
        }
        if (HasComp<SWForceCompletedTaskComponent>(taskUid))
        {
            comp.Completeness = 1.0;
            return;
        }
        var ev = new SWGetProgressEvent();
        RaiseLocalEvent(taskUid, ref ev);
        if (ev.Handled)
        {
            comp.Completeness = ev.Progress;
        }
    }
    public WeightedRandomPrototype FilterAvailableTasks(WeightedRandomPrototype proto, Entity<SWTaskContainerComponent> faction)
    {
        var keys = proto.Weights.Keys;
        var weightedProto = _serialization.CreateCopy(proto, notNullableOverride: true);
        weightedProto.Weights.Clear();
        var currentTasksProtolist = new List<string>();
        foreach (var task in faction.Comp.CurrentTasks)
        {
            TryPrototype(task.Owner, out var taskProto);
            if (taskProto != null)
            {
                currentTasksProtolist.Add(taskProto.ID);
            }
        }
        foreach (var (key, value) in proto.Weights)
        {
            if (!CheckRestrictions(currentTasksProtolist, key))
            {
                continue;
            }
            var factionEntityProto = Prototype(faction.Owner);
            if (factionEntityProto != null)
            {
                if (CheckTask(key, factionEntityProto.ID))
                {
                    weightedProto.Weights.Add(key, value);
                }
            }
        }
        return weightedProto;
    }

    private bool CheckRestrictions(List<string> existingTasksPrototypes, string taskProtoToCheck)
    {
        var taskProto = _prototypeManager.Index(taskProtoToCheck);
        var comp = (SWTaskComponent)taskProto.Components["SWTask"].Component;
        switch (comp.Restrictions)
        {
            case TaskSpawnRestrictions.NoRestrictions:
                return true;
            case TaskSpawnRestrictions.PerFaction:
                return existingTasksPrototypes.Count((x) => x == taskProtoToCheck) < comp.TasksCount;
            case TaskSpawnRestrictions.PerAllFactions:
                var factions = _swFaction.GetFactionsEntities();
                int count = 0;
                foreach (var faction in factions)
                {
                    if (!TryComp<SWTaskContainerComponent>(faction, out var taskContainer))
                    {
                        continue;
                    }

                    foreach (var task in taskContainer.CurrentTasks)
                    {
                        TryPrototype(task.Owner, out var proto);
                        if (proto != null)
                        {
                            if (proto == taskProto)
                            {
                                count++;
                            }
                        }
                    }
                }
                return count < comp.TasksCount;
            default:
                throw new NotImplementedException();
        }
    }

    /// <summary>
    /// Возвращает true если все требования для выдачи задания выполнены
    /// </summary>
    /// <param name="taskProto">Прототип задания</param>
    /// <returns></returns>
    public bool CheckTask(string taskProto, string faction, EntityUid? parent = null)
    {
        var uid = Spawn(taskProto);
        EnsureComp<SWTaskComponent>(uid).OwningFaction = faction;
        EnsureComp<SWTaskComponent>(uid).ParentTask = parent;
        var ev = new SWTaskCheckRequirementsEvent();
        RaiseLocalEvent(uid, ref ev);
        Del(uid);
        return !ev.Cancelled;
    }

    public Entity<SWTaskComponent>? TryAddTask(string factionId, string taskProto)
    {
        if (!CheckTask(taskProto, factionId))
        {
            return null;
        }

        return AddTask(factionId, taskProto);
    }
    public Entity<SWTaskComponent>? AddRandomTask(Entity<SWTaskContainerComponent> faction, string factionId,
                                                    List<string>? excludedTasks = null)
    {
        if (faction.Comp.AvailableTasks == null)
        {
            return null;
        }
        if (faction.Comp.CurrentTasks.Count() == faction.Comp.MaxAmountOfTasks)
        {
            return null;
        }
        _prototypeManager.TryIndex(faction.Comp.AvailableTasks, out var tasksSetProto);
        if (tasksSetProto == null)
        {
            return null;
        }
        var proto = _serialization.CreateCopy(tasksSetProto, notNullableOverride: true);
        proto.Weights.Clear();

        foreach (var (taskProto, count) in tasksSetProto.Weights)
        {
            if (excludedTasks != null && excludedTasks.Contains(taskProto))
            {
                continue;
            }

            proto.Weights.Add(taskProto, count);
        }

        var protoFiltered = FilterAvailableTasks(proto, faction);
        //Если доступных заданий не окажется, то мы просто попробуем в следующий раз
        if (protoFiltered.Weights.Count != 0)
        {
            string taskProto = protoFiltered.Pick();
            var task = AddTask(factionId, taskProto);
            return task;
        }
        return null;
    }

    public Entity<SWTaskComponent>? AddTask(string factionId, string taskProto)
    {
        var task = AddTaskNoInit(factionId, taskProto);
        InitTask(task);
        return task;
    }

    public Entity<SWTaskComponent> AddTaskNoInit(string? factionId, string taskProto, bool addToTaskList = true)
    {
        var task = Spawn(taskProto);
        var comp = EnsureComp<SWTaskComponent>(task);

        if (factionId == null)
        {
            return new Entity<SWTaskComponent>(task, comp);
        }

        var tmp = _swFaction.GetFactionEntity(factionId);

        if (tmp == null)
        {
            _sawmill.Error($"Attempted to add task to unknown faction : {factionId}");
            return new Entity<SWTaskComponent>(task, comp);
        }

        if (!TryComp<SWTaskContainerComponent>(tmp.Value.Owner, out var taskComp))
        {
            _sawmill.Error($"Attempted to add task to faction without TaskContainerComponent: {factionId}");
            return new Entity<SWTaskComponent>(task, comp);
        }
        Entity<SWTaskContainerComponent> faction = new(tmp.Value.Owner, taskComp);

        comp.OwningFaction = factionId;
        if (addToTaskList)
        {
            faction.Comp.CurrentTasks.Add(new Entity<SWTaskComponent>(task, comp));
        }
        if (comp.TimeLimit != null)
        {
            comp.TimeOfBlocking = _timing.CurTime + comp.TimeLimit;
        }

        return new Entity<SWTaskComponent>(task, comp);
    }

    public Entity<SWTaskComponent>? InitTask(Entity<SWTaskComponent> task)
    {
        RaiseLocalEvent(task.Owner, new SWTaskInitEvent());
        var ev = new SWTaskProvideDescriptionEvent();
        RaiseLocalEvent(task.Owner, ref ev);
        var ev2 = new SWTaskProvideAdditionalDescriptionEvent(task);
        RaiseLocalEvent(task.Owner, ref ev2);
        return task;
    }
    public List<Entity<SWTaskComponent>> GetFactionTasks(string? faction, bool hideSubtasks = true)
    {
        var res = new List<Entity<SWTaskComponent>>();
        if (faction == null)
        {
            return res;
        }
        Entity<SWFactionComponent>? ent = _swFaction.GetFactionEntity(faction);
        if (ent == null || !TryComp<SWTaskContainerComponent>(ent.Value.Owner, out var taskComp))
        {
            return res;
        }

        if (hideSubtasks)
        {
            res = taskComp.CurrentTasks.Where((x) => x.Comp.ParentTask == null).ToList();
        }
        else
        {
            res = taskComp.CurrentTasks;
        }
        return res;
    }

    public void UpdateTaskProgress(EntityUid task, FixedPoint2 progress)
    {
        var query1 = EntityQueryEnumerator<SWTaskGameruleComponent>();
        query1.MoveNext(out var taskGameruleUid, out var _);
        RaiseLocalEvent(taskGameruleUid, new SWTaskProgressUpdateEvent(task, progress));
    }
}
