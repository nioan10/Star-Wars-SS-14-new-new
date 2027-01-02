using System.Linq;
using System.Numerics;
using Content.Client._SW.GlobalWar.UI;
using Content.Client._SW.UserInterface;
using Content.Shared._SW.Holocomm;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;
using Robust.Shared.Utility;
using Robust.Shared.Timing;

namespace Content.Client._SW.Holocomm;

/// <summary>Personal field terminal. All frequency and contact data comes from the addressed server state.</summary>
public sealed class SWHolocommWindow : BaseWindow
{
    private static readonly Color Ink = Color.FromHex("#E3F4F4");
    private static readonly Color Dim = Color.FromHex("#91AAAE");
    private static readonly Color Cyan = Color.FromHex("#68E4EB");
    private static readonly Color Amber = Color.FromHex("#F4BA69");
    private static readonly Color Red = Color.FromHex("#FF9991");
    private static readonly Color Panel = Color.FromHex("#0B1A20");
    private static readonly Color Edge = Color.FromHex("#304A52");
    private readonly Label _frequency = new();
    private readonly Label _channel = new();
    private readonly Label _identity = new();
    private readonly Label _status = new();
    private readonly PanelContainer _callPanel = new();
    private bool _closing;
    private readonly RichTextLabel _notice = new();
    private readonly SWHolocommScope _scope = new();
    private readonly SWHolocommProjector _projector = new();
    private readonly Control _content = new();
    private readonly Control _dialFace = new();
    private readonly BoxContainer _visualColumn = Column(4);
    private readonly BoxContainer _dialDetails = Column(4);
    private readonly BoxContainer _body = new() { SeparationOverride = 12, HorizontalExpand = true, VerticalExpand = true };
    private readonly SWHolocommButton _previous = new() { Text = "‹", MinWidth = 30, MinHeight = 28 };
    private readonly SWHolocommButton _next = new() { Text = "›", MinWidth = 30, MinHeight = 28 };
    private bool? _compact;
    private readonly BoxContainer _channels = Column(2);
    private readonly BoxContainer _contacts = Column(5);
    private readonly RichTextLabel _contactsReason = new();
    private readonly BoxContainer _directory = Column(5);
    private readonly ScrollContainer[] _pages = new ScrollContainer[3];
    private readonly SWHolocommButton[] _tabs = new SWHolocommButton[3];
    private readonly LineEdit _dial = Digits(6);
    private readonly SWHolocommButton _dialButton = Button("dial", "dial-hint");
    private readonly SWHolocommButton _accept = Button("accept", "accept-hint");
    private readonly SWHolocommButton _decline = Button("decline", "decline-hint");
    private readonly SWHolocommButton _end = Button("end", "end-hint");
    private readonly SWHolocommButton _broadcast = Button("broadcast", "broadcast-hint");
    private readonly Dictionary<string, ChannelRow> _rows = new();
    private readonly Dictionary<string, DirectoryRow> _directoryRows = new();
    private readonly List<SWHolocommButton> _contactButtons = new();
    private SWHolocommState? _state;
    private string _contactsFingerprint = "";
    private string _directoryFingerprint = "";
    private int _page;
    private bool _confirmBroadcast;

    public event Action<SWHolocommOp, string, int, int>? Requested;

