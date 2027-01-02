using System.Linq;
using System.Numerics;
using Content.Server.Explosion.EntitySystems;
using Content.Server._SW.FieldGenerators;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared._SW.Artillery;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Server.GameStates;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._SW.Artillery;

public sealed partial class SWOrbitalStrikeSystem : EntitySystem
{
    [Dependency] private SWFieldGeneratorSystem _fields = default!;
    internal const float OrbitalMaxIntensity = 36f;
    private const float InitialImpactTime = 5.2f;
    internal const string OrbitalExplosion = "SWOrbitalHighExplosive";
    private const string FleetStrikeExplosion = "SWOrbitalStrikeHighExplosive";
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MapSystem _maps = default!;
    [Dependency] private ExplosionSystem _explosions = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private PvsOverrideSystem _pvs = default!;
    [Dependency] private SWStrikeRadioSystem _strikeRadio = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWOrbitalStrikeComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<MobThresholdsComponent, GetExplosionResistanceEvent>(OnOrbitalResistance);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        var query = EntityQueryEnumerator<SWStrikeWarningCooldownComponent>();
        while (query.MoveNext(out _, out var cooldown))
        {
            cooldown.NextWarning = TimeSpan.Zero;
            cooldown.NextGhostWarning = TimeSpan.Zero;
        }
    }

    private void OnOrbitalResistance(Entity<MobThresholdsComponent> ent, ref GetExplosionResistanceEvent args)
    {
        // Only the legacy airstrike explosion limits damage.
        if (args.ExplosionPrototype != OrbitalExplosion ||
            !TryComp<DamageableComponent>(ent, out var damageable) ||
            !TryComp<InjurableComponent>(ent, out var injurable) ||
            !_thresholds.TryGetThresholdForState(ent, MobState.Critical, out var threshold))
            return;

        // Leave room for delayed blood loss without changing other damage sources.
        var critical = threshold.Value.Float();
        var reserve = Math.Max(1f, critical * 0.2f);
        var remaining = critical - _damageable.GetTotalDamage((ent, damageable)).Float();

        var prototype = ProtoMan.Index<ExplosionPrototype>(OrbitalExplosion);
        var maximum = 0f;
        foreach (var (type, damage) in prototype.DamagePerIntensity.DamageDict)
        {
            if (_damageable.CanBeDamagedBy((ent, injurable), type))
                maximum += Math.Max(0f, damage.Float());
        }
        maximum *= OrbitalMaxIntensity * Math.Max(0f, _damageable.UniversalExplosionDamageModifier)
                   * Math.Max(0f, _damageable.UniversalAllDamageModifier);
        if (maximum > 0f)
            args.DamageCoefficient *= Math.Clamp((remaining - reserve) / maximum, 0f, 1f);
    }

    private void OnMapInit(Entity<SWOrbitalStrikeComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);
        if (ent.Comp.Active ||
            xform.GridUid is not { } grid || xform.MapUid is not { } mapEntity ||
            xform.MapID == MapId.Nullspace || TerminatingOrDeleted(mapEntity) ||
            !TryComp<MapGridComponent>(grid, out var mapGrid))
        {
            QueueDel(ent);
            return;
        }

        var state = EnsureComp<SWOrbitalStrikeRuntimeComponent>(ent);
        state.Grid = grid;
        state.Map = xform.MapID;
        state.Center = GridPosition(xform, grid);
        SelectImpacts(ent.Comp, grid, mapGrid, state.Center);
        ent.Comp.Fired = new ulong[4];
        var lead = TryComp<SWStrikeWarningComponent>(ent, out var warning)
            ? Math.Max(InitialImpactTime, warning.Lead) : InitialImpactTime;
        ent.Comp.StartedAt = _timing.CurTime + TimeSpan.FromSeconds(lead - InitialImpactTime);
        ent.Comp.Active = true;
        Dirty(ent);
        if (!ent.Comp.Precision)
            _pvs.AddGlobalOverride(ent.Owner);
        if (warning == null || HasComp<SWSilentAdminEffectComponent>(ent))
            return;

        TryComp<SWStrikeWarningCooldownComponent>(mapEntity, out var cooldown);
        if ((warning.Cooldown <= 0 || cooldown == null || _timing.CurTime >= cooldown.NextGhostWarning) &&
            _strikeRadio.PlayGhostReport(state.Map, warning.Sound) && warning.Cooldown > 0)
        {
            cooldown = EnsureComp<SWStrikeWarningCooldownComponent>(mapEntity);
            cooldown.NextGhostWarning = _timing.CurTime + TimeSpan.FromSeconds(warning.Cooldown);
        }

        if (warning.Cooldown > 0 && cooldown != null && _timing.CurTime < cooldown.NextWarning)
            return;

        var position = _transform.ToMapCoordinates(new EntityCoordinates(state.Grid, state.Center)).Position;
        var seconds = (int) Math.Ceiling(lead);
        var message = Loc.GetString("sw-strike-radio-warning", ("x", (int) MathF.Floor(position.X)),
            ("y", (int) MathF.Floor(position.Y)), ("seconds", seconds));
        if (_strikeRadio.Announce(ent, state.Map, warning.Channels, message,
                Loc.GetString("artillery-console-announcement-sent-by"), warning.Color, warning.Sound) && warning.Cooldown > 0)
        {
            var mapCooldown = EnsureComp<SWStrikeWarningCooldownComponent>(mapEntity);
            mapCooldown.NextWarning = _timing.CurTime + TimeSpan.FromSeconds(warning.Cooldown);
        }
    }

    private void SelectImpacts(SWOrbitalStrikeComponent strike, EntityUid grid, MapGridComponent mapGrid, Vector2 center)
    {
        var impacts = new List<Vector2>(217);
        var times = new List<float>(217);
        if (!strike.Precision)
        {
            float[] delays = { 0f, 0.13f, 0.29f, 0.50f, 0.67f, 0.86f };
            for (var slot = 0; slot < Math.Clamp(strike.Duration / 10, 1, 6) * 36; slot++)
            {
                for (var attempt = 0; attempt < 32; attempt++)
                {
                    var offset = new Vector2(_random.Next(-22, 23), _random.Next(-15, 16));
                    var windowStart = slot / 36 * 36;
                    var firstInWindow = times.FindIndex(time => time >= InitialImpactTime + windowStart / 36 * 10f);
                    if (offset.LengthSquared() < 8f ||
                        (firstInWindow >= 0 && impacts.Skip(firstInWindow).Any(existing => Vector2.DistanceSquared(existing, offset) < 8f)))
                        continue;

                    var coords = new EntityCoordinates(grid, center + offset);
                    if (!_maps.TryGetTileRef(grid, mapGrid, coords, out var tile) || tile.Tile.IsEmpty)
                        continue;

                    impacts.Add(offset);
                    var withinGroup = slot % 6;
                    var jitter = withinGroup == 0 ? 0f : _random.NextFloat(-0.03f, 0.03f);
                    times.Add(InitialImpactTime + 10f * (slot / 36) + 1.6f * ((slot % 36) / 6) + delays[withinGroup] + jitter);
                    break;
                }
            }
        }

        // Preserve the advertised first impact even when early random selections failed.
        if (impacts.Count > 0)
            times[0] = InitialImpactTime;
        impacts.Add(Vector2.Zero);
        times.Add(impacts.Count == 1 ? InitialImpactTime : InitialImpactTime + Math.Clamp(strike.Duration / 10, 1, 6) * 10f);
        strike.Impacts = impacts.ToArray();
        strike.ImpactTimes = times.ToArray();
    }
    private Vector2 GridPosition(TransformComponent xform, EntityUid grid)
    {
        if (xform.ParentUid == grid)
            return xform.LocalPosition;

        return _transform.ToCoordinates(grid, _transform.ToMapCoordinates(xform.Coordinates)).Position;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<SWOrbitalStrikeComponent, SWOrbitalStrikeRuntimeComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var strike, out var state, out var xform))
        {
            if (!strike.Active || !strike.HasValidSchedule || xform.GridUid != state.Grid || xform.MapID != state.Map ||
                !TryComp<MapGridComponent>(state.Grid, out var grid))
            {
                QueueDel(uid);
                continue;
            }

            if (Vector2.DistanceSquared(GridPosition(xform, state.Grid), state.Center) > 0.0001f)
            {
                QueueDel(uid);
                continue;
            }
            if (MetaData(uid).EntityPaused)
                continue;

            var elapsed = (float) (_timing.CurTime - strike.StartedAt).TotalSeconds;
            if (elapsed < 0)
                continue;
            if (!state.StartSoundPlayed)
            {
                state.StartSoundPlayed = true;
                var soundRange = strike.Precision ? 24f : 40f;
                var mapPosition = _transform.ToMapCoordinates(xform.Coordinates);
                var filter = Filter.Pvs(mapPosition).AddInRange(mapPosition, soundRange);
                _audio.PlayStatic(strike.Sound, filter, xform.Coordinates, true,
                    strike.Sound.Params.WithMaxDistance(soundRange));
            }
            while (state.NextSound < strike.Impacts.Length && elapsed >= strike.ImpactAt(state.NextSound) - 0.25f)
            {
                var soundIndex = state.NextSound++;
                var soundTarget = new EntityCoordinates(state.Grid, state.Center + strike.Impacts[soundIndex]);
                if (!_maps.TryGetTileRef(state.Grid, grid, soundTarget, out var soundTile) || soundTile.Tile.IsEmpty)
                    continue;

                var position = _transform.ToMapCoordinates(xform.Coordinates);
                var filter = Filter.Pvs(position).AddInRange(position, 48f);
                _audio.PlayStatic(strike.ShotSound, filter, xform.Coordinates, true, strike.ShotSound.Params);
                while (state.NextSound < strike.Impacts.Length &&
                       strike.ImpactAt(state.NextSound) - strike.ImpactAt(state.NextSound - 1) < 0.7f)
                    state.NextSound++;
            }
            while (state.Next < strike.Impacts.Length && elapsed >= strike.ImpactAt(state.Next))
            {
                var index = state.Next++;
                var coords = new EntityCoordinates(state.Grid, state.Center + strike.Impacts[index]);
                if (!_maps.TryGetTileRef(state.Grid, grid, coords, out var tile) || tile.Tile.IsEmpty)
                    continue;

                if (_fields.TryAbsorbOrbital(coords))
                    continue;

                var final = index == strike.Impacts.Length - 1;
                _explosions.QueueExplosion(_transform.ToMapCoordinates(coords), FleetStrikeExplosion,
                    final ? strike.FinalIntensity : strike.SideIntensity, 5f,
                    Math.Min(OrbitalMaxIntensity, final ? strike.FinalMaxIntensity : strike.SideMaxIntensity), uid,
                    maxTileBreak: 1, canCreateVacuum: false);
                strike.Fired[index / 64] |= 1UL << (index % 64);
                DirtyField(uid, strike, nameof(SWOrbitalStrikeComponent.Fired));
            }

            if (elapsed >= strike.ImpactAt(strike.Impacts.Length - 1) + 3.1f)
                QueueDel(uid);
        }
    }
}

[RegisterComponent]
public sealed partial class SWOrbitalStrikeRuntimeComponent : Component
{
    public EntityUid Grid;
    public MapId Map;
    public Vector2 Center;
    public int Next;
    public int NextSound;
    public bool StartSoundPlayed;
}
