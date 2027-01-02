using System.Linq;
using System.Numerics;
using Content.Server.Explosion.EntitySystems;
using Content.Server._SW.FieldGenerators;
using Content.Shared._SW.Artillery;
using Content.Shared.Radio;
using Robust.Shared.Prototypes;
using Robust.Server.Audio;
using Robust.Server.GameStates;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._SW.Artillery;

public sealed partial class SWAirstrikeSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MapSystem _maps = default!;
    [Dependency] private ExplosionSystem _explosions = default!;
    [Dependency] private SWFieldGeneratorSystem _fields = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private PvsOverrideSystem _pvs = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWAirstrikeComponent, MapInitEvent>(OnInit);
    }

    private void OnInit(Entity<SWAirstrikeComponent> ent, ref MapInitEvent args)
    {
        var x = Transform(ent);
        if (x.GridUid is not { } grid || x.MapID == MapId.Nullspace || !TryComp<MapGridComponent>(grid, out var mapGrid))
        {
            QueueDel(ent);
            return;
        }
        var state = EnsureComp<SWAirstrikeRuntimeComponent>(ent);
        if (!ent.Comp.SignalFlare &&
            (!float.IsFinite(state.ImpactTotalIntensity) || state.ImpactTotalIntensity <= 0f ||
             !float.IsFinite(state.ImpactIntensitySlope) || state.ImpactIntensitySlope <= 0f ||
             !float.IsFinite(state.ImpactMaxTileIntensity) || state.ImpactMaxTileIntensity <= 0f))
        {
            Log.Error($"Airstrike {ent.Owner} has invalid explosion settings; removing marker.");
            QueueDel(ent);
            return;
        }
        state.Grid = grid;
        state.Map = x.MapID;
        state.Center = _transform.ToCoordinates(grid, _transform.ToMapCoordinates(x.Coordinates)).Position;
        var forward = (_transform.GetWorldRotation(x) - _transform.GetWorldRotation(grid)).ToWorldVec();
        ent.Comp.Course = forward;
        if (!ent.Comp.SignalFlare)
        {
            var side = new Vector2(-forward.Y, forward.X);
            var points = new List<Vector2>();
            var times = new List<float>();
            // Three independent points in each 15-tile segment per aircraft.
            for (var row = 0; row < 3; row++)
            for (var segment = 0; segment < 4; segment++)
            for (var charge = 0; charge < 3; charge++)
            {
                for (var attempt = 0; attempt < 360; attempt++)
                {
                    var along = -30f + segment * 15f + _random.NextFloat(0f, 15f);
                    var lateral = (row - 1) * SWAirstrikeComponent.WingOffset + _random.NextFloat(-3.8f, 3.8f);
                    var point = forward * along + side * lateral;
                    var minimumDistance = attempt < 120 ? 2.5f : attempt < 240 ? 2f : 1.5f;
                    if (points.Any(existing => Vector2.DistanceSquared(existing, point) < minimumDistance * minimumDistance))
                        continue;

                    points.Add(point);
                    var dropTime = SWAirstrikeComponent.CenterTime + along / SWAirstrikeComponent.Speed +
                                   (row == 1 ? 0f : SWAirstrikeComponent.WingLag);
                    var target = new EntityCoordinates(grid, state.Center + point);
                    if (_maps.TryGetTileRef(grid, mapGrid, target, out var tile) && !tile.Tile.IsEmpty)
                        state.FirstDrop = Math.Min(state.FirstDrop, dropTime);
                    var delay = _random.NextFloat(0.8f, 1.2f);
                    times.Add(SWAirstrikeComponent.CenterTime + delay + along / SWAirstrikeComponent.Speed +
                              (row == 1 ? 0f : SWAirstrikeComponent.WingLag));
                    break;
                }
            }
            // Group by impact time, including the staggered wingmen.
            var order = Enumerable.Range(0, points.Count).OrderBy(i => times[i]).ToArray();
            ent.Comp.Impacts = order.Select(i => points[i]).ToArray();
            ent.Comp.ImpactTimes = order.Select(i => times[i]).ToArray();
        }
        ent.Comp.StartedAt = _timing.CurTime + (ent.Comp.SignalFlare ? TimeSpan.Zero : TimeSpan.FromSeconds(state.ReportDelay));
        ent.Comp.Active = true;
        Dirty(ent);
        _pvs.AddGlobalOverride(ent);
        if (ent.Comp.SignalFlare)
            PlayFlyby(x, state);
        else if (!HasComp<SWSilentAdminEffectComponent>(ent))
            SendAirstrikeReport(ent.Owner, state, _transform.GetWorldRotation(x).ToWorldVec());
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<SWAirstrikeComponent, SWAirstrikeRuntimeComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var strike, out var state, out var x))
        {
            if (!strike.Active || x.GridUid != state.Grid || x.MapID != state.Map || !TryComp<MapGridComponent>(state.Grid, out var grid) ||
                Vector2.DistanceSquared(_transform.ToCoordinates(state.Grid, _transform.ToMapCoordinates(x.Coordinates)).Position, state.Center) > 0.0001f)
            {
                QueueDel(uid);
                continue;
            }
            if (MetaData(uid).EntityPaused)
                continue;
            var elapsed = (float) (_timing.CurTime - strike.StartedAt).TotalSeconds;
            if (strike.SignalFlare)
            {
                var landing = SWAirstrikeComponent.CenterTime + SWAirstrikeComponent.FlareDescent;
                if (!state.OverrideRemoved && elapsed >= landing)
                {
                    _pvs.RemoveGlobalOverride(uid);
                    state.OverrideRemoved = true;
                }
                if (elapsed >= landing + SWAirstrikeComponent.FlareDuration)
                    QueueDel(uid);
                continue;
            }
            if (!state.FlybyPlayed && elapsed >= 0f)
            {
                state.FlybyPlayed = true;
                if (elapsed < state.FirstDrop)
                    PlayFlyby(x, state);
            }
            if (!state.WarningPlayed && elapsed >= state.FirstDrop - state.WarningLead)
            {
                state.WarningPlayed = true;
                if (elapsed < state.FirstDrop && !HasComp<SWSilentAdminEffectComponent>(uid))
                    PlayAirstrikeWarning(state, strike.Course);
            }
            while (state.NextSound < strike.Impacts.Length && elapsed >= strike.ImpactTimes[state.NextSound] - 1.05f)
            {
                var index = state.NextSound++;
                var scheduled = strike.ImpactTimes[index] - 1.05f;
                if (scheduled < state.NextSoundAt || elapsed - scheduled > 0.3f)
                    continue;
                var target = new EntityCoordinates(state.Grid, state.Center + strike.Impacts[index]);
                if (!_maps.TryGetTileRef(state.Grid, grid, target, out var tile) || tile.Tile.IsEmpty)
                    continue;
                var pos = _transform.ToMapCoordinates(target);
                if (state.FallSound != null)
                    _audio.PlayStatic(state.FallSound, Filter.Pvs(pos).AddInRange(pos, 48f), target, true, state.FallSound.Params.WithMaxDistance(48f));
                state.NextSoundAt = scheduled + 0.55f;
            }
            while (state.Next < strike.Impacts.Length && elapsed >= strike.ImpactTimes[state.Next])
            {
                var index = state.Next++;
                var target = new EntityCoordinates(state.Grid, state.Center + strike.Impacts[index]);
                if (!_maps.TryGetTileRef(state.Grid, grid, target, out var tile) || tile.Tile.IsEmpty)
                    continue;
                if (_fields.TryAbsorbAirstrike(target))
                    continue;
                _explosions.QueueExplosion(_transform.ToMapCoordinates(target), SWOrbitalStrikeSystem.OrbitalExplosion,
                    state.ImpactTotalIntensity, state.ImpactIntensitySlope,
                    Math.Min(SWOrbitalStrikeSystem.OrbitalMaxIntensity, state.ImpactMaxTileIntensity), uid,
                    maxTileBreak: 1, canCreateVacuum: false);
                strike.Fired |= 1UL << index;
                DirtyField(uid, strike, nameof(SWAirstrikeComponent.Fired));
            }
            if (elapsed >= 10f)
                QueueDel(uid);
        }
    }
}

[RegisterComponent]
public sealed partial class SWAirstrikeRuntimeComponent : Component
{
    [DataField] public List<ProtoId<RadioChannelPrototype>> Channels = new();
    [DataField] public Dictionary<Direction, SWAirstrikeDirectionReport> Reports = new();
    [DataField] public SoundSpecifier? WarningSound;
    [DataField] public SoundSpecifier? FlybySound;
    [DataField] public SoundSpecifier? FallSound;
    [DataField] public float ImpactTotalIntensity = 340f;
    [DataField] public float ImpactIntensitySlope = 5f;
    [DataField] public float ImpactMaxTileIntensity = 23f;
    [DataField] public float ReportDelay;
    [DataField] public float WarningLead;
    [DataField] public Color ReportColor = Color.White;

    public EntityUid Grid;
    public MapId Map;
    public Vector2 Center;
    public int Next;
    public int NextSound;
    public float NextSoundAt;
    public bool OverrideRemoved;
    public float FirstDrop = float.PositiveInfinity;
    public bool FlybyPlayed;
    public bool WarningPlayed;
}

[DataDefinition]
public sealed partial class SWAirstrikeDirectionReport
{
    [DataField] public LocId? Direction;
    [DataField] public SoundSpecifier? Sound;
}
