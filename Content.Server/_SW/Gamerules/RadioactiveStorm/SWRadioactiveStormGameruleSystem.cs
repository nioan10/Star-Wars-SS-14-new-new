using Content.Shared.GameTicking.Rules;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking.Rules;
using Content.Server.Weather;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking.Components;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Weather;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Content.Server._SW.Gamerules.RadioactiveStorm;
public sealed partial class SWRadioactiveStormGameruleSystem : GameRuleSystem<SWRadioactiveStormGameruleComponent>
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedRoofSystem _roofSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private WeatherSystem _sharedWeatherSystem = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IChatManager _chatManager = default!;

    public void TriggerStorm(EntityUid caller)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out _, out var comp, out _, out _))
        {
            if (comp.IsTriggered)
            {
                continue;
            }

            comp.IsTriggered = true;
            comp.AffectedMaps.Add(Transform(caller).MapID);
            comp.TimeOfStart = _timing.CurTime + comp.DelayBetweenTriggerAndStarting;
            comp.TimeOfEnd = comp.TimeOfStart + comp.Duration;
            _chatManager.DispatchServerAnnouncement(Loc.GetString(comp.StartAnnouncementId), colorOverride: comp.Color);
        }
    }
    public void StartStorm(SWRadioactiveStormGameruleComponent component)
    {
        if (component.InProgress)
        {
            return;
        }

        component.InProgress = true;
        foreach (var map in component.AffectedMaps)
        {
            _sharedWeatherSystem.TrySetWeather(map, component.WeatherId, out _, component.Duration);
        }
    }

    protected override void ActiveTick(EntityUid uid, SWRadioactiveStormGameruleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        if (component.TimeOfStart != null && _timing.CurTime >= component.TimeOfStart && !component.InProgress)
        {
            StartStorm(component);
        }

        if (component.TimeOfEnd != null && _timing.CurTime >= component.TimeOfEnd && component.InProgress)
        {
            EndStorm(component);
        }

        if (!component.InProgress)
        {
            return;
        }

        if (_timing.CurTime <= component.NextTimeDamageApplied)
        {
            return;
        }

        // The first component drives the walk: few mobs, tens of thousands of damageable entities.
        var query = EntityQueryEnumerator<MobStateComponent, DamageableComponent>();

        while (query.MoveNext(out var entity, out var _, out var _))
        {
            _transformSystem.TryGetGridTilePosition(entity, out var tilePosition);
            var grid = _transformSystem.GetGrid(entity);

            if (grid == null)
            {
                continue;
            }

            if (!TryComp<MapGridComponent>(grid, out var gridComp))
            {
                continue;
            }

            if (!component.AffectedMaps.Contains(Transform(entity).MapID))
            {
                continue;
            }

            if (!TryComp<RoofComponent>(grid, out var roofComp))
            {
                _damageableSystem.TryChangeDamage(entity, component.Damage);
                continue;
            }

            var ent = new Entity<MapGridComponent, RoofComponent>(grid.Value, gridComp, roofComp);
            if (!_roofSystem.IsRooved(ent, tilePosition) && _timing.CurTime >= component.NextTimeDamageApplied)
            {
                _damageableSystem.TryChangeDamage(entity, component.Damage);
            }
        }
        component.NextTimeDamageApplied = _timing.CurTime + component.Cooldown;
    }

    public void EndStorm(SWRadioactiveStormGameruleComponent component)
    {
        if (!component.InProgress)
        {
            return;
        }
        _chatManager.DispatchServerAnnouncement(Loc.GetString(component.EndAnnouncementId), colorOverride: component.Color);

        component.InProgress = false;
        component.IsTriggered = false;
        component.TimeOfStart = null;
        component.TimeOfEnd = null;
        foreach (var map in component.AffectedMaps)
        {
            _sharedWeatherSystem.TrySetWeather(map, null, out _);
        }
    }
}