    public SWHolocommWindow()
    {
        Stylesheet = SWGlobalWarConsoleStyle.Sheet();
        SetSize = new Vector2(680, 510);
        MinSize = new Vector2(360, 300);
        MouseFilter = MouseFilterMode.Stop;
        OnOpen += () => _closing = false;
        AddChild(_projector);
        AddChild(_content);
        _content.Margin = new Thickness(18, 14, 18, 74);
        _projector.Bind(_content, _scope);

        var root = Column(5);
        root.HorizontalExpand = true;
        root.VerticalExpand = true;
        _content.AddChild(root);
        var header = new BoxContainer { SeparationOverride = 6, HorizontalExpand = true, MinHeight = 24 };
        root.AddChild(header);
        header.AddChild(new Label { Text = L("title"), FontOverride = SWGlobalWarConsoleStyle.Bold(16), FontColorOverride = Cyan, HorizontalExpand = true, ClipText = true });
        _identity.FontOverride = SWGlobalWarConsoleStyle.SmallStrong;
        _identity.FontColorOverride = Cyan;
        _identity.ClipText = false;
        header.AddChild(_identity);
        var close = new SWTerminalCloseButton { SetSize = new Vector2(26, 26), HorizontalExpand = false, VerticalExpand = false, ToolTip = L("close") };
        close.OnPressed += _ => Close();
        header.AddChild(close);

        // The link status and call controls stay visible on every page.
        var callBox = Column(4);
        root.AddChild(_callPanel);
        _callPanel.AddChild(callBox);
        _status.FontOverride = SWGlobalWarConsoleStyle.Strong;
        _status.FontColorOverride = Ink;
        _status.ClipText = true;
        callBox.AddChild(_status);
        var callButtons = new BoxContainer { SeparationOverride = 5, HorizontalExpand = true };
        callBox.AddChild(callButtons);
        callButtons.AddChild(_accept);
        callButtons.AddChild(_decline);
        callButtons.AddChild(_end);
        _accept.SetAppearance(Amber, primary: true);
        _decline.SetAppearance(Red, danger: true);
        _end.SetAppearance(Red, danger: true);
        _accept.OnPressed += _ => Send(SWHolocommOp.Accept);
        _decline.OnPressed += _ => Send(SWHolocommOp.Decline);
        _end.OnPressed += _ => Send(SWHolocommOp.End);
        _notice.Visible = false;
        root.AddChild(_notice);

        root.AddChild(_body);
        _body.AddChild(_visualColumn);
        _dialFace.AddChild(_scope);
        _frequency.FontOverride = SWGlobalWarConsoleStyle.Bold(27);
        _frequency.FontColorOverride = Cyan;
        _frequency.Text = "—";
        _frequency.HorizontalAlignment = HAlignment.Center;
        _frequency.VerticalAlignment = VAlignment.Center;
        _frequency.MouseFilter = MouseFilterMode.Ignore;
        _dialFace.AddChild(_frequency);
        _visualColumn.AddChild(_dialFace);
        var step = new BoxContainer { SeparationOverride = 4, HorizontalExpand = true };
        _previous.ToolTip = L("previous-channel");
        _next.ToolTip = L("next-channel");
        _previous.SetAppearance(Cyan, quiet: true);
        _next.SetAppearance(Cyan, quiet: true);
        _previous.OnPressed += _ => StepChannel(-1);
        _next.OnPressed += _ => StepChannel(1);
        step.AddChild(_previous);
        _channel.HorizontalExpand = true;
        _channel.HorizontalAlignment = HAlignment.Stretch;
        _channel.Align = Label.AlignMode.Center;
        _channel.FontOverride = SWGlobalWarConsoleStyle.Strong;
        _channel.FontColorOverride = Ink;
        _channel.ClipText = true;
        step.AddChild(_channel);
        step.AddChild(_next);
        _dialDetails.HorizontalExpand = true;
        _dialDetails.AddChild(step);
        _visualColumn.AddChild(_dialDetails);

        var controls = Column(4);
        controls.HorizontalExpand = true;
        controls.VerticalExpand = true;
        _body.AddChild(controls);
        var navigation = new BoxContainer { SeparationOverride = 2, HorizontalExpand = true };
        controls.AddChild(navigation);
        var names = new[] { "channels", "call-tab", "command" };
        for (var i = 0; i < _tabs.Length; i++)
        {
            var page = i;
            _tabs[i] = new SWHolocommButton { Text = L(names[i]), MinHeight = 30, HorizontalExpand = true };
            _tabs[i].OnPressed += _ => SelectPage(page);
            navigation.AddChild(_tabs[i]);
            _pages[i] = new ScrollContainer { HScrollEnabled = false, HorizontalExpand = true, VerticalExpand = true };
            controls.AddChild(_pages[i]);
        }
        OnResized += AdaptLayout;
        AdaptLayout();
        var channelPage = Column(7);
        channelPage.HorizontalExpand = true;
        _pages[0].AddChild(channelPage);
        var channelHint = new Label { Text = L("channels-brief"), FontOverride = SWGlobalWarConsoleStyle.Small, FontColorOverride = Dim, HorizontalExpand = true, ClipText = true, ToolTip = L("channels-explainer") };
        channelPage.AddChild(channelHint);
        channelPage.AddChild(_channels);
        _channels.HorizontalExpand = true;

        var callPage = Column(8);
        callPage.HorizontalExpand = true;
        _pages[1].AddChild(callPage);
        callPage.AddChild(Heading("personal-call"));
        var dialRow = new BoxContainer { SeparationOverride = 6, HorizontalExpand = true };
        _dial.PlaceHolder = L("number-placeholder");
        _dial.ToolTip = L("number-hint");
        _dial.HorizontalExpand = true;
        dialRow.AddChild(_dial);
        _dialButton.HorizontalExpand = false;
        dialRow.AddChild(_dialButton);
        callPage.AddChild(dialRow);
        _dialButton.SetAppearance(Cyan, primary: true);
        _dialButton.OnPressed += _ => { if (Valid(_dial, 100000, 999999, out var n)) Send(SWHolocommOp.Dial, number: n); };
        _dial.OnTextChanged += _ => RefreshButtons();
        _contactsReason.SetMessage(FormattedMessage.FromUnformatted(L("contact-wait")), defaultColor: Dim);
        _contactsReason.ToolTip = L("contact-wait");
        _contactsReason.Visible = false;
        callPage.AddChild(_contactsReason);
        callPage.AddChild(_contacts);

        var commandPage = Column(8);
        commandPage.HorizontalExpand = true;
        _pages[2].AddChild(commandPage);
        commandPage.AddChild(Heading("emergency-title"));
        commandPage.AddChild(_broadcast);
        commandPage.AddChild(_directory);
        _broadcast.OnPressed += _ =>
        {
            if (_state is not { Commander: true, Enabled: true } state) return;
            if (state.Call == SWHolocommCall.Broadcasting) { _confirmBroadcast = false; Send(SWHolocommOp.StopBroadcast); return; }
            if (state.Call != SWHolocommCall.Idle) return;
            if (!_confirmBroadcast) { _confirmBroadcast = true; RefreshButtons(); return; }
            _confirmBroadcast = false;
            Send(SWHolocommOp.Broadcast);
            RefreshButtons();
        };
        SelectPage(0);
        RefreshButtons();
    }

