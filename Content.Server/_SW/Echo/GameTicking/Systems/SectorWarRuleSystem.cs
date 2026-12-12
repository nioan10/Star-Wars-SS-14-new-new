using System.Linq;
using System.Text;
using Content.Server._SW.TaskSystem;
using Content.Server.Chat.Systems;
using Content.Server.Echo.GameTicking.Rules.Components;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.GridPreloader;
using Content.Server.Maps;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared._SW.Economy.BankSystem;
using Content.Shared._SW.TaskSystem;
using Content.Shared.Echo.GameTicking.Components;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.GameTicking.Rules;
using Content.Shared.Maps;
using Content.Shared.Station.Components;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using static System.Collections.Specialized.BitVector32;

namespace Content.Server.Echo.GameTicking.Systems;

public sealed partial class SectorWarRuleSystem : GameRuleSystem<SectorWarRuleComponent>
{
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ServerGameTicker _sharedGameTicker = default!;
    [Dependency] private SWFactionGameruleSystem _sWFaction = default!;

    public SectorWarRuleComponent? GameRuleSingleton;

    protected override void AppendRoundEndText(Entity<SectorWarRuleComponent> rule, ref RoundEndTextAppendEvent args)
    {
        if (!HasComp<GameRuleComponent>(rule))
            return;

        var component = rule.Comp;
        base.AppendRoundEndText(rule, ref args);
        if (GameRuleSingleton == null)
            return;

        var message = new StringBuilder();
        message.AppendLine("Очки фракций:");
        foreach (var (faction, score) in component.FactionsScore)
        {
            var entfact = _sWFaction.GetFactionEntity(faction);
            if (entfact == null)
            {
                continue;
            }
            message.AppendLine($"{entfact.Value.Comp.Name} : {score} очков");
        }
        args.AddLine(message.AppendLine().ToString());
    }
    protected override void ActiveTick(EntityUid uid, SectorWarRuleComponent comp, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, comp, gameRule, frameTime);

        if (_gameTiming.CurTime >= _sharedGameTicker.RoundStartTimeSpan
                                    + TimeSpan.FromSeconds(comp.StatesEndTimes[comp.CurState])
                                    && comp.CurState != SWSpaceWarGameState.AttackingFull) {
            comp.CurState++;
            DispatchAnnouncements(comp);
        }
    }

    private void DispatchAnnouncements(SectorWarRuleComponent comp)
    {
        List<EntityUid> republicStations = new();
        List<EntityUid> empireStations = new();
        Filter empireFilter = Filter.Empty();
        Filter republicFilter = Filter.Empty();
        var query = EntityQueryEnumerator<CapturableStationComponent>();
        while (query.MoveNext(out var stationUid, out var fact))
        {
            if (fact.Fraction != null && fact.Fraction == "RepublicFaction")
            {
                republicStations.Add(stationUid);
            }

            if (fact.Fraction != null && fact.Fraction == "EmpireFaction")
            {
                empireStations.Add(stationUid);
            }
        }

        foreach (var station in republicStations)
        {
            if (!TryComp<StationDataComponent>(station, out var dataComp))
            {
                continue;
            }

            foreach (var grid in dataComp.Grids)
            {
                republicFilter.AddInGrid(grid);
            }
        }

        _chat.DispatchFilteredAnnouncement(republicFilter,
                         Loc.GetString(comp.RepublicAnnouncementTexts[comp.CurState]),
                         announcementSound: comp.AnnouncementSounds[comp.CurState],
                         sender: Loc.GetString(comp.RepublicSender),
                         colorOverride: comp.RepublicAnnouncementColor);

        foreach (var station in empireStations)
        {
            if (!TryComp<StationDataComponent>(station, out var dataComp))
            {
                continue;
            }

            foreach (var grid in dataComp.Grids)
            {
                empireFilter.AddInGrid(grid);
            }
        }

        _chat.DispatchFilteredAnnouncement(empireFilter,
                    Loc.GetString(comp.EmpireAnnouncementTexts[comp.CurState]),
                    announcementSound: comp.AnnouncementSounds[comp.CurState],
                    sender: Loc.GetString(comp.EmpireSender),
                    colorOverride: comp.EmpireAnnouncementColor);
    }

    protected override void Added(Entity<SectorWarRuleComponent, GameRuleComponent> rule, ref GameRuleAddedEvent args)
    {
        var uid = rule.Owner;
        var component = rule.Comp1;
        var gameRule = rule.Comp2;

        GameRuleSingleton = component;
        var maps = new List<GameMapPrototype>();


        //foreach (var map in component.Maps)
        //{
        //    var gameMap = _prototypeManager.Index(map);
        //    maps.Add(gameMap);
        //    _map.CreateMap(out var mapId);
        //    GameTicker.LoadGameMap(gameMap, mapId, new MapLoadOptions { LoadMap = true, DoMapInit = true });
        //    //_map.InitializeMap(mapId);
        //    //_gameTicker.LoadGameMap(_prototype.Index<GameMapPrototype>(map.Id), mapId, null);
        //    _map.SetPaused(mapId, false);
        //    Log.Info($"Created map {mapId} for {ToPrettyString(uid):rule}");
        //    /*
        //    if (gameMap.MapPath is var path)
        //    {
        //        var options = new MapLoadOptions { LoadMap = true };
        //        if (!_mapLoader.TryLoad(mapId, path.ToString(), out var roots, options))
        //        {
        //            Log.Error($"Failed to load map from {path}!");
        //            Del(mapUid);
        //            ForceEndSelf(uid, gameRule);
        //            return;
        //        }

        //        grids = roots;
        //    }
        //    */
        //    //_map.SetPaused(mapId, false);
        //    var station = _stationSystem.GetStationInMap(mapId);
        //    if (station != null)
        //    {
        //        EnsureComp<CapturableStationComponent>(station.Value);
        //    }
        //    var ev = new LoadingMapsEvent(maps);
        //    RaiseLocalEvent(uid, ev);
        //}
    }

    protected override void Started(Entity<SectorWarRuleComponent, GameRuleComponent> rule, ref GameRuleStartedEvent args)
    {
        var uid = rule.Owner;
        var component = rule.Comp1;
        var gameRule = rule.Comp2;

        base.Started(rule, ref args);
        var factions = _sWFaction.GetFactions();
        foreach (var (id, faction) in factions)
        {
            if (faction == null) continue;
            if (!TryComp<SWBankAccountContainerComponent>(faction, out var comp)) continue;

            comp.CurrentAmount = component.StartBalance;
        }

        foreach (var (factionid, _) in factions)
        {
            component.FactionsScore[factionid] = 0;
        }
    }
}
