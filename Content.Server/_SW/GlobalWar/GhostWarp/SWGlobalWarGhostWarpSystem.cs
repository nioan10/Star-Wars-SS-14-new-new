using Content.Shared.Ghost.Components;
using Content.Server.Administration.Managers;
using Content.Server.Ghost;
using Robust.Shared.Player;
using Content.Server.Popups;
using Content.Shared._SW.GlobalWar;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Warps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._SW.GlobalWar.GhostWarp;

/// <summary>
/// Lists every surface and orbit of the campaign in the ghost warp menu, loaded or not. A ghost that warps to one is
/// placed at its planetary teleporter and keeps the map awake while it stays there, so it can watch and move.
/// </summary>
public sealed partial class SWGlobalWarGhostWarpSystem : EntitySystem
{
    [Dependency] private SWGlobalWarGameruleSystem _rules = default!;
    [Dependency] private SWGlobalWarPlanetSystem _planets = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private const string LeaseReason = "ghost-warp";

    private readonly Dictionary<(EntityUid Planet, SWGlobalWarPlanetLocation Location), EntityUid> _beacons = new();
    private readonly Dictionary<EntityUid, SWGlobalWarLocationLease> _watchers = new();
    private readonly List<EntityUid> _left = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _beacons.Clear();
            _watchers.Clear();
        });
    }

    public bool IsCampaignBeacon(EntityUid beacon)
    {
        if (!_rules.TryGetGlobalWarGamerule(out var rule) ||
            !TryComp<SWGlobalWarGhostWarpComponent>(beacon, out var warp) ||
            !_beacons.TryGetValue((warp.Planet, warp.Location), out var registered) || registered != beacon ||
            TerminatingOrDeleted(warp.Planet))
            return false;

        foreach (var planet in rule.Comp.PlanetEntities.Values)
        {
            if (planet == warp.Planet)
                return true;
        }
        return false;
    }

    public bool PrepareWarp(ICommonSession session, EntityUid ghost, EntityUid beacon)
    {
        if (!IsCampaignBeacon(beacon) || !TryComp<SWGlobalWarGhostWarpComponent>(beacon, out var warp))
            return false;

        var loaded = _planets.TryGetPlanetMap(warp.Planet, warp.Location, out _);
        if ((!loaded && !_admins.HasAdminFlag(session, AdminFlags.Admin)) ||
            !TryWatch(ghost, warp.Planet, warp.Location, out var map))
        {
            _popup.PopupEntity(Loc.GetString(loaded ? "sw-global-war-ghost-warp-failed" : "sw-global-war-ghost-warp-unloaded"), ghost, ghost);
            return false;
        }

        _transform.SetCoordinates(beacon, ArrivalPoint(map));
        return true;
    }

    private bool TryWatch(EntityUid ghost, EntityUid planet, SWGlobalWarPlanetLocation location, out EntityUid map)
    {
        map = default;
        Release(ghost);
        if (!_planets.TryAcquireLocationLease(planet, location, ghost, Guid.NewGuid(), LeaseReason, out var lease))
            return false;
        _watchers[ghost] = lease;
        map = lease.Map;
        return true;
    }

    private void Release(EntityUid ghost)
    {
        if (_watchers.Remove(ghost, out var lease))
            _planets.ReleaseLocationLease(lease);
    }

    /// <summary>The planetary teleporter of the location, else the middle of its largest grid.</summary>
    private EntityCoordinates ArrivalPoint(EntityUid map)
    {
        var teleporters = AllEntityQuery<SWGlobalWarPlanetTeleporterComponent, TransformComponent>();
        while (teleporters.MoveNext(out _, out var transform))
        {
            if (transform.MapUid == map)
                return transform.Coordinates;
        }

        EntityUid? best = null;
        var size = -1f;
        var grids = AllEntityQuery<MapGridComponent, TransformComponent>();
        while (grids.MoveNext(out var uid, out var grid, out var transform))
        {
            if (transform.MapUid != map || grid.LocalAABB.MaxDimension <= size)
                continue;
            size = grid.LocalAABB.MaxDimension;
            best = uid;
        }

        return best is { } found
            ? new EntityCoordinates(found, Comp<MapGridComponent>(found).LocalAABB.Center)
            : new EntityCoordinates(map, default);
    }

    /// <summary>One beacon per surface and orbit of the active rule; a destroyed map takes its beacon with it.</summary>
    public void EnsureBeacons()
    {
        if (!_rules.TryGetGlobalWarGamerule(out var rule))
            return;

        foreach (var (id, planet) in rule.Comp.PlanetEntities)
        {
            var prototype = _prototypes.Index(id);
            foreach (var location in new[] { SWGlobalWarPlanetLocation.Surface, SWGlobalWarPlanetLocation.Orbit })
            {
                if ((location == SWGlobalWarPlanetLocation.Surface ? prototype.Surface : prototype.Orbit) == null ||
                    _beacons.TryGetValue((planet, location), out var existing) && !TerminatingOrDeleted(existing))
                    continue;

                var beacon = Spawn(null, MapCoordinates.Nullspace);
                var warp = AddComp<SWGlobalWarGhostWarpComponent>(beacon);
                warp.Planet = planet;
                warp.Location = location;
                AddComp<WarpPointComponent>(beacon);
                EntityManager.System<MetaDataSystem>().SetEntityName(beacon, Loc.GetString(
                    location == SWGlobalWarPlanetLocation.Surface
                        ? "sw-global-war-ghost-warp-surface"
                        : "sw-global-war-ghost-warp-orbit",
                    ("planet", Name(planet))));
                _beacons[(planet, location)] = beacon;
            }
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_watchers.Count == 0)
            return;

        // A ghost holds its location only while it stays on that map.
        foreach (var (ghost, lease) in _watchers)
        {
            if (TerminatingOrDeleted(ghost) || !HasComp<GhostComponent>(ghost) || Transform(ghost).MapUid != lease.Map)
                _left.Add(ghost);
        }
        foreach (var ghost in _left)
            Release(ghost);
        _left.Clear();
    }
}