    public override void Close()
    {
        if (Parent == null || _closing) return;
        _closing = true;
        try
        {
            if (Size.X >= 2 && Size.Y >= 2) _projector.PlayCollapse(this);
        }
        finally
        {
            base.Close();
        }
    }

    private void AdaptLayout()
    {
        var width = Size.X > 0 ? Size.X : SetSize.X;
        var height = Size.Y > 0 ? Size.Y : SetSize.Y;
        UpdateIdentity();
        var compact = width < 600 || height < 460;
        _content.Margin = new Thickness(18, 14, 18, height < 460 ? 48 : 74);
        if (_compact == compact) return;
        _compact = compact;
        var dial = compact ? 110f : 184f;
        _body.Orientation = compact ? BoxContainer.LayoutOrientation.Vertical : BoxContainer.LayoutOrientation.Horizontal;
        _visualColumn.Orientation = compact ? BoxContainer.LayoutOrientation.Horizontal : BoxContainer.LayoutOrientation.Vertical;
        _visualColumn.SetWidth = compact ? float.NaN : 240;
        _visualColumn.HorizontalExpand = compact;
        _tabs[2].Text = L(compact ? "command-short" : "command");
        _dialFace.HorizontalAlignment = HAlignment.Center;
        _dialFace.SetSize = new Vector2(dial, dial);
        _scope.MinSize = new Vector2(dial, dial);
        _scope.SetSize = new Vector2(dial, dial);
        _frequency.FontOverride = SWGlobalWarConsoleStyle.Bold(compact ? 19 : 27);
    }

    private void UpdateIdentity()
    {
        if (_state is not { } state) return;
        var number = state.PersonalNumber > 0 ? state.PersonalNumber.ToString("D6") : "------";
        var full = Loc.GetString("sw-holocomm-ui-personal-number", ("number", number));
        var width = Size.X > 0 ? Size.X : SetSize.X;
        _identity.Text = width < 520 ? $"№ {number}" : full;
        _identity.ToolTip = full;
    }

    private void StepChannel(int delta)
    {
        if (_state is not { Enabled: true } state || state.Presets.Length < 2) return;
        var index = Array.FindIndex(state.Presets, p => p.Selected);
        if (index < 0) index = 0;
        var next = (index + delta + state.Presets.Length) % state.Presets.Length;
        Send(SWHolocommOp.Select, state.Presets[next].Id);
    }

    protected override DragMode GetDragModeFor(Vector2 position)
    {
        if (Resizable)
        {
            var mode = DragMode.None;
            if (position.Y < 7) mode |= DragMode.Top;
            else if (position.Y > Size.Y - 7) mode |= DragMode.Bottom;
            if (position.X < 7) mode |= DragMode.Left;
            else if (position.X > Size.X - 7) mode |= DragMode.Right;
            if (mode != DragMode.None) return mode;
        }
        return position.Y < 43 ? DragMode.Move : DragMode.None;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        if (args.Function == EngineKeyFunctions.EscapeMenu)
        {
            Close();
            args.Handle();
            return;
        }
        base.KeyBindDown(args);
    }

