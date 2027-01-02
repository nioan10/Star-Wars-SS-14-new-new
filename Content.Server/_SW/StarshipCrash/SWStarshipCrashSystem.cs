using Content.Server._SW.Artillery;
using Content.Server._SW.Holocomm;
using System.Numerics;
using System.Linq;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Content.Shared.Ghost.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Robust.Shared.Containers;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.Physics.Components;
using Content.Server.Chat.Systems;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Maps;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.Station.Components;
using Content.Shared._SW.StarshipCrash;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Server.GameStates;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Localization;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._SW.StarshipCrash;

[RegisterComponent]
public sealed partial class SWStarshipCrashServerComponent : Component
{
    [DataField] public SoundSpecifier RadioNeutral = new SoundPathSpecifier("/Audio/_SW/Effects/StarshipCrash/radio-neutral.ogg");
    [DataField] public string Explosion = "SWStarshipCrashExplosion";
    [DataField] public float Intensity = 750f;
    [DataField] public float MaxIntensity = 100f;
    [DataField] public SoundSpecifier DescentSound = new SoundPathSpecifier("/Audio/_SW/Effects/StarshipCrash/descent.ogg");
    [DataField] public SoundSpecifier DebrisSound = new SoundPathSpecifier("/Audio/_SW/Effects/StarshipCrash/debris.ogg");
    [DataField] public SoundSpecifier FlightSound = new SoundPathSpecifier("/Audio/Effects/Shuttle/shuttle_impact3.ogg");
    [DataField] public List<ProtoId<SWStarshipCrashShipPrototype>> Ships = new();
    public EntityUid Grid;
    public MapId Map;
    public Vector2 Center;
    public HashSet<string>? AutomaticGroundTiles;
    public bool DescentPlayed;
    public bool FlightPlayed;
    public bool DebrisPlayed;
    public bool Impacted;
    public bool LootSpawned;
    public bool GlobalPvsRemoved;
    public MapCoordinates ImpactPosition;
    public TimeSpan NextExplosionCheck;
    public Dictionary<EntityCoordinates, EntityUid> WreckPositions = new();
}

