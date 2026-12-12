using Content.Server._SW.TaskSystem;
using Content.Server.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking;

namespace Content.Server._SW.Cultist;

public sealed partial class SWCultistRoundEndSystem : EntitySystem
{
    [Dependency] private SWCultistGameRuleSystem _cultists = default!;
    [Dependency] private GameTicker _ticker = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundEndTextAppendEvent>(OnRoundEndText, before: [typeof(SWTasksGameRuleSystem)]);
    }

    private void OnRoundEndText(ref RoundEndTextAppendEvent args)
    {
        if (_ticker.RunLevel != GameRunLevel.PostRound)
            return;
        var rules = AllEntityQuery<SWCultistGameRuleComponent>();
        while (rules.MoveNext(out var uid, out var rule))
        {
            if (HasComp<GameRuleComponent>(uid))
                _cultists.AppendCultistRoundEndText(uid, rule, ref args);
        }
    }
}