    private static string L(string key) => Loc.GetString("sw-holocomm-ui-" + key);
    private static BoxContainer Column(int gap = 6) => new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = gap };
    private static Label Heading(string key) => new() { Text = L(key), FontOverride = SWGlobalWarConsoleStyle.SmallStrong, FontColorOverride = Dim };
    private static Label SmallLabel(string key) => new() { Text = L(key), FontOverride = SWGlobalWarConsoleStyle.SmallStrong, FontColorOverride = Dim };
    private static SWHolocommButton Button(string text, string hint) => new()
    {
        Text = L(text), ToolTip = L(hint), MinHeight = 30, HorizontalExpand = true,
    };
    private static StyleBoxFlat InputBox() => SWTerminalStyle.Box(Color.FromHex("#0B2634"), Color.FromHex("#376878"), 1, 6, 4);
    private static LineEdit Digits(int length) => new()
    {
        StyleBoxOverride = InputBox(), IsValid = text => text.Length <= length && text.All(c => c >= '0' && c <= '9'), MinHeight = 30,
    };
    private static bool Valid(LineEdit edit, int min, int max, out int number) => int.TryParse(edit.Text, out number) && number >= min && number <= max;
    private void Send(SWHolocommOp op, string channel = "", int number = 0, int expected = 0) => Requested?.Invoke(op, channel, number, expected);

    private void SelectPage(int page)
    {
        if (page == 2 && _state is not { Commander: true }) page = 0;
        if (_page != page)
        {
            _confirmBroadcast = false;
            foreach (var row in _directoryRows.Values) row.CancelConfirmation();
        }
        _page = page;
        for (var i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == page;
            _tabs[i].SetAppearance(Cyan, selected: i == page, tab: true);
        }
        RefreshButtons();
    }

    public void UpdateState(SWHolocommState state)
    {
        var old = _state;
        _state = state;
        var resetEffects = old == null || old.PersonalNumber != state.PersonalNumber || old.Commander != state.Commander || old.CanRotate != state.CanRotate;
        if (resetEffects)
        {
            _scope.ResetEffects();
            foreach (var row in _rows.Values) row.ResetEffects();
            foreach (var row in _directoryRows.Values) row.ResetEffects();
        }
        if (old == null || old.PersonalNumber != state.PersonalNumber)
        {
            _dial.Text = "";
            _rows.Clear();
            _channels.DisposeAllChildren();
            _contactsFingerprint = "";
            _directoryFingerprint = "";
            _confirmBroadcast = false;
            foreach (var page in _pages) page.SetScrollValue(Vector2.Zero);
            SelectPage(0);
        }
        var confirmation = resetEffects ? null : state.Confirmation;
        if (confirmation != null && old?.Confirmation is { } previousConfirmation &&
            previousConfirmation.Op == confirmation.Op && previousConfirmation.Channel == confirmation.Channel &&
            previousConfirmation.PreviousFrequency == confirmation.PreviousFrequency && previousConfirmation.Frequency == confirmation.Frequency)
            confirmation = null;
        var selected = state.Presets.FirstOrDefault(p => p.Selected);
        _frequency.Text = selected is { Frequency: >= 10000 and <= 99999 } ? SWHolocommFrequency.Format(selected.Frequency) : "—";
        _channel.Text = selected == null ? L("no-channel") :
            Loc.TryGetString($"sw-holocomm-hud-channel-{selected.Id}", out var shortName) ? shortName : selected.Name;
        _channel.ToolTip = selected == null ? _channel.Text : selected.Name;
        UpdateIdentity();
        if (state.Call == SWHolocommCall.Incoming && old?.Call != SWHolocommCall.Incoming)
            _projector.Incoming(_body);
        else if (state.Call == SWHolocommCall.Active && old?.Call != SWHolocommCall.Active)
            _projector.RevealNow();
        _callPanel.PanelOverride = state.Call == SWHolocommCall.Incoming
            ? SWTerminalStyle.Box(Color.FromHex("#382B20"), Amber, 1, 9, 6)
            : SWTerminalStyle.Box(Color.Transparent, Color.Transparent, 0);
        _status.Text = Loc.GetString("sw-holocomm-ui-status-" + state.Call.ToString().ToLowerInvariant(), ("peer", state.Peer));
        _status.ToolTip = _status.Text;
        _status.FontColorOverride = state.Call == SWHolocommCall.Incoming ? Amber : state.Call is SWHolocommCall.Broadcasting or SWHolocommCall.Receiving ? Red : Ink;
        var previous = old?.Presets.FirstOrDefault(p => p.Selected);
        var comparable = !resetEffects && old != null && old.Enabled && state.Enabled;
        var selectionChanged = comparable && previous != null && selected != null && previous.Id != selected.Id;
        if (comparable && previous != null && selected != null && (selectionChanged || previous.Frequency != selected.Frequency))
            _scope.Transition(previous.Frequency, selected.Frequency);
        _scope.Frequency = selected?.Frequency ?? 0;
        _scope.Call = state.Call;
        _scope.Powered = state.Enabled;
        _notice.SetMessage(FormattedMessage.FromUnformatted(state.Notice), defaultColor: Dim);
        _notice.Visible = !string.IsNullOrEmpty(state.Notice);
        _notice.ToolTip = state.Notice;
        _tabs[2].Visible = state.Commander;
        if (!state.Commander && _page == 2) SelectPage(0);
        if (old?.Call != state.Call || old?.Commander != state.Commander || old?.CanRotate != state.CanRotate || old?.Enabled != state.Enabled)
        {
            _confirmBroadcast = false;
            foreach (var row in _directoryRows.Values) row.CancelConfirmation();
        }

        var ids = state.Presets.Select(p => p.Id).ToHashSet();
        if (_rows.Count != ids.Count || _rows.Keys.Any(id => !ids.Contains(id)))
        {
            _rows.Clear();
            _channels.DisposeAllChildren();
            foreach (var preset in state.Presets)
            {
                var row = new ChannelRow(this, preset);
                _rows.Add(preset.Id, row);
                _channels.AddChild(row.Root);
            }
        }
        foreach (var preset in state.Presets)
        {
            _rows[preset.Id].Update(preset, state.Enabled, confirmation);
            if (selectionChanged && preset.Selected) _rows[preset.Id].Root.Confirm();
        }
        UpdateContacts(state);
        UpdateDirectory(state, confirmation);
        RefreshButtons();
    }

    private void UpdateContacts(SWHolocommState state)
    {
        _contactsReason.Visible = state.Commander && state.Call != SWHolocommCall.Idle;
        var fingerprint = state.Commander ? "1:" + string.Join("\n", state.Contacts.Select(c => $"{c.Number}:{c.Name}:{c.Job}")) : "0:";
        if (fingerprint != _contactsFingerprint || _contacts.ChildCount == 0 && state.Commander)
        {
            _contactsFingerprint = fingerprint;
            _contacts.DisposeAllChildren();
            _contactButtons.Clear();
            if (state.Commander)
            {
                _contacts.AddChild(Heading("directory"));
                foreach (var contact in state.Contacts)
                {
                    var number = contact.Number;
                    var panel = new PanelContainer { PanelOverride = SWTerminalStyle.Box(Panel, Edge, 1, 8, 5), HorizontalExpand = true };
                    var row = new BoxContainer { SeparationOverride = 6, HorizontalExpand = true };
                    panel.AddChild(row);
                    var info = Column(1);
                    info.HorizontalExpand = true;
                    var name = new Label { Text = contact.Name, ToolTip = contact.Name, ClipText = true, FontColorOverride = Ink, FontOverride = SWGlobalWarConsoleStyle.Strong };
                    var job = new Label { Text = contact.Job, ToolTip = contact.Job, ClipText = true, FontColorOverride = Dim, FontOverride = SWGlobalWarConsoleStyle.Small };
                    info.AddChild(name);
                    info.AddChild(job);
                    row.AddChild(info);
                    var button = new SWHolocommButton { Text = Loc.GetString("sw-holocomm-ui-contact-call", ("number", number.ToString("D6"))), ToolTip = L("contact-hint"), MinHeight = 30 };
                    button.SetAppearance(Cyan);
                    button.OnPressed += _ => Send(SWHolocommOp.Dial, number: number);
                    row.AddChild(button);
                    _contactButtons.Add(button);
                    _contacts.AddChild(panel);
                }
            }
        }
        foreach (var button in _contactButtons) button.Disabled = !state.Enabled || state.Call != SWHolocommCall.Idle;
    }

    private void UpdateDirectory(SWHolocommState state, SWHolocommConfirmation? confirmation)
    {
        var fingerprint = state.Commander && state.CanRotate ? string.Join("\n", state.Directory.Select(p => $"{p.Id}:{p.Name}:{p.Key}")) : "";
        if (fingerprint != _directoryFingerprint)
        {
            _directoryFingerprint = fingerprint;
            _directoryRows.Clear();
            _directory.DisposeAllChildren();
            if (state.Commander && state.CanRotate)
            {
                _directory.AddChild(Heading("network-directory"));
                var hint = new RichTextLabel { HorizontalExpand = true, ToolTip = L("network-explainer") };
                hint.SetMessage(FormattedMessage.FromUnformatted(L("network-explainer")), defaultColor: Dim);
                _directory.AddChild(hint);
                foreach (var channel in state.Directory)
                {
                    var row = new DirectoryRow(this, channel);
                    _directoryRows.Add(channel.Id, row);
                    _directory.AddChild(row.Root);
                }
            }
        }
        if (state.Commander && state.CanRotate)
            foreach (var channel in state.Directory)
                if (_directoryRows.TryGetValue(channel.Id, out var row)) row.Update(channel, state.Enabled, confirmation);
    }

    private void RefreshButtons()
    {
        var state = _state;
        var enabled = state?.Enabled == true;
        _previous.Disabled = _next.Disabled = state is not { Enabled: true, Presets.Length: >= 2 };
        _dialButton.Disabled = !enabled || state?.Call != SWHolocommCall.Idle || !Valid(_dial, 100000, 999999, out _);
        _accept.Visible = state?.Call == SWHolocommCall.Incoming;
        _decline.Visible = state?.Call == SWHolocommCall.Incoming;
        _end.Visible = state?.Call is SWHolocommCall.Active or SWHolocommCall.Outgoing;
        _accept.Disabled = _decline.Disabled = _end.Disabled = !enabled;
        _broadcast.Disabled = state == null || !state.Enabled || !state.Commander || state.Call is not (SWHolocommCall.Idle or SWHolocommCall.Broadcasting);
        _broadcast.Text = L(state?.Call == SWHolocommCall.Broadcasting ? "stop-broadcast" : _confirmBroadcast ? "confirm-broadcast" : "broadcast");
        _broadcast.SetAppearance(state?.Call == SWHolocommCall.Broadcasting ? Red : Cyan, danger: state?.Call == SWHolocommCall.Broadcasting);
    }

    private sealed class ChannelRow
    {
        public readonly SWHolocommTuningPanel Root = new() { HorizontalExpand = true };
        private readonly SWHolocommWindow _owner;
        private readonly string _id;
        private readonly Label _label = new() { ClipText = true, FontColorOverride = Ink, FontOverride = SWGlobalWarConsoleStyle.Strong, HorizontalExpand = true };
        private readonly Label _key = new() { ClipText = true, FontColorOverride = Dim, FontOverride = SWGlobalWarConsoleStyle.Small, SetWidth = 28 };
        private readonly SWHolocommButton _editToggle = new() { SetWidth = 92, MinHeight = 28 };
        private readonly BoxContainer _editor = new() { SeparationOverride = 5, HorizontalExpand = true };
        private bool _expanded;
        private readonly LineEdit _frequency = new() { StyleBoxOverride = InputBox(), MinHeight = 30, IsValid = text => text.Length <= 8 && text.All(c => char.IsAsciiDigit(c) || c is '+' or '-' or '.' or ',') };
        private readonly SWHolocommButton _tune = Button("tune", "tune-hint");
        private readonly SWHolocommButton _select = Button("select", "select-hint");
        private bool _editing;
        private bool _setting;
        private bool _enabled;
        private bool _selected;
        private bool _canTune;
        private int _current;
        private int _pendingTarget;
        private string _pendingInput = "";

        public ChannelRow(SWHolocommWindow owner, SWHolocommPreset preset)
        {
            _owner = owner;
            _id = preset.Id;
            var box = Column(2);
            Root.AddChild(box);
            var summary = new BoxContainer { SeparationOverride = 4, HorizontalExpand = true, MinHeight = 28 };
            box.AddChild(summary);
            summary.AddChild(_label);
            summary.AddChild(_key);
            _editToggle.ToolTip = L("expand-frequency-hint");
            _editToggle.SetAppearance(Cyan, quiet: true);
            _editToggle.OnPressed += _ => { _expanded = !_expanded; Refresh(); };
            summary.AddChild(_editToggle);
            _select.HorizontalExpand = false;
            summary.AddChild(_select);
            box.AddChild(_editor);
            _frequency.HorizontalExpand = true;
            _frequency.ToolTip = L("frequency-hint");
            _frequency.PlaceHolder = L("frequency-placeholder");
            _editor.AddChild(_frequency);
            _tune.HorizontalExpand = false;
            _editor.AddChild(_tune);
            _frequency.OnTextChanged += _ => { if (!_setting) _editing = true; Refresh(); };
            _tune.OnPressed += _ => { if (TryFrequency(out var n)) { _editing = true; _pendingTarget = n; _pendingInput = _frequency.Text; _owner.Send(SWHolocommOp.Tune, _id, n); } };
            _select.OnPressed += _ => _owner.Send(SWHolocommOp.Select, _id);
        }
        public void Update(SWHolocommPreset preset, bool enabled, SWHolocommConfirmation? confirmation)
        {
            _label.Text = Loc.TryGetString($"sw-holocomm-hud-channel-{preset.Id}", out var shortName) ? shortName : preset.Name;
            _label.ToolTip = preset.Name;
            _key.Text = preset.Key;
            _key.ToolTip = preset.Key;
            _editToggle.Text = (preset.Frequency is >= 10000 and <= 99999 ? SWHolocommFrequency.Format(preset.Frequency) : "—") + (_expanded ? " ▴" : " ▾");
            var value = preset.Frequency is >= 10000 and <= 99999 ? SWHolocommFrequency.Format(preset.Frequency) : "";
            if (enabled && confirmation is { Op: SWHolocommOp.Tune } && confirmation.Channel == _id && confirmation.Frequency == preset.Frequency)
            {
                if (confirmation.PreviousFrequency != confirmation.Frequency) Root.Confirm();
                if (_pendingTarget == confirmation.Frequency)
                {
                    if (_frequency.Text == _pendingInput) _editing = false;
                    _pendingTarget = 0;
                }
            }
            if (!_editing || _frequency.Text == value)
            {
                if (_frequency.Text != value) { _setting = true; _frequency.Text = value; _setting = false; }
                _editing = false;
            }
            _enabled = enabled;
            _canTune = preset.CanTune;
            _current = preset.Frequency;
            if (_selected && !preset.Selected && _editing) _expanded = true;
            _selected = preset.Selected;
            var panel = SWTerminalStyle.Box(_selected ? Color.FromHex("#102A36").WithAlpha(0.55f) : Color.Transparent, _selected ? Cyan : Edge.WithAlpha(0.45f), 1, 5, 2);
            panel.BorderThickness = new Thickness(_selected ? 2 : 0, 0, 0, 0);
            Root.PanelOverride = panel;
            Refresh();
        }
        public void ResetEffects() { _pendingTarget = 0; Root.Reset(); }
        private bool TryFrequency(out int result)
        {
            result = 0;
            var text = _frequency.Text;
            var relative = text.StartsWith('+') || text.StartsWith('-');
            if (!SWHolocommFrequency.TryParse(text, relative, out var value)) return false;
            if (relative)
            {
                if (_current == 0 || value == 0) return false;
                value += _current;
            }
            result = value;
            return value is >= 10000 and <= 99999;
        }
        private void Refresh()
        {
            _editor.Visible = _canTune && (_selected || _expanded);
            _editToggle.Text = (_current is >= 10000 and <= 99999 ? SWHolocommFrequency.Format(_current) : "—") + (_expanded ? " ▴" : " ▾");
            _editToggle.Visible = !_selected;
            _editToggle.Disabled = !_enabled || !_canTune;
            _tune.Disabled = !_enabled || !TryFrequency(out _);
            _select.Visible = !_selected;
            _select.Disabled = !_enabled || _selected;
            _select.Text = L(_selected ? "selected" : "select");
            _tune.SetAppearance(Cyan);
            _select.SetAppearance(_selected ? Cyan : Ink, selected: _selected);
        }
    }

    private sealed class DirectoryRow
    {
        public readonly SWHolocommTuningPanel Root = new() { PanelOverride = SWTerminalStyle.Box(Panel, Edge, 1, 8, 6), HorizontalExpand = true };
        private readonly SWHolocommWindow _owner;
        private readonly string _id;
        private readonly Label _label = new() { FontColorOverride = Ink, HorizontalExpand = true };
        private readonly Label _preview = new() { FontColorOverride = Cyan };
        private readonly LineEdit _shift = new() { StyleBoxOverride = InputBox(), MinHeight = 30, HorizontalExpand = true, IsValid = text => text.Length <= 8 && text.All(c => char.IsAsciiDigit(c) || c is '+' or '-' or '.' or ',') };
        private readonly SWHolocommButton _rotate = Button("rotate-short", "rotate-hint");
        private int _frequency;
        private bool _enabled;
        private bool _confirmed;
        public DirectoryRow(SWHolocommWindow owner, SWHolocommPreset preset)
        {
            _owner = owner;
            _id = preset.Id;
            var box = Column(4);
            Root.AddChild(box);
            box.AddChild(_label);
            _shift.PlaceHolder = L("shift-placeholder");
            _shift.ToolTip = L("shift-hint");
            box.AddChild(_shift);
            box.AddChild(_preview);
            box.AddChild(_rotate);
            _shift.OnTextChanged += _ => { CancelConfirmation(); Refresh(); };
            _rotate.SetAppearance(Red);
            _rotate.OnPressed += args =>
            {
                if (_owner._state is not { Commander: true, CanRotate: true, Enabled: true } || !TryShift(out var delta, out _)) return;
                if (!_confirmed) { _confirmed = true; _rotate.Text = L("confirm-rotate"); return; }
                CancelConfirmation();
                _owner.Send(SWHolocommOp.Rotate, _id, delta, _frequency);
            };
        }
        private bool TryShift(out int delta, out long target)
        {
            target = 0;
            if (!SWHolocommFrequency.TryParse(_shift.Text, true, out delta) || delta == 0) return false;
            target = (long) _frequency + delta;
            return target is >= 10000 and <= 99999;
        }
        private void Refresh()
        {
            var valid = TryShift(out var delta, out var target);
            _preview.Text = valid ? $"{SWHolocommFrequency.Format(_frequency)} {(delta > 0 ? "+" : "−")} {SWHolocommFrequency.Format(Math.Abs(delta))} → {SWHolocommFrequency.Format((int) target)}" : L("shift-hint");
            _rotate.Disabled = !_enabled || !valid;
        }
        public void Update(SWHolocommPreset preset, bool enabled, SWHolocommConfirmation? confirmation)
        {
            if (enabled && confirmation is { Op: SWHolocommOp.Rotate } && confirmation.Channel == _id &&
                confirmation.Frequency == preset.Frequency && confirmation.PreviousFrequency != confirmation.Frequency)
            {
                Root.Confirm(network: true);
                _owner._scope.ConfirmNetwork();
            }
            if (_frequency != preset.Frequency || _enabled != enabled) CancelConfirmation();
            _frequency = preset.Frequency;
            _enabled = enabled;
            _label.Text = Loc.GetString("sw-holocomm-ui-directory-row", ("name", preset.Name), ("frequency", SWHolocommFrequency.Format(preset.Frequency)));
            _label.ToolTip = _label.Text;
            Refresh();
        }
        public void ResetEffects() { Root.Reset(); CancelConfirmation(); }
        public void CancelConfirmation() { _confirmed = false; _rotate.Text = L("rotate-short"); }
    }

}

