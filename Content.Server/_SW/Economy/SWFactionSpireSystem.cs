using Content.Server._SW.Economy.BankSystem;
using Content.Server._SW.TaskSystem;
using Content.Server.Access.Components;
using Content.Server.Radio.EntitySystems;
using Content.Shared._SW.Economy;
using Content.Shared._SW.Economy.BankSystem;
using Content.Shared._SW.Economy.Prototypes;
using Content.Shared._SW.TaskSystem;
using Content.Shared.Access.Components;
using Content.Shared.Containers;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Radio;
using Content.Shared.Roles;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._SW.Economy;

/// <summary>
/// Server-side spire logic: capture timers, payouts, radio warning, sounds, BUI state.
/// Sprite layers and glow are applied client-side from the networked fields.
/// Capture gate is card-only (PresetIdCard job); faction entity lookup uses the
/// faction gamerule system (lead review), not a local enumerator.
/// </summary>
public sealed partial class SWFactionSpireSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SWBankSystem _bank = default!;
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IComponentFactory _componentFactory = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private SWFactionGameruleSystem _factionRule = default!;

    private const float PushInterval = 0.5f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWFactionSpireComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<SWFactionSpireComponent, SWFactionSpireCaptureMessage>(OnCaptureMessage);
        SubscribeLocalEvent<SWFactionSpireComponent, SWFactionSpireEjectMessage>(OnEjectMessage);
        SubscribeLocalEvent<SWFactionSpireComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<SWFactionSpireComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnMapInit(Entity<SWFactionSpireComponent> ent, ref MapInitEvent args)
    {
        if (!string.IsNullOrWhiteSpace(ent.Comp.SpireName))
            _metaData.SetEntityName(ent.Owner, ent.Comp.SpireName);

        ent.Comp.HadCard = TryGetCard(ent, out _);
        Dirty(ent.Owner, ent.Comp);
        PushState(ent);
    }

    private void OnShutdown(Entity<SWFactionSpireComponent> ent, ref ComponentShutdown args)
    {
        ent.Comp.RewritingStream = _audio.Stop(ent.Comp.RewritingStream);
    }

    private void OnCaptureMessage(Entity<SWFactionSpireComponent> ent, ref SWFactionSpireCaptureMessage args)
    {
        _audio.PlayPvs(ent.Comp.ButtonSound, ent.Owner);

        var comp = ent.Comp;
        if (comp.IsCapturing)
            return;

        if (!TryGetCard(ent, out var cardUid))
        {
            _popup.PopupEntity(Loc.GetString("sw-spire-no-card"), ent.Owner, args.Actor);
            return;
        }

        if (!TryComp<PresetIdCardComponent>(cardUid, out var preset) || preset.JobName is not { } cardJob)
        {
            _popup.PopupEntity(Loc.GetString("sw-spire-card-no-job"), ent.Owner, args.Actor);
            return;
        }

        if (!TryMatchFaction(cardJob, out var factionId, out var factionName))
        {
            _popup.PopupEntity(Loc.GetString("sw-spire-no-access"), ent.Owner, args.Actor);
            return;
        }

        if (factionId == comp.OwnerFaction)
        {
            _popup.PopupEntity(Loc.GetString("sw-spire-own-faction"), ent.Owner, args.Actor);
            return;
        }

        comp.CapturingFaction = factionId;
        comp.IsCapturing = true;
        comp.CaptureProgress = 0f;

        comp.RewritingStream = _audio.PlayPvs(comp.RewritingSound, ent.Owner, comp.RewritingSound.Params.WithLoop(true))?.Entity;

        if (TryGetFactionChannel(comp.OwnerFaction, out var channel))
        {
            var message = Loc.GetString("sw-spire-under-attack",
                ("spire", MetaData(ent.Owner).EntityName),
                ("faction", factionName));
            _radio.SendRadioMessage(ent.Owner, message, channel, ent.Owner, false);
        }

        Dirty(ent.Owner, comp);
        PushState(ent);
    }

    private void OnEjectMessage(Entity<SWFactionSpireComponent> ent, ref SWFactionSpireEjectMessage args)
    {
        var wasCapturing = ent.Comp.IsCapturing;
        if (!TryEject(ent, args.Actor))
            return;

        _audio.PlayPvs(wasCapturing ? ent.Comp.CancelSound : ent.Comp.ButtonSound, ent.Owner);
        PushState(ent);
    }

    private void OnGetVerbs(Entity<SWFactionSpireComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !TryGetCard(ent, out _))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("sw-spire-eject-verb"),
            Act = () =>
            {
                var wasCapturing = ent.Comp.IsCapturing;
                if (!TryEject(ent, user))
                    return;

                _audio.PlayPvs(wasCapturing ? ent.Comp.CancelSound : ent.Comp.ButtonSound, ent.Owner);
                PushState(ent);
            },
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<SWFactionSpireComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var ent = new Entity<SWFactionSpireComponent>(uid, comp);
            var changed = false;

            EjectExtraCards(ent);

            var hasCard = TryGetCard(ent, out _);
            if (hasCard != comp.HadCard)
            {
                comp.HadCard = hasCard;
                PushState(ent);
            }

            if (comp.IsCapturing && !hasCard)
            {
                comp.IsCapturing = false;
                comp.CapturingFaction = string.Empty;
                comp.CaptureProgress = 0f;
                comp.RewritingStream = _audio.Stop(comp.RewritingStream);
                changed = true;
            }

            if (comp.IsCapturing)
            {
                comp.CaptureProgress += frameTime / comp.CaptureTime;
                if (comp.CaptureProgress >= 1f)
                {
                    comp.OwnerFaction = comp.CapturingFaction;
                    comp.CapturingFaction = string.Empty;
                    comp.IsCapturing = false;
                    comp.CaptureProgress = 0f;
                    comp.PayoutProgress = 0f;
                    comp.RewritingStream = _audio.Stop(comp.RewritingStream);
                    _audio.PlayPvs(comp.RewritingEndSound, uid);
                    changed = true;
                }
            }
            else if (comp.OwnerFaction != string.Empty)
            {
                comp.PayoutProgress += frameTime / comp.PayoutInterval;
                if (comp.PayoutProgress >= 1f)
                {
                    comp.PayoutProgress = 0f;
                    comp.BeamActive = true;
                    comp.BeamTimer = comp.BeamDuration;
                    Pay(ent);
                    changed = true;
                }
            }

            if (comp.BeamActive)
            {
                comp.BeamTimer -= frameTime;
                if (comp.BeamTimer <= 0f)
                {
                    comp.BeamActive = false;
                    changed = true;
                }
            }

            if (comp.IsCapturing || comp.OwnerFaction != string.Empty)
            {
                comp.PushTimer += frameTime;
                if (comp.PushTimer >= PushInterval)
                {
                    comp.PushTimer = 0f;
                    PushState(ent);
                }
            }

            if (changed)
            {
                Dirty(ent.Owner, comp);
                PushState(ent);
            }
        }
    }

    private void EjectExtraCards(Entity<SWFactionSpireComponent> ent)
    {
        if (!TryComp<ContainerManagerComponent>(ent, out var containers))
            return;
        if (!containers.Containers.TryGetValue(ent.Comp.CardContainerId, out var slot))
            return;

        while (slot.ContainedEntities.Count > 1)
        {
            _containers.Remove(slot.ContainedEntities[^1], slot);
        }
    }

    private bool TryEject(Entity<SWFactionSpireComponent> ent, EntityUid actor)
    {
        if (!TryGetCard(ent, out var card))
            return false;
        if (!TryComp<ContainerManagerComponent>(ent, out var containers))
            return false;
        if (!containers.Containers.TryGetValue(ent.Comp.CardContainerId, out var container))
            return false;

        _containers.Remove(card, container);
        _hands.TryPickupAnyHand(actor, card);
        return true;
    }

    private void Pay(Entity<SWFactionSpireComponent> ent)
    {
        // Faction entity comes from the gamerule system (lead review).
        if (_factionRule.GetFactionEntity(ent.Comp.OwnerFaction) is not { } faction)
            return;
        if (!TryComp<SWBankAccountContainerComponent>(faction.Owner, out var account))
            return;

        var add = new Dictionary<ProtoId<SWCurrencyPrototype>, float>
        {
            { ent.Comp.PayoutCurrency, ent.Comp.PayoutAmount },
        };
        account.CurrentAmount = _bank.Sum(account.CurrentAmount, add);
        _bank.UpdateAllInterfaces();
    }

    private bool TryGetCard(Entity<SWFactionSpireComponent> ent, out EntityUid card)
    {
        card = default;
        if (!TryComp<ContainerManagerComponent>(ent, out var containers))
            return false;
        if (!containers.Containers.TryGetValue(ent.Comp.CardContainerId, out var container))
            return false;
        if (container.ContainedEntities.Count == 0)
            return false;
        card = container.ContainedEntities[0];
        return true;
    }

    private bool TryMatchFaction(ProtoId<JobPrototype> job, out string factionId, out string factionName)
    {
        factionId = string.Empty;
        factionName = string.Empty;
        foreach (var proto in _prototype.EnumeratePrototypes<EntityPrototype>())
        {
            if (!proto.TryGetComponent<SWFactionComponent>(out var faction, _componentFactory))
                continue;
            if (!faction.RelatedJobs.Contains(job))
                continue;

            factionId = proto.ID;
            factionName = faction.Name;
            return true;
        }
        return false;
    }

    private bool TryGetFactionChannel(string factionId, out ProtoId<RadioChannelPrototype> channel)
    {
        channel = default;
        if (factionId == string.Empty)
            return false;

        if (_prototype.TryIndex<EntityPrototype>(factionId, out var proto) &&
            proto.TryGetComponent<SWFactionComponent>(out var faction, _componentFactory) &&
            faction.SpireRadioChannel is { } configured)
        {
            channel = configured;
            return true;
        }

        return false;
    }

    private void PushState(Entity<SWFactionSpireComponent> ent)
    {
        var comp = ent.Comp;
        var state = new SWFactionSpireBoundUserInterfaceState
        {
            OwnerFaction = comp.OwnerFaction,
            OwnerName = comp.OwnerFaction == string.Empty ? Loc.GetString("sw-spire-neutral") : NameOf(comp.OwnerFaction),
            CapturingName = comp.CapturingFaction == string.Empty ? string.Empty : NameOf(comp.CapturingFaction),
            IsCapturing = comp.IsCapturing,
            CaptureProgress = comp.CaptureProgress,
            PayoutProgress = comp.PayoutProgress,
            CaptureRemainingSeconds = comp.IsCapturing ? comp.CaptureTime * (1f - comp.CaptureProgress) : 0f,
            PayoutRemainingSeconds = comp.OwnerFaction != string.Empty ? comp.PayoutInterval * (1f - comp.PayoutProgress) : 0f,
        };

        if (TryGetCard(ent, out var card) && TryComp<IdCardComponent>(card, out var id))
        {
            state.HasCard = true;
            state.CardName = id.FullName ?? string.Empty;
            state.CardJob = id.LocalizedJobTitle ?? string.Empty;
            state.CardIcon = id.JobIcon;
        }

        _ui.SetUiState(ent.Owner, SWFactionSpireUiKey.Key, state);
    }

    private string NameOf(string factionId)
    {
        if (_prototype.TryIndex<EntityPrototype>(factionId, out var proto) &&
            proto.TryGetComponent<SWFactionComponent>(out var faction, _componentFactory))
        {
            return faction.Name;
        }
        return factionId;
    }
}