public sealed partial class SWStarshipCrashSystem : EntitySystem
{
    [Dependency] private SWHolocommSystem _holocomm = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ILocalizationManager _localization = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ExplosionSystem _explosions = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private PvsOverrideSystem _pvs = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private PowerCellSystem _cells = default!;
    [Dependency] private SharedBatterySystem _battery = default!;
    [Dependency] private IGameMapManager _gameMap = default!;
    [Dependency] private ServerStationSystem _stations = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedRoofSystem _roof = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWStarshipCrashComponent, MapInitEvent>(OnMapInit);
    }

    private Vector2 GridPosition(TransformComponent xform, EntityUid grid) => xform.ParentUid == grid
        ? xform.LocalPosition
        : _transform.ToCoordinates(grid, _transform.ToMapCoordinates(xform.Coordinates)).Position;

    private void OnMapInit(Entity<SWStarshipCrashComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);
        if (ent.Comp.Active || !TryComp<SWStarshipCrashServerComponent>(ent, out var state) ||
            xform.GridUid is not { } grid || xform.MapID == MapId.Nullspace || !HasComp<MapGridComponent>(grid))
        {
            QueueDel(ent);
            return;
        }
        var selected = ChooseShip(state);
        if (selected == null)
        {
            QueueDel(ent);
            return;
        }
        state.Grid = grid;
        state.Map = xform.MapID;
        state.Center = GridPosition(xform, grid);

        ent.Comp.StartedAt = _timing.CurTime;
        ent.Comp.Heading = _random.NextFloat(0f, MathF.PI * 2f);
        ent.Comp.Seed = _random.Next(0, int.MaxValue);
        ent.Comp.Variant = selected.ID;
        ent.Comp.Active = true;
        Dirty(ent);
        _pvs.AddGlobalOverride(ent.Owner);

        if (HasComp<SWSilentAdminEffectComponent>(ent))
            return;

        var filter = CrashRadioRecipients(ent.Owner, state.Map);
        var ghosts = Filter.Empty().AddWhereAttachedEntity(uid =>
            HasComp<GhostComponent>(uid) && Transform(uid).MapID == state.Map);
        if (filter.Count == 0 && ghosts.Count == 0)
            return;
        var station = _stations.GetOwningStation(ent);
        var balmora = _gameMap.GetSelectedMap()?.ID is "oldBalmora" or "newBalmora" &&
                      station is { } owner && HasComp<StationEventEligibleComponent>(owner);
        var key = balmora ? selected.Warning.Id : "sw-starship-crash-warning-neutral";
        if (filter.Count > 0)
        {
            var mapPosition = _transform.ToMapCoordinates(xform.Coordinates).Position;
            _chat.DispatchFilteredAnnouncement(filter,
                Loc.GetString(key, ("x", (int) mapPosition.X), ("y", (int) mapPosition.Y), ("seconds", (int) ent.Comp.ImpactDelay)),
                ent, Loc.GetString(balmora ? "sw-starship-crash-sender-balmora" : "sw-starship-crash-sender"), playSound: false);
        }
        var sound = balmora ? selected.Radio : state.RadioNeutral;
        var listeners = Filter.Empty().Merge(filter).Merge(ghosts);
        if (listeners.Count > 0)
            _audio.PlayGlobal(sound, listeners, true, sound.Params);
    }

    private SWStarshipCrashShipPrototype? ChooseShip(SWStarshipCrashServerComponent state)
    {
        var ships = new List<SWStarshipCrashShipPrototype>();
        var totalWeight = 0;
        foreach (var id in state.Ships)
        {
            if (!ProtoMan.TryIndex(id, out var ship) || ship.Weight <= 0 || ship.Weight > int.MaxValue - totalWeight ||
                string.IsNullOrWhiteSpace(ship.Warning.Id) || !_localization.HasString(ship.Warning.Id) ||
                string.IsNullOrWhiteSpace(ship.Texture.CanonPath) || ship.Radio == null ||
                !float.IsFinite(ship.CropTop) || ship.CropTop < 0f ||
                !float.IsFinite(ship.NozzleX) || !float.IsFinite(ship.NozzleY) ||
                ship.Loot.Count == 0 || ship.Loot.Any(loot => !ProtoMan.HasIndex(loot)) ||
                ship.Scrap.Any(scrap => !ProtoMan.HasIndex(scrap)) ||
                (ship.Recorder is { } recorder && !ProtoMan.HasIndex(recorder)))
                continue;
            ships.Add(ship);
            totalWeight += ship.Weight;
        }
        if (totalWeight == 0)
            return null;
        var choice = _random.Next(totalWeight);
        foreach (var ship in ships)
        {
            if (choice < ship.Weight)
            {
                return ship;
            }
            choice -= ship.Weight;
        }
        return null;
    }

    private Filter CrashRadioRecipients(EntityUid source, MapId map)
    {
        var filter = Filter.Empty();
        var radios = EntityQueryEnumerator<ActiveRadioComponent, TransformComponent>();
        while (radios.MoveNext(out var radioUid, out var radio, out var radioTransform))
        {
            if (radioTransform.MapID != map)
                continue;
            var observer = HasComp<GhostComponent>(radioUid) && HasComp<IntrinsicRadioReceiverComponent>(radioUid);
            if (!observer && TryComp<HeadsetComponent>(radioUid, out var headset))
            {
                if (!headset.Enabled || !headset.IsEquipped)
                    continue;
            }
            else if (!observer && (!TryComp<RadioSpeakerComponent>(radioUid, out var speaker) || !speaker.Enabled))
                continue;
            if (!_power.IsPowered(radioUid))
                continue;
            if (HasComp<PowerCellSlotComponent>(radioUid) || HasComp<BatteryComponent>(radioUid))
            {
                if (!_cells.TryGetBatteryFromEntityOrSlot(radioUid, out var battery) || _battery.GetCharge(battery.Value.Owner).Charge <= 0)
                    continue;
            }
            // Observers have an intrinsic receiver; other receivers must be held or worn.
            EntityUid holder;
            if (observer) holder = radioUid;
            else
            {
                if (!_containers.TryGetContainingContainer(radioUid, out var container)) continue;
                holder = container.Owner;
                if (!IsHeldOrEquipped(holder, radioUid)) continue;
            }
            if (!TryComp<ActorComponent>(holder, out var actor) || Transform(holder).MapID != map)
                continue;
            // Emergency broadcasts bypass station telecoms; device frequencies still determine jamming.
            var channels = radio.ReceiveAllChannels
                ? radio.Channels.Append(new ProtoId<RadioChannelPrototype>("Handheld"))
                : radio.Channels.AsEnumerable();
            foreach (var channelId in channels)
            {
                if (!ProtoMan.TryIndex(channelId, out RadioChannelPrototype? channel))
                    continue;
                if (!_holocomm.CanReceiveAnnouncement(source, radioUid, channel, true))
                    continue;
                filter.AddPlayer(actor.PlayerSession);
                break;
            }
        }
        return filter;
    }

    private bool IsHeldOrEquipped(EntityUid holder, EntityUid item)
    {
        foreach (var held in _hands.EnumerateHeld((holder, null)))
            if (held == item)
                return true;
        if (_inventory.TryGetContainerSlotEnumerator((holder, null), out var slots))
            while (slots.NextItem(out var equipped))
                if (equipped == item)
                    return true;
        return false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<SWStarshipCrashComponent, SWStarshipCrashServerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var crash, out var state, out var xform))
        {
            if (!crash.Active || xform.GridUid != state.Grid || xform.MapID != state.Map ||
                !HasComp<MapGridComponent>(state.Grid) || Vector2.DistanceSquared(GridPosition(xform, state.Grid), state.Center) > 0.0001f)
            {
                QueueDel(uid);
                continue;
            }
            if (MetaData(uid).EntityPaused)
                continue;
            var elapsed = (float) (_timing.CurTime - crash.StartedAt).TotalSeconds;
            if (!state.DescentPlayed && elapsed >= crash.ImpactDelay - 5.5f)
            {
                state.DescentPlayed = true;
                var pos = _transform.ToMapCoordinates(xform.Coordinates);
                _audio.PlayStatic(state.DescentSound, Filter.Pvs(pos).AddInRange(pos, 48f), xform.Coordinates, true,
                    state.DescentSound.Params.WithMaxDistance(48f).WithReferenceDistance(8f).WithRolloffFactor(0.35f));
            }
            if (!state.FlightPlayed && elapsed >= crash.ImpactDelay - 3f)
            {
                state.FlightPlayed = true;
                var pos = _transform.ToMapCoordinates(xform.Coordinates);
                _audio.PlayStatic(state.FlightSound, Filter.Pvs(pos).AddInRange(pos, 48f), xform.Coordinates, true,
                    state.FlightSound.Params.WithMaxDistance(48f));
            }
            if (!state.Impacted && elapsed >= crash.ImpactDelay)
            {
                state.Impacted = true;
                state.ImpactPosition = _transform.ToMapCoordinates(xform.Coordinates);
                _explosions.QueueExplosion(state.ImpactPosition, state.Explosion,
                    state.Intensity, 5f, state.MaxIntensity, uid, maxTileBreak: 1, canCreateVacuum: false);
                SpawnCrashWreckage(crash, state);
            }
            if (state.Impacted && !state.DebrisPlayed && elapsed >= crash.ImpactDelay + 0.7f)
            {
                state.DebrisPlayed = true;
                var pos = _transform.ToMapCoordinates(xform.Coordinates);
                _audio.PlayStatic(state.DebrisSound, Filter.Pvs(pos).AddInRange(pos, 40f), xform.Coordinates, true,
                    state.DebrisSound.Params.WithMaxDistance(40f).WithReferenceDistance(6f).WithRolloffFactor(0.5f));
            }
            if (state.Impacted && !state.LootSpawned && _timing.CurTime >= state.NextExplosionCheck)
            {
                state.NextExplosionCheck = _timing.CurTime + TimeSpan.FromSeconds(elapsed >= crash.ImpactDelay + 8f ? 1 : 0.2);
                if (!_explosions.IsSWCrashExplosionPending(uid, state.Explosion, state.ImpactPosition))
                {
                    state.LootSpawned = true;
                    SpawnCrashLoot(crash, state);
                }
                else if (elapsed >= crash.ImpactDelay + 8f && !state.GlobalPvsRemoved)
                {
                    state.GlobalPvsRemoved = true;
                    _pvs.RemoveGlobalOverride(uid);
                }
            }
            if (state.LootSpawned && elapsed >= crash.ImpactDelay + 8f)
                QueueDel(uid);
        }
    }

    private void SpawnCrashWreckage(SWStarshipCrashComponent crash, SWStarshipCrashServerComponent state)
    {
        var positions = FindLootPositions(state.Grid, state.Center, crash.Heading, crash.Seed, state.AutomaticGroundTiles);
        var random = new Random(crash.Seed);
        float Jitter(float range) => (float) (random.NextDouble() * 2 - 1) * range;
        // Reserve the first two positions for surviving crates.
        var near = positions.Skip(2).OrderBy(p => Vector2.DistanceSquared(p.Position, state.Center)).ToList();
        if (near.Count > 0)
        {
            var separated = near.Where(p => positions.Take(2).All(c => Vector2.DistanceSquared(p.Position, c.Position) >= 6.25f)).ToList();
            var enginePosition = separated.Count > 0 ? separated[0] : near[0];
            var engine = Spawn("SWStarshipCrashEngine", enginePosition);
            _transform.SetLocalRotation(engine, new Angle(crash.Heading + Jitter(0.65f)));
            state.WreckPositions.Add(enginePosition, engine);
            near.Remove(enginePosition);
        }
        // Each section uses a different clear tile; spread along and across the flight path.
        var forward = new Vector2(MathF.Cos(crash.Heading), MathF.Sin(crash.Heading));
        var side = new Vector2(-forward.Y, forward.X);
        var sections = new (string Prototype, Vector2 Offset)[]
        {
            ("SWStarshipCrashHull", forward * (-2f + Jitter(1f)) + side * Jitter(1.5f)),
            ("SWStarshipCrashWing", forward * Jitter(1.5f) + side * (3f + Jitter(1f))),
            ("SWStarshipCrashCockpit", forward * (3f + Jitter(1f)) + side * (-2f + Jitter(1f))),
        };
        foreach (var (prototype, offset) in sections)
        {
            if (near.Count == 0)
                break;
            var target = state.Center + offset;
            var separated = near.Where(p => positions.Take(2).All(c => Vector2.DistanceSquared(p.Position, c.Position) >= 6.25f) &&
                                            state.WreckPositions.Keys.All(w => Vector2.DistanceSquared(p.Position, w.Position) >= 6.25f)).ToList();
            var position = (separated.Count > 0 ? separated : near).MinBy(p => Vector2.DistanceSquared(p.Position, target));
            var wreck = Spawn(prototype, position);
            _transform.SetLocalRotation(wreck, new Angle(crash.Heading + Jitter(0.85f)));
            state.WreckPositions.Add(position, wreck);
            near.Remove(position);
        }
    }

    private void SpawnCrashLoot(SWStarshipCrashComponent crash, SWStarshipCrashServerComponent state)
    {
        if (crash.Variant is not { } variant || !ProtoMan.TryIndex(variant, out var ship))
            return;
        var loot = ship.Loot;
        var positions = FindLootPositions(state.Grid, state.Center, crash.Heading, crash.Seed, state.AutomaticGroundTiles)
            .Where(p => !state.WreckPositions.ContainsKey(p)).ToList();
        var fallback = new EntityCoordinates(state.Grid, state.Center);
        var fallbackTile = new Vector2i((int) MathF.Floor(state.Center.X), (int) MathF.Floor(state.Center.Y));
        var fallbackInWater = false;
        if (state.AutomaticGroundTiles != null && TryComp<MapGridComponent>(state.Grid, out var mapGrid))
        {
            foreach (var anchored in _map.GetAnchoredEntities(state.Grid, mapGrid, fallbackTile))
            {
                if (HasWaterCover(anchored))
                {
                    fallbackInWater = true;
                    break;
                }
            }
        }
        // If all clear cells disappeared, reserve the fallback for the primary crate.
        if (positions.Count == 0 && !fallbackInWater && state.WreckPositions.TryGetValue(fallback, out var blockingWreck))
        {
            QueueDel(blockingWreck);
            state.WreckPositions.Remove(fallback);
        }
        var cargo = loot;
        var used = new HashSet<EntityCoordinates>();
        for (var i = 0; i < cargo.Count; i++)
        {
            // Preserve the primary cargo if nothing is clear; optional crates need distinct tiles.
            if (i >= positions.Count && (i > 0 || fallbackInWater))
                break;
            var destination = i < positions.Count ? positions[i] : fallback;
            used.Add(destination);
            Spawn(cargo[i], destination);
        }
        var near = positions.Where(p => !used.Contains(p) && !state.WreckPositions.ContainsKey(p))
            .OrderBy(p => Vector2.DistanceSquared(p.Position, state.Center)).ToList();
        foreach (var proto in ship.Scrap)
        {
            if (near.Count == 0)
                continue;
            Spawn(proto, near[0]);
            near.RemoveAt(0);
        }
        if (ship.Recorder is { } recorder && (positions.Count > 0 || !fallbackInWater))
        {
            // Reuse a dry cargo position before falling back to the impact point.
            Spawn(recorder, near.Count > 0 ? near[0] : positions.Count > 0 ? positions[0] : fallback);
        }
    }

    private bool HasWaterCover(EntityUid entity) =>
        HasComp<FloorOccluderComponent>(entity) && HasComp<SpeedModifierContactsComponent>(entity);

    public bool IsBlockedTile(EntityUid grid, MapGridComponent mapGrid, Vector2i tile)
    {
        foreach (var anchored in _map.GetAnchoredEntities(grid, mapGrid, tile))
        {
            if (HasWaterCover(anchored) || TryComp<PhysicsComponent>(anchored, out var body) && body.Hard)
                return true;
        }
        return false;
    }

    // Bounded flood fill keeps the thrown cargo on dry, uncovered and connected floor.
    private List<EntityCoordinates> FindLootPositions(EntityUid grid, Vector2 center, float heading, int seed, HashSet<string>? automaticGroundTiles)
    {
        var result = new List<EntityCoordinates>();
        if (!TryComp<MapGridComponent>(grid, out var mapGrid))
            return result;
        TryComp<RoofComponent>(grid, out var roof);
        var origin = new Vector2i((int) MathF.Floor(center.X), (int) MathF.Floor(center.Y));
        var visited = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        var points = new List<Vector2i>();
        var directions = new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) };
        var allowRoof = false;
        bool IsClear(Vector2i tile)
        {
            var coords = _map.GridTileToLocal(grid, mapGrid, tile);
            if (!_map.TryGetTileRef(grid, mapGrid, coords, out var tileRef) || tileRef.Tile.IsEmpty ||
                _tiles[tileRef.Tile.TypeId] is not ContentTileDefinition def ||
                (automaticGroundTiles != null && !automaticGroundTiles.Contains(def.ID)) ||
                def.ID.Contains("water", StringComparison.OrdinalIgnoreCase) ||
                def.ID.Contains("lava", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!allowRoof && roof != null && _roof.IsRooved(new Entity<MapGridComponent, RoofComponent>(grid, mapGrid, roof), tile))
                return false;
            return !IsBlockedTile(grid, mapGrid, tile);
        }
        // If the impact itself is obstructed, choose the nearest open tile as the search root.
        for (var pass = 0; pass < 2 && queue.Count == 0; pass++)
        {
            // Manual strikes inside a building still need accessible loot.
            allowRoof = pass == 1;
            for (var radius = 0; radius <= 8 && queue.Count == 0; radius++)
            for (var x = -radius; x <= radius && queue.Count == 0; x++)
            for (var y = -radius; y <= radius && queue.Count == 0; y++)
            {
                var candidate = origin + new Vector2i(x, y);
                if (!IsClear(candidate))
                    continue;
                visited.Add(candidate);
                queue.Enqueue(candidate);
            }
        }
        while (queue.TryDequeue(out var current))
        {
            points.Add(current);
            foreach (var direction in directions)
            {
                var next = current + direction;
                if (Math.Abs(next.X - origin.X) > 8 || Math.Abs(next.Y - origin.Y) > 8 ||
                    !visited.Add(next) || !IsClear(next))
                    continue;
                queue.Enqueue(next);
            }
        }
        // If a roof alone leaves only one clear tile, try its immediate neighbours.
        if (points.Count == 1 && !allowRoof)
        {
            allowRoof = true;
            foreach (var direction in directions)
            {
                var candidate = points[0] + direction;
                if (Math.Abs(candidate.X - origin.X) <= 8 && Math.Abs(candidate.Y - origin.Y) <= 8 && IsClear(candidate))
                    points.Add(candidate);
            }
        }
        var forward = new Vector2(MathF.Cos(heading), MathF.Sin(heading));
        var random = new Random(seed);
        var ordered = points.Select(p => (Tile: p, Offset: new Vector2(p.X - origin.X, p.Y - origin.Y), Jitter: random.NextDouble() * 3))
            .Where(p => p.Offset.Length() is >= 6f and <= 8f && Vector2.Dot(p.Offset, forward) > 0f)
            .OrderByDescending(p => Vector2.Dot(p.Offset, forward) - MathF.Abs(p.Offset.Length() - 7f) + p.Jitter);
        var selected = new HashSet<Vector2i>();
        foreach (var point in ordered)
        {
            selected.Add(point.Tile);
            result.Add(_map.GridTileToLocal(grid, mapGrid, point.Tile));
        }
        foreach (var candidate in points.Select(p => (Tile: p, Jitter: random.NextDouble() * 4))
                     .OrderByDescending(p => (p.Tile.X - origin.X) * (p.Tile.X - origin.X) +
                                             (p.Tile.Y - origin.Y) * (p.Tile.Y - origin.Y) + p.Jitter))
        {
            if (selected.Add(candidate.Tile))
                result.Add(_map.GridTileToLocal(grid, mapGrid, candidate.Tile));
        }
        // Spread the two crates apart when the available terrain permits it.
        if (result.Count > 2)
        {
            var second = result.FindIndex(1, p => Vector2.DistanceSquared(p.Position, result[0].Position) >= 6.25f);
            if (second > 1)
                (result[1], result[second]) = (result[second], result[1]);
        }
        return result;
    }
}
