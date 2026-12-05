using System.Globalization;
using Content.Server.Access.Systems;
using Content.Server.Administration.Logs;
using Content.Server.AlertLevel;
using Content.Server.Chat.Systems;
using Content.Server.DeviceNetwork;
using Content.Server.DeviceNetwork.Components;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.Interaction;
using Content.Server.Popups;
using Content.Server.RoundEnd;
using Content.Server.Screens;
using Content.Server.Screens.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.Communications;
using Content.Shared.Database;
using Content.Shared.DeviceNetwork;
using Content.Shared.Emag.Components;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Content.Shared._SW.Artillery;
using static Content.Shared.Administration.Notes.AdminMessageEuiState;

namespace Content.Server._SW.Artillery
{
    public sealed partial class ArtilleryConsoleSystem : EntitySystem
    {
        [Dependency] private SharedTransformSystem _sharedTransformSystem = default!;
        [Dependency] private UserInterfaceSystem _uiSystem = default!;
        [Dependency] private ChatSystem _chatSystem = default!;
        [Dependency] private AccessReaderSystem _accessReaderSystem = default!;
        [Dependency] private PopupSystem _popupSystem = default!;
        [Dependency] private SharedMapSystem _mapManager = default!;
        [Dependency] private IGameTiming _timing = default!;

        private static readonly TimeSpan UIUpdateInterval = TimeSpan.FromSeconds(1);

        private TimeSpan _nextUIUpdate;

        public override void Initialize()
        {
            SubscribeLocalEvent<ArtilleryConsoleComponent, ArtilleryConsoleCallArtileryMessage>(OnCallArtillery);
            SubscribeLocalEvent<ArtilleryConsoleComponent, MapInitEvent>(OnCommunicationsConsoleMapInit);
            SubscribeLocalEvent<ArtilleryConsoleComponent, ComponentInit>((uid, comp, _) => UpdateArtilleryConsoleInterface(uid, comp));
            SubscribeLocalEvent<ArtilleryConsoleComponent, BoundUIOpenedEvent>((uid, comp, _) => UpdateArtilleryConsoleInterface(uid, comp));
        }

        private void OnCallArtillery(Entity<ArtilleryConsoleComponent> ent, ref ArtilleryConsoleCallArtileryMessage args)
        {
            if (!CanUse(args.Actor, ent.Owner))
            {
                _popupSystem.PopupCursor(Loc.GetString("comms-console-permission-denied"), args.Actor, PopupType.Medium);
                return;
            }
            if (!CanCall(ent.Comp))
            {
                var reason = ent.Comp.AttacksLeft > 0 ? "sw-artillery-cooldown" : "sw-artillery-no-attacks";
                _popupSystem.PopupCursor(Loc.GetString(reason), args.Actor, PopupType.Medium);
                return;
            }
            MapId id = _sharedTransformSystem.GetMapId(ent.Owner);
            var target = new MapCoordinates(new System.Numerics.Vector2(args.x, args.y), id);
            // A strike off the grid hits nothing and still costs an attack.
            if (!_mapManager.TryFindGridAt(target, out _, out _))
            {
                _popupSystem.PopupCursor(Loc.GetString("sw-artillery-bad-coordinates"), args.Actor, PopupType.Medium);
                return;
            }
            var title = Loc.GetString(ent.Comp.Title);
            var msg = Loc.GetString(ent.Comp.AnnouncementText);
            _chatSystem.DispatchGlobalAnnouncement(msg, title, announcementSound: ent.Comp.Sound, colorOverride: ent.Comp.Color);
            Spawn(ent.Comp.ArtilleryProto, target);
            ent.Comp.CurrentDelay = ent.Comp.DelayBetweenCalls;
            ent.Comp.AttacksLeft--;
            UpdateArtilleryConsoleInterface(ent.Owner, ent.Comp);
        }
        public void UpdateArtilleryConsoleInterface(EntityUid uid, ArtilleryConsoleComponent comp)
        {
            _uiSystem.SetUiState(uid, ArtilleryConsoleUiKey.Key, new ArtilleryConsoleInterfaceState
                (
                CanCall(comp),
                TimeSpan.FromSeconds(comp.CurrentDelay),
                comp.AttacksLeft)
                );
        }

        public bool CanCall(ArtilleryConsoleComponent comp)
        {
            return comp.CurrentDelay <= 0f && comp.AttacksLeft > 0;
        }

        public override void Update(float frameTime)
        {
            var updateUI = _timing.CurTime >= _nextUIUpdate;
            if (updateUI)
            {
                _nextUIUpdate = _timing.CurTime + UIUpdateInterval;
            }

            var query = EntityQueryEnumerator<ArtilleryConsoleComponent>();
            while (query.MoveNext(out var uid, out var comp))
            {
                if (comp.CurrentDelay >= 0f)
                {
                    comp.CurrentDelay -= frameTime;
                }

                // The countdown shows whole seconds, and a closed console gets its state when it opens.
                if (updateUI && _uiSystem.IsUiOpen(uid, ArtilleryConsoleUiKey.Key))
                {
                    UpdateArtilleryConsoleInterface(uid, comp);
                }
            }

            base.Update(frameTime);
        }
        private bool CanUse(EntityUid user, EntityUid console)
        {
            if (TryComp<AccessReaderComponent>(console, out var accessReaderComponent) && !HasComp<EmaggedComponent>(console))
            {
                return _accessReaderSystem.IsAllowed(user, console, accessReaderComponent);
            }
            return true;
        }
        public void OnCommunicationsConsoleMapInit(EntityUid uid, ArtilleryConsoleComponent comp, MapInitEvent args)
        {
            comp.CurrentDelay = comp.DelayBetweenCalls;
        }
    }
}
