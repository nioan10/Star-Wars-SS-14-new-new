using Content.Shared.CCVar; // SW: respect the server description setting.
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private FlavorText.FlavorText? _flavorText;
    private TextEdit? _flavorTextEdit;

    /// <summary>
    /// Refreshes the flavor text editor status.
    /// </summary>
    public void RefreshFlavorText()
    {
        if (_cfgManager.GetCVar(CCVars.FlavorText)) // SW: use the replicated setting, including runtime changes.
        {
            if (_flavorText != null)
                return;

            _flavorText = new FlavorText.FlavorText();
            TabContainer.AddChild(_flavorText);
            TabContainer.SetTabTitle(TabContainer.ChildCount - 1, Loc.GetString("humanoid-profile-editor-flavortext-tab"));
            _flavorTextEdit = _flavorText.CFlavorTextInput;
            UpdateFlavorTextEdit(); // SW: restore the current profile when the tab appears.

            _flavorText.OnFlavorTextChanged += OnFlavorTextChange;
        }
        else
        {
            if (_flavorText == null)
                return;

            // SW start: keep the selected tab valid when descriptions are disabled.
            var flavorTab = _flavorText.GetPositionInParent();
            var selectedTab = TabContainer.CurrentTab;
            if (selectedTab >= flavorTab)
                TabContainer.CurrentTab = 0;

            TabContainer.RemoveChild(_flavorText);
            if (selectedTab > flavorTab)
                TabContainer.CurrentTab = selectedTab - 1;
            // SW end
            _flavorText.OnFlavorTextChanged -= OnFlavorTextChange;
            _flavorText.Dispose();
            _flavorTextEdit?.Dispose();
            _flavorTextEdit = null;
            _flavorText = null;
        }
    }

    private void OnFlavorTextChange(string content)
    {
        if (Profile is null)
            return;

        Profile = Profile.WithFlavorText(content);
        SetDirty();
    }

    private void UpdateFlavorTextEdit()
    {
        if (_flavorTextEdit != null)
        {
            _flavorTextEdit.TextRope = new Rope.Leaf(Profile?.FlavorText ?? "");
        }
    }
}