/// <summary>Local glass controls for the personal holocommunicator.</summary>
public sealed class SWHolocommButton : Button
{
    private Color _color = Color.FromHex("#DCEFF3");
    private bool _selected, _primary, _quiet, _danger;
    public SWHolocommButton() { ModulateSelfOverride = Color.White; RefreshAppearance(); }
    public void SetAppearance(Color color, bool primary = false, bool selected = false, bool quiet = false, bool tab = false, bool danger = false)
    {
        _color = color; _selected = selected; _primary = primary; _quiet = quiet || tab; _danger = danger;
        RefreshAppearance();
    }
    protected override void DrawModeChanged() { base.DrawModeChanged(); RefreshAppearance(); }
    private void RefreshAppearance()
    {
        if (Label == null) return;
        var hover = DrawMode is DrawModeEnum.Hover or DrawModeEnum.Pressed;
        var fill = Disabled ? Color.FromHex("#10202A") : _danger ? Color.FromHex("#452B2B") :
            _selected ? Color.FromHex("#164354") : _primary && _color == Color.FromHex("#F4BA69") ? Color.FromHex("#77522D") : _primary ? Color.FromHex("#20586A") :
            hover ? Color.FromHex("#174252") : _quiet ? Color.Transparent : Color.FromHex("#102D3B");
        var edge = _selected ? Color.FromHex("#58CDE0") : Color.Transparent;
        StyleBoxOverride = SWTerminalStyle.Box(fill, edge, _selected ? 1 : 0, 7, 5);
        Label.FontOverride = _selected || _primary ? SWGlobalWarConsoleStyle.Strong : SWGlobalWarConsoleStyle.Body;
        Label.FontColorOverride = Disabled ? Color.FromHex("#647C84") : _selected || _primary ? Color.White : _color;
    }
}
